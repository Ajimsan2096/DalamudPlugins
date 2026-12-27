// Draws the name of every font of the online library in it, for the list of fonts of Body Studio.
//
//   dotnet run -c Release --project scripts/FontSamples -- <folder to keep the fonts in> assets/SkinStudio/fonts/samples.bin
//
// It downloads all of them the first time (about 300 MB). Then write the hash it prints in FontSamples.Hash
// (src/SkinStudio/Services/Storage/FontSamples.cs). Fonts that come out later are drawn by the plugin itself.
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;

var library = new OnlineFonts(args[0]);
var store = new FontStore(Path.Combine(args[0], "none"), library, Array.Empty<string>());
var fonts = library.SavedList(out _) ?? await library.List();
var most = args.Length > 2 ? int.Parse(args[2]) : int.MaxValue;
var made = new ConcurrentBag<(string, RgbaImage)>();
var failed = new ConcurrentBag<string>();
await Parallel.ForEachAsync(fonts.Take(most), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (f, ct) =>
{
    try
    {
        var choice = new FontChoice { Id = f.Id, Family = f.Family, Weight = f.Weights.OrderBy(w => Math.Abs(w - 400)).First() };
        var ready = await store.Open(new TextStyle { Text = f.Family, Font = choice, Align = TextAlign.Left }, ct);
        if (TextDrawing.Draw(ready.Style, ready.Fonts, FontSamples.MaxWidth, true, ct, FontSamples.PerEm)?.Image is { Height: <= FontSamples.MaxHeight } image)
            made.Add((f.Id, image));
        else
            failed.Add(f.Id + " (empty)");
    }
    catch (Exception ex)
    {
        failed.Add($"{f.Id} ({ex.GetBaseException().Message})");
    }
});
var file = FontSamples.Write(made);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
File.WriteAllBytes(args[1], file);
Console.WriteLine($"{made.Count} of {fonts.Count} fonts, {file.Length / 1024} KB, SHA-256 {Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant()}");
foreach (var f in failed.Order())
    Console.WriteLine("  without a sample: " + f);

namespace SkinStudio.Services
{
    internal static class DiagLog
    {
        public static void Debug(Exception ex, string message) { }
        public static void Warning(Exception ex, string message) => Console.Error.WriteLine($"{message}: {ex.Message}");
    }
}
