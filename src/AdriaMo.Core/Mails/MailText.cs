using System.Globalization;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace AdriaMo.Core.Mails;

/// <summary>The text of a mail (spec §9): the {{placeholders}} of a template, French dates without ICU, and the addresses typed by a person.</summary>
public static partial class MailText
{
    /// <summary>The variables a template may use (spec §9), in the order the interface lists them.</summary>
    public static readonly IReadOnlyList<string> Placeholders =
    [
        "date", "nouveauxConstats", "nombreNouveaux", "constatsOuverts", "nombreOuverts", "photosJointes", "photosRestees", "lienPublic",
    ];

    private static readonly string[] Days = ["dimanche", "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi"];

    private static readonly string[] Months =
    [
        "janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre",
    ];

    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex PlaceholderPattern();

    /// <summary>The names a text uses as <c>{{name}}</c> that are not variables of the spec: a typo the person must fix.</summary>
    /// <param name="text">A subject or a body.</param>
    /// <returns>The unknown names, without duplicates.</returns>
    public static IReadOnlyList<string> UnknownPlaceholders(string? text) =>
    [
        .. PlaceholderPattern().Matches(text ?? "")
            .Select(match => match.Groups[1].Value)
            .Where(name => !Placeholders.Contains(name, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>Fills a template; a name with no value stays as typed, which <see cref="UnknownPlaceholders"/> has refused before.</summary>
    /// <param name="template">The template.</param>
    /// <param name="values">The value of each variable.</param>
    /// <returns>The text.</returns>
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        return PlaceholderPattern().Replace(template, match => values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);
    }

    /// <summary>A subject on one line: a title with a line break must not become a header of the message.</summary>
    /// <param name="text">The rendered subject.</param>
    /// <returns>The words of the text, separated by one space.</returns>
    public static string SingleLine(string? text) =>
        string.Join(' ', (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>A date in French: "jeudi 3 décembre 2026".</summary>
    /// <param name="date">The date.</param>
    /// <returns>The text.</returns>
    public static string LongDate(DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"{Days[(int)date.DayOfWeek]} {date.Day} {Months[date.Month - 1]} {date.Year}");

    /// <summary>How long a constat has been open, as the public page says it.</summary>
    /// <param name="days">The calendar days since the first observation, zero or more.</param>
    /// <returns>"ouvert aujourd'hui", "ouvert depuis 1 jour", "ouvert depuis 94 jours".</returns>
    public static string OpenSince(int days)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(days);
        return days switch
        {
            0 => "ouvert aujourd'hui",
            1 => "ouvert depuis 1 jour",
            _ => string.Create(CultureInfo.InvariantCulture, $"ouvert depuis {days} jours"),
        };
    }

    /// <summary>Splits a list typed by a person (commas, semicolons, spaces or lines) into addresses and the entries that are not one.</summary>
    /// <param name="text">The typed list.</param>
    /// <returns>The addresses, lower-cased and without duplicates, and the entries refused.</returns>
    public static (IReadOnlyList<string> Valid, IReadOnlyList<string> Invalid) ParseAddresses(string? text)
    {
        var valid = new List<string>();
        var invalid = new List<string>();
        foreach (var entry in (text ?? "").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (MailAddress.TryCreate(entry, out var address) && address.Address == entry && address.Host.Contains('.'))
            {
                var normal = address.Address.ToLowerInvariant();
                if (!valid.Contains(normal, StringComparer.Ordinal))
                {
                    valid.Add(normal);
                }
            }
            else
            {
                invalid.Add(entry);
            }
        }

        return (valid, invalid);
    }
}
