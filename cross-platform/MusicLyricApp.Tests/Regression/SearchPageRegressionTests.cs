using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Moq;
using MusicLyricApp.Core.Localization;
using MusicLyricApp.Models;
using MusicLyricApp.ViewModels;
using MusicLyricApp.ViewModels.Messages;
using MusicLyricApp.Views;
using TKCode.Arc;

namespace MusicLyricAppTest.Regression;

/// <summary>The Arc search page: query controls, empty states, fuzzy results in place and toasts.</summary>
public class SearchPageRegressionTests
{
    private sealed class Scope : IDisposable
    {
        public TestWorkspace Ws { get; } = new();
        public MainWindow Window { get; }
        public MainWindowViewModel Vm { get; }
        public SearchView Page { get; }

        public Scope()
        {
            Ws.Settings.Config.ConfirmBeforeExit = false;
            Ws.Storage().SaveConfig(Ws.Settings);
            Window = new MainWindow(Ws.Storage(), Ws.Search(new(MockBehavior.Strict)));
            Vm = Assert.IsType<MainWindowViewModel>(Window.DataContext);
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Page = Window.FindControl<SearchView>("SearchPage")!;
        }

        public T Find<T>(string name) where T : Control =>
            Assert.Single(Page.GetVisualDescendants().OfType<T>(), x => x.Name == name);

        public void Dispose()
        {
            Window.Close();
            WeakReferenceMessenger.Default.UnregisterAll(Vm);
            Ws.Dispose();
        }
    }

    [AvaloniaFact]
    public void FormatControlsRefreshLoadedLyricsWithoutSearching()
    {
        using var scope = new Scope();
        var vm = scope.Vm;
        var song = TestWorkspace.Song(lyric: "[00:01.000]hello");
        song.LyricVo.TranslateLyric = "[00:01.000]你好";
        vm.SettingBean.Config.OutputLyricTypes = "0,1";
        vm.SearchResultViewModel.SaveVoMap.Add("123", song);
        vm.SearchResultViewModel.SongName = song.SongVo.Name;
        vm.SearchResultViewModel.ConsoleOutput = "previous preview";

        // Drive the actual controls to cover their two-way bindings as well as the renderer.
        scope.Find<Select>("LrcTypeSelect").SelectedItem =
            vm.SearchParamViewModel.LrcType.Items.Single(x => x.Value == ShowLrcTypeEnum.MERGE);
        vm.SearchParamViewModel.LrcMergeSeparator = " / ";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("[00:01.000]hello / 你好", scope.Find<AvaloniaEdit.TextEditor>("LyricPreview").Text);

        scope.Find<Select>("OutputFormatSelect").SelectedItem =
            vm.SearchParamViewModel.OutputFormat.Items.Single(x => x.Value == OutputFormatEnum.SRT);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("00:00:01,000 -->", scope.Find<AvaloniaEdit.TextEditor>("LyricPreview").Text);
        Assert.Contains("hello / 你好", vm.SearchResultViewModel.ConsoleOutput);

        scope.Find<Select>("OutputFormatSelect").SelectedItem =
            vm.SearchParamViewModel.OutputFormat.Items.Single(x => x.Value == OutputFormatEnum.LRC);
        scope.Find<Select>("LrcTypeSelect").SelectedItem =
            vm.SearchParamViewModel.LrcType.Items.Single(x => x.Value == ShowLrcTypeEnum.STAGGER);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(string.Join(Environment.NewLine, "[00:01.000]hello", "[00:01.000]你好"),
            scope.Find<AvaloniaEdit.TextEditor>("LyricPreview").Text);
        Assert.Same(song, vm.SearchResultViewModel.SaveVoMap["123"]);
        Assert.Equal(song.SongVo.Name, vm.SearchResultViewModel.SongName);
        Assert.Empty(vm.TipErrorMessage);
    }

