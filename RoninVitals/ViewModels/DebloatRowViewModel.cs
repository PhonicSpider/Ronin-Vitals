using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Models;

namespace RoninVitals.ViewModels;

/// <summary>One item on the debloat screen and what this PC currently says about it.</summary>
public sealed class DebloatRowViewModel(DebloatItem item) : ObservableObject
{
    private DebloatState _state = DebloatState.Checking;
    private bool _canTurnBackOn;
    private bool _isLocked;
    private bool _isSelected;

    public DebloatItem Item { get; } = item;

    /// <summary>A list item with no name of its own is announced as its class name, so the name comes from here.</summary>
    public override string ToString() => Item.Name;

    public DebloatState State => _state;

    public bool CanSelect => _state == DebloatState.Present && !_isLocked;
    public bool CanTurnBackOn => _canTurnBackOn && _state == DebloatState.Done && !_isLocked;
    public bool CanReinstall => Item.IsApp && _state == DebloatState.Done && !_isLocked;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value && CanSelect);
    }

    public string StateText => _isLocked ? "Locked" : _state switch
    {
        DebloatState.Checking => "Checking…",
        DebloatState.Present => Item.IsApp ? "Installed" : Item.OnLabel,
        DebloatState.Done => Item.IsApp ? "Not installed" : Item.OffLabel,
        DebloatState.NotOnThisPc => "Not on this PC",
        _ => "Couldn't check",
    };

    /// <summary>What a screen reader says after the checkbox name: the risk, what it is, what is lost and where it stands.</summary>
    public string AccessibleDescription => $"{RiskTag}. {Item.Description} You lose: {Item.WhatYouLose} {StateText}.";

    public string RiskTag => Item.NeedsCare ? "Check first" : "Safe";

    /// <summary>The exact change, for anyone who wants to know before ticking.</summary>
    public string ChangeDetail => Item.IsApp
        ? $"Removes for your account: {string.Join(", ", Item.PackageNames)}"
        : string.Join(Environment.NewLine, Item.Settings.Select(Describe));

    internal void Show(DebloatState state, bool canTurnBackOn)
    {
        _state = state;
        _canTurnBackOn = canTurnBackOn;
        Refresh();
    }

    /// <summary>Bars changes when they would land on a different account from the one signed in.</summary>
    internal void Lock()
    {
        _isLocked = true;
        Refresh();
    }

    private void Refresh()
    {
        if (!CanSelect) IsSelected = false;
        OnPropertyChanged(string.Empty); // every property above can follow from the state
    }

    private static string Describe(RegistrySetting setting)
    {
        var hive = setting.Root == RegistryRoot.CurrentUser ? "HKCU" : "HKLM";
        return $@"Sets {hive}\{setting.KeyPath}\{setting.ValueName} to {setting.OffValue}";
    }
}
