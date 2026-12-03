namespace AdriaMo.Api.Data;

/// <summary>A message of the shared thread of the administrators (spec §15).</summary>
internal sealed class ChatMessage
{
    /// <summary>The identifier; it grows with time, so it also says which message is newer.</summary>
    public int Id { get; set; }

    /// <summary>The account that wrote it.</summary>
    public required string AuthorId { get; set; }

    /// <summary>The text.</summary>
    public required string Text { get; set; }

    /// <summary>When it was written.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>What the thread knows about one administrator: how far they have read, and whether to remind them by mail.</summary>
internal sealed class ChatMember
{
    /// <summary>The account.</summary>
    public required string UserId { get; set; }

    /// <summary>The last message read: everything up to it is read.</summary>
    public int LastReadMessageId { get; set; }

    /// <summary>After how many minutes of unread messages to send a mail, or <c>null</c> for never.</summary>
    public int? ReminderMinutes { get; set; }

    /// <summary>The address the reminder goes to: accounts have none of their own.</summary>
    public string? ReminderEmail { get; set; }

    /// <summary>When the last reminder was tried: once for a run of unread messages, whether it left or not.</summary>
    public DateTimeOffset? LastRemindedAt { get; set; }

    /// <summary>Why the last reminder did not leave, for the administrator to see; <c>null</c> when it left.</summary>
    public string? ReminderError { get; set; }
}
