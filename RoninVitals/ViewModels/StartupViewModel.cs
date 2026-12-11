using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

public enum StartupStage { Checking, UpdateAvailable, Downloading, Installing, Failed }

/// <summary>What the person chose on the loading screen: take the update, or carry on without it (Not now, Cancel or Continue).</summary>
public enum StartupChoice { UpdateNow, Decline }

/// <summary>What the loading screen says and which buttons it offers at each step of checking for and installing an update.</summary>
public sealed partial class StartupViewModel : ObservableObject
{
    private TaskCompletionSource<StartupChoice> _pendingChoice = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIndeterminate), nameof(ShowUpdateNow), nameof(ShowDecline), nameof(DeclineLabel), nameof(ShowReleaseLink))]
    private StartupStage _stage = StartupStage.Checking;

    [ObservableProperty] private string _headline = "Starting Ronin Vitals";
    [ObservableProperty] private string _detail = "Checking for a newer version...";
    [ObservableProperty] private double _progress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowReleaseLink))] private string? _releasePageUrl;

    public bool IsIndeterminate => Stage is StartupStage.Checking or StartupStage.Installing;
    public bool ShowUpdateNow => Stage == StartupStage.UpdateAvailable;
    public bool ShowDecline => Stage is StartupStage.UpdateAvailable or StartupStage.Downloading or StartupStage.Failed;
    public bool ShowReleaseLink => ReleasePageUrl is not null && Stage is StartupStage.UpdateAvailable or StartupStage.Failed;

    public string DeclineLabel => Stage switch
    {
        StartupStage.UpdateAvailable => "Not now",
        StartupStage.Downloading => "Cancel",
        _ => "Continue",
    };

    public void ShowChecking()
    {
        Stage = StartupStage.Checking;
        Headline = "Starting Ronin Vitals";
        Detail = "Checking for a newer version...";
    }

    public void OfferUpdate(AvailableUpdate update)
    {
        ReleasePageUrl = update.PageUrl;
        Headline = $"Version {FormatVersion(update.Version)} is available";
        var notes = AppUpdateRules.SummarizeNotes(update.Notes);
        var size = AppUpdateRules.DescribeSize(update.PackageSizeBytes);
        Detail = notes.Length == 0 ? $"A download of {size}. You are on {FormatVersion(AppUpdateService.CurrentVersion)}." : $"{notes}{Environment.NewLine}{Environment.NewLine}A download of {size}. You are on {FormatVersion(AppUpdateService.CurrentVersion)}.";
        Stage = StartupStage.UpdateAvailable;
    }

    public void BeginDownload(AvailableUpdate update)
    {
        Progress = 0;
        Headline = $"Downloading version {FormatVersion(update.Version)}";
        Detail = "0%";
        Stage = StartupStage.Downloading;
    }

    public void ReportProgress(double fraction)
    {
        Progress = Math.Clamp(fraction, 0, 1);
        Detail = $"{(int)(Progress * 100)}%";
    }

    public void BeginInstall(AvailableUpdate update)
    {
        Headline = $"Installing version {FormatVersion(update.Version)}";
        Detail = "Ronin Vitals will restart in a moment.";
        Stage = StartupStage.Installing;
    }

    public void ShowFailure(string message)
    {
        Headline = "The update didn't finish";
        Detail = $"{message}{Environment.NewLine}{Environment.NewLine}Ronin Vitals will start as it is. You can try again next time it opens.";
        Stage = StartupStage.Failed;
    }

    /// <summary>Waits for the person's next button press. Asking again drops an earlier wait that was never answered.</summary>
    public Task<StartupChoice> NextChoiceAsync()
    {
        _pendingChoice.TrySetCanceled();
        _pendingChoice = new TaskCompletionSource<StartupChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        return _pendingChoice.Task;
    }

    [RelayCommand]
    private void UpdateNow() => _pendingChoice.TrySetResult(StartupChoice.UpdateNow);

    [RelayCommand]
    private void Decline() => _pendingChoice.TrySetResult(StartupChoice.Decline);

    [RelayCommand]
    private void OpenReleasePage()
    {
        if (!AppUpdateRules.IsTrustedPageUrl(ReleasePageUrl)) return;

        try { Process.Start(new ProcessStartInfo(ReleasePageUrl!) { UseShellExecute = true })?.Dispose(); }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Trace.TraceWarning($"Couldn't open the release page: {exception.Message}");
        }
    }

    private static string FormatVersion(Version version) => version.ToString(3);
}
