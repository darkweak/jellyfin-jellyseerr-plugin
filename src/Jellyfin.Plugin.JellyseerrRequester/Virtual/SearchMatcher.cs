using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.JellyseerrRequester.Virtual;

/// <summary>
/// Helps a search find what was meant when TMDB doesn't find what was typed: a year after the title, accents and
/// punctuation, typos.
/// </summary>
public static class SearchMatcher
{
    // Words left out when comparing a typo'd query with a title.
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "the", "of", "et", "le", "la", "les", "l", "un", "une", "de", "des", "du", "d"
    };

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    // "Dune 2021", "Dune (2021)": the title, then a year from 1900 to 2099.
    private static readonly Regex YearAtEnd = new(@"^(?<title>.*\p{L}.*?)[\s,\-]*[\(\[]?(?<year>(?:19|20)\d{2})[\)\]]?$", RegexOptions.Compiled);

    /// <summary>
    /// Brings a text to lower case letters and digits separated by single spaces: "Amélie & Co: L'Été!" gives
    /// "amelie co l ete".
    /// </summary>
    /// <param name="text">Text.</param>
    /// <returns>Normalized text.</returns>
    public static string Normalize(string? text)
    {
        var builder = new StringBuilder();
        foreach (var c in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }

        // Letters like "æ" or "œ" don't decompose.
        return Spaces.Replace(builder.ToString().Replace("œ", "oe", StringComparison.Ordinal).Replace("æ", "ae", StringComparison.Ordinal), " ").Trim();
    }

    /// <summary>
    /// Splits off a year typed after the title: "Dune 2021" gives ("Dune", 2021). "1917" or "Blade Runner 2049"
    /// also give a year, so the query as typed is searched as well.
    /// </summary>
    /// <param name="query">Query.</param>
    /// <returns>The title and the year, or null when the query doesn't end in a year.</returns>
    public static (string Title, int Year)? TrailingYear(string query)
    {
        var match = YearAtEnd.Match(query.Trim());
        if (!match.Success)
        {
            return null;
        }

        var title = match.Groups["title"].Value.Trim();
        return title.Length >= 2 ? (title, int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>
    /// Gets shorter queries whose results should include a title the query has a typo in: its longest words, and
    /// the beginning of the longest one ("inceptoin" gives "ince").
    /// </summary>
    /// <param name="query">Query.</param>
    /// <returns>At most three queries, none equal to the query.</returns>
    public static IReadOnlyList<string> TypoQueries(string query)
    {
        var normalized = Normalize(query);
        var words = Words(normalized).Where(w => w.Length >= 3 && !w.All(char.IsDigit) && !Ignored.Contains(w)).OrderByDescending(w => w.Length).ToList();
        if (words.Count == 0)
        {
            return Array.Empty<string>();
        }

        var queries = new List<string>();
        if (words.Count >= 2)
        {
            queries.AddRange(words.Take(2));
        }

        if (words[0].Length >= 5)
        {
            queries.Add(words[0][..4]);
        }

        return queries.Where(q => q != normalized).Distinct().Take(3).ToList();
    }

    /// <summary>
    /// Whether a title is close enough to a query with a typo in it: each word of the query is, give or take a
    /// letter or two, a word of the title, or the start of one (the query may still be being typed).
    /// </summary>
    /// <param name="query">Query.</param>
    /// <param name="title">Title.</param>
    /// <returns>Whether the title matches.</returns>
    public static bool IsClose(string query, string? title)
    {
        var queryWords = Words(Normalize(query)).ToList();
        var titleWords = Words(Normalize(title)).ToList();
        if (queryWords.Count == 0 || titleWords.Count == 0)
        {
            return false;
        }

        // "spiderman" for "Spider-Man", "starwars" for "Star Wars".
        var joinedQuery = string.Concat(queryWords);
        var joinedTitle = string.Concat(titleWords);
        if (joinedQuery.Length >= 4 && IsWordClose(joinedQuery, joinedTitle, allowPrefix: true))
        {
            return true;
        }

        var meaningful = queryWords.Where(w => !Ignored.Contains(w)).ToList();
        if (meaningful.Count == 0)
        {
            meaningful = queryWords;
        }

        var last = queryWords[^1];
        return meaningful.All(q => titleWords.Any(t => IsWordClose(q, t, allowPrefix: q == last)));
    }

    // Up to 1 letter wrong in a word of 4 to 6 letters, 2 from 7; a shorter word must be exact.
    private static bool IsWordClose(string query, string word, bool allowPrefix)
    {
        if (word == query || (allowPrefix && query.Length >= 2 && word.StartsWith(query, StringComparison.Ordinal)))
        {
            return true;
        }

        var allowed = query.Length < 4 ? 0 : query.Length < 7 ? 1 : 2;
        if (allowed == 0)
        {
            return false;
        }

        if (Distance(query, word) <= allowed)
        {
            return true;
        }

        // The start of a longer word, with a typo: "inceptoi" for "inception".
        return allowPrefix && query.Length >= 5 && word.Length > query.Length && Distance(query, word[..query.Length]) <= allowed;
    }

    private static IEnumerable<string> Words(string normalized)
        => normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // Optimal string alignment distance: insertions, deletions, substitutions and swaps of two letters.
    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2)
        {
            return 3;
        }

        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }
}
