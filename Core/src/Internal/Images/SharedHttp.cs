namespace Markwardt.LiveAi;

/// <summary>
/// The connections the image generators share, so that none of them holds anything that would have to be disposed.
/// </summary>
internal static class SharedHttp
{
    /// <summary>
    /// Gets the handler, which renews its connections so that a change of address is seen.
    /// </summary>
    public static HttpMessageHandler Handler { get; } = new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
}
