namespace AdriaMo.Core.Mails;

/// <summary>How often a routine sends (spec §9).</summary>
public enum MailFrequency
{
    /// <summary>Every working day, Monday to Friday.</summary>
    WorkingDays,

    /// <summary>Every week, on one day of the week.</summary>
    Weekly,

    /// <summary>Every month, on one day of the month (1 to <see cref="MailSchedule.LastDayOfMonth"/>).</summary>
    Monthly,
}

/// <summary>
/// When a routine sends (spec §9): a frequency and a time of day, read in the building's local calendar. A send that was missed
/// leaves exactly one send to make, never one per missed day.
/// </summary>
/// <param name="Frequency">How often.</param>
/// <param name="Weekday">The day of the week of a weekly routine.</param>
/// <param name="DayOfMonth">The day of the month of a monthly routine.</param>
/// <param name="SendTime">The local time of the day.</param>
public sealed record MailSchedule(MailFrequency Frequency, DayOfWeek Weekday, int DayOfMonth, TimeOnly SendTime)
{
    /// <summary>The last day of the month a routine can choose: every month has it.</summary>
    public const int LastDayOfMonth = 28;

    /// <summary>The longest gap between two occurrences, in days: the search for the latest one stops there.</summary>
    private const int LongestGap = 31;

    /// <summary>Checks the fields of a schedule.</summary>
    /// <returns>The problems by field (<c>frequency</c>, <c>weekday</c>, <c>dayOfMonth</c>); empty when the schedule is accepted.</returns>
    public IReadOnlyDictionary<string, string[]> Check()
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(Frequency))
        {
            errors["frequency"] = ["Unknown"];
        }

        if (Frequency == MailFrequency.Weekly && !Enum.IsDefined(Weekday))
        {
            errors["weekday"] = ["Unknown"];
        }

        if (Frequency == MailFrequency.Monthly && DayOfMonth is < 1 or > LastDayOfMonth)
        {
            errors["dayOfMonth"] = ["OutOfRange"];
        }

        return errors;
    }

    /// <summary>
    /// The schedule without the fields its frequency does not use (Monday and the 1st): two schedules that send the same days are
    /// then equal, and a change of a field that counts for nothing changes nothing.
    /// </summary>
    /// <returns>The schedule.</returns>
    public MailSchedule Normalized() => this with
    {
        Weekday = Frequency == MailFrequency.Weekly ? Weekday : DayOfWeek.Monday,
        DayOfMonth = Frequency == MailFrequency.Monthly ? DayOfMonth : 1,
    };

    /// <summary>Whether the routine sends on a day.</summary>
    /// <param name="day">The local day.</param>
    /// <returns>Whether it does.</returns>
    public bool Occurs(DateOnly day) => Frequency switch
    {
        MailFrequency.WorkingDays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        MailFrequency.Weekly => day.DayOfWeek == Weekday,
        MailFrequency.Monthly => day.Day == DayOfMonth,
        _ => false,
    };

    /// <summary>The day of the latest send whose time has come.</summary>
    /// <param name="localNow">The local date and time now.</param>
    /// <returns>The day, or <c>null</c> when the schedule never sends.</returns>
    public DateOnly? LatestSlot(DateTime localNow)
    {
        var today = DateOnly.FromDateTime(localNow);
        var latest = TimeOnly.FromDateTime(localNow) < SendTime ? today.AddDays(-1) : today;
        for (var back = 0; back <= LongestGap; back++)
        {
            var day = latest.AddDays(-back);
            if (Occurs(day))
            {
                return day;
            }
        }

        return null;
    }

    /// <summary>The next send, after now.</summary>
    /// <param name="localNow">The local date and time now.</param>
    /// <returns>The local date and time of the send, or <c>null</c> when the schedule never sends.</returns>
    public DateTime? NextSend(DateTime localNow)
    {
        var today = DateOnly.FromDateTime(localNow);
        for (var ahead = 0; ahead <= LongestGap; ahead++)
        {
            var at = today.AddDays(ahead).ToDateTime(SendTime);
            if (at > localNow && Occurs(DateOnly.FromDateTime(at)))
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>Whether a send is due: a send whose time has come that has not been made.</summary>
    /// <param name="localNow">The local date and time now.</param>
    /// <param name="lastSlot">The day of the latest send made or skipped, or <c>null</c> when none was.</param>
    /// <returns>Whether it is.</returns>
    public bool IsDue(DateTime localNow, DateOnly? lastSlot) => LatestSlot(localNow) is { } slot && (lastSlot is null || slot > lastSlot);
}

/// <summary>The key of a frequency, as the API writes it: "working-days", "weekly", "monthly".</summary>
public static class MailFrequencyKey
{
    /// <summary>The key of a frequency.</summary>
    /// <param name="frequency">The frequency.</param>
    /// <returns>Its key, in kebab case.</returns>
    public static string Of(MailFrequency frequency) => System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(frequency.ToString());

    /// <summary>Reads a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="frequency">The frequency, when the key is known.</param>
    /// <returns>Whether the key is one of the three: a number or another name is not.</returns>
    public static bool TryParse(string? key, out MailFrequency frequency)
    {
        var match = Enum.GetValues<MailFrequency>().Where(c => string.Equals(Of(c), key, StringComparison.Ordinal)).Cast<MailFrequency?>().FirstOrDefault();
        if (match is { } found)
        {
            frequency = found;
            return true;
        }

        frequency = default;
        return false;
    }
}
