using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Quefy.Api.Infrastructure;
using Quefy.Infrastructure.External;

namespace Quefy.Api.Tests;

/// <summary>Pairing lockout, the daily AI cap and the artwork colour picker.</summary>
public class HardeningTests
{
    [Fact]
    public void Pairing_locks_an_address_after_ten_wrong_codes_for_the_rest_of_the_window()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-08T12:00:00Z", CultureInfo.InvariantCulture));
        var guard = new PairingGuard(clock);

        for (var i = 0; i < PairingGuard.MaxFailures - 1; i++)
        {
            guard.Failed("1.2.3.4");
        }

        Assert.Null(guard.LockedFor("1.2.3.4"));
        guard.Failed("1.2.3.4");
        Assert.Equal(PairingGuard.Window, guard.LockedFor("1.2.3.4"));
        Assert.Null(guard.LockedFor("5.6.7.8"));

        clock.Advance(PairingGuard.Window);
        Assert.Null(guard.LockedFor("1.2.3.4"));
    }

    [Fact]
    public void Pairing_success_clears_earlier_failures()
    {
        var guard = new PairingGuard(new FakeTimeProvider());
        for (var i = 0; i < PairingGuard.MaxFailures - 1; i++)
        {
            guard.Failed("1.2.3.4");
        }

        guard.Succeeded("1.2.3.4");
        guard.Failed("1.2.3.4");
        Assert.Null(guard.LockedFor("1.2.3.4"));
    }

    [Fact]
    public void Daily_ai_cap_refuses_after_the_cap_and_resets_at_midnight_utc()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-08T23:00:00Z", CultureInfo.InvariantCulture));
        var runtime = new OpenRouterRuntime(clock);

        Assert.True(runtime.TryTakeDailySlot(2, out _));
        Assert.True(runtime.TryTakeDailySlot(2, out _));
        Assert.False(runtime.TryTakeDailySlot(2, out var first));
        Assert.True(first);
        Assert.False(runtime.TryTakeDailySlot(2, out var second));
        Assert.False(second);

        clock.Advance(TimeSpan.FromHours(1));
        Assert.True(runtime.TryTakeDailySlot(2, out _));
        Assert.True(runtime.TryTakeDailySlot(0, out _));
    }

    [Fact]
    public void Artwork_colour_prefers_the_vivid_centre_over_a_black_border()
    {
        const int size = 40;
        var rgb = new byte[size * size * 3];
        for (var y = 8; y < 32; y++)
        {
            for (var x = 8; x < 32; x++)
            {
                var i = ((y * size) + x) * 3;
                rgb[i] = 220;
                rgb[i + 1] = 30;
                rgb[i + 2] = 40;
            }
        }

        var color = ArtworkColorExtractor.DominantColor(rgb, size, size)!;
        var r = Convert.ToInt32(color[1..3], 16);
        var g = Convert.ToInt32(color[3..5], 16);
        var b = Convert.ToInt32(color[5..7], 16);
        Assert.True(r > 2 * g && r > 2 * b, color);
    }

    [Fact]
    public void Artwork_colour_keeps_grey_covers_grey_and_rejects_empty_images()
    {
        var grey = Enumerable.Repeat((byte)128, 10 * 10 * 3).ToArray();
        var color = ArtworkColorExtractor.DominantColor(grey, 10, 10)!;
        Assert.Equal(color[1..3], color[3..5]);
        Assert.Equal(color[3..5], color[5..7]);
        Assert.Null(ArtworkColorExtractor.DominantColor([], 0, 0));
    }
}
