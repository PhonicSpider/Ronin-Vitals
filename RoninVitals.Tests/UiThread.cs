using System.Windows;
using System.Windows.Threading;
using Xunit;

namespace RoninVitals.Tests;

/// <summary>
/// One long-lived UI thread that owns the app's real resources, since a process can hold only one WPF Application and tests
/// have no running app of their own. Work is sent to it the way the app sends work to its window thread.
/// </summary>
internal static class UiThread
{
    private static readonly string[] AppResourceFiles = ["Colors.xaml", "Typography.xaml", "Controls.xaml"];
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(60);
    private static readonly Lazy<Dispatcher> Window = new(StartWindowThread);

    private static Dispatcher StartWindowThread()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (var file in AppResourceFiles)
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/RoninVitals;component/Resources/{file}") });

            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Test UI thread" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(ready.Wait(HangLimit), "the UI thread did not start");
        return dispatcher!;
    }

    public static T Run<T>(Func<T> work)
    {
        var operation = Window.Value.InvokeAsync(work);
        Assert.True(operation.Task.Wait(HangLimit), "the work took too long");
        return operation.Task.Result;
    }

    public static void Run(Action work) => Run(() =>
    {
        work();
        return true;
    });
}
