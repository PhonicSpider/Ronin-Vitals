using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

/// <summary>One thing on the Settings screen. A null command means it can't be used here, and the description says why.</summary>
public sealed record SettingsItem(string Title, string Description, string ButtonText, IRelayCommand? Command)
{
    public bool IsAvailable => Command is not null;
}

public sealed record SettingsSection(string Title, IReadOnlyList<SettingsItem> Items);

/// <summary>Settings is a list of sections of items, so a new setting is one more entry here and needs no new layout.</summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly Action _goBack;
    private readonly Action? _checkFiles;
    private readonly AppSettingsStore? _settings;
    private readonly Func<string?>? _openPowerShell;

    /// <param name="checkFiles">Null for a copy that has no list of files to check against.</param>
    public SettingsViewModel(Action goBack, Action? checkFiles = null, AppSettingsStore? settings = null, Func<string?>? openPowerShell = null)
    {
        _goBack = goBack;
        _checkFiles = checkFiles;
        _settings = settings;
        _openPowerShell = openPowerShell;
        Sections = Build();
    }

    [ObservableProperty] private IReadOnlyList<SettingsSection> _sections = [];

    /// <summary>Why the last press did nothing. Empty when there is nothing to say.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string _message = string.Empty;

    public bool HasMessage => Message.Length > 0;

    private List<SettingsSection> Build()
    {
        var checkFiles = _checkFiles;
        var startAsAdmin = _settings?.Load().StartAsAdministrator ?? false;
        List<SettingsSection> sections =
        [
            new SettingsSection("Maintenance",
            [
                new SettingsItem("Check and repair files",
                    checkFiles is null
                        ? "Not available in this copy. A single program file has no list of files to check; the installed and portable copies do."
                        : "Closes Ronin Vitals, checks every one of its files, offers to repair any that are wrong and opens it again.",
                    "Check files",
                    checkFiles is null ? null : new RelayCommand(checkFiles)),
            ]),
        ];

        if (_settings is not null)
        {
            sections.Add(new SettingsSection("Administrator",
            [
                new SettingsItem("Start as administrator",
                    startAsAdmin
                        ? "On. Windows asks for approval each time Ronin Vitals starts."
                        : "Off. Ronin Vitals runs as you, and asks only when something needs administrator rights.",
                    startAsAdmin ? "Turn off" : "Turn on",
                    new RelayCommand(ToggleStartAsAdmin)),
                new SettingsItem("PowerShell as administrator",
                    "Opens a separate PowerShell window with administrator rights, for typing your own commands. The console inside Ronin Vitals runs as you.",
                    "Open",
                    _openPowerShell is null ? null : new RelayCommand(() => Message = _openPowerShell() ?? string.Empty)),
            ]));
        }

        return sections;
    }

    private void ToggleStartAsAdmin()
    {
        var current = _settings!.Load();
        Message = _settings.Save(current with { StartAsAdministrator = !current.StartAsAdministrator }) ?? string.Empty;
        Sections = Build();
    }

    [RelayCommand]
    private void GoBack() => _goBack();
}
