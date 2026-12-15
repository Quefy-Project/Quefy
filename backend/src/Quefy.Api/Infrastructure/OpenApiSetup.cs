using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Quefy.Api.Infrastructure;

/// <summary>OpenAPI 3.1 document: API info, JWT bearer scheme, per-operation security and the error catalog.</summary>
public static class OpenApiSetup
{
    public static IServiceCollection AddQuefyOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi("v1", o =>
        {
            o.AddDocumentTransformer<InfoTransformer>();
            o.AddOperationTransformer<SecurityTransformer>();
        });
        return services;
    }

    private sealed class InfoTransformer : IOpenApiDocumentTransformer
    {
        public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
        {
            document.Info = new OpenApiInfo
            {
                Title = "Quefy API",
                Version = "v1",
                Description = """
                    Smart social jukebox. Anyone can host a party; guests join by code, add tracks, vote and skip together.

                    **Auth** — `POST /api/v1/auth/device` returns a JWT; send it as `Authorization: Bearer …`.
                    Realtime: SignalR hubs `/hubs/room` (members) and `/hubs/speaker` (speaker devices), token via `access_token` query.

                    **Errors** — RFC 9457 problem details: `type` = `https://quefy.app/problems/{code}`, plus a stable `code`
                    and `traceId`. 400 malformed/validation · 401 auth · 403 room role · 404 missing · 409 state conflict /
                    duplicates / optimistic concurrency · 422 Fair-Play & business rules · 429 rate limits with `Retry-After` ·
                    502/503 upstream catalog or speaker unavailable.
                    """,
            };

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Access token from /api/v1/auth/device or /api/v1/auth/refresh.",
            };
            return Task.CompletedTask;
        }
    }

    private sealed class SecurityTransformer : IOpenApiOperationTransformer
    {
        public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
        {
            var metadata = context.Description.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Responses?.Remove("401");
                return Task.CompletedTask;
            }

            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = [],
            });
            return Task.CompletedTask;
        }
    }
}
