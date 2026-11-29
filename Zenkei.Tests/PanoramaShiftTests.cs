using SkiaSharp;
using Xunit;
using Zenkei.Controls;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Tests;

/// <summary>The 180° shift: the picture's halves swap and the scene's angles follow.</summary>
public class PanoramaShiftTests
{
    /// <summary>A PNG whose pixel at (x, y) has red = x, so any column that moved is visible.</summary>
    private static byte[] ColumnPng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
                bitmap.SetPixel(x, y, new SKColor((byte)x, (byte)y, 0));
        using var image = SKImage.FromBitmap(bitmap);
        using var data  = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Theory]
    [InlineData(8)]   // even: an exact half
    [InlineData(9)]   // odd: the shift rounds down
    public void ShiftHalfTurn_MovesEveryColumnByHalfTheWidth(int width)
    {
        var shifted = PanoramaShifter.ShiftHalfTurn(ColumnPng(width, 3));

        Assert.NotNull(shifted);
        using var result = SKBitmap.Decode(shifted);
        Assert.Equal(width, result.Width);
        Assert.Equal(3, result.Height);
        for (var x = 0; x < width; x++)
            Assert.Equal((x + width / 2) % width, result.GetPixel(x, 1).Red);
    }

    [Fact]
    public void ShiftHalfTurn_TwiceOnAnEvenWidth_GivesBackTheOriginalPixels()
    {
        var once  = PanoramaShifter.ShiftHalfTurn(ColumnPng(16, 4))!;
        var twice = PanoramaShifter.ShiftHalfTurn(once);

        Assert.NotNull(twice);
        using var result = SKBitmap.Decode(twice);
        for (var x = 0; x < 16; x++)
            Assert.Equal(x, result.GetPixel(x, 2).Red);
    }

    [Fact]
    public void ShiftHalfTurn_KeepsTheFormat_AndRefusesWhatItCannotRead()
    {
        using var data  = SKData.CreateCopy(PanoramaShifter.ShiftHalfTurn(ColumnPng(8, 2))!);
        using var codec = SKCodec.Create(data);
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);

        Assert.Null(PanoramaShifter.ShiftHalfTurn([1, 2, 3, 4]));
    }

    [Fact]
    public void HalfTurnAngles_TurnMarkersViewAndCompass_AndRestoreThemExactly()
    {
        var marker = new InfoMarker { Coords = new YawPitch(Math.PI / 2, 0.25) };
        var scene = new Scene
        {
            Initial     = new YawPitch(-Math.PI / 2, Math.PI / 2),
            NorthOffset = 170,
            MinYaw      = -90,
            MaxYaw      = 0,
        };
        scene.Markers.Add(marker);
        var angles = new PanoramaShifter.HalfTurnAngles(scene);

        angles.Apply();

        Assert.Equal(-Math.PI / 2, marker.Coords!.Value.Yaw, 9);   // 90° + 180° wraps to −90°
        Assert.Equal(0.25, marker.Coords.Value.Pitch);              // pitch is untouched
        Assert.Equal(Math.PI / 2, scene.Initial.Yaw, 9);
        Assert.Equal(-10, scene.NorthOffset!.Value, 9);             // 170° + 180° = 350° → −10°
        Assert.Equal(90, scene.MinYaw);
        Assert.Equal(180, scene.MaxYaw);

        angles.Restore();

        Assert.Equal(new YawPitch(Math.PI / 2, 0.25), marker.Coords);
        Assert.Equal(new YawPitch(-Math.PI / 2, Math.PI / 2), scene.Initial);
        Assert.Equal(170, scene.NorthOffset);
        Assert.Equal(-90, scene.MinYaw);
        Assert.Equal(0, scene.MaxYaw);
    }

    [Fact]
    public void HalfTurnAngles_DropALookLimit_ThatWouldCrossTheSeam()
    {
        // −90…90 turned by 180° is 90…−90: an arc across ±180°, which cannot be written.
        var scene  = new Scene { MinYaw = -90, MaxYaw = 90 };
        var angles = new PanoramaShifter.HalfTurnAngles(scene);

        Assert.True(angles.WouldDropLookLimits);
        angles.Apply();
        Assert.Null(scene.MinYaw);
        Assert.Null(scene.MaxYaw);

        angles.Restore();
        Assert.Equal(-90, scene.MinYaw);
        Assert.Equal(90, scene.MaxYaw);
    }
}
