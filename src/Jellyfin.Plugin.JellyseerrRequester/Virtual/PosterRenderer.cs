using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.JellyseerrRequester.Localization;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Jellyfin.Plugin.JellyseerrRequester.Virtual;

/// <summary>
/// Fetches TMDB artwork for virtual items and draws a status badge on posters.
/// Uses the SkiaSharp library bundled with Jellyfin.
/// </summary>
public class PosterRenderer
{
    private const string TmdbImageBase = "https://image.tmdb.org/t/p/";
    private const int MaxCacheEntries = 300;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<PosterRenderer> _logger;
    private readonly ConcurrentDictionary<string, (DateTime Used, byte[] Data)> _cache = new();
    private SKTypeface? _typeface;
    private bool _typefaceResolved;

    /// <summary>
    /// Initializes a new instance of the <see cref="PosterRenderer"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger.</param>
    public PosterRenderer(IHttpClientFactory httpClientFactory, ILogger<PosterRenderer> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Gets a poster with an optional status badge, as JPEG.
    /// </summary>
    /// <param name="posterPath">TMDB poster path (may be null: a placeholder is drawn).</param>
    /// <param name="title">Title for the placeholder.</param>
    /// <param name="badge">Status badge; null for none.</param>
    /// <param name="language">Language of the badge.</param>
    /// <param name="width">Requested width, or null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JPEG bytes.</returns>
    public async Task<byte[]> GetPosterAsync(string? posterPath, string title, PosterBadge? badge, string language, int? width, CancellationToken cancellationToken)
    {
        var targetWidth = Math.Clamp(width ?? 400, 80, 780);
        var key = $"p|{posterPath}|{title}|{badge?.Tag}|{language}|{targetWidth}";
        if (TryGetCached(key, out var cached))
        {
            return cached;
        }

        var source = string.IsNullOrEmpty(posterPath)
            ? null
            : await DownloadAsync(TmdbImageBase + (targetWidth > 342 ? "w780" : "w342") + posterPath, cancellationToken).ConfigureAwait(false);

        byte[] result;
        try
        {
            result = Render(source, title, badge, language, targetWidth);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never break a client over artwork: fall back to the untouched poster.
            _logger.LogWarning(ex, "Jellyseerr Requester: could not draw poster badge");
            result = source ?? Array.Empty<byte>();
        }

        AddCached(key, result);
        return result;
    }

    /// <summary>
    /// Gets a backdrop image as JPEG.
    /// </summary>
    /// <param name="backdropPath">TMDB backdrop path.</param>
    /// <param name="width">Requested width.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>JPEG bytes, or null.</returns>
    public async Task<byte[]?> GetBackdropAsync(string? backdropPath, int? width, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(backdropPath))
        {
            return null;
        }

        var size = width is > 0 and <= 780 ? "w780" : "w1280";
        var key = "b|" + size + backdropPath;
        if (TryGetCached(key, out var cached))
        {
            return cached;
        }

        var data = await DownloadAsync(TmdbImageBase + size + backdropPath, cancellationToken).ConfigureAwait(false);
        if (data is not null)
        {
            AddCached(key, data);
        }

        return data;
    }

