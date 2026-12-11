namespace oTelIntel.Common;

/// <summary>
/// Explicit success/failure outcome, for operations against an external database. Existing
/// repositories predate it and still throw.
/// </summary>
public record Result<T>
{
    public bool IsSuccess { get; init; }
    public T? Value { get; init; }
    public Error? Error { get; init; }

    public static Result<T> Success(T value) => new() { IsSuccess = true, Value = value };

    public static Result<T> Failure(Error error) => new() { IsSuccess = false, Error = error };
}

/// <summary>
/// <see cref="Message"/> is safe to show a user. <see cref="Exception"/> is for logging only and
/// must never be rendered, because driver messages can echo connection details.
/// </summary>
public record Error(ErrorCode Code, string Message, Exception? Exception = null);

public enum ErrorCode
{
    DatabaseUnavailable,
    ValidationFailure,
    Conflict,
    Unknown
}
