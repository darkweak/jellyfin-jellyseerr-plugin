using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.JellyseerrRequester.Recommendations;

/// <summary>
/// A period of the year with its own home page row, e.g. Christmas movies and shows in December.
/// </summary>
/// <param name="Key">Short name, e.g. "christmas".</param>
/// <param name="Title">Row title, in English (translated when shown).</param>
/// <param name="Keywords">TMDB keywords whose titles fill the row, most fitting first.</param>
/// <param name="MovieGenre">TMDB movie genre that completes the row when the keywords don't give enough titles.</param>
/// <param name="IsOn">Whether the row is shown on a date.</param>
public sealed record Season(string Key, string Title, IReadOnlyList<string> Keywords, int? MovieGenre, Func<DateOnly, bool> IsOn);

/// <summary>
/// The seasonal home page rows, and when each one is shown.
/// </summary>
public static class SeasonalCalendar
{
    private const int RomanceGenre = 10749;
    private const int HorrorGenre = 27;

    /// <summary>
    /// Gets every seasonal row, in the order they're shown when more than one is on.
    /// A holiday comes before the season it falls in, so it keeps its titles (a title is in one row only).
    /// </summary>
    public static IReadOnlyList<Season> All { get; } = new[]
    {
        new Season("valentine", "Movies and shows for Valentine's Day", new[] { "valentine's day", "romantic comedy" }, RomanceGenre, d => Between(d, 2, 1, 2, 14)),
        new Season("easter", "Easter movies and shows", new[] { "easter", "easter bunny" }, null, d => IsAroundEaster(d)),
        new Season("spring", "Spring movies and shows", new[] { "spring", "springtime", "cherry blossom", "flower", "garden" }, null, d => Between(d, 3, 20, 6, 20)),
        new Season("summer", "Summer movies and shows", new[] { "summer", "summer vacation", "summer camp", "beach" }, null, d => Between(d, 6, 21, 9, 22)),
        new Season("halloween", "Halloween movies and shows", new[] { "halloween" }, HorrorGenre, d => Between(d, 10, 1, 10, 31)),
        new Season("christmas", "Christmas movies and shows", new[] { "christmas", "santa claus" }, null, d => Between(d, 12, 1, 12, 31)),
        new Season("newyear", "New Year's Eve movies and shows", new[] { "new year's eve" }, null, d => Between(d, 12, 26, 12, 31) || Between(d, 1, 1, 1, 1))
    };

    /// <summary>
    /// Gets the rows shown on a date.
    /// </summary>
    /// <param name="date">The day.</param>
    /// <returns>The seasons on that day, possibly none.</returns>
    public static IReadOnlyList<Season> On(DateOnly date) => All.Where(s => s.IsOn(date)).ToList();

    /// <summary>
    /// Gets Easter Sunday (Western churches) of a year.
    /// </summary>
    /// <param name="year">The year.</param>
    /// <returns>The date.</returns>
    public static DateOnly Easter(int year)
    {
        // Anonymous Gregorian algorithm (Meeus/Jones/Butcher).
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var month = (h + l - (7 * m) + 114) / 31;
        var day = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }

    // The two weeks before Easter, to Easter Monday.
    private static bool IsAroundEaster(DateOnly date)
    {
        var easter = Easter(date.Year);
        return date >= easter.AddDays(-14) && date <= easter.AddDays(1);
    }

    private static bool Between(DateOnly date, int fromMonth, int fromDay, int toMonth, int toDay)
    {
        var day = (date.Month * 100) + date.Day;
        return day >= (fromMonth * 100) + fromDay && day <= (toMonth * 100) + toDay;
    }
}
