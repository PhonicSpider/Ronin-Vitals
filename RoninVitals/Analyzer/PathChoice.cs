namespace RoninVitals.Analyzer;

/// <summary>One entry in the Analyzer's drop-down: the path it stands for and the words shown for it.</summary>
public sealed record PathChoice(string Path, string Display)
{
    public override string ToString() => Display;
}

/// <summary>The signed-in person's own folders, offered as quick picks.</summary>
public sealed record UserFolderShortcuts(string Downloads, string Desktop, string Documents);
