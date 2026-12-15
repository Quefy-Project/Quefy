using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using StbImageSharp;

namespace Quefy.Infrastructure.External;

/// <summary>
/// Picks a UI-friendly dominant colour from album art: downsample to 24×24, weight pixels by
/// saturation (so a vivid cover beats its black border), then clamp lightness so white text and
/// glass controls stay legible on top of it. Decoding uses StbImageSharp (pure C#, MIT/Unlicense):
/// ImageSharp 4 fails Release builds without a paid licence key.
/// </summary>
public sealed class ArtworkColorExtractor(HttpClient http, ILogger<ArtworkColorExtractor> log) : IArtworkColorExtractor
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private const int Grid = 24;

    public async Task<string?> ExtractAsync(string imageUrl, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(imageUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > MaxBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            var image = ImageResult.FromMemory(buffer.ToArray(), ColorComponents.RedGreenBlue);
            return DominantColor(image.Data, image.Width, image.Height);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogDebug(ex, "Artwork colour extraction failed for {Url}", imageUrl);
            return null;
        }
    }

    /// <summary>The colour for tightly packed RGB pixels (3 bytes each), or null for an empty image.</summary>
    public static string? DominantColor(byte[] rgb, int width, int height)
    {
        if (width <= 0 || height <= 0 || rgb.Length < width * height * 3)
        {
            return null;
        }

        // Box-downsample to at most 24×24 cells, then weight each cell by its saturation.
        var cols = Math.Min(Grid, width);
        var rows = Math.Min(Grid, height);
        double r = 0, g = 0, b = 0, total = 0;
        for (var cy = 0; cy < rows; cy++)
        {
            int y0 = cy * height / rows, y1 = Math.Max(y0 + 1, (cy + 1) * height / rows);
            for (var cx = 0; cx < cols; cx++)
            {
                int x0 = cx * width / cols, x1 = Math.Max(x0 + 1, (cx + 1) * width / cols);
                double sr = 0, sg = 0, sb = 0;
                var n = 0;
                for (var y = y0; y < y1; y++)
                {
                    var row = y * width * 3;
                    for (var x = x0; x < x1; x++)
                    {
                        var i = row + (x * 3);
                        sr += rgb[i];
                        sg += rgb[i + 1];
                        sb += rgb[i + 2];
                        n++;
                    }
                }

                sr /= n;
                sg /= n;
                sb /= n;
                var (_, s, l) = ToHsl(sr / 255.0, sg / 255.0, sb / 255.0);
                var weight = 0.05 + (s * (1 - Math.Abs((2 * l) - 1)));
                r += sr * weight;
                g += sg * weight;
                b += sb * weight;
                total += weight;
            }
        }

        var (hue, sat, light) = ToHsl(r / total / 255.0, g / total / 255.0, b / total / 255.0);
        light = Math.Clamp(light, 0.28, 0.52);
        sat = Math.Min(sat, 0.85);
        var (fr, fg, fb) = FromHsl(hue, sat, light);
        return $"#{(int)Math.Round(fr * 255):X2}{(int)Math.Round(fg * 255):X2}{(int)Math.Round(fb * 255):X2}";
    }

    private static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max - min < 1e-6)
        {
            return (0, 0, l);
        }

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;
        return (h / 6, s, l);
    }

    private static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        if (s < 1e-6)
        {
            return (l, l, l);
        }

        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + ((q - p) * 6 * t);
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + ((q - p) * ((2.0 / 3) - t) * 6);
            return p;
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        var p = (2 * l) - q;
        return (Hue(p, q, h + (1.0 / 3)), Hue(p, q, h), Hue(p, q, h - (1.0 / 3)));
    }
}
