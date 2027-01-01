namespace Markwardt.LiveAi.Tests;

/// <summary>
/// Starts HTTP servers for tests.
/// </summary>
internal static class LocalListener
{
    /// <summary>
    /// Starts a server on a free port of this machine.
    /// </summary>
    /// <returns>The running server and its address, which has no slash at the end.</returns>
    public static (HttpListener Listener, string Url) Start()
    {
        for (int attempt = 1; ; attempt++)
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            string url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            HttpListener listener = new();
            listener.Prefixes.Add($"{url}/");

            try
            {
                listener.Start();
                return (listener, url);
            }
            catch (HttpListenerException) when (attempt < 20)
            {
                // Another test took the port between the look for a free one and its use.
                listener.Close();
            }
        }
    }
}
