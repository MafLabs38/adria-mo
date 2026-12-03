using AdriaMo.Core.Petitions;

namespace AdriaMo.Core.Test;

/// <summary>The rules of the puzzle before the signature button (spec §14.5).</summary>
public sealed class PetitionPuzzleTests
{
    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(100, 94, true)]
    [InlineData(100, 106, true)]
    [InlineData(100, 93, false)]
    [InlineData(100, 107, false)]
    [InlineData(100, 0, false)]
    public void The_piece_fits_within_a_few_pixels(int target, int position, bool expected) =>
        PetitionPuzzle.Fits(target, position).Should().Be(expected);

    [Theory]
    [InlineData(1500, 12, true)]
    [InlineData(350, 3, true)]
    [InlineData(349, 12, false)]
    [InlineData(1500, 2, false)]
    [InlineData(120_000, 40, true)]
    [InlineData(120_001, 40, false)]
    public void A_hand_takes_a_moment_and_goes_through_positions(int durationMs, int moves, bool expected) =>
        PetitionPuzzle.LooksHuman(durationMs, moves).Should().Be(expected);

    [Fact]
    public void A_hole_is_never_where_the_piece_starts_nor_out_of_the_picture()
    {
        PetitionPuzzle.MinTarget.Should().BeGreaterThan(PetitionPuzzle.Tolerance);
        (PetitionPuzzle.MaxTarget + PetitionPuzzle.PieceWidth).Should().BeLessThan(PetitionPuzzle.Width);
        PetitionPuzzle.MinTarget.Should().BeLessThan(PetitionPuzzle.MaxTarget);
    }
}
