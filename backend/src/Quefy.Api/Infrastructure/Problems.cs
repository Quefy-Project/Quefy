using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quefy.Domain.Common;

namespace Quefy.Api.Infrastructure;

/// <summary>
/// RFC 9457 problem details for every error: <c>type</c> = https://quefy.app/problems/{code},
/// plus <c>code</c> (stable, localized by clients), <c>traceId</c> and any extra fields.
/// </summary>
public static class Problems
{
    public const string TypeBase = "https://quefy.app/problems/";

    public static int StatusFor(ErrorKind kind) => kind switch
    {
        ErrorKind.BadRequest => StatusCodes.Status400BadRequest,
        ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.Unprocessable => StatusCodes.Status422UnprocessableEntity,
        ErrorKind.TooManyRequests => StatusCodes.Status429TooManyRequests,
        ErrorKind.BadGateway => StatusCodes.Status502BadGateway,
        ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };

    /// <summary>Default codes for problems produced by the framework itself (routing, auth, …).</summary>
    public static string CodeForStatus(int status) => status switch
    {
        400 => Errors.MalformedRequest.Code,
        401 => Errors.Unauthorized.Code,
        403 => "forbidden",
        404 => "not_found",
        405 => "method_not_allowed",
        409 => "conflict",
        415 => "unsupported_media_type",
        422 => "unprocessable",
        429 => Errors.RateLimited.Code,
        _ => status >= 500 ? "internal_error" : "error",
    };

    public static void Enrich(ProblemDetails problem, HttpContext http)
    {
        if (!problem.Extensions.ContainsKey("code"))
        {
            var code = CodeForStatus(problem.Status ?? http.Response.StatusCode);
            problem.Extensions["code"] = code;
            problem.Type = TypeBase + code;
        }

        problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
    }
}

/// <summary>Maps exceptions to problem details. Unexpected exceptions are logged and returned as a generic 500.</summary>
public sealed class ProblemExceptionHandler(IProblemDetailsService problems, ILogger<ProblemExceptionHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        if (exception is OperationCanceledException && http.RequestAborted.IsCancellationRequested)
        {
            return true; // client went away
        }

        var problem = new ProblemDetails();
        switch (exception)
        {
            case QuefyException q:
                problem.Status = Problems.StatusFor(q.Error.Kind);
                problem.Title = q.Error.Title;
                problem.Detail = q.Detail;
                problem.Type = Problems.TypeBase + q.Error.Code;
                problem.Extensions["code"] = q.Error.Code;
                foreach (var (key, value) in q.Extensions)
                {
                    problem.Extensions[key] = value;
                }

                if (q.Extensions.TryGetValue("retryAfterSeconds", out var retry) && retry is not null)
                {
                    http.Response.Headers.RetryAfter = retry.ToString();
                }

                break;
            case DbUpdateConcurrencyException:
                problem.Status = StatusCodes.Status409Conflict;
                problem.Title = Errors.ConcurrencyConflict.Title;
                problem.Type = Problems.TypeBase + Errors.ConcurrencyConflict.Code;
                problem.Extensions["code"] = Errors.ConcurrencyConflict.Code;
                break;
            case var _ when IsDatabaseDown(exception):
                // PostgreSQL restarting or unreachable, or the pool exhausted: the request may simply be retried.
                log.LogWarning(exception, "Database unavailable for {Method} {Path}", http.Request.Method, http.Request.Path);
                problem.Status = StatusCodes.Status503ServiceUnavailable;
                problem.Title = Errors.DatabaseUnavailable.Title;
                problem.Type = Problems.TypeBase + Errors.DatabaseUnavailable.Code;
                problem.Extensions["code"] = Errors.DatabaseUnavailable.Code;
                problem.Extensions["retryAfterSeconds"] = 5;
                http.Response.Headers.RetryAfter = "5";
                break;
            case BadHttpRequestException bad:
                problem.Status = bad.StatusCode;
                problem.Title = Errors.MalformedRequest.Title;
                problem.Type = Problems.TypeBase + Errors.MalformedRequest.Code;
                problem.Extensions["code"] = Errors.MalformedRequest.Code;
                break;
            default:
                log.LogError(exception, "Unhandled exception for {Method} {Path}", http.Request.Method, http.Request.Path);
                problem.Status = StatusCodes.Status500InternalServerError;
                problem.Title = "Something went wrong on our side.";
                problem.Type = Problems.TypeBase + "internal_error";
                problem.Extensions["code"] = "internal_error";
                break;
        }

        http.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem, Exception = exception });
    }

    /// <summary>A transient Npgsql failure anywhere in the chain (EF Core wraps it in InvalidOperationException).</summary>
    private static bool IsDatabaseDown(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is Npgsql.NpgsqlException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }
}