    [AvaloniaFact]
    public void LeavingSettingsRefreshesTimestampAndLyricOrder()
    {
        using var scope = new Scope();
        var vm = scope.Vm;
        var song = TestWorkspace.Song(lyric: "[00:01.000]hello");
        song.LyricVo.TranslateLyric = "[00:01.000]你好";
        vm.SettingBean.Config.OutputLyricTypes = "0,1";
        vm.SearchResultViewModel.SaveVoMap.Add("123", song);
        vm.SearchResultViewModel.SongName = song.SongVo.Name;
        vm.CurrentPageKey = MainWindowViewModel.PageSettings;
        var settings = vm.SettingViewModel!;
        settings.SelectedLyricsTypeItem = settings.LyricsTypes[1];
        settings.MoveUpCommand.Execute(null);
        vm.SettingBean.Config.LrcTimestampFormat = "[mm:ss]";
        vm.CurrentPageKey = MainWindowViewModel.PageSearch;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(string.Join(Environment.NewLine, "[00:01]你好", "[00:01]hello"),
            scope.Find<AvaloniaEdit.TextEditor>("LyricPreview").Text);
        Assert.Empty(vm.TipErrorMessage);
    }

    [AvaloniaFact]
    public void EnterInSearchFieldRunsOneExactSearch()
    {
        using var scope = new Scope();
        var tips = new List<(string Message, bool IsError)>();
        scope.Vm.TipRaised += (message, isError) => tips.Add((message, isError));
        scope.Vm.IsBlurSearch = true;

        var field = scope.Find<SearchField>("SearchTextBox");
        field.Focus();
        scope.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scope.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        // Enter forces an exact search; an empty query reports exactly one error and opens no fuzzy results.
        Assert.False(scope.Vm.IsBlurSearch);
        var tip = Assert.Single(tips);
        Assert.True(tip.IsError);
        Assert.False(scope.Vm.IsShowingBlurResults);
    }

    [AvaloniaFact]
    public void SodaMusicSourceIsOfferedAndHidesTheSignInButton()
    {
        using var scope = new Scope();
        var source = scope.Find<SegmentedControl>("SourceSegment");
        var login = scope.Find<TKCode.Arc.Button>("LoginStatusButton");
        Assert.True(login.IsEffectivelyVisible);

        var soda = Assert.Single(source.Items.OfType<SegmentedOption>(),
            o => Equals(o.Value, SearchSourceEnum.SODA_MUSIC));
        Assert.Equal(LocalizationService.Get("Enum.SearchSourceEnum.SODA_MUSIC"), soda.Label);

        source.SelectedValue = SearchSourceEnum.SODA_MUSIC;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SearchSourceEnum.SODA_MUSIC, scope.Vm.SearchParamViewModel.SearchSource.Value);
        // Soda Music needs no cookie, so there is no sign-in state to show.
        Assert.False(login.IsEffectivelyVisible);

