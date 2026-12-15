using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Quefy.Api.Infrastructure;
using Quefy.Application.Catalog;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Domain.Common;

namespace Quefy.Api.Controllers;

/// <summary>Music catalog search (Deezer), cached and coalesced.</summary>
[Route("api/v1/catalog")]
[Tags("Catalog")]
public sealed class CatalogController(CatalogService catalog) : ApiController
{
    /// <summary>Search tracks as you type.</summary>
    [HttpGet("search")]
    [EnableRateLimiting(RateLimits.Search)]
    [ProducesResponseType<SearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway, "application/problem+json")]
    public async Task<ActionResult<SearchResponse>> Search([FromQuery, Required, StringLength(100)] string q, [FromQuery, Range(1, 50)] int limit = 25, CancellationToken ct = default) =>
        await catalog.SearchAsync(q, limit, ct);

    /// <summary>Track details by reference, e.g. <c>deezer:953097</c>.</summary>
    [HttpGet("tracks/{trackRef}")]
    [ProducesResponseType<CatalogTrackDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<CatalogTrackDto>> Track(string trackRef, CancellationToken ct) =>
        (await catalog.GetTrackAsync(trackRef, ct)).ToCatalogDto();

    /// <summary>Redirects to a freshly signed 30-second preview (used by preview speakers).</summary>
    [HttpGet("tracks/{trackRef}/preview")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Search)]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Preview(string trackRef, CancellationToken ct)
    {
        var url = await catalog.GetPreviewUrlAsync(trackRef, ct) ?? throw new QuefyException(Errors.TrackNotFound, "No preview available.");
        return Redirect(url);
    }
}
