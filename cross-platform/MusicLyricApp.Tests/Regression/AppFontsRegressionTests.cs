using Avalonia.Headless.XUnit;
using Avalonia.Media;
using AvaloniaEdit;
using MusicLyricApp.Core;

namespace MusicLyricAppTest.Regression;

/// <summary>
/// Issue #346: on Linux the system default font can be a Type1 font Avalonia cannot read, and the app quit at start.
/// The default family ($Default) must be the bundled Inter, never whatever the system reports.
/// </summary>
public class AppFontsRegressionTests
{
    [AvaloniaFact]
    public void DefaultFamilyIsTheBundledInter()
    {
        Assert.Equal("Inter", FontManager.Current.DefaultFontFamily.Name);
        var glyphs = Typeface.Default.GlyphTypeface;
        Assert.Equal("Inter", glyphs.FamilyName);

        // The editor measures text with $Default in its constructor, before any style applies; that is where it crashed.
        var editor = new TextEditor();
        Assert.True(editor.TextArea.TextView.DefaultLineHeight > 0);
    }
}
