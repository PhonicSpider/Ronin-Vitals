namespace RoninVitals.Analyzer;

/// <summary>The wording and timing of the duplicate search's progress line.</summary>
public static class DuplicateProgress
{
    private const int FilesPerReport = 200;
    private const long BytesPerReport = 256L * 1024 * 1024;

    /// <summary>Data is shown beside the file count because files vary from a few bytes to many gigabytes, so a count alone says little about what is left.</summary>
    public static string Describe(int checkedFiles, int totalFiles, long checkedBytes, long totalBytes) =>
        $"Checked {checkedFiles:N0} of {totalFiles:N0} files ({SizeText.Describe(checkedBytes)} of {SizeText.Describe(totalBytes)})";

    /// <summary>A report is due after enough files or enough data, so a few huge files still update the line.</summary>
    public static bool IsDue(int filesSinceReport, long bytesSinceReport) =>
        filesSinceReport >= FilesPerReport || bytesSinceReport >= BytesPerReport;
}
