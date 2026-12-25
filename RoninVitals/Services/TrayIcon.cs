using System.ComponentModel;
using System.Runtime.InteropServices;

namespace RoninVitals.Services;

/// <summary>An icon beside the clock, owned by one window. Right-clicking it asks that window's owner for a menu.</summary>
public sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8001; // WM_APP + 1
    private const int LeftDoubleClick = 0x0203, RightButtonUp = 0x0205, ContextMenuKey = 0x007B;
    private const int Add = 0, Delete = 2;
    private const int HasMessage = 1, HasIcon = 2, HasTip = 4;

    private readonly IntPtr _window;
    private readonly string _tip;
    private readonly Action _menu;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private IntPtr _icon;
    private bool _shown;

    public TrayIcon(IntPtr window, string tip, Action menu)
    {
        _window = window;
        _tip = tip;
        _menu = menu;
        // Lets Explorer tell an elevated window that the taskbar came back.
        ChangeWindowMessageFilterEx(window, _taskbarCreated, 1, IntPtr.Zero);
    }

    /// <summary>Puts the icon beside the clock. Returns why it couldn't, or null.</summary>
    public string? Show()
    {
        if (_icon == IntPtr.Zero && Environment.ProcessPath is { } path)
            ExtractIconEx(path, 0, IntPtr.Zero, out _icon, 1);
        var icon = _icon != IntPtr.Zero ? _icon : LoadIcon(IntPtr.Zero, 32512); // Windows' plain application icon

        var data = Data();
        data.Flags = HasMessage | HasIcon | HasTip;
        data.CallbackMessage = CallbackMessage;
        data.Icon = icon;
        data.Tip = _tip;
        _shown = ShellNotifyIcon(Add, ref data);
        if (_shown) return null;

        var error = Marshal.GetLastWin32Error();
        var reason = error == 0 ? "the taskbar didn't accept it, which happens when Windows Explorer isn't running or is busy" : new Win32Exception(error).Message;
        return $"The icon beside the clock couldn't be added: {reason}. Use the buttons at the top of the widget.";
    }

    /// <summary>To be called for every message the owning window receives.</summary>
    public void Handle(int message, IntPtr lParam)
    {
        if (message == _taskbarCreated && _taskbarCreated != 0) Show(); // Explorer restarted and forgot the icon
        else if (message == CallbackMessage && (int)lParam is RightButtonUp or ContextMenuKey or LeftDoubleClick) _menu();
    }

    public void Dispose()
    {
        if (_shown)
        {
            var data = Data();
            ShellNotifyIcon(Delete, ref data);
            _shown = false;
        }

        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
    }

    private NotifyIconData Data() => new() { Size = Marshal.SizeOf<NotifyIconData>(), Window = _window, Id = 1, Tip = "", Info = "", InfoTitle = "" };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public IntPtr Window;
        public int Id;
        public int Flags;
        public int CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State;
        public int StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(int message, ref NotifyIconData data);

    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconEx(string file, int index, IntPtr large, out IntPtr small, int count);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIcon(IntPtr instance, int name);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, int action, IntPtr status);
}
