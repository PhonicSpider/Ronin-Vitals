namespace RoninVitals.Models;

public enum DebloatGroup
{
    AppsAndGames,
    ArtificialIntelligence,
    Privacy,
    AdsAndSuggestions,
    LocationAndSensors,
    SpeedAndBackground,
}

public enum RegistryRoot
{
    CurrentUser,
    LocalMachine,
}

/// <summary>Where an item stands on this PC. "Done" means already switched off or already removed.</summary>
public enum DebloatState
{
    Checking,
    Present,
    Done,
    NotOnThisPc,
    Unknown,
}

/// <summary>One registry value that switches a feature off. A null Windows default means the value normally doesn't exist.</summary>
public sealed record RegistrySetting(RegistryRoot Root, string KeyPath, string ValueName, object OffValue, object? WindowsDefault)
{
    /// <summary>Stricter values that count as off too, and are left as they are.</summary>
    public IReadOnlyList<object> AlsoOffValues { get; init; } = [];

    /// <summary>Where the Settings app keeps the person's own choice, read when the value above is absent.</summary>
    public string? UserChoiceKeyPath { get; init; }

    public bool MissingMeansOff { get; init; }
}

/// <summary>One line on the debloat screen: either an app to remove or a feature to switch off, never both.</summary>
public sealed record DebloatItem
{
    /// <summary>Stable name for the item, so a choice still means the same thing after its wording changes.</summary>
    public required string Id { get; init; }
    public required DebloatGroup Group { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string WhatYouLose { get; init; }
    public bool NeedsCare { get; init; }
    public IReadOnlyList<string> PackageNames { get; init; } = [];
    public IReadOnlyList<RegistrySetting> Settings { get; init; } = [];
    public string OnLabel { get; init; } = "On";
    public string OffLabel { get; init; } = "Off";
    /// <summary>First Windows build that has the feature; 0 means any.</summary>
    public int MinimumBuild { get; init; }
    /// <summary>What to search the Store for to get a removed app back, when the name isn't a good search.</summary>
    public string? StoreSearchTerm { get; init; }

    public bool IsApp => PackageNames.Count > 0;

    /// <summary>True when the change belongs to one person's account instead of the whole PC.</summary>
    public bool IsPerUser => IsApp || Settings.Any(setting => setting.Root == RegistryRoot.CurrentUser);
}
