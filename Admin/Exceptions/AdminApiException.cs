namespace NexaApi.Admin.Exceptions;

/// <summary>Domain error mapped to an HTTP status with a { error } body (same shape as Nexa-Api).</summary>
public class AdminApiException : Exception
{
    public int StatusCode { get; }
    public string? Code { get; }

    public AdminApiException(int statusCode, string message, string? code = null) : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }

    public static AdminApiException NotFound(string message) => new(StatusCodes.Status404NotFound, message, "not_found");
    public static AdminApiException BadRequest(string message) => new(StatusCodes.Status400BadRequest, message, "bad_request");
    public static AdminApiException Forbidden(string message) => new(StatusCodes.Status403Forbidden, message, "forbidden");
    public static AdminApiException Conflict(string message) => new(StatusCodes.Status409Conflict, message, "conflict");
}
