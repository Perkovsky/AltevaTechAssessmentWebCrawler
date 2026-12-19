using Microsoft.AspNetCore.Diagnostics;
using Npgsql;
using RabbitMQ.Client.Exceptions;

namespace Crawler.Api.Infrastructure;

/// <summary>Maps unhandled exceptions to RFC 9457 problem details; dependency outages become 503 so clients can retry.</summary>
internal sealed partial class GlobalExceptionHandler(IProblemDetailsService problemDetails, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var isTransient = exception is TimeoutException or BrokerUnreachableException
            || exception is NpgsqlException { IsTransient: true }
            || exception.InnerException is NpgsqlException { IsTransient: true };

        if (isTransient)
        {
            LogDependencyUnavailable(exception);
            httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            httpContext.Response.Headers.RetryAfter = "5";
        }
        else
        {
            LogUnhandled(exception);
            httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = httpContext.Response.StatusCode,
                Title = isTransient ? "Service temporarily unavailable" : "An unexpected error occurred",
            },
        });
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A dependency is unavailable")]
    private partial void LogDependencyUnavailable(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception")]
    private partial void LogUnhandled(Exception exception);
}
