using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace LunaDrome.Services;

/// <summary>
/// The "Starry sky" app background (Settings > Background, the Lunar theme's own): a night sky
/// drawn for the window's exact size, so the moon stays in the top corner on a wide window and on
/// a phone alike. Stars, a faint milky way and a waxing moon with its glow, on a transparent
/// canvas so the theme color is the sky. A fixed seed keeps the same sky every time.
/// </summary>
public static class StarrySky
{
    private const int MaxSide = 2200;

    public static async Task<BitmapImage?> LoadAsync(double width, double height)
    {
        if (width < 1 || height < 1)
            return null;
        var scale = Math.Min(1, MaxSide / Math.Max(width, height));
        var png = await Task.Run(() => Render((int)(width * scale), (int)(height * scale)));
        var bitmap = new BitmapImage();
        using var stream = new MemoryStream(png);
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        return bitmap;
    }

    private static byte[] Render(int width, int height)
    {
        var random = new Random(1969);   // the year of the first moon landing
        var unit = Math.Min(width, height);
        var dot = Math.Max(1f, Math.Max(width, height) / 1600f);   // star size grows with the canvas

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        // A deeper blue toward the top, so the moon's corner is the darkest part of the sky.
        using (var sky = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height),
                new[] { new SKColor(10, 16, 44, 150), new SKColor(10, 16, 44, 0) }, null, SKShaderTileMode.Clamp),
        })
            canvas.DrawRect(0, 0, width, height, sky);

        // The milky way: a soft diagonal haze from the bottom left, thick with tiny stars.
        var band = new SKPoint(width * 0.05f, height * 1.0f);
        var bandEnd = new SKPoint(width * 0.95f, height * 0.05f);
        using (var haze = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(150, 160, 230, 26),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, unit * 0.09f),
            StrokeWidth = unit * 0.16f,
            StrokeCap = SKStrokeCap.Round,
        })
            canvas.DrawLine(band, bandEnd, haze);

        using var star = new SKPaint { IsAntialias = true };
        using var glow = new SKPaint { IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3f * dot) };
        SKColor Tint(byte alpha) => random.Next(6) switch
        {
            0 => new SKColor(255, 226, 190, alpha),   // a warm one now and then
            1 or 2 => new SKColor(196, 212, 255, alpha),
            _ => new SKColor(255, 255, 255, alpha),
        };

        // Milky way dust: small, faint, gathered around the band.
        var dust = width * height / 1800;
        for (var i = 0; i < dust; i++)
        {
            var t = (float)random.NextDouble();
            var spread = (float)((random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * unit * 0.14);
            var x = band.X + (bandEnd.X - band.X) * t + spread * 0.7f;
            var y = band.Y + (bandEnd.Y - band.Y) * t + spread;
            star.Color = Tint((byte)random.Next(40, 130));
            canvas.DrawCircle(x, y, dot * (0.35f + (float)random.NextDouble() * 0.45f), star);
        }

        // The stars proper, over the whole sky.
        var count = width * height / 2600;
        for (var i = 0; i < count; i++)
        {
            var x = (float)random.NextDouble() * width;
            var y = (float)random.NextDouble() * height;
            var size = Math.Pow(random.NextDouble(), 3);   // mostly small, a few bright
            var radius = dot * (float)(0.4 + size * 1.6);
            var alpha = (byte)(90 + size * 165);
            if (size > 0.45)
            {
                glow.Color = Tint((byte)(alpha / 2));
                canvas.DrawCircle(x, y, radius * 3.2f, glow);
            }
            star.Color = Tint(alpha);
            canvas.DrawCircle(x, y, radius, star);
            if (size > 0.8)   // the brightest get a little sparkle
            {
                using var ray = new SKPaint { IsAntialias = true, Color = star.Color.WithAlpha(110), StrokeWidth = dot * 0.6f };
                canvas.DrawLine(x - radius * 5, y, x + radius * 5, y, ray);
                canvas.DrawLine(x, y - radius * 5, x, y + radius * 5, ray);
            }
        }

        DrawMoon(canvas, width - unit * 0.2f, unit * 0.2f, unit * 0.065f);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void DrawMoon(SKCanvas canvas, float cx, float cy, float r)
    {
        // The glow around it, wide and faint.
        using (var halo = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(new SKPoint(cx, cy), r * 6,
                new[] { new SKColor(235, 232, 210, 45), new SKColor(200, 210, 255, 14), new SKColor(200, 210, 255, 0) },
                new[] { 0f, 0.35f, 1f }, SKShaderTileMode.Clamp),
        })
            canvas.DrawCircle(cx, cy, r * 6, halo);

        // Moon and craters on their own layer, so the night side can be cut away below. Half
        // see-through, so a button or text that ends up in front of it stays readable.
        using var layer = new SKPaint { Color = SKColors.White.WithAlpha(120) };
        canvas.SaveLayer(layer);
        using (var disc = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(new SKPoint(cx - r * 0.3f, cy - r * 0.3f), r * 1.4f,
                new[] { new SKColor(252, 250, 238), new SKColor(214, 210, 192) }, null, SKShaderTileMode.Clamp),
        })
            canvas.DrawCircle(cx, cy, r, disc);

        using var crater = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(150, 146, 128, 70),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, r * 0.04f),
        };
        foreach (var (dx, dy, size) in new[]
                 { (-0.35f, -0.2f, 0.26f), (0.2f, 0.3f, 0.2f), (0.38f, -0.35f, 0.13f), (-0.1f, 0.55f, 0.1f), (0.05f, -0.05f, 0.09f), (-0.55f, 0.25f, 0.12f) })
            canvas.DrawCircle(cx + dx * r, cy + dy * r, size * r, crater);

        // A waxing gibbous: the shadow side mostly cut away, a hint of earthshine left.
        using (var night = new SKPaint
        {
            IsAntialias = true,
            BlendMode = SKBlendMode.DstOut,
            Color = new SKColor(0, 0, 0, 215),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, r * 0.08f),
        })
            canvas.DrawCircle(cx - r * 1.35f, cy - r * 0.25f, r * 1.05f, night);
        canvas.Restore();
    }
}
