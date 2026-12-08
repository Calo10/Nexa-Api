namespace NexaApi.Billing;

/// <summary>Expected billing failure with an HTTP status and a stable machine-readable code.</summary>
public class BillingException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }
    public object? Details { get; }

    public BillingException(int statusCode, string code, string message, object? details = null) : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        Details = details;
    }

    public static BillingException NotFound(string message) => new(404, "not_found", message);
    public static BillingException BadRequest(string message, string code = "bad_request") => new(400, code, message);
    public static BillingException Conflict(string message, string code = "conflict") => new(409, code, message);
    public static BillingException Forbidden(string message, string code = "forbidden") => new(403, code, message);
}
