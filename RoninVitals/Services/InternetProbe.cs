using System.Net.Sockets;

namespace RoninVitals.Services;

internal static class InternetProbe
{
    private const string Host = "1.1.1.1";
    private const int HttpsPort = 443;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    // Opens a TCP connection and closes it: nothing is sent.
    public static bool CanConnect()
    {
        try
        {
            using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            using var timeout = new CancellationTokenSource(ConnectTimeout);
            socket.ConnectAsync(Host, HttpsPort, timeout.Token).AsTask().GetAwaiter().GetResult();
            return true;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException)
        {
            return false;
        }
    }
}
