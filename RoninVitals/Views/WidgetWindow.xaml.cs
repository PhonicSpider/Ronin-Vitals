using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using RoninVitals.Services;
using RoninVitals.ViewModels;

namespace RoninVitals.Views;

public partial class WidgetWindow : Window
{
    private readonly WidgetViewModel _viewModel;
    private readonly WidgetPositionStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private WidgetPosition? _saved;
    private TrayIcon? _tray;

    public WidgetWindow(WidgetViewModel viewModel, WidgetPositionStore store)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _store = store;

        var (saved, problem) = store.Load();
        _saved = saved;
        _viewModel.Notice = problem;

        _timer.Tick += (_, _) => _viewModel.Sample();
        Loaded += (_, _) =>
        {
            Move(WidgetPlacement.Place(_saved, SystemParameters.WorkArea, AllScreens(), new Size(ActualWidth, ActualHeight)));
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _tray?.Dispose();
        };
        SourceInitialized += (_, _) => AddTrayIcon();
        // A pinned widget stays in its corner as lines appear and its height changes.
        SizeChanged += (_, _) =>
        {
            if (IsLoaded && _saved is { Corner: not WidgetCorner.None })
                Move(WidgetPlacement.CornerPoint(_saved.Corner, SystemParameters.WorkArea, new Size(ActualWidth, ActualHeight)));
        };

        PinButton.Click += (_, _) =>
        {
            var corner = WidgetPlacement.NextCorner(_saved?.Corner ?? WidgetCorner.None);
            var point = WidgetPlacement.CornerPoint(corner, SystemParameters.WorkArea, new Size(ActualWidth, ActualHeight));
            Move(point);
            Remember(new WidgetPosition(point.X, point.Y, corner));
        };
        TitleRow.MouseLeftButtonDown += (_, _) =>
        {
            var from = new Point(Left, Top);
            DragMove();
            if (new Point(Left, Top) != from) Remember(new WidgetPosition(Left, Top, WidgetCorner.None));
        };
    }

    /// <summary>The right-click menu of the icon beside the clock.</summary>
    public static ContextMenu TrayMenu(WidgetViewModel viewModel)
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem { Header = "Back to the full window", Command = viewModel.BackToFullCommand });
        menu.Items.Add(new MenuItem { Header = "Close Ronin Vitals", Command = viewModel.CloseCommand });
        return menu;
    }

    private void AddTrayIcon()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var menu = TrayMenu(_viewModel);
        var tray = _tray = new TrayIcon(handle, "Ronin Vitals widget", () =>
        {
            SetForegroundWindow(handle); // without this the menu stays open when clicking elsewhere
            menu.IsOpen = true;
        });
        HwndSource.FromHwnd(handle)?.AddHook((IntPtr _, int message, IntPtr _, IntPtr lParam, ref bool _) =>
        {
            tray.Handle(message, lParam);
            return IntPtr.Zero;
        });
        if (tray.Show() is { } problem) _viewModel.Notice = problem;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    private static Rect AllScreens() => new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    private void Move(Point point) => (Left, Top) = (point.X, point.Y);

    private void Remember(WidgetPosition position)
    {
        _saved = position;
        _viewModel.Notice = _store.Save(position);
    }
}
