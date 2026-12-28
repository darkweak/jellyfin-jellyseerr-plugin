using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.JellyseerrRequester.Localization;

/// <summary>
/// Translates what the plugin shows to users. Texts are written in English in the code; <see cref="French"/> has
/// their translations. To add a language: add its table to <see cref="Tables"/>, and to the web script and settings page.
/// </summary>
/// <remarks>
/// The language is the one of the current request: what Jellyfin web is displayed in (sent as a cookie by the web
/// script), then the app's Accept-Language, then the server's display language.
/// </remarks>
public static partial class Localizer
{
    /// <summary>Cookie the web script sets to the language Jellyfin web is displayed in.</summary>
    public const string LanguageCookie = "jsr-lang";

    private const string English = "en";

    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new(StringComparer.OrdinalIgnoreCase) { ["fr"] = French };

    private static readonly HttpContextAccessor Accessor = new();

    /// <summary>Gets or sets how to read the server's display language, e.g. "fr".</summary>
    public static Func<string?> ServerLanguage { get; set; } = () => null;

    /// <summary>
    /// Gets the language of the current request ("en" or "fr"); English outside of requests, as for logs.
    /// </summary>
    public static string Language
    {
        get
        {
            try
            {
                if (Accessor.HttpContext?.Request is not { } request)
                {
                    return English;
                }

                return Supported(request.Cookies[LanguageCookie])
                    ?? (StringWithQualityHeaderValue.TryParseList(request.Headers.AcceptLanguage, out var accepted)
                        ? accepted.Where(a => a.Quality is not 0).OrderByDescending(a => a.Quality ?? 1).Select(a => Supported(a.Value.Value)).FirstOrDefault(l => l is not null)
                        : null)
                    ?? Supported(ServerLanguage())
                    ?? English;
            }
            catch (ObjectDisposedException)
            {
                // Work shared between requests, that outlived the one that started it.
                return English;
            }
        }
    }

    /// <summary>
    /// Gets the language titles and overviews are asked from Jellyseerr (TMDB) in, for the current request: the
    /// language Jellyfin web is displayed in, then the app's Accept-Language, then the server's display language.
    /// Any language, not only those the plugin is translated to, e.g. "de" or "pt-BR". Null outside of requests,
    /// so Jellyseerr uses its own.
    /// </summary>
    public static string? ContentLanguage
    {
        get
        {
            try
            {
                if (Accessor.HttpContext?.Request is not { } request)
                {
                    return null;
                }

                return LanguageCode(request.Cookies[LanguageCookie])
                    ?? (StringWithQualityHeaderValue.TryParseList(request.Headers.AcceptLanguage, out var accepted)
                        ? accepted.Where(a => a.Quality is not 0).OrderByDescending(a => a.Quality ?? 1).Select(a => LanguageCode(a.Value.Value)).FirstOrDefault(l => l is not null)
                        : null)
                    ?? LanguageCode(ServerLanguage());
            }
            catch (ObjectDisposedException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Translates a text to the language of the current request.
    /// </summary>
    /// <param name="english">English text, with {0} placeholders.</param>
    /// <param name="args">Values of the placeholders.</param>
    /// <returns>Translated text.</returns>
    public static string T(string english, params object?[] args) => Translate(Language, english, args);

    /// <summary>
    /// Translates a text.
    /// </summary>
    /// <param name="language">Language.</param>
    /// <param name="english">English text, with {0} placeholders.</param>
    /// <param name="args">Values of the placeholders.</param>
    /// <returns>Translated text.</returns>
    public static string Translate(string language, string english, params object?[] args)
    {
        var text = Tables.TryGetValue(language, out var table) && table.TryGetValue(english, out var translated) ? translated : english;
        return args.Length == 0 ? text : string.Format(Culture(language), text, args);
    }

    /// <summary>
    /// Marks an image tag with the language of the current request: badges have text, and apps keep images by tag.
    /// </summary>
    /// <param name="tag">Image tag.</param>
    /// <returns>The tag, for this language.</returns>
    public static string? LocalizeTag(string? tag) => tag is null || Language == English ? tag : tag + "-" + Language;

    /// <summary>
    /// Gets the language an image is asked in. Apps often load images without saying their language, but with the tag.
    /// </summary>
    /// <param name="tag">Image tag, if any.</param>
    /// <returns>Language.</returns>
    public static string LanguageOfTag(string? tag) => string.IsNullOrEmpty(tag)
        ? Language
        : Tables.Keys.FirstOrDefault(l => tag.EndsWith("-" + l, StringComparison.OrdinalIgnoreCase)) ?? English;

    // "fr-CA" -> "fr"; null when there's no translation.
    private static string? Supported(string? language)
    {
        var code = (language ?? string.Empty).Split('-', '_')[0].Trim();
        return code.Equals(English, StringComparison.OrdinalIgnoreCase) ? English
            : Tables.Keys.FirstOrDefault(l => l.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    // "fr" -> "fr", "pt_br" -> "pt-BR"; null for anything else ("*", empty, garbage).
    private static string? LanguageCode(string? language)
    {
        var match = System.Text.RegularExpressions.Regex.Match(language?.Trim() ?? string.Empty, "^([A-Za-z]{2,3})(?:[-_]([A-Za-z]{2}))?$");
        if (!match.Success)
        {
            return null;
        }

        var code = match.Groups[1].Value.ToLowerInvariant();
        return match.Groups[2].Success ? code + "-" + match.Groups[2].Value.ToUpperInvariant() : code;
    }

    private static CultureInfo Culture(string language)
    {
        try
        {
            return language == English ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }
}

/// <summary>
/// A text translated when it's read, so that it can be cached and shown to users of different languages.
/// </summary>
/// <param name="english">English text, with {0} placeholders.</param>
/// <param name="args">Values of the placeholders; can be translated texts themselves.</param>
public sealed class Text(string english, params object?[] args)
{
    /// <inheritdoc />
    public override string ToString() => Localizer.T(english, args);
}
