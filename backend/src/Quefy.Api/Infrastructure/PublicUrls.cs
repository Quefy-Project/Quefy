using Microsoft.Extensions.Options;
using Quefy.Application.Common;

namespace Quefy.Api.Infrastructure;

/// <summary>
/// The public origin for invite links. Uses App:PublicBaseUrl when set; otherwise learns it from incoming
/// requests, preferring HTTPS (a tunnel) over LAN addresses over localhost.
/// </summary>
public sealed class PublicUrls(IOptions<AppOptions> options) : IPublicUrls
{
    private volatile string? _learned;
    private volatile int _learnedRank = -1;

    // Blank counts as unset: Docker Compose passes an empty PUBLIC_BASE_URL through as "".
    public string BaseUrl => string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl)
        ? _learned ?? "http://localhost:5080"
        : options.Value.PublicBaseUrl.Trim().TrimEnd('/');

    public string InviteUrl(string roomCode) => $"{BaseUrl}/join/{roomCode}";

    public void Observe(HttpRequest request)
    {
        if (!string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl) || !request.Host.HasValue)
        {
            return;
        }

        var host = request.Host.Host;
        var rank = request.IsHttps ? 3 : host is "localhost" or "127.0.0.1" or "::1" ? 1 : 2;
        if (rank >= _learnedRank)
        {
            _learned = $"{request.Scheme}://{request.Host}";
            _learnedRank = rank;
        }
    }
}
