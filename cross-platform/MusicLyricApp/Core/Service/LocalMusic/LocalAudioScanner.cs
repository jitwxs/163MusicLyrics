using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MusicLyricApp.Core.Service.LocalMusic;

public sealed record LocalAudioFile(string Path, string Title, string Artist, string Album, long Duration,
    string? Error = null);

public interface IAudioMetadataReader
{
    LocalAudioFile Read(string path);
}

/// <summary>Reads tags without modifying the audio. Filename parsing only fills missing tags.</summary>
public sealed class AudioMetadataReader : IAudioMetadataReader
{
    // Cover art can make an ID3 chunk large, but anything beyond this is not a plausible tag.
    private const long MaxId3ChunkSize = 64L * 1024 * 1024;

    public LocalAudioFile Read(string path)
    {
        var (fileTitle, fileArtist) = ParseFileName(path);
        string? title, artist, album;
        long duration;
        if (string.Equals(System.IO.Path.GetExtension(path), ".dff", StringComparison.OrdinalIgnoreCase))
        {
            // TagLibSharp has no DSDIFF support, so DFF goes through the chunk reader below.
            (var tag, duration) = ReadDff(path);
            (title, artist, album) = (tag?.Title, JoinPerformers(tag?.Performers), tag?.Album);
        }
        else
        {
            // Exceptions (corrupt files etc.) propagate so the scanner reports them as row errors.
            using var file = TagLib.File.Create(path);
            (title, artist, album) = (file.Tag.Title, JoinPerformers(file.Tag.Performers), file.Tag.Album);
            duration = (long)file.Properties.Duration.TotalMilliseconds;
        }
        return new LocalAudioFile(path,
            string.IsNullOrWhiteSpace(title) ? fileTitle : title.Trim(),
            string.IsNullOrWhiteSpace(artist) ? fileArtist : artist,
            album?.Trim() ?? "", duration);
    }

