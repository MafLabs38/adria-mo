namespace AdriaMo.Core.Visio;

/// <summary>
/// The rules of the video room of the administrators (spec §16): how many may be in it, how long a silent browser is still
/// counted, and what a signalling message may carry. The pictures and the sound never go through the back end: only the small
/// messages two browsers need to find each other do.
/// </summary>
public static class VisioRules
{
    /// <summary>The most people in the room: browsers are linked one to one, and each link carries a copy of the picture.</summary>
    public const int MaxParticipants = 4;

    /// <summary>The longest signalling message, in characters (a session description is a few thousand).</summary>
    public const int MaxSignalLength = 16_384;

    /// <summary>The most messages waiting for one browser: past it the oldest are dropped.</summary>
    public const int MaxQueuedSignals = 200;

    /// <summary>How long a browser may stay silent before it is no longer in the room: it asks for news every second or so.</summary>
    public static TimeSpan SilenceLimit { get; } = TimeSpan.FromSeconds(20);

    /// <summary>The kinds of signalling message: the offer, the answer, and the network addresses found on the way.</summary>
    public static IReadOnlyList<string> SignalTypes { get; } = ["offer", "answer", "candidate"];

    /// <summary>Checks a signalling message.</summary>
    /// <param name="type">The kind of message.</param>
    /// <param name="data">What it carries, as text.</param>
    /// <returns>The error codes by field; empty when it is accepted.</returns>
    public static IReadOnlyDictionary<string, string[]> CheckSignal(string? type, string? data)
    {
        var errors = new Dictionary<string, string[]>();
        if (type is null || !SignalTypes.Contains(type))
        {
            errors["type"] = ["Unknown"];
        }

        if (string.IsNullOrEmpty(data))
        {
            errors["data"] = ["Required"];
        }
        else if (data.Length > MaxSignalLength)
        {
            errors["data"] = ["TooLong"];
        }

        return errors;
    }

    /// <summary>Whether a browser last heard from at <paramref name="lastSeen"/> is still in the room.</summary>
    /// <param name="lastSeen">When it last asked for news.</param>
    /// <param name="now">The instant now.</param>
    /// <returns><c>true</c> while it has not been silent too long.</returns>
    public static bool IsPresent(DateTimeOffset lastSeen, DateTimeOffset now) => now - lastSeen <= SilenceLimit;
}
