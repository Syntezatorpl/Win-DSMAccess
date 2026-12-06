namespace DsmAccess.Core.Updates;

/// <summary>Why checking for, downloading or preparing an update failed. The interface turns each value into a sentence.</summary>
public enum UpdateProblem
{
    /// <summary>No connection to the server (name resolution, refused or broken connection, TLS).</summary>
    Network,

    /// <summary>The server did not answer, or stopped sending, within the time limit.</summary>
    Timeout,

    /// <summary>GitHub refused the request because its limit of requests without sign-in was reached.</summary>
    RateLimited,

    /// <summary>An HTTP status other than success; <see cref="UpdateException.HttpStatus"/> has it.</summary>
    HttpStatus,

    /// <summary>The answer is not what the GitHub API sends.</summary>
    InvalidResponse,

    /// <summary>The answer or the file is larger than the program accepts.</summary>
    TooLarge,

    /// <summary>The address of the file is not one of the program's releases.</summary>
    UnexpectedAddress,

    /// <summary>GitHub gives no SHA-256 digest for the file, so it cannot be checked.</summary>
    NoDigest,

    /// <summary>The downloaded file has another size than GitHub gives.</summary>
    SizeMismatch,

    /// <summary>The SHA-256 of the downloaded file differs from the digest GitHub gives.</summary>
    HashMismatch,

    /// <summary>The ZIP package is damaged or does not contain the program.</summary>
    InvalidPackage,

    /// <summary>A file could not be written, moved or read on this computer.</summary>
    LocalFile,

    /// <summary>Installing over a ZIP copy failed, and not every previous file of the program could be put back.</summary>
    RestoreFailed,
}

/// <summary>A failed update step. The message is an English diagnostic and never shown to the user.</summary>
public sealed class UpdateException : Exception
{
    public UpdateException(UpdateProblem problem, int? httpStatus = null, Exception? inner = null)
        : base(httpStatus is { } status ? $"Update failed: {problem} (HTTP {status})." : $"Update failed: {problem}.", inner)
    {
        Problem = problem;
        HttpStatus = httpStatus;
    }

    public UpdateProblem Problem { get; }

    public int? HttpStatus { get; }
}