    private static string? JoinPerformers(string[]? performers) =>
        performers?.Any(x => !string.IsNullOrWhiteSpace(x)) == true
            ? string.Join(" / ", performers.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())) : null;

    /// <summary>
    /// Walks the DSDIFF (DFF) chunks: duration comes from PROP plus the DSD/DST chunk, tags from the
    /// unofficial but common "ID3 " chunk, which writers place after the audio data near the end of the file.
    /// </summary>
    private static (TagLib.Id3v2.Tag? Tag, long Duration) ReadDff(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[12];
        if (stream.Read(header[..4]) != 4 || !header[..4].SequenceEqual("FRM8"u8)
            || stream.Read(header) != 12 || !header[8..].SequenceEqual("DSD "u8))
            throw new TagLib.CorruptFileException("Not a DSDIFF (DFF) file.");

        TagLib.Id3v2.Tag? tag = null;
        uint sampleRate = 0, channels = 0;
        long dsdBytes = 0, dstFrames = 0, dstFrameRate = 0;
        // Iterate to the end of the file rather than the FRM8 size: some taggers append the ID3 chunk after it.
        while (stream.Position + 12 <= stream.Length)
        {
            var start = stream.Position;
            if (stream.Read(header) != 12) break;
            var id = Encoding.ASCII.GetString(header[..4]);
            var size = BinaryPrimitives.ReadInt64BigEndian(header[4..]);
            var dataStart = start + 12;
            if (size < 0 || size > stream.Length - dataStart) break;
            switch (id)
            {
                case "PROP":
                    (sampleRate, channels) = ReadDffProperties(stream, dataStart + size);
                    break;
                case "DSD ":
                    dsdBytes = size;
                    break;
                case "DST ":
                    (dstFrames, dstFrameRate) = ReadDstFrameInfo(stream, dataStart + size);
                    break;
                case "ID3 " when tag == null && size <= MaxId3ChunkSize:
                    var data = new byte[size];
                    stream.ReadExactly(data);
                    try { tag = new TagLib.Id3v2.Tag(new TagLib.ByteVector(data)); }
                    catch (TagLib.CorruptFileException) { } // A broken tag must not hide the filename fallback.
                    break;
            }
            // DSDIFF pads odd-sized chunks to an even length.
            stream.Position = dataStart + size + (size & 1);
        }

        long duration = 0;
        if (dsdBytes > 0 && sampleRate > 0 && channels > 0)
            duration = (long)(dsdBytes * 8 * 1000.0 / ((double)sampleRate * channels));
        else if (dstFrames > 0 && dstFrameRate > 0)
            duration = dstFrames * 1000 / dstFrameRate;
        return (tag, duration);
    }

    private static (uint SampleRate, uint Channels) ReadDffProperties(Stream stream, long end)
    {
        Span<byte> buffer = stackalloc byte[12];
        if (stream.Read(buffer[..4]) != 4 || !buffer[..4].SequenceEqual("SND "u8)) return (0, 0);
        uint sampleRate = 0, channels = 0;
        while (stream.Position + 12 <= end && stream.Read(buffer) == 12)
        {
            var size = BinaryPrimitives.ReadInt64BigEndian(buffer[4..]);
            var next = stream.Position + size + (size & 1);
            if (size < 0 || next > end) break;
            if (buffer[..4].SequenceEqual("FS  "u8) && size >= 4 && stream.Read(buffer[..4]) == 4)
                sampleRate = BinaryPrimitives.ReadUInt32BigEndian(buffer);
            else if (buffer[..4].SequenceEqual("CHNL"u8) && size >= 2 && stream.Read(buffer[..2]) == 2)
                channels = BinaryPrimitives.ReadUInt16BigEndian(buffer);
            stream.Position = next;
        }
        return (sampleRate, channels);
    }

    private static (long Frames, long FrameRate) ReadDstFrameInfo(Stream stream, long end)
    {
        // The DST chunk starts with FRTE: frame count (uint32) and frame rate (uint16).
        Span<byte> buffer = stackalloc byte[18];
        if (stream.Position + 18 > end || stream.Read(buffer) != 18 || !buffer[..4].SequenceEqual("FRTE"u8))
            return (0, 0);
        return (BinaryPrimitives.ReadUInt32BigEndian(buffer[12..]), BinaryPrimitives.ReadUInt16BigEndian(buffer[16..]));
    }

    public static (string Title, string Artist) ParseFileName(string path)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(path).Trim();
        // Preserve numeric song titles; only remove a track number when followed by a separator and text.
        stem = Regex.Replace(stem, @"^\d{1,3}\s*[-._]\s*(?=\S)", "");
        var parts = Regex.Split(stem, @"\s+[-–—]\s+", RegexOptions.None, TimeSpan.FromSeconds(1));
        return parts.Length == 2 ? (parts[1].Trim(), parts[0].Trim()) : (stem, "");
    }
}

public sealed class LocalAudioScanner(IAudioMetadataReader? reader = null)
{
    private readonly IAudioMetadataReader _reader = reader ?? new AudioMetadataReader();
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".m4a", ".ogg", ".wav", ".wma", ".ape", ".dsf", ".dff" };

    public void Scan(string root, bool recursive, IProgress<LocalAudioFile> files,
        IProgress<string> issues, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(System.IO.Path.GetFullPath(root));
        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(directory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                issues.Report($"{directory}: {ex.Message}");
                continue;
            }
            Array.Sort(entries, StringComparer.Ordinal);
            foreach (var path in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var attributes = File.GetAttributes(path);
                    // Do not follow symlinks: prevents loops and escaping the selected directory.
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (recursive) pending.Push(path);
                        continue;
                    }
                    if (!Extensions.Contains(System.IO.Path.GetExtension(path))) continue;
                    files.Report(_reader.Read(path));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (Extensions.Contains(System.IO.Path.GetExtension(path)))
                        files.Report(new LocalAudioFile(path, "", "", "", 0, ex.Message));
                    else issues.Report($"{path}: {ex.Message}");
                }
            }
        }
    }
}