        source.SelectedValue = SearchSourceEnum.QQ_MUSIC;
        Dispatcher.UIThread.RunJobs();
        Assert.True(login.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void SegmentedControlsAndViewModelStayInSync()
    {
        using var scope = new Scope();
        var source = scope.Find<SegmentedControl>("SourceSegment");
        var type = scope.Find<SegmentedControl>("TypeSegment");
        var param = scope.Vm.SearchParamViewModel;

        Assert.Equal(param.SearchSource.Value, source.SelectedValue);
        Assert.Equal(param.SearchType.Value, type.SelectedValue);

        source.SelectedValue = SearchSourceEnum.QQ_MUSIC;
        type.SelectedValue = SearchTypeEnum.PLAYLIST_ID;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SearchSourceEnum.QQ_MUSIC, param.SearchSource.Value);
        Assert.Equal(SearchTypeEnum.PLAYLIST_ID, param.SearchType.Value);
        Assert.Equal(SearchSourceEnum.QQ_MUSIC, scope.Vm.SettingBean.Param.SearchSource);

        param.SearchSource.Value = SearchSourceEnum.NET_EASE_MUSIC;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SearchSourceEnum.NET_EASE_MUSIC, source.SelectedValue);
    }

    [AvaloniaFact]
    public void EmptyStatesShowUntilASongIsRendered()
    {
        using var scope = new Scope();
        var songEmpty = scope.Find<EmptyState>("SongEmptyState");
        var previewEmpty = scope.Find<EmptyState>("PreviewEmptyState");
        var strip = scope.Find<Border>("SongPlaybackPanel");
        // Before any search: one guide in the preview area, no song strip.
        Assert.True(songEmpty.IsVisible);
        Assert.False(previewEmpty.IsVisible);
        Assert.False(strip.IsVisible);
        Assert.Equal(LocalizationService.Get("Search.EmptyTitle"), songEmpty.Title);

        // A song without lyrics: the strip shows the song, the preview says there are no lyrics.
        scope.Vm.SearchResultViewModel.SongName = "song";
        Dispatcher.UIThread.RunJobs();
        Assert.True(strip.IsVisible);
        Assert.False(songEmpty.IsVisible);
        Assert.True(previewEmpty.IsVisible);

        scope.Vm.SearchResultViewModel.ConsoleOutput = "[00:01.000]hello";
        Dispatcher.UIThread.RunJobs();
        Assert.False(songEmpty.IsVisible);
        Assert.False(previewEmpty.IsVisible);
        Assert.Equal("[00:01.000]hello", scope.Find<AvaloniaEdit.TextEditor>("LyricPreview").Text);
        Assert.Equal("song", scope.Find<TextBlock>("SongTitle").Text);
        // A long title stays within two lines so the lyrics keep the room.
        Assert.Equal(2, scope.Find<TextBlock>("SongTitle").MaxLines);

        // Badge.Icon renders a raw Geometry as its type name; every badge icon must be a control.
        var badges = scope.Page.GetVisualDescendants().OfType<Badge>().ToList();
        Assert.NotEmpty(badges);
        Assert.All(badges, b => Assert.IsType<ArcGlyph>(b.Icon));
    }

    [AvaloniaFact]
    public void FuzzyResultsReplacePreviewAndBackReturnsToIt()
    {
        using var scope = new Scope();
        var result = new SearchResultVo { SearchSource = SearchSourceEnum.QQ_MUSIC };
        result.SongVos.Add(new() { DisplayId = "1", Title = "song", AuthorName = ["singer"], AlbumName = "album" });
        var results = new BlurSearchViewModel([result]);
        results.LoadTypeAResults();
        var save = scope.Find<TKCode.Arc.Button>("SaveButton");
        var view = scope.Find<BlurSearchView>("BlurResultsView");
        Assert.False(view.IsVisible);
        Assert.True(save.IsEffectivelyVisible);

        scope.Vm.BlurResults = results;
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.IsVisible);
        Assert.Same(results, view.DataContext);
        Assert.Single(results.SearchResults);
        // The results view carries its own primary action, so the page's save bar steps aside.
        Assert.False(save.IsEffectivelyVisible);

        view.FindControl<TKCode.Arc.Button>("BackButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(scope.Vm.BlurResults);
        Assert.False(view.IsVisible);
        Assert.True(save.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void ChoosingFuzzyResultsClosesThemAndRequestsLyrics()
    {
        using var scope = new Scope();
        var result = new SearchResultVo { SearchSource = SearchSourceEnum.QQ_MUSIC };
        result.SongVos.Add(new() { DisplayId = "1", Title = "song", AuthorName = ["singer"], AlbumName = "album" });
        var results = new BlurSearchViewModel([result]);
        results.LoadTypeAResults();
        scope.Vm.BlurResults = results;
        var receiver = new object();
        string? requested = null;
        WeakReferenceMessenger.Default.Register<BlurSearchResultsMessage>(receiver, (_, m) => requested = m.Value);
        try
        {
            results.SelectedItems = results.SearchResults.Cast<object>().ToList();
            results.DownloadSelectedCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("qq.com/songDetail/1", requested);
            Assert.Null(scope.Vm.BlurResults);
        }
        finally { WeakReferenceMessenger.Default.UnregisterAll(receiver); }
    }

    [AvaloniaFact]
    public void SwitchingLanguageRelabelsSelectsAndTheSourceBadge()
    {
        var original = LocalizationService.Instance.Language;
        var ws = new TestWorkspace();
        ws.Settings.Config.ConfirmBeforeExit = false;
        ws.Settings.Config.Language = "en-US";
        ws.Storage().SaveConfig(ws.Settings);
        var window = new MainWindow(ws.Storage(), ws.Search(new(MockBehavior.Strict)));
        var vm = Assert.IsType<MainWindowViewModel>(window.DataContext);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var select = Assert.Single(window.GetVisualDescendants().OfType<Select>(), s => s.Name == "LrcTypeSelect");
            Assert.NotNull(vm.SearchParamViewModel.LrcType.Selected);
            Assert.Equal(vm.SearchParamViewModel.LrcType.Selected.DisplayName, select.SelectedText);
            vm.SearchResultViewModel.SetSongSource(SearchSourceEnum.QQ_MUSIC);
            var english = vm.SearchResultViewModel.SongSource;

            LocalizationService.Instance.SetLanguage("zh-CN");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(LocalizationService.Get("Enum.ShowLrcTypeEnum." + vm.SearchParamViewModel.LrcType.Value), select.SelectedText);
            Assert.Equal(LocalizationService.Get("Enum.SearchSourceEnum.QQ_MUSIC"), vm.SearchResultViewModel.SongSource);
            Assert.NotEqual(english, vm.SearchResultViewModel.SongSource);

            // Repeated switches while the page is hidden (as from the settings page) keep following.
            vm.CurrentPageKey = MainWindowViewModel.PageSettings;
            foreach (var language in new[] { "en-US", "zh-TW", "zh-CN", "zh-TW", "en-US", "zh-CN" })
            {
                LocalizationService.Instance.SetLanguage(language);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(LocalizationService.Get("Enum.ShowLrcTypeEnum." + vm.SearchParamViewModel.LrcType.Value), select.SelectedText);
            }
        }
        finally
        {
            window.Close();
            WeakReferenceMessenger.Default.UnregisterAll(vm);
            LocalizationService.Instance.SetLanguage(original);
            ws.Dispose();
        }
    }

    [AvaloniaFact]
    public void StatusMessagesAppearAsToasts()
    {
        using var scope = new Scope();
        scope.Vm.ExecuteCloseBlurResultsCommand.Execute(null);
        scope.Vm.ExecuteOpenDownloadManagerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var stack = Assert.IsType<ToastStack>(ToastHost.GetStack(scope.Window));
        Assert.True(stack.Count > 0);
        Assert.Equal(LocalizationService.Get("Status.Main.DownloadOpened"), scope.Vm.TipNormalMessage);
    }

    /// <summary>Issue #348: toasts covered the save button at the bottom right of the page.</summary>
    [AvaloniaFact]
    public void ToastsStayAboveTheVisiblePageActionBar()
    {
        using var scope = new Scope();
        scope.Vm.ExecuteCloseBlurResultsCommand.Execute(null);
        var stack = scope.Window.FindControl<ToastStack>("Toasts")!;
        Assert.Same(stack, ToastHost.GetStack(scope.Window));
        Toast.Show(scope.Window, "命中本地缓存");
        // An empty download manager has no action bar, so the stack keeps its usual place.
        scope.Vm.CurrentPageKey = MainWindowViewModel.PageBatch;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, stack.Margin.Bottom);
        scope.Vm.BatchSearchViewModel.Items.Add(new BatchSearchItemViewModel { SongId = "186008", SongName = "园游会" });
        Dispatcher.UIThread.RunJobs();

        foreach (var page in new[] { MainWindowViewModel.PageSearch, MainWindowViewModel.PageBatch,
                     MainWindowViewModel.PageConvert, MainWindowViewModel.PageLocal })
        {
            scope.Vm.CurrentPageKey = page;
            Dispatcher.UIThread.RunJobs();
            var bar = Assert.Single(scope.Window.GetVisualDescendants().OfType<Control>(),
                x => ToastInset.GetAvoid(x) && x.IsEffectivelyVisible);
            var barTop = bar.TranslatePoint(default, scope.Window)!.Value.Y;
            var list = Assert.Single(stack.GetVisualDescendants().OfType<Control>(), x => x.Name == "PART_List");
            var toastBottom = list.TranslatePoint(new Point(0, list.Bounds.Height), scope.Window)!.Value.Y;
            Assert.True(list.Bounds.Height > 0, page);
            Assert.True(toastBottom <= barTop, $"{page}: toast bottom {toastBottom} overlaps action bar top {barTop}");
        }

        scope.Vm.CurrentPageKey = "settings/lyrics";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, stack.Margin.Bottom);
    }
}
