using AdriaMo.Core.Mails;

namespace AdriaMo.Api.Data;

/// <summary>A planned mail (spec §9): who gets it, what it says, and when it leaves.</summary>
internal sealed class MailRoutine
{
    /// <summary>The identifier.</summary>
    public int Id { get; set; }

    /// <summary>A name for the administrator ("Point du lundi").</summary>
    public required string Name { get; set; }

    /// <summary>The To addresses, one per line.</summary>
    public required string To { get; set; }

    /// <summary>The Cc addresses, one per line, or empty.</summary>
    public string Cc { get; set; } = "";

    /// <summary>The Bcc addresses, one per line, or empty.</summary>
    public string Bcc { get; set; } = "";

    /// <summary>The subject template.</summary>
    public required string Subject { get; set; }

    /// <summary>The body template.</summary>
    public required string Body { get; set; }

    /// <summary>How often it leaves.</summary>
    public MailFrequency Frequency { get; set; }

    /// <summary>The day of the week of a weekly routine.</summary>
    public DayOfWeek Weekday { get; set; } = DayOfWeek.Monday;

    /// <summary>The day of the month of a monthly routine.</summary>
    public int DayOfMonth { get; set; } = 1;

    /// <summary>The local time of day it leaves.</summary>
    public TimeOnly SendTime { get; set; } = new(9, 0);

    /// <summary>Whether it leaves; a paused routine sends nothing.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The day of the latest scheduled send made or skipped: what the schedule is compared with to know a send is due.</summary>
    public DateOnly? LastSlot { get; set; }

    /// <summary>When a mail last left, scheduled or not: the next one speaks of what is new since then.</summary>
    public DateTimeOffset? LastSentAt { get; set; }

    /// <summary>When a send was last tried.</summary>
    public DateTimeOffset? LastAttemptAt { get; set; }

    /// <summary>The day of the scheduled send that is failing, or <c>null</c> when none is.</summary>
    public DateOnly? FailedSlot { get; set; }

    /// <summary>How many times that scheduled send has failed: the retries wait longer each time and stop at a limit.</summary>
    public int FailedAttempts { get; set; }

    /// <summary>What the last attempt failed with (the kind of error, never its text), or <c>null</c> when it went well.</summary>
    public string? LastError { get; set; }

    /// <summary>When it was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When it last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The schedule of this routine.</summary>
    public MailSchedule Schedule => new(Frequency, Weekday, DayOfMonth, SendTime);
}

/// <summary>How a mail was triggered.</summary>
internal enum MailKind
{
    /// <summary>By the schedule.</summary>
    Scheduled,

    /// <summary>By an administrator, with "send now".</summary>
    Manual,
}

/// <summary>One attempt to send a mail: the history of what left, and what failed (spec §9).</summary>
internal sealed class MailLog
{
    /// <summary>The identifier.</summary>
    public int Id { get; set; }

    /// <summary>The routine, kept as a number only: the history outlives a deleted routine.</summary>
    public int RoutineId { get; set; }

    /// <summary>The name of the routine when it was tried.</summary>
    public required string RoutineName { get; set; }

    /// <summary>When it was tried.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>How it was triggered.</summary>
    public MailKind Kind { get; set; }

    /// <summary>Whether the mail left.</summary>
    public bool Succeeded { get; set; }

    /// <summary>The kind of error of a failure, or <c>null</c>.</summary>
    public string? Error { get; set; }

    /// <summary>The subject, as sent.</summary>
    public required string Subject { get; set; }

    /// <summary>The number of recipients, copies included.</summary>
    public int Recipients { get; set; }

    /// <summary>The number of photos attached.</summary>
    public int Photos { get; set; }

    /// <summary>The numbers of the constats the mail spoke of, separated by commas.</summary>
    public string ConstatIds { get; set; } = "";
}
