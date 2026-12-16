using System.IO;

namespace RoninVitals.Analyzer;

/// <summary>One record from the volume's file table: who it is and which folder holds it. Sizes are not in the table.</summary>
internal sealed record MftEntry(ulong Frn, ulong ParentFrn, string Name, bool IsDirectory, FileAttributes Attributes = default);
