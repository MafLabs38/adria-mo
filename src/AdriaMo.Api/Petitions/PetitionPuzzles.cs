using System.Security.Cryptography;
using AdriaMo.Core.Petitions;

namespace AdriaMo.Api.Petitions;

/// <summary>A puzzle given to a page.</summary>
/// <param name="Id">Its secret name, to answer with.</param>
/// <param name="Background">The picture with its hole, as a PNG in base64.</param>
/// <param name="Piece">The piece, as a PNG in base64: as tall as the picture, the piece at the height of the hole.</param>
/// <param name="Width">The width of the picture.</param>
/// <param name="Height">The height of the picture.</param>
/// <param name="PieceWidth">The width of the piece.</param>
internal sealed record PuzzleDto(string Id, string Background, string Piece, int Width, int Height, int PieceWidth);

/// <summary>What a page answers for the piece it slid.</summary>
/// <param name="X">Where the piece was left, from the left of the picture.</param>
/// <param name="DurationMs">From the first touch to the release.</param>
/// <param name="Moves">How many positions the piece went through.</param>
internal sealed record PuzzleAnswer(int X, int DurationMs, int Moves);

/// <summary>The proof that a puzzle was solved, to send with the signature.</summary>
/// <param name="Ticket">The secret name of the solved puzzle.</param>
internal sealed record PuzzleTicketDto(string Ticket);

/// <summary>
/// The puzzles given and the solved ones (spec §14.5), kept in memory for a few minutes: a puzzle answers once, right or wrong, and
/// a solved one pays for one signature. A restart forgets them; the page then asks for a new one.
/// </summary>
/// <param name="time">The clock.</param>
/// <param name="capacity">The most puzzles and tickets kept at once: past it, nobody gets a new one until some expire.</param>
internal sealed class PetitionPuzzles(TimeProvider time, int capacity = PetitionPuzzles.DefaultCapacity)
{
    /// <summary>The usual capacity (spec §14.5).</summary>
    internal const int DefaultCapacity = 4000;

    private readonly Dictionary<string, Entry> _entries = [];
    private readonly object _gate = new();

    /// <summary>Draws a new puzzle.</summary>
    /// <returns>The puzzle, or <c>null</c> when too many are waiting.</returns>
    public PuzzleDto? Issue()
    {
        var now = time.GetUtcNow();
        var target = RandomNumberGenerator.GetInt32(PetitionPuzzle.MinTarget, PetitionPuzzle.MaxTarget + 1);
        var top = RandomNumberGenerator.GetInt32(8, PetitionPuzzle.Height - PetitionPuzzle.Body - 8);
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', '-').Replace('/', '_');
        lock (_gate)
        {
            Purge(now);
            if (_entries.Count >= capacity)
            {
                return null;
            }

            _entries[id] = new Entry(target, now + PetitionPuzzle.Lifetime, Solved: false);
        }

        var (background, piece) = PetitionPuzzleImages.Draw(target, top);
        return new PuzzleDto(
            id,
            Convert.ToBase64String(background),
            Convert.ToBase64String(piece),
            PetitionPuzzle.Width,
            PetitionPuzzle.Height,
            PetitionPuzzle.PieceWidth);
    }

    /// <summary>Takes the answer to a puzzle. The puzzle is used up whatever the answer: a robot cannot try positions.</summary>
    /// <param name="id">The secret name of the puzzle.</param>
    /// <param name="answer">Where the piece was left, and how.</param>
    /// <returns>Whether the piece fits and was moved like a hand; the puzzle is then a ticket.</returns>
    public bool Answer(string? id, PuzzleAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (string.IsNullOrEmpty(id))
        {
            return false;
        }

        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(id, out var entry) || entry.Solved || entry.Expires <= now)
            {
                _entries.Remove(id);
                return false;
            }

            if (!PetitionPuzzle.Fits(entry.Target, answer.X) || !PetitionPuzzle.LooksHuman(answer.DurationMs, answer.Moves))
            {
                _entries.Remove(id);
                return false;
            }

            _entries[id] = entry with { Solved = true, Expires = now + PetitionPuzzle.Lifetime };
            return true;
        }
    }

    /// <summary>Spends a ticket: a solved puzzle is worth one signature.</summary>
    /// <param name="ticket">The secret name of the solved puzzle.</param>
    /// <returns>Whether the ticket was good.</returns>
    public bool Spend(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return false;
        }

        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(ticket, out var entry) || !entry.Solved || entry.Expires <= now)
            {
                return false;
            }

            _entries.Remove(ticket);
            return true;
        }
    }

    /// <summary>Where the hole of a puzzle is: for the tests, which cannot see the picture.</summary>
    /// <param name="id">The secret name of the puzzle.</param>
    /// <returns>The left of the hole, or <c>null</c> when the puzzle is unknown.</returns>
    internal int? TargetOf(string id)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(id, out var entry) ? entry.Target : null;
        }
    }

    private void Purge(DateTimeOffset now)
    {
        foreach (var id in _entries.Where(e => e.Value.Expires <= now).Select(e => e.Key).ToList())
        {
            _entries.Remove(id);
        }
    }

    private readonly record struct Entry(int Target, DateTimeOffset Expires, bool Solved);
}
