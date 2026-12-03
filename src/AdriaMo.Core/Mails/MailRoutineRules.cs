namespace AdriaMo.Core.Mails;

/// <summary>The addresses and the problems of a routine as typed.</summary>
/// <param name="Errors">The problems by field; empty when the routine is accepted. A code may carry its subject after a colon:
/// <c>Invalid:pas-une-adresse</c>, <c>UnknownPlaceholder:datte</c>.</param>
/// <param name="To">The addresses of the To field, normalised.</param>
/// <param name="Cc">The addresses of the Cc field, normalised.</param>
/// <param name="Bcc">The addresses of the Bcc field, normalised.</param>
public sealed record RoutineCheck(
    IReadOnlyDictionary<string, string[]> Errors,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    IReadOnlyList<string> Bcc);

/// <summary>What a mail routine must hold (spec §9): the checks of a creation or an edit, by field and code.</summary>
public static class MailRoutineRules
{
    /// <summary>The longest name, in characters.</summary>
    public const int NameMaxLength = 80;

    /// <summary>The longest subject template, in characters.</summary>
    public const int SubjectMaxLength = 200;

    /// <summary>The longest body template, in characters.</summary>
    public const int BodyMaxLength = 5000;

    /// <summary>The most addresses in one field.</summary>
    public const int MaxAddresses = 20;

    /// <summary>Checks a routine.</summary>
    /// <param name="name">The name.</param>
    /// <param name="to">The To addresses as typed.</param>
    /// <param name="cc">The Cc addresses as typed.</param>
    /// <param name="bcc">The Bcc addresses as typed.</param>
    /// <param name="subject">The subject template.</param>
    /// <param name="body">The body template.</param>
    /// <param name="schedule">The schedule.</param>
    /// <returns>The problems and the normalised addresses.</returns>
    public static RoutineCheck Check(string? name, string? to, string? cc, string? bcc, string? subject, string? body, MailSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        var errors = new Dictionary<string, string[]>();
        CheckText(errors, "name", name, NameMaxLength, checkPlaceholders: false);
        CheckText(errors, "subject", subject, SubjectMaxLength, checkPlaceholders: true);
        CheckText(errors, "body", body, BodyMaxLength, checkPlaceholders: true);
        var toList = CheckAddresses(errors, "to", to, required: true);
        var ccList = CheckAddresses(errors, "cc", cc, required: false);
        var bccList = CheckAddresses(errors, "bcc", bcc, required: false);
        foreach (var (field, problems) in schedule.Check())
        {
            errors[field] = problems;
        }

        return new RoutineCheck(errors, toList, ccList, bccList);
    }

    private static void CheckText(Dictionary<string, string[]> errors, string field, string? text, int maxLength, bool checkPlaceholders)
    {
        var trimmed = text?.Trim() ?? "";
        var problems = new List<string>();
        if (trimmed.Length == 0)
        {
            problems.Add("Required");
        }
        else if (trimmed.Length > maxLength)
        {
            problems.Add("TooLong");
        }

        if (checkPlaceholders)
        {
            problems.AddRange(MailText.UnknownPlaceholders(trimmed).Select(unknown => "UnknownPlaceholder:" + unknown));
        }

        if (problems.Count > 0)
        {
            errors[field] = [.. problems];
        }
    }

    private static IReadOnlyList<string> CheckAddresses(Dictionary<string, string[]> errors, string field, string? typed, bool required)
    {
        var (valid, invalid) = MailText.ParseAddresses(typed);
        var problems = new List<string>();
        if (required && valid.Count == 0 && invalid.Count == 0)
        {
            problems.Add("Required");
        }

        problems.AddRange(invalid.Select(entry => "Invalid:" + entry));
        if (valid.Count > MaxAddresses)
        {
            problems.Add("TooMany");
        }

        if (problems.Count > 0)
        {
            errors[field] = [.. problems];
        }

        return valid;
    }
}
