using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Theme;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class ThemeTests
{
    private static readonly Vector4[] Palette =
    {
        new(0.55f, 0.66f, 1f, 1f), new(0.45f, 0.90f, 0.55f, 1f), new(1f, 0.72f, 0.35f, 1f), new(1f, 0.47f, 0.47f, 1f), new(1f, 0.58f, 0.78f, 1f),
        new(0.40f, 0.85f, 0.85f, 1f), new(1f, 0.84f, 0.40f, 1f), new(0.72f, 0.58f, 1f, 1f),
    };

    public static void Run()
    {
        Check(Near(Contrast.Ratio(Vector4.One, new(0, 0, 0, 1)), 21, 0.01f) && Near(Contrast.Ratio(Vector4.One, Vector4.One), 1, 0.01f), "contrast: 21 for black on white, 1 for the same colour");
        var dark = new Vector4(0.06f, 0.06f, 0.06f, 1f);
        Check(Palette.All(c => Contrast.Readable(c, dark) == c), "on Dalamud's dark look every colour stays as it was");
        foreach (var (name, back) in new[] { ("white", Vector4.One), ("light grey", new Vector4(0.85f, 0.85f, 0.87f, 1f)), ("pink", new Vector4(1f, 0.78f, 0.84f, 1f)) })
        {
            Check(Palette.All(c => Contrast.Ratio(c, back) < 3f), $"on {name} they could hardly be read");
            Check(Palette.All(c => Contrast.Ratio(Contrast.Readable(c, back), back) >= Contrast.ForText - 0.01f), $"on {name} they now read well");
        }
        var green = Contrast.Readable(Palette[1] with { W = 0.5f }, Vector4.One);
        Check(green.Y > green.X && green.Y > green.Z && green.W == 0.5f, "green is still green, as see-through as it was");
        var steps = Enumerable.Range(0, 21).Select(i => new Vector4(i / 20f, i / 20f, i / 20f, 1f));
        Check(steps.All(b => Palette.All(c => Contrast.Ratio(Contrast.Readable(c, b, 4.5f), b) >= 4.49f)), "on every grey there is a colour that reads");
    }
}