    private byte[] Render(byte[]? source, string title, PosterBadge? badge, string language, int width)
    {
        var height = width * 3 / 2;
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("Could not create drawing surface.");
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0x1f, 0x29, 0x37));

        using var image = source is null ? null : SKImage.FromEncodedData(source);
        if (image is not null)
        {
            // Cover-fit the poster into 2:3.
            var scale = Math.Max((float)width / image.Width, (float)height / image.Height);
            var w = image.Width * scale;
            var h = image.Height * scale;
            var dest = SKRect.Create((width - w) / 2, (height - h) / 2, w, h);
            canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        else
        {
            DrawCenteredText(canvas, title, width / 2f, height / 2f, width * 0.08f, width * 0.85f, SKColors.White);
        }

        if (badge is not null)
        {
            DrawBadge(canvas, width, height, badge, language);
        }

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }

    // Icon on a colored disc, label and progress bar, over a gradient that keeps them readable on any poster.
    // Sized to be read from across the room on a TV.
    private void DrawBadge(SKCanvas canvas, int width, int height, PosterBadge badge, string language)
    {
        var (english, color) = Style(badge);
        var text = badge is { State: BadgeState.Downloading, Percent: { } done }
            ? Localizer.Translate(language, "Downloading {0}%", done)
            : Localizer.Translate(language, english);
        var margin = width * 0.05f;
        var disc = width * 0.135f;
        var bar = badge.Percent is null ? 0f : Math.Max(3f, width * 0.024f);
        var cy = height - margin - (bar > 0 ? bar + (margin * 0.7f) : 0) - (disc / 2);

        var top = cy - (disc * 1.9f);
        using (var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, top),
            new SKPoint(0, height),
            new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(190), SKColors.Black.WithAlpha(235) },
            new[] { 0f, 0.5f, 1f },
            SKShaderTileMode.Clamp))
        using (var scrim = new SKPaint { Shader = shader })
        {
            canvas.DrawRect(SKRect.Create(0, top, width, height - top), scrim);
        }

        using var fill = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawCircle(margin + (disc / 2), cy, disc / 2, fill);
        var iconSize = disc * 0.5f;
        DrawIcon(canvas, badge.State, SKRect.Create(margin + ((disc - iconSize) / 2), cy - (iconSize / 2), iconSize, iconSize), disc * 0.085f);

        if (GetTypeface() is { } typeface)
        {
            using var font = new SKFont(typeface, width * 0.082f) { Embolden = typeface.FontStyle.Weight < 600 };
            if (font.ContainsGlyphs(text))
            {
                var x = margin + disc + (width * 0.03f);
                var available = width - margin - x;
                var measured = font.MeasureText(text);
                if (measured > available)
                {
                    font.Size *= available / measured;
                }

                using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
                font.GetFontMetrics(out var metrics);
                canvas.DrawText(text, x, cy - ((metrics.Ascent + metrics.Descent) / 2), SKTextAlign.Left, font, textPaint);
            }
        }

        if (badge.Percent is { } percent)
        {
            var track = SKRect.Create(margin, height - margin - bar, width - (2 * margin), bar);
            using var trackPaint = new SKPaint { Color = SKColors.White.WithAlpha(70), IsAntialias = true };
            canvas.DrawRoundRect(track, bar / 2, bar / 2, trackPaint);
            if (percent > 0)
            {
                var filled = SKRect.Create(track.Left, track.Top, Math.Max(bar, track.Width * percent / 100f), bar);
                using var donePaint = new SKPaint { Color = badge.State is BadgeState.Paused or BadgeState.Stalled ? new SKColor(0xd4, 0xd4, 0xd8) : color, IsAntialias = true };
                canvas.DrawRoundRect(filled, bar / 2, bar / 2, donePaint);
            }
        }
    }

    private static void DrawIcon(SKCanvas canvas, BadgeState state, SKRect icon, float strokeWidth)
    {
        using var stroke = new SKPaint
        {
            Color = SKColors.White,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1.5f, strokeWidth),
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };
        using var path = new SKPath();

        // Points are given in a 0-1 box.
        float X(float v) => icon.Left + (icon.Width * v);
        float Y(float v) => icon.Top + (icon.Height * v);
        void Line(params float[] points)
        {
            path.MoveTo(X(points[0]), Y(points[1]));
            for (var i = 2; i < points.Length; i += 2)
            {
                path.LineTo(X(points[i]), Y(points[i + 1]));
            }
        }

        switch (state)
        {
            case BadgeState.Requested:
                // Clock.
                canvas.DrawCircle(icon.MidX, icon.MidY, icon.Width / 2, stroke);
                Line(0.5f, 0.22f, 0.5f, 0.52f, 0.7f, 0.64f);
                break;
            case BadgeState.Downloading:
                // Arrow down.
                Line(0.5f, 0, 0.5f, 1);
                Line(0.12f, 0.62f, 0.5f, 1, 0.88f, 0.62f);
                break;
            case BadgeState.Queued:
                // List.
                Line(0, 0.15f, 1, 0.15f);
                Line(0, 0.5f, 1, 0.5f);
                Line(0, 0.85f, 0.55f, 0.85f);
                break;
            case BadgeState.Paused:
                Line(0.25f, 0.08f, 0.25f, 0.92f);
                Line(0.75f, 0.08f, 0.75f, 0.92f);
                break;
            case BadgeState.Searching:
                // Magnifier.
                canvas.DrawCircle(X(0.42f), Y(0.42f), icon.Width * 0.4f, stroke);
                Line(0.72f, 0.72f, 1, 1);
                break;
            case BadgeState.Importing:
                // Arrow into a tray.
                Line(0.5f, 0, 0.5f, 0.62f);
                Line(0.24f, 0.38f, 0.5f, 0.64f, 0.76f, 0.38f);
                Line(0, 0.62f, 0, 1, 1, 1, 1, 0.62f);
                break;
            case BadgeState.Unreleased:
                // Calendar.
                canvas.DrawRect(SKRect.Create(X(0.04f), Y(0.14f), icon.Width * 0.92f, icon.Height * 0.84f), stroke);
                Line(0.04f, 0.44f, 0.96f, 0.44f);
                Line(0.3f, 0, 0.3f, 0.14f);
                Line(0.7f, 0, 0.7f, 0.14f);
                break;
            case BadgeState.Stalled:
                // Hourglass.
                Line(0.1f, 0, 0.9f, 0, 0.1f, 1, 0.9f, 1, 0.1f, 0);
                break;
            case BadgeState.Available:
                // Check mark.
                Line(0, 0.54f, 0.36f, 0.88f, 1, 0.14f);
                break;
            default:
                // Plus.
                Line(0.5f, 0, 0.5f, 1);
                Line(0, 0.5f, 1, 0.5f);
                break;
        }

        canvas.DrawPath(path, stroke);
    }

    private void DrawCenteredText(SKCanvas canvas, string text, float cx, float cy, float size, float maxWidth, SKColor color)
    {
        var typeface = GetTypeface();
        if (typeface is null)
        {
            return;
        }

        using var font = new SKFont(typeface, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };

        // Greedy word wrap.
        var lines = new System.Collections.Generic.List<string>();
        var line = string.Empty;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(candidate) > maxWidth)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = candidate;
            }
        }

        if (line.Length > 0)
        {
            lines.Add(line);
        }

        var lineHeight = size * 1.25f;
        var y = cy - ((lines.Count - 1) * lineHeight / 2);
        foreach (var l in lines.Take(6))
        {
            canvas.DrawText(l, cx, y, SKTextAlign.Center, font, paint);
            y += lineHeight;
        }
    }

    private SKTypeface? GetTypeface()
    {
        if (_typefaceResolved)
        {
            return _typeface;
        }

        foreach (var family in new[] { "DejaVu Sans", "Noto Sans", "Liberation Sans", "Arial", "Helvetica", "Segoe UI", "sans-serif" })
        {
            var tf = SKTypeface.FromFamilyName(family, SKFontStyle.Bold);
            if (tf is not null && tf.GlyphCount > 0 && string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase))
            {
                _typeface = tf;
                break;
            }
        }

        _typeface ??= SKTypeface.Default is { GlyphCount: > 0 } d ? d : null;
        _typefaceResolved = true;
        if (_typeface is null)
        {
            _logger.LogInformation("Jellyseerr Requester: no font found, poster badges will show icons only");
        }

        return _typeface;
    }

    private static (string Text, SKColor Color) Style(PosterBadge badge) => badge.State switch
    {
        BadgeState.Request => ("Request", new SKColor(0x4f, 0x46, 0xe5)),
        BadgeState.RequestMore => ("Request more", new SKColor(0x4f, 0x46, 0xe5)),
        BadgeState.Requested => ("Requested", new SKColor(0xb4, 0x53, 0x09)),
        BadgeState.Downloading => ("Downloading", new SKColor(0x25, 0x63, 0xeb)),
        BadgeState.Queued => ("Queued", new SKColor(0x52, 0x52, 0x5b)),
        BadgeState.Paused => ("Paused", new SKColor(0x52, 0x52, 0x5b)),
        BadgeState.Searching => ("Searching", new SKColor(0x52, 0x52, 0x5b)),
        BadgeState.Importing => ("Importing", new SKColor(0x0f, 0x76, 0x6e)),
        BadgeState.Unreleased => ("Not released", new SKColor(0x52, 0x52, 0x5b)),
        BadgeState.Stalled => ("Not available yet", new SKColor(0x52, 0x52, 0x5b)),
        _ => ("Available", new SKColor(0x15, 0x80, 0x3d))
    };

    private async Task<byte[]?> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            return await client.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Jellyseerr Requester: could not download {Url}: {Message}", url, ex.Message);
            return null;
        }
    }

    private bool TryGetCached(string key, out byte[] data)
    {
        if (_cache.TryGetValue(key, out var entry))
        {
            _cache[key] = (DateTime.UtcNow, entry.Data);
            data = entry.Data;
            return true;
        }

        data = Array.Empty<byte>();
        return false;
    }

    private void AddCached(string key, byte[] data)
    {
        _cache[key] = (DateTime.UtcNow, data);
        if (_cache.Count > MaxCacheEntries)
        {
            foreach (var old in _cache.OrderBy(kv => kv.Value.Used).Take(_cache.Count - MaxCacheEntries).ToList())
            {
                _cache.TryRemove(old.Key, out _);
            }
        }
    }
}
