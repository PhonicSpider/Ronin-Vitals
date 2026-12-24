using System.IO;
using System.Text.Json;
using RoninVitals.Models;

namespace RoninVitals.Services.Admin;

/// <summary>What the app asks the helper for: a job's name from the closed list, and its one value when it takes one.</summary>
internal sealed record AdminRequest(string Job, string? Argument = null);

/// <summary>A check's result, or an exit code, or why there is neither.</summary>
/// <summary>A reply with <paramref name="Progress"/> set is news about a job still running; the answer follows.</summary>
internal sealed record AdminReply(CheckResult? Check = null, int? ExitCode = null, string? Error = null, string? Progress = null, long? Count = null)
{
    public const string Declined = "declined";
}

/// <summary>Messages on the pipe: a four-byte length, then that much JSON. Both sides refuse one over the limit unread.</summary>
internal static class AdminProtocol
{
    public const int MaxRequestBytes = 4 * 1024;
    public const int MaxReplyBytes = 4 * 1024 * 1024;

    public static void Write<T>(Stream stream, T message, int limit)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        if (body.Length > limit) throw new InvalidDataException("The message is over the size limit.");

        stream.Write(BitConverter.GetBytes(body.Length));
        stream.Write(body);
        stream.Flush();
    }

    /// <summary>The next message, or null when the other side has gone.</summary>
    public static T? Read<T>(Stream stream, int limit) where T : class
    {
        var header = new byte[sizeof(int)];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length) return null;

        var body = new byte[CheckedLength(header, limit)];
        stream.ReadExactly(body);
        return JsonSerializer.Deserialize<T>(body);
    }

    /// <summary>As <see cref="Read{T}"/>, but waiting can be called off.</summary>
    public static async Task<T?> ReadAsync<T>(Stream stream, int limit, CancellationToken cancellationToken) where T : class
    {
        var header = new byte[sizeof(int)];
        if (await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken) < header.Length) return null;

        var body = new byte[CheckedLength(header, limit)];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return JsonSerializer.Deserialize<T>(body);
    }

    private static int CheckedLength(byte[] header, int limit)
    {
        var length = BitConverter.ToInt32(header);
        return length > 0 && length <= limit ? length : throw new InvalidDataException("The message length is not allowed.");
    }
}
