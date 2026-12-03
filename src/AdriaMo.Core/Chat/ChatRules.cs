using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Chat;

/// <summary>A message as typed, once cleaned.</summary>
/// <param name="Errors">The error codes by field; empty when it is accepted.</param>
/// <param name="Text">The text, trimmed.</param>
public sealed record ChatMessageCheck(IReadOnlyDictionary<string, string[]> Errors, string Text);

/// <summary>The reminder settings of one administrator as typed, once cleaned.</summary>
/// <param name="Errors">The error codes by field; empty when they are accepted.</param>
/// <param name="Minutes">The delay in minutes, or <c>null</c> for no reminder.</param>
/// <param name="Email">The address, lower-cased, or <c>null</c> when none was given.</param>
public sealed record ChatReminderCheck(IReadOnlyDictionary<string, string[]> Errors, int? Minutes, string? Email);

/// <summary>
/// The rules of the messaging between administrators (spec §15): what a message holds, the delays an administrator may choose
/// before being reminded by mail, and when a reminder is due.
/// </summary>
public static class ChatRules
{
    /// <summary>The longest message, in characters.</summary>
    public const int MessageMaxLength = 2000;

    /// <summary>The longest address, in characters.</summary>
    public const int EmailMaxLength = 254;

    /// <summary>The longest text kept of why a reminder did not leave.</summary>
    public const int ReminderErrorMaxLength = 80;

    /// <summary>The delays, in minutes, an administrator may choose before the reminder mail: a quarter of an hour, an hour, four hours.</summary>
    public static IReadOnlyList<int> ReminderDelays { get; } = [15, 60, 240];

    /// <summary>Checks a message.</summary>
    /// <param name="text">The text as typed.</param>
    /// <returns>The check.</returns>
    public static ChatMessageCheck CheckMessage(string? text)
    {
        var clean = (text ?? "").Trim();
        var errors = new Dictionary<string, string[]>();
        if (clean.Length == 0)
        {
            errors["text"] = ["Required"];
        }
        else if (clean.Length > MessageMaxLength)
        {
            errors["text"] = ["TooLong"];
        }

        return new ChatMessageCheck(errors, clean);
    }

    /// <summary>Checks the reminder settings: a delay from the list, and an address to write to when there is a delay.</summary>
    /// <param name="minutes">The delay chosen, or <c>null</c> for no reminder.</param>
    /// <param name="email">The address as typed.</param>
    /// <returns>The check.</returns>
    public static ChatReminderCheck CheckReminder(int? minutes, string? email)
    {
        var errors = new Dictionary<string, string[]>();
        if (minutes is { } delay && !ReminderDelays.Contains(delay))
        {
            errors["reminderMinutes"] = ["Unknown"];
        }

        var address = (email ?? "").Trim();
        string? normal = null;
        if (address.Length > 0)
        {
            var (valid, invalid) = MailText.ParseAddresses(address);
            if (address.Length > EmailMaxLength || valid.Count != 1 || invalid.Count > 0)
            {
                errors["email"] = ["Invalid"];
            }
            else
            {
                normal = valid[0];
            }
        }
        else if (minutes is not null)
        {
            errors["email"] = ["Required"];
        }

        return new ChatReminderCheck(errors, minutes, normal);
    }

    /// <summary>
    /// Whether a reminder is due. It is when the oldest message still unread has waited the delay, and nothing has been sent since
    /// that message arrived: one mail per run of unread messages, not one per half minute.
    /// </summary>
    /// <param name="oldestUnreadAt">When the oldest unread message was written, or <c>null</c> when everything is read.</param>
    /// <param name="lastRemindedAt">When the last reminder was sent, or <c>null</c> when none was.</param>
    /// <param name="now">The instant now.</param>
    /// <param name="delayMinutes">The delay the administrator chose, or <c>null</c> for no reminder.</param>
    /// <returns>Whether to send a mail now.</returns>
    public static bool ReminderDue(DateTimeOffset? oldestUnreadAt, DateTimeOffset? lastRemindedAt, DateTimeOffset now, int? delayMinutes)
    {
        if (delayMinutes is not { } delay || oldestUnreadAt is not { } oldest)
        {
            return false;
        }

        if (lastRemindedAt is { } reminded && reminded >= oldest)
        {
            return false;
        }

        return now - oldest >= TimeSpan.FromMinutes(delay);
    }
}
