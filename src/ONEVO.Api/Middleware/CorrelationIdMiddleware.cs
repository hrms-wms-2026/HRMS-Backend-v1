namespace ONEVO.Api.Middleware;

public class CorrelationIdMiddleware
{
    private const string CorrelationIdHeader = "X-Correlation-Id";
    public const string CorrelationIdTag = "crownus.correlation_id";
    /// <summary>Same as the correlation_id columns of the audit tables.</summary>
    public const int MaxLength = 100;
    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var inbound = context.Request.Headers[CorrelationIdHeader].ToString();
        var correlationId = IsValid(inbound) ? inbound : Guid.NewGuid().ToString();

        context.Items[CorrelationIdHeader] = correlationId;
        context.Response.Headers[CorrelationIdHeader] = correlationId;
        // Task 17: on the request span too, so a browser's correlation id finds the request and its SQL calls.
        System.Diagnostics.Activity.Current?.SetTag(CorrelationIdTag, correlationId);

        using (Serilog.Context.LogContext.PushProperty("CorrelationId", correlationId))
        {
            await _next(context);
        }
    }

    /// <summary>
    /// The value comes from the client and is written to logs, audit rows and the response, so only a
    /// short, plain token is kept. Anything else is replaced, not refused: a bad id must not fail a request.
    /// </summary>
    private static bool IsValid(string value)
        => value.Length is > 0 and <= MaxLength
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}
