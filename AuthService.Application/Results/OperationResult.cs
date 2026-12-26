using System.Net;

namespace AuthService.Application.Results;

public sealed record OperationResult<T>(
    HttpStatusCode StatusCode,
    T? Data,
    string? Message,
    bool ApiEnvelope = true,
    IReadOnlyList<string>? Errors = null)
{
    public static OperationResult<T> Success(
        T? data = default,
        string? message = null,
        bool apiEnvelope = true) =>
        new(HttpStatusCode.OK, data, message, apiEnvelope);

    public static OperationResult<T> Failure(
        HttpStatusCode statusCode,
        string message,
        IEnumerable<string>? errors = null) =>
        new(statusCode, default, message, true, errors?.ToArray());
}
