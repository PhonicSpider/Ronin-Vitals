using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace RoninVitals.Services.Admin;

/// <summary>The helper's end of the pipe: one client, the process it was started for, one job at a time.</summary>
internal static class AdminHelperServer
{
    private static readonly TimeSpan WaitForClient = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The pipe, open to people signed in on this PC and never over the network. Who is really on the other end is checked after
    /// connecting, by process id: the access list only keeps others from trying.
    /// </summary>
    public static NamedPipeServerStream Create(string pipeName) =>
        NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, AccessFor(WindowsIdentity.GetCurrent().User!));

    /// <summary>Who may open the pipe. <paramref name="owner"/> is the helper's own account.</summary>
    internal static PipeSecurity AccessFor(SecurityIdentifier? owner)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        if (owner is not null) security.AddAccessRule(new PipeAccessRule(owner, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    /// <summary>
    /// Serves until the client goes away, sends something unreadable, or <paramref name="stop"/> is raised. A stop raised while a
    /// job runs lets it finish and be answered first.
    /// </summary>
    public static async Task ServeAsync(NamedPipeServerStream pipe, AdminJobs jobs, Func<int, bool> isExpectedClient, CancellationToken stop)
    {
        await using var owned = pipe;
        try
        {
            using (var connectLimit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                connectLimit.CancelAfter(WaitForClient);
                await pipe.WaitForConnectionAsync(connectLimit.Token).ConfigureAwait(false);
            }

            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientId) || !isExpectedClient((int)clientId)) return;

            Task<AdminRequest?>? next = null;
            while (!stop.IsCancellationRequested)
            {
                var request = await (next ?? Next()).ConfigureAwait(false);
                next = null;
                if (request?.Job is null) return;
                if (request.Job == AdminJobs.Cancel) continue; // it arrived after its job had finished

                using var cancel = new CancellationTokenSource();
                void Send(AdminReply reply) => AdminProtocol.Write(pipe, reply, AdminProtocol.MaxReplyBytes);
                var work = Task.Run(() => jobs.Run(request, Send, cancel.Token), CancellationToken.None);

                // Listen while it works, so it can be cancelled or noticed as unwanted.
                next = Next();
                if (await Task.WhenAny(work, next).ConfigureAwait(false) == next && next.IsCompletedSuccessfully
                    && next.Result is null or { Job: AdminJobs.Cancel })
                {
                    cancel.Cancel();
                    if (next.Result is not null) next = null;
                }

                var outcome = await work.ConfigureAwait(false);
                Send(outcome.Reply);
                outcome.Body?.Invoke(pipe);
                if (stop.IsCancellationRequested) pipe.WaitForPipeDrain();
            }

            Task<AdminRequest?> Next() => AdminProtocol.ReadAsync<AdminRequest>(pipe, AdminProtocol.MaxRequestBytes, stop);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            // Stopped, the app went away, or it sent something this helper will not read. Each ends the session.
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}
