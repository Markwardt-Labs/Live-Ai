namespace Markwardt.LiveAi;

/// <summary>
/// Why work on files elsewhere failed.
/// </summary>
/// <param name="Kind">The kind of failure.</param>
/// <param name="Message">What the AI is told.</param>
internal sealed record FileFailure(FileFailureKind Kind, string Message)
{
    /// <summary>
    /// Describes an exception.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The failure.</returns>
    public static FileFailure From(Exception exception)
        => new(
            exception switch
            {
                FileNotFoundException => FileFailureKind.FileNotFound,
                DirectoryNotFoundException => FileFailureKind.FolderNotFound,
                UnauthorizedAccessException => FileFailureKind.Refused,
                ArgumentException => FileFailureKind.Argument,
                TimeoutException => FileFailureKind.Timeout,
                _ => FileFailureKind.Other
            },
            exception.Message);

    /// <summary>
    /// Makes the exception that the work would have failed with here.
    /// </summary>
    /// <returns>The exception.</returns>
    public Exception ToException()
    {
        string message = (Message ?? string.Empty).Shortened(2000);

        return Kind switch
        {
            FileFailureKind.FileNotFound => new FileNotFoundException(message),
            FileFailureKind.FolderNotFound => new DirectoryNotFoundException(message),
            FileFailureKind.Refused => new UnauthorizedAccessException(message),
            FileFailureKind.Argument => new ArgumentException(message),
            FileFailureKind.Timeout => new TimeoutException(message),
            _ => new IOException(message)
        };
    }
}
