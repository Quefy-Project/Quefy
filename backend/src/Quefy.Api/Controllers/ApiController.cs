using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Quefy.Api.Infrastructure;

namespace Quefy.Api.Controllers;

/// <summary>Base for all v1 controllers: JSON in/out, authenticated users, problem-details errors.</summary>
[ApiController]
[Authorize]
[Produces("application/json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
public abstract class ApiController : ControllerBase
{
    protected Guid UserId => User.UserId();

    protected string? UserAgent => Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;
}
