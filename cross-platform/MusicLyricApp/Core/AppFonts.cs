using Avalonia;
using Avalonia.Media;
using TKCode.Arc.Fonts;

namespace MusicLyricApp.Core;

/// <summary>
/// The fonts the app ships with, and the default family that points at them.
/// </summary>
public static class AppFonts
{
    /// <summary>Inter, bundled through <c>WithInterFont()</c>; Arc's body text already uses it.</summary>
    public const string DefaultFamilyName = "fonts:Inter#Inter";

    /// <summary>
    /// Registers Inter, Geist and Geist Mono, and makes Inter the default family (<c>$Default</c>). Without that,
    /// <c>$Default</c> is whatever the system reports, and on Linux fontconfig can report a Type1 font such as
    /// Bitstream Charter from xfonts-scalable. Avalonia cannot read Type1 ("No cmap table found"), so the first
    /// control that measured text before its style applied (the lyric editor) threw and the app quit at start
    /// (#346). Characters Inter lacks, such as Chinese, still fall back to system fonts by character.
    /// </summary>
    public static AppBuilder WithAppFonts(this AppBuilder builder) => builder
        .WithInterFont()
        .WithArcFonts()
        .With(new FontManagerOptions { DefaultFamilyName = DefaultFamilyName });
}
