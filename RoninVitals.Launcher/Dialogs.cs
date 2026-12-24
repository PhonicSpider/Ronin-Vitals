using System.Runtime.InteropServices;

/// <summary>
/// The launcher's two screens, drawn by Windows' own task dialog: progress while files are checked or downloaded, and a
/// question when something is wrong. It needs no UI framework, so the launcher stays small and loads nothing of the app's.
/// </summary>
internal static class Dialogs
{
    private const string Title = "Ronin Vitals";

    private const int AllowCancel = 0x0008, ProgressBar = 0x0200, CallbackTimer = 0x0800, SizeToContent = 0x1000000;
    private const int CancelButton = 0x0008, CloseButton = 0x0020;
    private const uint Created = 0, Timer = 4, ClickButton = 0x400 + 102, SetProgress = 0x400 + 106;
    private const int CancelId = 2, ActionId = 100;
    private static readonly IntPtr WarningIcon = 0xFFFF, InformationIcon = 0xFFFD;

    /// <summary>Runs <paramref name="work"/> behind a progress screen. Cancel there cancels it.</summary>
    public static T Progress<T>(string heading, string text, Func<IProgress<double>, CancellationToken, T> work)
    {
        using var cancel = new CancellationTokenSource();
        var done = new Fraction();
        var task = Task.Run(() => work(done, cancel.Token));

        Show(heading, text, ProgressBar | CallbackTimer, CancelButton, null, IntPtr.Zero, (window, message) =>
        {
            if (message != Timer) return;

            SendMessage(window, SetProgress, (IntPtr)(int)(done.Value * 100), IntPtr.Zero);
            if (task.IsCompleted) SendMessage(window, ClickButton, CancelId, IntPtr.Zero);
        });

        if (!task.IsCompleted) cancel.Cancel();
        return task.GetAwaiter().GetResult();
    }

    /// <summary>True when the person pressed the <paramref name="action"/> button.</summary>
    public static bool Ask(string heading, string text, string action) =>
        Show(heading, text, 0, CloseButton, action, WarningIcon, null) == ActionId;

    public static void Tell(string heading, string text) => Show(heading, text, 0, CloseButton, null, InformationIcon, null);

    private sealed class Fraction : IProgress<double>
    {
        private long _value;
        public double Value => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _value));
        public void Report(double value) => Interlocked.Exchange(ref _value, BitConverter.DoubleToInt64Bits(value));
    }

    private static int Show(string heading, string text, int flags, int buttons, string? action, IntPtr icon, Action<IntPtr, uint>? on)
    {
        Callback callback = (window, message, _, _, _) =>
        {
            if (message is Created or Timer) on?.Invoke(window, message);
            return 0;
        };
        var strings = new[] { Title, heading, text, action ?? "" }.Select(Marshal.StringToHGlobalUni).ToArray();
        var button = Marshal.AllocHGlobal(Marshal.SizeOf<Button>());
        try
        {
            Marshal.StructureToPtr(new Button { Id = ActionId, Text = strings[3] }, button, false);
            var config = new Config
            {
                Size = (uint)Marshal.SizeOf<Config>(),
                Flags = flags | AllowCancel | SizeToContent,
                CommonButtons = buttons,
                WindowTitle = strings[0],
                MainIcon = icon,
                MainInstruction = strings[1],
                Content = strings[2],
                ButtonCount = action is null ? 0u : 1u,
                Buttons = action is null ? IntPtr.Zero : button,
                DefaultButton = action is null ? 0 : ActionId,
                Callback = Marshal.GetFunctionPointerForDelegate(callback),
            };
            Marshal.ThrowExceptionForHR(TaskDialogIndirect(ref config, out var pressed, IntPtr.Zero, IntPtr.Zero));
            return pressed;
        }
        finally
        {
            foreach (var value in strings) Marshal.FreeHGlobal(value);
            Marshal.FreeHGlobal(button);
            GC.KeepAlive(callback);
        }
    }

    private delegate int Callback(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, IntPtr data);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Button
    {
        public int Id;
        public IntPtr Text;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Config
    {
        public uint Size;
        public IntPtr Parent, Instance;
        public int Flags, CommonButtons;
        public IntPtr WindowTitle, MainIcon, MainInstruction, Content;
        public uint ButtonCount;
        public IntPtr Buttons;
        public int DefaultButton;
        public uint RadioButtonCount;
        public IntPtr RadioButtons;
        public int DefaultRadioButton;
        public IntPtr VerificationText, ExpandedInformation, ExpandedControlText, CollapsedControlText, FooterIcon, Footer;
        public IntPtr Callback, CallbackData;
        public uint Width;
    }

    [DllImport("comctl32.dll")]
    private static extern int TaskDialogIndirect(ref Config config, out int button, IntPtr radioButton, IntPtr verification);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
