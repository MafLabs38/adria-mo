using System.Security.Cryptography;
using AdriaMo.Core.Petitions;
using SkiaSharp;

namespace AdriaMo.Api.Petitions;

/// <summary>
/// Draws the puzzle before the signature button (spec §14.5): a picture made of colours and shapes, with a hole, and the piece
/// that fits it. Nothing here is a photo of the building: the pictures are invented for each puzzle.
/// </summary>
internal static class PetitionPuzzleImages
{
    private const int TabRadius = 10;

    /// <summary>Draws a picture with a hole at the given place, and the piece that fills it.</summary>
    /// <param name="target">The left of the hole, in pixels.</param>
    /// <param name="top">The top of the hole, in pixels.</param>
    /// <returns>The picture and the piece, as PNG files.</returns>
    public static (byte[] Background, byte[] Piece) Draw(int target, int top)
    {
        using var background = DrawBackground();
        using var piece = new SKBitmap(PetitionPuzzle.PieceWidth, PetitionPuzzle.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        piece.Erase(SKColors.Transparent);

        for (var y = 0; y < PetitionPuzzle.Body; y++)
        {
            for (var x = 0; x < PetitionPuzzle.PieceWidth; x++)
            {
                if (!Inside(x, y))
                {
                    continue;
                }

                var source = background.GetPixel(target + x, top + y);
                piece.SetPixel(x, top + y, Edge(x, y) ? new SKColor(255, 255, 255) : source);
                background.SetPixel(target + x, top + y, Edge(x, y) ? new SKColor(255, 255, 255, 255) : Shadow(source));
            }
        }

        return (Encode(background), Encode(piece));
    }

    private static SKBitmap DrawBackground()
    {
        var bitmap = new SKBitmap(PetitionPuzzle.Width, PetitionPuzzle.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using (var sky = new SKPaint())
        {
            sky.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(PetitionPuzzle.Width, PetitionPuzzle.Height),
                [RandomColor(90, 200), RandomColor(90, 200)],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, PetitionPuzzle.Width, PetitionPuzzle.Height, sky);
        }

        using var paint = new SKPaint { IsAntialias = true };
        for (var i = 0; i < 14; i++)
        {
            paint.Color = RandomColor(40, 240).WithAlpha((byte)Next(90, 200));
            var x = Next(-20, PetitionPuzzle.Width);
            var y = Next(-20, PetitionPuzzle.Height);
            var size = Next(16, 70);
            switch (Next(0, 3))
            {
                case 0:
                    canvas.DrawCircle(x, y, size / 2f, paint);
                    break;
                case 1:
                    canvas.DrawRect(x, y, size, size * 0.6f, paint);
                    break;
                default:
                    canvas.DrawOval(x, y, size / 2f, size / 3f, paint);
                    break;
            }
        }

        return bitmap;
    }

    private static SKColor RandomColor(int min, int max) =>
        new((byte)Next(min, max), (byte)Next(min, max), (byte)Next(min, max));

    /// <summary>The hole: the picture underneath, darkened, with a little grain.</summary>
    private static SKColor Shadow(SKColor source)
    {
        var grain = Next(-8, 9);
        byte Dim(byte value) => (byte)Math.Clamp((value * 0.45) + grain, 0, 255);
        return new SKColor(Dim(source.Red), Dim(source.Green), Dim(source.Blue));
    }

    /// <summary>Whether a point of the piece's box is part of the piece: a square and a round tab on its right.</summary>
    private static bool Inside(int x, int y)
    {
        if (x < PetitionPuzzle.Body)
        {
            return y < PetitionPuzzle.Body;
        }

        var dx = x - PetitionPuzzle.Body;
        var dy = y - (PetitionPuzzle.Body / 2);
        return (dx * dx) + (dy * dy) <= TabRadius * TabRadius;
    }

    private static bool Edge(int x, int y) =>
        !Inside(x - 1, y) || !Inside(x + 1, y) || !Inside(x, y - 1) || !Inside(x, y + 1) || x == 0 || y == 0;

    private static int Next(int min, int max) => RandomNumberGenerator.GetInt32(min, max);

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
