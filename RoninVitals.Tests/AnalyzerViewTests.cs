using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RoninVitals.Analyzer;
using RoninVitals.ViewModels;
using RoninVitals.Views;

namespace RoninVitals.Tests;

/// <summary>The Analyzer screen bound to a real view model and laid out, so a bad binding or template shows up here and not at the person's desk.</summary>
public sealed class AnalyzerViewTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("analyzer-view");

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class StubScanner(TaskCompletionSource<ScanOutcome>? gate = null) : IAnalyzerScanner
    {
        public Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
        {
            writeLog("[Stub] scanning");
            if (gate is not null) return gate.Task.WaitAsync(cancellationToken);

            var root = new DiskNode { Name = "Data", FullPath = target.FullPath, IsDirectory = true, SizeBytes = 2048 };
            root.Children.Add(new DiskNode { Name = "big.bin", FullPath = target.FullPath + @"\big.bin", SizeBytes = 2048, Parent = root });
            return Task.FromResult(new ScanOutcome(root, "Directory walk", TimeSpan.FromSeconds(2), 1));
        }
    }

    private sealed record SamplePanel(string Words);

    private static readonly AnalyzerTool[] Tools =
    [
        new("quick", "Quick look", "Shows something without a scan.", "M3,3 L21,21", NeedsScan: false, _ => new SamplePanel("hello from the tool")),
        new("sizes", "Biggest items", "Ranks what is taking the space.", "M3,21 L21,3", NeedsScan: true, _ => new SamplePanel("ranked")),
    ];

    private AnalyzerViewModel ModelWithTools() =>
        new(() => { }, new StubScanner(), () => [], () => null, _ => { }, tools: Tools, resolvePath: AnalyzerViewModelTests.ResolveNow) { TargetText = _folder.FullName };

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private AnalyzerViewModel Model(IAnalyzerScanner scanner) => new(() => { }, scanner, () => [], () => null, _ => { }, resolvePath: AnalyzerViewModelTests.ResolveNow) { TargetText = _folder.FullName };

    private static AnalyzerView Show(AnalyzerViewModel model)
    {
        var view = new AnalyzerView { DataContext = model };
        view.Measure(new Size(900, 640));
        view.Arrange(new Rect(0, 0, 900, 640));
        view.UpdateLayout();
        return view;
    }

    [Fact]
    public void AScanResultAppearsAsATreeRowNamedForAScreenReader() => UiThread.Run(() =>
    {
        var model = Model(new StubScanner());
        var view = Show(model);
        var tree = (TreeView)view.FindName("ScanTree");
        Assert.Empty(tree.Items);

        model.ScanCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        view.UpdateLayout();

        var row = Assert.IsType<TreeViewItem>(tree.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.Equal("Data, folder, 2 KB", AutomationProperties.GetName(row));
        Assert.Equal(AnalyzerState.Done, model.State);
        return true;
    });

    private static void Point(UIElement element, bool enter) =>
        element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = enter ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });

    [Fact]
    public void EveryTabHasANameAndHelpTextAndTheCaptionFollowsThePointer() => UiThread.Run(() =>
    {
        var model = ModelWithTools();
        var view = Show(model);
        var tabs = (TabControl)view.FindName("ToolTabs");
        var caption = (TextBlock)view.FindName("ToolCaption");

        var items = Descendants<TabItem>(tabs).ToList();

        Assert.Equal(2, items.Count);
        Assert.Equal(["Quick look", "Biggest items"], items.Select(AutomationProperties.GetName));
        Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(item))));
        Assert.Contains("Needs a finished scan first", AutomationProperties.GetHelpText(items[1]));
        Assert.Equal(AnalyzerViewModel.NoScanHint, caption.Text);

        Point(items[0], enter: true);
        Assert.Equal("Shows something without a scan.", caption.Text);

        Point(items[0], enter: false);
        Assert.Equal(AnalyzerViewModel.NoScanHint, caption.Text);
        return true;
    });

    [Fact]
    public void ATabForAToolThatNeedsAScanIsDisabledUntilThereIsOneAndNoTabIsPickedOnItsOwn() => UiThread.Run(() =>
    {
        var model = ModelWithTools();
        var view = Show(model);
        var tabs = (TabControl)view.FindName("ToolTabs");
        var items = Descendants<TabItem>(tabs).ToList();

        Assert.True(items[0].IsEnabled);
        Assert.False(items[1].IsEnabled);
        Assert.Null(tabs.SelectedItem);
        Assert.Null(model.ToolPanel);

        model.ScanCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        view.UpdateLayout();

        Assert.True(Descendants<TabItem>(tabs).All(item => item.IsEnabled));
        Assert.Null(tabs.SelectedItem);
        return true;
    });

    [Fact]
    public void PickingATabOpensItsPanelAndAnotherTabReplacesIt() => UiThread.Run(() =>
    {
        var model = ModelWithTools();
        var view = Show(model);
        view.Resources.Add(new DataTemplateKey(typeof(SamplePanel)), new DataTemplate(typeof(SamplePanel)) { VisualTree = new FrameworkElementFactory(typeof(Border)) });
        var tabs = (TabControl)view.FindName("ToolTabs");

        tabs.SelectedIndex = 0;
        view.UpdateLayout();
        Assert.Equal("Quick look", model.SelectedTool?.Title);
        Assert.IsType<SamplePanel>(model.ToolPanel);

        model.ScanCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        tabs.SelectedIndex = 1;
        view.UpdateLayout();
        Assert.Equal("Biggest items", model.SelectedTool?.Title);
        Assert.True(model.ToolItems[1].IsSelected);
        return true;
    });

    [Fact]
    public void TabsStackIntoMoreRowsInANarrowPaneAndEveryTabStaysInsideThePane() => UiThread.Run(() =>
    {
        var model = new AnalyzerViewModel(() => { }, new StubScanner(), () => [], () => null, _ => { }, resolvePath: AnalyzerViewModelTests.ResolveNow) { TargetText = _folder.FullName };
        var view = new AnalyzerView { DataContext = model };
        view.Measure(new Size(820, 640));
        view.Arrange(new Rect(0, 0, 820, 640));
        view.UpdateLayout();
        var tabs = (TabControl)view.FindName("ToolTabs");
        var items = Descendants<TabItem>(tabs).ToList();

        Assert.Equal(model.ToolItems.Count, items.Count);
        var rows = items.Select(item => Math.Round(item.TransformToAncestor(tabs).Transform(new Point(0, 0)).Y)).Distinct().Count();
        Assert.True(rows > 1, "six tabs should not fit on one row of a narrow pane");
        Assert.All(items, item => Assert.True(item.TransformToAncestor(tabs).Transform(new Point(item.ActualWidth, 0)).X <= tabs.ActualWidth + 0.5, $"{AutomationProperties.GetName(item)} runs off the right edge"));
        return true;
    });

    [Fact]
    public void TheToolTabsSitAboveTheToolsPanelInTheBandBesideTheStatusLine() => UiThread.Run(() =>
    {
        var view = Show(ModelWithTools());
        var tabs = (TabControl)view.FindName("ToolTabs");
        var card = (FrameworkElement)view.FindName("ToolCard");

        var tabsBox = tabs.TransformToAncestor(view).TransformBounds(new Rect(0, 0, tabs.ActualWidth, tabs.ActualHeight));
        var cardBox = card.TransformToAncestor(view).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));

        Assert.True(tabsBox.Height > 0, "the tabs should be showing");
        Assert.True(tabsBox.Bottom <= cardBox.Top + 0.5, "the tabs should end above the tools card, not sit inside it");
        Assert.True(tabsBox.Left >= cardBox.Left - 0.5 && tabsBox.Right <= cardBox.Right + 0.5, "the tabs stay over the tools card's column");
        return true;
    });

    [Fact]
    public void EveryIconButtonAndTabDrawsItsIconAsAFilledShape() => UiThread.Run(() =>
    {
        var view = Show(ModelWithTools());
        var shapes = Descendants<ButtonBase>((ItemsControl)view.FindName("ActionBar")).SelectMany(Descendants<System.Windows.Shapes.Path>)
            .Concat(Descendants<TabItem>((TabControl)view.FindName("ToolTabs")).SelectMany(Descendants<System.Windows.Shapes.Path>)).ToList();

        Assert.NotEmpty(shapes);
        Assert.All(shapes, shape =>
        {
            Assert.NotNull(shape.Fill);
            Assert.Null(shape.Stroke);
        });
        return true;
    });

    [Fact]
    public void EveryIconIsDrawnAtItsNativeSizeSoPixelArtStaysSharp() => UiThread.Run(() =>
    {
        var view = Show(ModelWithTools());
        var boxes = Descendants<ButtonBase>((ItemsControl)view.FindName("ActionBar")).SelectMany(Descendants<Viewbox>)
            .Concat(Descendants<TabItem>((TabControl)view.FindName("ToolTabs")).SelectMany(Descendants<Viewbox>)).ToList();

        Assert.NotEmpty(boxes);
        Assert.All(boxes, box =>
        {
            Assert.Equal(24, box.Width);
            Assert.Equal(24, box.Height);
        });
        return true;
    });

    [Fact]
    public void EveryActionHasAButtonWithANameAndHelpTextAndTogglesAreToggleButtons() => UiThread.Run(() =>
    {
        var model = ModelWithTools();
        var view = Show(model);
        var bar = (ItemsControl)view.FindName("ActionBar");

        var buttons = Descendants<ButtonBase>(bar).Where(button => button.IsVisible || button.Visibility == Visibility.Visible).ToList();

        Assert.Equal(AnalyzerActionCatalog.All.Count, buttons.Count);
        Assert.Equal(AnalyzerActionCatalog.All.Select(action => action.Title), buttons.Select(AutomationProperties.GetName));
        Assert.All(buttons, button => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(button))));
        Assert.Equal(AnalyzerActionCatalog.All.Select(action => action.IsToggle), buttons.Select(button => button is ToggleButton));
        Assert.All(buttons, button => Assert.False(button.IsEnabled));
        return true;
    });

    [Fact]
    public void ThePointerOverAnActionShowsItsDescriptionInTheCaption() => UiThread.Run(() =>
    {
        var view = Show(ModelWithTools());
        var caption = (TextBlock)view.FindName("ToolCaption");
        var collapse = Descendants<ButtonBase>((ItemsControl)view.FindName("ActionBar")).First(button => AutomationProperties.GetName(button) == "Collapse all");

        Point(collapse, enter: true);
        Assert.Equal("Closes every open folder in the results.", caption.Text);

        Point(collapse, enter: false);
        Assert.Equal(AnalyzerViewModel.NoScanHint, caption.Text);
        return true;
    });

    [Fact]
    public void WithNoToolsTheTabStripIsHiddenButTheActionBarStays() => UiThread.Run(() =>
    {
        var model = new AnalyzerViewModel(() => { }, new StubScanner(), () => [], () => null, _ => { }, tools: [], resolvePath: AnalyzerViewModelTests.ResolveNow);
        var view = Show(model);

        Assert.Equal(Visibility.Collapsed, ((TabControl)view.FindName("ToolTabs")).Visibility);
        Assert.Equal(Visibility.Visible, ((ItemsControl)view.FindName("ActionBar")).Visibility);
        return true;
    });

    [Fact]
    public void AToolsPanelIsShownThroughTheTemplateRegisteredForItsType() => UiThread.Run(() =>
    {
        var model = ModelWithTools();
        var view = Show(model);
        var words = new FrameworkElementFactory(typeof(TextBlock));
        words.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SamplePanel.Words)));
        view.Resources.Add(new DataTemplateKey(typeof(SamplePanel)), new DataTemplate(typeof(SamplePanel)) { VisualTree = words });

        model.SelectToolCommand.Execute(Tools[0]);
        view.UpdateLayout();

        var host = (ContentControl)view.FindName("ToolHost");
        Assert.Contains(Descendants<TextBlock>(host), text => text.Text == "hello from the tool");
        Assert.Equal(Visibility.Visible, host.Visibility);
        Assert.Equal(Visibility.Collapsed, ((TextBlock)view.FindName("ToolPanelPlaceholder")).Visibility);
        return true;
    });

    [Fact]
    public void EveryToolInTheCatalogHasATemplateForItsPanel() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));
        var scan = TreeBuilder.Folder(@"C:\", TreeBuilder.File(@"C:\a.bin", 10));

        foreach (var tool in AnalyzerToolCatalog.All)
        {
            var panel = tool.CreatePanel(PanelTestKit.Context(scan));
            Assert.True(view.TryFindResource(new DataTemplateKey(panel.GetType())) is DataTemplate, $"{tool.Title} has no template for {panel.GetType().Name}");
        }

        return true;
    });

    [Fact]
    public async Task EveryToolPanelDrawsItsOwnListAndControlsWithNames()
    {
        var scan = TreeBuilder.Folder(@"C:\", TreeBuilder.File(@"C:\a.bin", 10, new DateTime(2015, 1, 1, 12, 0, 0, DateTimeKind.Utc)), TreeBuilder.File(@"C:\hiberfil.sys", 5));
        // The panels are made here, off the window thread, so waiting for their first result cannot block the window.
        var panels = new List<(string Title, object Panel)>();
        foreach (var tool in AnalyzerToolCatalog.All)
        {
            var panel = tool.CreatePanel(PanelTestKit.Context(scan));
            await ((RoninVitals.Analyzer.Tools.AnalyzerPanelBase)panel).Loading;
            panels.Add((tool.Title, panel));
        }

        UiThread.Run(() =>
        {
            foreach (var (title, panel) in panels)
            {
                var host = new ContentControl { Content = panel, Width = 340, Height = 260 };
                host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/RoninVitals;component/Views/AnalyzerToolTemplates.xaml", UriKind.Relative) });
                host.Measure(new Size(340, 260));
                host.Arrange(new Rect(0, 0, 340, 260));
                host.UpdateLayout();

                var controls = Descendants<ListBox>(host).Cast<Control>().Concat(Descendants<Button>(host)).ToList();
                Assert.NotEmpty(controls);
                Assert.All(controls, control => Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(control).GetName()), $"{title}: a {control.GetType().Name} has no name"));
                Assert.All(Descendants<ListBox>(host), list => Assert.True(list.ActualWidth <= 340, $"{title}: a list is wider than the pane"));
                var resultList = Descendants<ListBox>(host).LastOrDefault(list => list.Style?.TargetType == typeof(ListBox) && AutomationProperties.GetName(list) != "What to save");
                if (title != "Export") Assert.True(resultList is { ActualHeight: >= 80 }, $"{title}: the result list is only {resultList?.ActualHeight} tall in a 260 pixel pane");
            }

            return true;
        });
    }

    [Fact]
    public void TheHeadlineIsALevelOneHeadingThatCanTakeFocusWhenTheScreenOpens() => UiThread.Run(() =>
    {
        var headline = (TextBlock)Show(Model(new StubScanner())).FindName("Headline");

        Assert.Equal(AutomationHeadingLevel.Level1, AutomationProperties.GetHeadingLevel(headline));
        Assert.True(headline.Focusable);
        return true;
    });

    [Fact]
    public void ThePathBoxsTextFieldCarriesTheNameAndHelpSoTheFocusedFieldIsNotAnonymous() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));
        var pathBox = (ComboBox)view.FindName("PathBox");
        var field = (TextBox)pathBox.Template.FindName("PART_EditableTextBox", pathBox);

        Assert.Equal("Drive or folder to scan", AutomationProperties.GetName(field));
        Assert.Contains("press Enter", AutomationProperties.GetHelpText(field));
        return true;
    });

    [Fact]
    public void BothSplittersDrawAVisibleBarAlongTheirWholeLength() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));
        var vertical = (GridSplitter)view.FindName("ResultsSplitter");
        var horizontal = (GridSplitter)view.FindName("LogSplitter");

        var verticalBar = (Border)vertical.Template.FindName("Line", vertical);
        var horizontalBar = (Border)horizontal.Template.FindName("Line", horizontal);

        Assert.True(verticalBar.ActualHeight > 30, $"vertical bar is {verticalBar.ActualHeight} tall");
        Assert.True(horizontalBar.ActualWidth > 30, $"horizontal bar is {horizontalBar.ActualWidth} wide");
        var resting = Assert.IsType<SolidColorBrush>(verticalBar.Background).Color;
        Assert.NotEqual(((SolidColorBrush)Application.Current.Resources["Vitals.Border.Brush"]).Color, resting);
        return true;
    });

    [Fact]
    public void AtTheDefaultWindowSizeThePanesOpenAtTheSizesTheOwnerChose() => UiThread.Run(() =>
    {
        // The space the screen gets inside the default 1068 by 912 window.
        var view = new AnalyzerView { DataContext = Model(new StubScanner()) };
        view.Measure(new Size(1050, 674));
        view.Arrange(new Rect(0, 0, 1050, 674));
        view.UpdateLayout();

        Assert.InRange(((ColumnDefinition)view.FindName("TreeColumn")).ActualWidth, 611, 619);
        Assert.InRange(((ColumnDefinition)view.FindName("ToolColumn")).ActualWidth, 365, 373);
        Assert.InRange(((RowDefinition)view.FindName("LogRow")).ActualHeight, 112, 124);
        return true;
    });

    [Fact]
    public void EverythingStaysOnScreenAtTheSmallestWindow() => UiThread.Run(() =>
    {
        var model = Model(new StubScanner());
        var view = new AnalyzerView { DataContext = model };
        view.Measure(new Size(820, 440));
        view.Arrange(new Rect(0, 0, 820, 440));
        view.UpdateLayout();

        foreach (var name in new[] { "ScanButton", "LogList" })
        {
            var element = (FrameworkElement)view.FindName(name);
            var bottom = element.TransformToAncestor(view).Transform(new Point(0, element.ActualHeight)).Y;
            Assert.True(bottom <= 440 + 0.5, $"{name} ends at {bottom}");
        }

        var copy = Descendants<Button>(view).First(button => AutomationProperties.GetName(button) == "Copy the activity log");
        Assert.True(copy.TransformToAncestor(view).Transform(new Point(0, copy.ActualHeight)).Y <= 440.5);
        Assert.True(((FrameworkElement)view.FindName("LogList")).ActualHeight >= 20);
        return true;
    });

    [Fact]
    public void AnEmptyStatusLineTakesNoRoomAndIsNotAnEmptyElementForAScreenReader() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));

        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("ToolMessageText")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("StateMessageText")).Visibility);
        return true;
    });

    [Fact]
    public void ARowCarriesItsFullPathAsHelpTextAndTooltipOnTheRowItselfSoKeyboardUsersGetIt() => UiThread.Run(() =>
    {
        var model = Model(new StubScanner());
        var view = Show(model);
        model.ScanCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        view.UpdateLayout();
        var row = (TreeViewItem)((TreeView)view.FindName("ScanTree")).ItemContainerGenerator.ContainerFromIndex(0);

        Assert.Equal(Path.TrimEndingDirectorySeparator(_folder.FullName), AutomationProperties.GetHelpText(row));
        Assert.Equal(Path.TrimEndingDirectorySeparator(_folder.FullName), row.ToolTip);
        return true;
    });

    [Fact]
    public void TheTreeAndTheLogShowAVisibleFocusRingEvenWhenEmpty() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));

        Assert.NotNull(((Control)view.FindName("ScanTree")).FocusVisualStyle);
        Assert.NotNull(((Control)view.FindName("LogList")).FocusVisualStyle);
        return true;
    });

    [Fact]
    public void TheShowOrHideButtonSaysWhichOneItWillDo() => UiThread.Run(() =>
    {
        var model = Model(new StubScanner());
        var view = Show(model);
        var toggle = (Button)view.FindName("LogToggleButton");
        Assert.Equal("Hide the activity log", AutomationProperties.GetName(toggle));

        model.ToggleLogCommand.Execute(null);

        Assert.Equal("Show the activity log", AutomationProperties.GetName(toggle));
        return true;
    });

    [Fact]
    public void ScanStaysEnabledBeforeDuringAndAfterAScanSoFocusIsNeverThrownOutOfIt() => UiThread.Run(() =>
    {
        var gate = new TaskCompletionSource<ScanOutcome>();
        var model = Model(new StubScanner(gate));
        var view = Show(model);
        var scan = (Button)view.FindName("ScanButton");
        Assert.True(scan.IsEnabled);

        var running = model.ScanCommand.ExecuteAsync(null);
        view.UpdateLayout();
        Assert.True(scan.IsEnabled);

        model.CancelCommand.Execute(null);
        view.UpdateLayout();
        Assert.True(scan.IsEnabled);
        return true;
    });

    [Fact]
    public void BothSplittersCanBeReachedAndMovedFromTheKeyboardAndAreNamed() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));

        foreach (var name in new[] { "ResultsSplitter", "LogSplitter" })
        {
            var splitter = (System.Windows.Controls.GridSplitter)view.FindName(name);
            Assert.True(splitter.Focusable, $"{name} can't take focus");
            Assert.True(splitter.IsTabStop, $"{name} is not a tab stop");
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(splitter)));
            Assert.True(splitter.KeyboardIncrement > 0);
        }

        return true;
    });

    [Fact]
    public void AnOpenToolsHeadingCanTakeFocusSoTheScreenReaderStartsAtTheTopOfThePanel() => UiThread.Run(() =>
    {
        var view = Show(ModelWithTools());

        var heading = (TextBlock)view.FindName("ToolHeading");

        Assert.True(heading.Focusable);
        Assert.False(KeyboardNavigation.GetIsTabStop(heading));
        Assert.Equal(AutomationHeadingLevel.Level2, AutomationProperties.GetHeadingLevel(heading));
        return true;
    });

    private sealed class WideScanner(int children) : IAnalyzerScanner
    {
        public Task<ScanOutcome> ScanAsync(AnalyzerTarget target, Action<string> writeLog, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
        {
            var root = new DiskNode { Name = "Wide", FullPath = target.FullPath, IsDirectory = true, SizeBytes = children };
            for (var number = 0; number < children; number++)
                root.Children.Add(new DiskNode { Name = $"file{number}.bin", FullPath = $@"{target.FullPath}\file{number}.bin", SizeBytes = 1, Parent = root });
            return Task.FromResult(new ScanOutcome(root, "Directory walk", TimeSpan.FromSeconds(1), children));
        }
    }

    [Fact]
    public void AFolderWithThousandsOfEntriesOnlyBuildsTheRowsThatAreOnScreen() => UiThread.Run(() =>
    {
        var model = Model(new WideScanner(5_000));
        var view = Show(model);
        model.ScanCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        model.Root!.IsExpanded = true;
        view.UpdateLayout();

        var rows = Descendants<TreeViewItem>((TreeView)view.FindName("ScanTree")).Count();

        Assert.InRange(rows, 2, 400);
        return true;
    });

    [Fact]
    public void CancelIsOnlyThereWhileScanning() => UiThread.Run(() =>
    {
        var gate = new TaskCompletionSource<ScanOutcome>();
        var model = Model(new StubScanner(gate));
        var view = Show(model);
        var cancel = (Button)view.FindName("CancelButton");
        Assert.Equal(Visibility.Collapsed, cancel.Visibility);

        _ = model.ScanCommand.ExecuteAsync(null);
        view.UpdateLayout();
        Assert.Equal(Visibility.Visible, cancel.Visibility);

        model.CancelCommand.Execute(null);
        view.UpdateLayout();
        Assert.Equal(Visibility.Collapsed, cancel.Visibility);
        return true;
    });

    [Fact]
    public void TheLogShowsTheScansLinesAndHidingItGivesTheSpaceBack() => UiThread.Run(() =>
    {
        var model = Model(new StubScanner());
        var view = Show(model);
        var log = (ListBox)view.FindName("LogList");

        model.ScanCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        view.UpdateLayout();
        Assert.Contains(log.Items.Cast<object>(), line => line.ToString()!.Contains("[Stub] scanning"));
        Assert.Equal(Visibility.Visible, log.Visibility);

        model.ToggleLogCommand.Execute(null);
        view.UpdateLayout();
        Assert.Equal(Visibility.Collapsed, log.Visibility);
        Assert.Equal(0, ((RowDefinition)view.FindName("SplitterRow")).Height.Value);
        return true;
    });
}
