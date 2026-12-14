using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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

    [Fact]
    public void EveryToolButtonHasANameAndHelpTextAndTheCaptionFollowsThePointer() => UiThread.Run(() =>
    {
        var model = ModelWithTools();
        var view = Show(model);
        var strip = (ItemsControl)view.FindName("ToolStrip");
        var caption = (TextBlock)view.FindName("ToolCaption");

        var buttons = Descendants<Button>(strip).ToList();

        Assert.Equal(2, buttons.Count);
        Assert.Equal(["Quick look", "Biggest items"], buttons.Select(AutomationProperties.GetName));
        Assert.All(buttons, button => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(button))));
        Assert.Contains("Needs a finished scan first", AutomationProperties.GetHelpText(buttons[1]));
        Assert.Equal(string.Empty, caption.Text);

        buttons[0].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
        Assert.Equal("Shows something without a scan.", caption.Text);

        buttons[0].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
        Assert.Equal(string.Empty, caption.Text);
        return true;
    });

    [Fact]
    public void WithNoToolsTheStripAndCaptionAreHidden() => UiThread.Run(() =>
    {
        var view = Show(Model(new StubScanner()));

        Assert.Equal(Visibility.Collapsed, ((ItemsControl)view.FindName("ToolStrip")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((TextBlock)view.FindName("ToolCaption")).Visibility);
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
