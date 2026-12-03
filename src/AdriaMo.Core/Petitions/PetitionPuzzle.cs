namespace AdriaMo.Core.Petitions;

/// <summary>
/// The puzzle that stands before the "Je signe" button (spec §14.5): a piece to slide into its hole. What counts as solved, and as
/// a hand that moved, is decided here; the pictures are drawn by the back end.
/// </summary>
public static class PetitionPuzzle
{
    /// <summary>The width of the picture, in pixels.</summary>
    public const int Width = 300;

    /// <summary>The height of the picture, in pixels.</summary>
    public const int Height = 150;

    /// <summary>The side of the square body of the piece, in pixels.</summary>
    public const int Body = 44;

    /// <summary>The width of the piece with its tab, in pixels.</summary>
    public const int PieceWidth = 56;

    /// <summary>How far, in pixels, the piece may be from its hole and still fit.</summary>
    public const int Tolerance = 6;

    /// <summary>The quickest a hand slides the piece, in milliseconds; a script is faster.</summary>
    public const int MinDurationMs = 350;

    /// <summary>The longest between the first touch and the release, in milliseconds.</summary>
    public const int MaxDurationMs = 120_000;

    /// <summary>The fewest positions a hand goes through on the way: a script jumps.</summary>
    public const int MinMoves = 3;

    /// <summary>How long a puzzle, and a solved one, stay valid.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>The leftmost place a hole can be: far enough from where the piece starts.</summary>
    public static int MinTarget => Width / 3;

    /// <summary>The rightmost place a hole can be: the piece must fit in the picture.</summary>
    public static int MaxTarget => Width - PieceWidth - 8;

    /// <summary>Whether the piece, left at a position, fits its hole.</summary>
    /// <param name="target">Where the hole is.</param>
    /// <param name="position">Where the piece was left.</param>
    /// <returns>Whether it fits.</returns>
    public static bool Fits(int target, int position) => Math.Abs(target - position) <= Tolerance;

    /// <summary>Whether the way the piece was moved looks like a hand: neither instant nor a jump.</summary>
    /// <param name="durationMs">From the first touch to the release.</param>
    /// <param name="moves">How many positions the piece went through.</param>
    /// <returns>Whether it does.</returns>
    public static bool LooksHuman(int durationMs, int moves) =>
        durationMs is >= MinDurationMs and <= MaxDurationMs && moves >= MinMoves;
}
