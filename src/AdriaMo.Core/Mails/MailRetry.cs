namespace AdriaMo.Core.Mails;

/// <summary>
/// How a scheduled send that fails is tried again (spec §9): after 10, then 20, then 40 minutes, four tries at most per slot. A
/// revoked password must not become hundreds of refused logins a day. The next slot, or "send now", starts again.
/// </summary>
public static class MailRetry
{
    /// <summary>How many times a scheduled send is tried for one slot.</summary>
    public const int MaxAttempts = 4;

    private static readonly TimeSpan[] Waits = [TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(40)];

    /// <summary>The wait before the try that follows some failures.</summary>
    /// <param name="failures">How many times the send has failed for this slot (at least one).</param>
    /// <returns>The wait: 10, 20 or 40 minutes.</returns>
    public static TimeSpan DelayAfter(int failures) => Waits[Math.Clamp(failures, 1, Waits.Length) - 1];

    /// <summary>Whether the send of the slot has used its tries.</summary>
    /// <param name="failedSlot">The slot that is failing, or <c>null</c>.</param>
    /// <param name="failedAttempts">How many times it has failed.</param>
    /// <param name="latestSlot">The slot that is due now.</param>
    /// <returns>Whether it has: the administrator is told, and nothing more is tried until the next slot.</returns>
    public static bool IsExhausted(DateOnly? failedSlot, int failedAttempts, DateOnly? latestSlot) =>
        failedSlot is not null && failedSlot == latestSlot && failedAttempts >= MaxAttempts;

    /// <summary>Whether the send that is due may be tried now: it has not failed yet, or it has waited long enough and has tries left.</summary>
    /// <param name="failedSlot">The slot that is failing, or <c>null</c>.</param>
    /// <param name="failedAttempts">How many times it has failed.</param>
    /// <param name="lastAttempt">When it was last tried.</param>
    /// <param name="now">The instant now.</param>
    /// <param name="latestSlot">The slot that is due now.</param>
    /// <returns>Whether it may.</returns>
    public static bool MayTry(DateOnly? failedSlot, int failedAttempts, DateTimeOffset? lastAttempt, DateTimeOffset now, DateOnly? latestSlot)
    {
        if (failedSlot != latestSlot || failedAttempts == 0)
        {
            return true;
        }

        return !IsExhausted(failedSlot, failedAttempts, latestSlot) && (lastAttempt is not { } at || now - at >= DelayAfter(failedAttempts));
    }
}
