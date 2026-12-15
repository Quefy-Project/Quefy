using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Domain.Common;

namespace Quefy.Api.Infrastructure;

/// <summary>
/// Opt-in <c>Idempotency-Key</c> support (IETF draft): the first request's response is stored for 24 h
/// and replayed for retries with the same key and body; a different body → 409, a concurrent duplicate → 409.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class IdempotentAttribute() : TypeFilterAttribute(typeof(IdempotencyFilter));

public sealed class IdempotencyFilter(IAppDbContext db, TimeProvider clock, IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> json) : IAsyncActionFilter
{
    public const string Header = "Idempotency-Key";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var key = context.HttpContext.Request.Headers[Header].ToString();
        if (string.IsNullOrEmpty(key))
        {
            await next();
            return;
        }

        if (key.Length > 64 || key.Any(c => c < 0x21 || c > 0x7E))
        {
            throw new QuefyException(Errors.ValidationFailed, "Idempotency-Key must be 1-64 visible ASCII characters.").With("field", Header);
        }

        var userId = context.HttpContext.User.UserId();
        var request = context.HttpContext.Request;
        var arguments = context.ActionArguments.Where(a => a.Value is not CancellationToken).ToDictionary(a => a.Key, a => a.Value);
        var fingerprint = $"{request.Method} {request.Path} {JsonSerializer.Serialize(arguments, json.Value.JsonSerializerOptions)}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));

        var existing = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId && r.Key == key);
        if (existing is not null && existing.ExpiresAt > clock.GetUtcNow())
        {
            if (existing.RequestHash != hash)
            {
                throw new QuefyException(Errors.IdempotencyKeyReused);
            }

            if (!existing.IsCompleted)
            {
                throw new QuefyException(Errors.RequestInProgress);
            }

            context.HttpContext.Response.Headers["Idempotent-Replayed"] = "true";
            context.Result = new ContentResult { StatusCode = existing.StatusCode, Content = existing.ResponseBody, ContentType = "application/json" };
            return;
        }

        if (existing is not null)
        {
            await db.IdempotencyRecords.Where(r => r.UserId == userId && r.Key == key).ExecuteDeleteAsync();
        }

        var record = IdempotencyRecord.Start(userId, key, hash, clock.GetUtcNow());
        db.IdempotencyRecords.Add(record);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            throw new QuefyException(Errors.RequestInProgress);
        }

        var executed = await next();
        if (executed.Exception is not null && !executed.ExceptionHandled)
        {
            // Failed requests aren't cached: the client may retry with the same key.
            await db.IdempotencyRecords.Where(r => r.UserId == userId && r.Key == key).ExecuteDeleteAsync();
            return;
        }

        var (status, body) = executed.Result switch
        {
            ObjectResult o => (o.StatusCode ?? StatusCodes.Status200OK, JsonSerializer.Serialize(o.Value, json.Value.JsonSerializerOptions)),
            StatusCodeResult s => (s.StatusCode, (string?)null),
            _ => (StatusCodes.Status200OK, (string?)null),
        };
        record.Complete(status, body);
        await db.SaveChangesAsync();
    }
}
