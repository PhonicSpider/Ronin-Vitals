using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace RoninVitals.Services.Admin;

/// <summary>A started helper: its process id, and whether it has since ended.</summary>
internal sealed record AdminHelper(int ProcessId, Func<bool> HasExited);

internal sealed record AdminHelperStart(AdminHelper? Helper, bool Declined = false, string? Error = null);

/// <summary>What to do with a job that reports as it goes, sends more after its answer, and can be cancelled.</summary>
internal sealed record AdminFollow(Action<AdminReply> Progress, Action<Stream> Body, CancellationToken Cancellation);

/// <summary>Starts the elevated helper, which is what raises the Windows prompt.</summary>
internal interface IAdminHelperStarter
{
    AdminHelperStart Start(string pipeName);
}

/// <summary>
/// The app's side of the helper: started at the first admin job and kept for later ones, so the person approves once. It ends
/// when the app closes, <see cref="TurnOff"/> is called (widget mode, the Turn off button), or the helper ends itself
/// (screen lock, sign-out); the next job then asks again.
/// </summary>
internal sealed class AdminSession(IAdminHelperStarter starter) : IDisposable
{
    private const int ConnectTimeoutMilliseconds = 30_000;

    private readonly object _oneJobAtATime = new();
    private NamedPipeClientStream? _pipe;
    private AdminHelper? _helper;
    private int _runs;
    private bool _declinedInThisRun;

    public bool IsOn => _pipe is not null && _helper is { } helper && !helper.HasExited();

    /// <summary>Raised when <see cref="IsOn"/> may have changed. Not raised on the window's thread.</summary>
    public event Action? Changed;

    /// <summary>Runs a job, asking for approval first if needed. Waits for the job, so never call it on the window's thread.</summary>
    public AdminReply Run(string job, string? argument = null, AdminFollow? follow = null)
    {
        lock (_oneJobAtATime)
        {
            // A second try covers a helper that ended (screen lock) between the check and the send.
            for (var attempt = 0; ; attempt++)
            {
                if (!IsOn && Start() is { } failure) return failure;

                try
                {
                    if (Exchange(new AdminRequest(job, argument), follow) is { } reply) return reply;
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or ObjectDisposedException or System.Text.Json.JsonException)
                {
                }
                catch (OperationCanceledException)
                {
                    Close(); // cancelled part way through the answer, so the rest of it is still in the pipe
                    return new AdminReply(Error: "Cancelled.");
                }

                Close();
                if (attempt > 0) return new AdminReply(Error: "The administrator helper stopped before it answered.");
            }
        }
    }

    private AdminReply? Exchange(AdminRequest request, AdminFollow? follow)
    {
        var pipe = _pipe!;
        AdminProtocol.Write(pipe, request, AdminProtocol.MaxRequestBytes);
        using var onCancel = follow?.Cancellation.Register(() =>
        {
            try { AdminProtocol.Write(pipe, new AdminRequest(AdminJobs.Cancel), AdminProtocol.MaxRequestBytes); }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException) { } // the helper has gone, so has the job
        });

        while (AdminProtocol.Read<AdminReply>(pipe, AdminProtocol.MaxReplyBytes) is { } reply)
        {
            if (reply.Progress is not null) follow?.Progress(reply);
            else
            {
                if (reply.ExitCode == 0 && follow is not null) follow.Body(pipe);
                return reply;
            }
        }

        return null;
    }

    /// <summary>Wraps one press that runs many jobs: if the prompt is declined, the rest don't ask again.</summary>
    public IDisposable OneRequest()
    {
        Interlocked.Increment(ref _runs);
        return new Request(this);
    }

    private sealed class Request(AdminSession session) : IDisposable
    {
        public void Dispose()
        {
            if (Interlocked.Decrement(ref session._runs) == 0) session._declinedInThisRun = false;
        }
    }

    /// <summary>Gives up administrator rights. A job already running finishes first.</summary>
    public void TurnOff()
    {
        lock (_oneJobAtATime) Close();
    }

    public void Dispose() => TurnOff();

    private AdminReply? Start()
    {
        Close();
        var name = "RoninVitals-admin-" + Guid.NewGuid().ToString("N");
        if (_declinedInThisRun) return new AdminReply(Error: AdminReply.Declined);
        var start = starter.Start(name);
        if (start.Declined)
        {
            _declinedInThisRun = _runs > 0;
            return new AdminReply(Error: AdminReply.Declined);
        }
        if (start.Helper is not { } helper) return new AdminReply(Error: start.Error ?? "The administrator helper couldn't be started.");

        // Identification only: whoever answers this name must not be able to act as this person.
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            pipe.Connect(ConnectTimeoutMilliseconds);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverId) || serverId != helper.ProcessId)
                throw new IOException("Another program answered in the helper's place.");
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            pipe.Dispose();
            return new AdminReply(Error: exception.Message);
        }

        _pipe = pipe;
        _helper = helper;
        Changed?.Invoke();
        return null;
    }

    private void Close()
    {
        if (_pipe is null) return;

        _pipe.Dispose();
        _pipe = null;
        _helper = null;
        Changed?.Invoke();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
