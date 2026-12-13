using System.Security.Cryptography.X509Certificates;

namespace RoninVitals.Services;

/// <summary>Who signed a file. Publisher is the signing certificate's subject; it is only filled in when Windows trusts the signature.</summary>
public sealed record FileSignature(bool IsValid, string? Publisher)
{
    /// <summary>A file with no signature, or one Windows doesn't trust.</summary>
    public static FileSignature Untrusted { get; } = new(false, null);
}

/// <summary>The rule for "made by the same people": both files carry a signature Windows trusts, from the same publisher.</summary>
internal static class PublisherRules
{
    public static bool IsSamePublisher(FileSignature known, FileSignature candidate) =>
        known is { IsValid: true, Publisher: { Length: > 0 } knownPublisher }
        && candidate is { IsValid: true, Publisher: { Length: > 0 } candidatePublisher }
        && knownPublisher.Equals(candidatePublisher, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads a file's signature with Windows' own trust check.</summary>
internal static class FileSignatures
{
    /// <summary>
    /// Never throws. Anything that goes wrong counts as not signed, because this decides whether to trust a file: the safe answer to a
    /// failure is no.
    /// </summary>
    public static FileSignature Read(string path)
    {
        try
        {
            // Holding the file keeps it from being swapped between the trust check and reading the publisher.
            using var held = FileGuard.TryHold(path);
            if (held is null || AuthenticodeVerifier.Verify(path) != AuthenticodeVerifier.ValidSignature) return FileSignature.Untrusted;

            using var certificate = X509Certificate.CreateFromSignedFile(path);
            return string.IsNullOrWhiteSpace(certificate.Subject) ? FileSignature.Untrusted : new FileSignature(true, certificate.Subject);
        }
        catch (Exception)
        {
            return FileSignature.Untrusted;
        }
    }
}
