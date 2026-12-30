using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;

namespace SkinStudio.Tests;

internal static class TextTests
{
    private const string Latin = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,-!";
    private const string Hebrew = "אבגדהוזחטיכלמנסעפצקרשת";

    private static readonly Lazy<TextFonts> Fonts = new(() => new TextFonts(new TextFace(TestFont.Make("Box", Latin)), new[] { new TextFace(TestFont.Make("Box Hebrew", Hebrew + "漢字")) }));

    private static TextStyle Say(string text) => new() { Text = text, Align = TextAlign.Left };

    private static TextShape Lay(TextStyle style) => TextLayout.Build(style, Fonts.Value);

    private static float Wide(TextStyle style) => Lay(style) is var s ? s.InkMax.X - s.InkMin.X : 0;

    private static float Tall(TextStyle style) => Lay(style) is var s ? s.InkMax.Y - s.InkMin.Y : 0;

    /// <summary>In the game the program's folder is another one: the file must be looked for in the plugin's, and only when a text needs it.</summary>
    private static void RunLoading()
    {
        var apart = new System.Runtime.Loader.AssemblyLoadContext("another program", true);
        var here = apart.LoadFromAssemblyPath(typeof(TextTests).Assembly.Location);
        var elsewhere = Path.Combine(Path.GetTempPath(), "bodystudio-" + Guid.NewGuid().ToString("N"));
        here.GetType(typeof(HarfBuzzFile).FullName!)!.GetProperty(nameof(HarfBuzzFile.Folder))!.SetValue(null, elsewhere);
        string? said = null;
        try
        {
            here.GetType(typeof(HarfBuzz).FullName!)!.GetMethod(nameof(HarfBuzz.hb_buffer_create))!.Invoke(null, null);
        }
        catch (Exception ex)
        {
            said = ex.ToString();
        }
        Assert.Check(said?.Contains(elsewhere, StringComparison.Ordinal) == true, "HarfBuzz is looked for in the folder of the plugin, and not before a text needs it");
        apart.Unload();
    }

    public static void RunLayout()
    {
        RunLoading();
        Assert.Check(Lay(Say("abc")).Outlines.Count == 3, "each letter is drawn once");
        Assert.Check(Assert.Near(Wide(Say("abc")), 1.7f, 0.01f), $"three letters are as wide as the font says ({Wide(Say("abc")):0.000})");
        Assert.Check(Lay(Say("  \n ")).Empty, "only spaces draw nothing");
        Assert.Check(Lay(Say("a\nb")).Lines.Count == 2, "Enter starts another line");
        Assert.Check(Assert.Near(Wide(Say("abc") with { Tracking = 10 }), 1.9f, 0.01f), "spacing goes between letters, not after the last one");
        Assert.Check(Assert.Near(Wide(Say("a b") with { WordSpace = 50 }), 2.2f, 0.01f), "word spacing goes in the spaces");
        Assert.Check(Assert.Near(Wide(Say("abc") with { WidthScale = 2 }), 3.4f, 0.02f), "wider letters are wider");
        Assert.Check(Tall(Say("a\nb") with { Leading = 2 }) > Tall(Say("a\nb") with { Leading = 1 }) + 0.9f, "line spacing");
        Assert.Check(Lay(Say("aaa bbb ccc ddd") with { WrapAt = 5 }).Lines.Count == 2, "long lines are broken at a space");
        Assert.Check(Lay(Say("漢字漢字漢字漢字") with { WrapAt = 2 }).Lines.Count >= 2, "Chinese breaks between any two characters");
        Assert.Check(Wide(Say("漢漢漢") with { Flow = TextFlow.VerticalUpright }) < 1.1f && Tall(Say("漢漢漢") with { Flow = TextFlow.VerticalUpright }) > 2, "a column goes down");

        Assert.Check(TextLayout.WithCase("hola MUNDO", TextCase.Title) == "Hola Mundo" && TextLayout.WithCase("Straße", TextCase.Upper).StartsWith("STRA", StringComparison.Ordinal), "capitals");

        static string Read(string line, bool right)
        {
            var chars = line.Select(c => c.ToString()).ToList();
            return string.Concat(TextOrder.Visual(TextOrder.Levels(chars, right)).Select(i => chars[i]));
        }
        Assert.Check(Read("אבג", true) == "גבא", "Hebrew goes from right to left");
        Assert.Check(Read("אב 123 גד", true) == "דג 123 בא", "numbers inside it don't");
        Assert.Check(Read("ab אבג cd", false) == "ab גבא cd", "a word of it inside a Latin line turns alone");
        Assert.Check(TextOrder.StartsRight("  שלום abc") && !TextOrder.StartsRight("abc שלום"), "the first letter says where a line starts");

        var flat = Lay(Say("abcdef"));
        foreach (var warp in Enum.GetValues<TextWarp>())
            foreach (var bend in new[] { -1f, 0f, 1f })
            {
                var shape = Lay(Say("abcdef") with { Warp = warp, WarpBend = bend, WarpAcross = 0.5f, RigidLetters = warp == TextWarp.Circle });
                if (shape.Outlines.Any(o => o.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y))) || shape.Outlines.Count < flat.Outlines.Count)
                    Assert.Check(false, $"the shape {warp} at {bend} breaks the letters");
            }
        Assert.Check(true, "all the shapes give letters at their extremes");
    }

    private static TextPicture? Draw(TextStyle style, int side = 256, bool height = false) => TextDrawing.Draw(style, Fonts.Value, side, height);

    private static (int R, int G, int B, int A) At(TextPicture p, float x, float y)
    {
        var i = ((int)(y * (p.Image.Height - 1)) * p.Image.Width + (int)(x * (p.Image.Width - 1))) * 4;
        return (p.Image.Pixels[i], p.Image.Pixels[i + 1], p.Image.Pixels[i + 2], p.Image.Pixels[i + 3]);
    }

    public static void RunDrawing()
    {
        Assert.Check(Draw(Say(" ")) == null, "nothing to draw without letters");
        var red = Say("a") with { Look = new TextLook { Fill = new TextFill { Colour = new Vector3(1, 0, 0) } } };
        var one = Draw(red)!;
        Assert.Check(At(one, 0.5f, 0.5f) == (255, 0, 0, 255), "a letter in its colour");
        Assert.Check(At(one, 0, 0).A == 0, "and clear round it");
        Assert.Check(Math.Max(one.Image.Width, one.Image.Height) <= 256 && Assert.Near(one.Image.Width / (float)one.Image.Height, one.Size.X / one.Size.Y, 0.05f), "in the size asked for, with the shape of the text");
        var big = Draw(red, 1024)!;
        Assert.Check(Vector2.Distance(big.Size, one.Size) < 0.05f * one.Size.Length(), "the same size in letters, drawn large or small");

        var gradient = Draw(red with { Look = new TextLook { Fill = new TextFill { Kind = FillKind.Linear, Colour = new Vector3(1, 0, 0), End = new Vector3(0, 0, 1) } } })!;
        var (top, bottom) = (At(gradient, 0.5f, 0.1f), At(gradient, 0.5f, 0.8f));
        Assert.Check(top.R > top.B + 100 && bottom.B > bottom.R + 100, $"a gradient from the top down ({top}, {bottom})");

        var hollow = Draw(red with { Look = new TextLook { Fill = new TextFill { Kind = FillKind.None }, Stroke = new TextStroke { On = true, Colour = new Vector3(0, 1, 0), Size = 5 } } })!;
        Assert.Check(At(hollow, 0.5f, 0.5f).A == 0 && Enumerable.Range(0, 40).Any(i => At(hollow, i / 40f, 0.5f) is { G: 255, A: 255 }), "only an outline");
        Assert.Check(hollow.Size.X > one.Size.X, "the picture grows for the outline");

        foreach (var (name, look) in new (string, TextLook)[]
                 {
                     ("shadow", new() { Shadow = new() { On = true } }), ("inner shadow", new() { InnerShadow = new() { On = true, Colour = Vector3.UnitY } }), ("glow", new() { Glow = new() { On = true } }),
                     ("inner glow", new() { InnerGlow = new() { On = true } }), ("bevel", new() { Bevel = new() { On = true } }), ("wear", new() { Wear = new() { On = true } }),
                     ("second outline", new() { Stroke2 = new() { On = true, Colour = Vector3.UnitX } }),
                 })
            Assert.Check(!Draw(Say("ab") with { Look = look })!.Image.Pixels.AsSpan().SequenceEqual(Draw(Say("ab"))!.Image.Pixels), $"the {name} is seen");
        var worn = Say("ab") with { Look = new TextLook { Wear = new TextWear { On = true } } };
        Assert.Check(Draw(worn)!.Image.Pixels.AsSpan().SequenceEqual(Draw(worn)!.Image.Pixels), "the same text is drawn the same every time");

        var high = Draw(red with { Look = red.Look with { Shadow = new() { On = true }, Glow = new() { On = true } } }, 256, true)!;
        Assert.Check(At(high, 0.5f, 0.5f) == (255, 255, 255, 255) && Vector2.Distance(high.Size, one.Size) < 0.1f, "as relief: white letters, with no shadow round them");
        Assert.Check(Draw(Say(new string('a', 500)), 128) != null && Draw(Say(string.Join('\n', Enumerable.Repeat("a", 300))), 128) != null, "very long texts are still drawn");
        foreach (var preset in TextPresets.All)
            if (Draw(Say("ab") with { Look = preset.Value }, 96) is not { } p || p.Image.Pixels.Where((_, i) => i % 4 == 3).Max() < 100)
                Assert.Check(false, $"the style {preset.Key} can't be seen");
        Assert.Check(TextPresets.All.Count == Enum.GetValues<TextPreset>().Length, "every ready-made style is there");
        // A text written as a scar: black letters, recoloured by the layer, whose darkness gives the relief, up or down.
        var letters = Draw(Say("ab"), 128)!.Image;
        static float Lean(RgbaImage n) => Enumerable.Range(0, n.Width * n.Height).Average(i => MathF.Abs(n.Pixels[i * 4] - 128) + MathF.Abs(n.Pixels[i * 4 + 1] - 128));
        var up = NormalMath.FromInk(letters, null, 0.15f, ReliefSource.Detail, false);
        var down = NormalMath.FromInk(letters, null, 0.15f, ReliefSource.Detail, true);
        Assert.Check(Lean(up) > 1f && !up.Pixels.AsSpan().SequenceEqual(down.Pixels), "a scar text has relief, raised or sunk");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var stopped = false;
        try
        {
            TextDrawing.Draw(Say("abc"), Fonts.Value, 2048, false, stop.Token);
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }
        Assert.Check(stopped, "a drawing no longer wanted stops");
    }

    public static void RunStyles()
    {
        var bad = JsonConvert.DeserializeObject<TextStyle>("""
            {"Text":null,"Font":null,"Tracking":1e30,"WidthScale":"NaN","Warp":99,"Detail":-3,"Look":{"Fill":null,"Stroke":{"On":true,"Size":-5,"Colour":{"X":9,"Y":-1,"Z":0}},"Shadow":{"Size":100000}}}
            """)!.Repaired();
        Assert.Check(bad.Text.Length == 0 && bad.Font != null && bad.Tracking == 300 && bad.WidthScale == 1 && bad.Warp == TextWarp.None && bad.Detail == TextDetail.Normal, "a damaged text is put right");
        Assert.Check(bad.Look.Fill != null && bad.Look.Stroke.Size == 0 && bad.Look.Stroke.Colour == new Vector3(1, 0, 0) && bad.Look.Shadow.Size == 80, "and its look");
        var longest = new TextStyle { Text = new string('a', TextStyle.MaxLength - 1) + "😀" }.Repaired().Text;
        Assert.Check(longest.Length == TextStyle.MaxLength - 1, "a text too long isn't cut through a character");
        Assert.Check(new TextStyle().Repaired() == new TextStyle() && TextPresets.All.Values.All(l => l.Repaired() == l), "what is right stays as it is");

        var full = new TextStyle { Text = "Olá 漢字 😀\nשלום", Font = new FontChoice { Source = FontSource.Mine, Id = "x", Family = "X", Weight = 700, Italic = true }, Warp = TextWarp.Flag, Look = TextPresets.All[TextPreset.Gold] };
        Assert.Check(JsonConvert.DeserializeObject<TextStyle>(JsonConvert.SerializeObject(full)) == full, "a text comes back from a project the same");

        var rare = "a😀𓂀𝔄é漢";
        Assert.Check(TextBox.ToField(rare).All(c => !char.IsSurrogate(c)) && TextBox.FromField(TextBox.ToField(rare)) == rare, "emojis go through the text field");
        Assert.Check(TextBox.ToField(rare).Length == 6, "each as one character");

        foreach (var set in Enum.GetValues<SymbolSet>())
        {
            var all = TextSymbols.Of(set);
            if (all.Count < 12 || all.Any(string.IsNullOrWhiteSpace) || all.Distinct().Count() != all.Count)
                Assert.Check(false, $"the symbols of {set}: {all.Count}, {all.Count - all.Distinct().Count()} repeated ({string.Concat(all.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key))})");
        }
        var without = Enum.GetValues<SymbolSet>().SelectMany(s => TextSymbols.Of(s)).SelectMany(s => s.EnumerateRunes()).Where(r => !TextFace.Shapeless(r.Value))
                          .Where(r => !FontFallbacks.For(r.Value, new HashSet<int> { r.Value }, HanStyle.Auto, false).Any()).Distinct().ToList();
        Assert.Check(without.Count == 0, $"some font has each of the symbols offered ({string.Join(' ', without.Take(400).Select(r => $"{r.Value:X}"))})");
    }

    /// <summary>The online library, as far as these tests need it.</summary>
    private sealed class Library : HttpMessageHandler
    {
        public bool Down;
        public int Asked, Broken;
        public readonly List<string> Urls = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Urls)
                Urls.Add(request.RequestUri!.ToString());
            Interlocked.Increment(ref Asked);
            if (Down)
                throw new HttpRequestException("no connection");
            var url = request.RequestUri!.ToString();
            byte[]? data = null;
            if (url.EndsWith("/fonts", StringComparison.Ordinal))
                data = """
                    [{"id":"boxy","family":"Boxy","subsets":["latin"],"weights":[400,700],"styles":["normal"],"category":"display","license":"OFL-1.1"},
                     {"id":"../evil","family":"Evil","subsets":["latin"],"weights":[400],"styles":["normal"],"category":"display"},
                     {"id":"signs","family":"Signs","subsets":["latin"],"weights":[400],"styles":["normal"],"category":"icons"}]
                    """u8.ToArray();
            else if (url.EndsWith("/fonts/boxy", StringComparison.Ordinal))
                data = """
                    {"id":"boxy","family":"Boxy","defSubset":"latin","category":"display","weights":[400,700],"styles":["normal"],"unicodeRange":{"latin":"U+0000-00FF","latin-ext":"U+0100-02BA"},
                     "variants":{"400":{"normal":{"latin":{"url":{"ttf":"https://cdn.jsdelivr.net/fontsource/fonts/boxy@5.1.2/latin-400-normal.ttf"}},"latin-ext":{"url":{}}}}}}
                    """u8.ToArray();
            else if (url.Contains("boxy@5.1.2/latin-ext-", StringComparison.Ordinal))
                data = TestFont.Make("Boxy", "ĀāĂ");
            else if (url.Contains("boxy@5.1.2/latin-", StringComparison.Ordinal))
                data = Broken-- > 0 ? "<html>"u8.ToArray() : TestFont.Make("Boxy", Latin, url.Contains("700") ? 700 : 400);
            else if (url.EndsWith("/fonts/fresh", StringComparison.Ordinal))
                data = """
                    {"id":"fresh","family":"Fresh","defSubset":"latin","subsets":["latin"],"category":"display","weights":[400],"styles":["normal"],"npmVersion":"6.0.0","unicodeRange":{"latin":"U+0000-00FF"},"variants":{}}
                    """u8.ToArray();
            else if (url.Contains("fresh@6.0.0/latin-400-normal.woff2", StringComparison.Ordinal))
                data = Packed(TestFont.Make("Fresh", Latin));
            return Task.FromResult(data == null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    /// <summary>The same font as a .woff.</summary>
    private static byte[] Packed(byte[] font)
    {
        static uint U32(byte[] d, int o) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o));
        int count = font[4] << 8 | font[5], at = 44 + count * 20;
        using var body = new MemoryStream();
        var made = new byte[at];
        void Put(int o, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(made.AsSpan(o), v);
        "wOFF"u8.CopyTo(made);
        font.AsSpan(0, 4).CopyTo(made.AsSpan(4));
        made[13] = (byte)count;
        Put(16, (uint)font.Length);
        for (var i = 0; i < count; i++)
        {
            int from = 12 + i * 16, to = 44 + i * 20, length = (int)U32(font, from + 12);
            var table = font.AsSpan((int)U32(font, from + 8), length);
            using var zip = new MemoryStream();
            using (var z = new ZLibStream(zip, CompressionLevel.SmallestSize, true))
                z.Write(table);
            var data = zip.Length < length ? zip.ToArray() : table.ToArray();
            font.AsSpan(from, 4).CopyTo(made.AsSpan(to));
            Put(to + 4, (uint)(at + body.Length));
            Put(to + 8, (uint)data.Length);
            Put(to + 12, (uint)length);
            Put(to + 16, U32(font, from + 4));
            body.Write(data);
            while (body.Length % 4 != 0)
                body.WriteByte(0);
        }
        return made.Concat(body.ToArray()).ToArray();
    }

    private static string Folder() => Directory.CreateTempSubdirectory("bodystudio-text").FullName;

    private static readonly FontChoice Boxy = new() { Id = "boxy", Family = "Boxy" };

    private static FontStore Store(string folder, Library net, Func<bool>? allowed = null) =>
        new(folder, new OnlineFonts(Path.Combine(folder, "online"), net) { Pause = TimeSpan.FromMilliseconds(1), Allowed = allowed ?? (() => true) }, Array.Empty<string>());

    private static T Now<T>(Task<T> task) => task.GetAwaiter().GetResult();

    private static Exception? Fails(Func<Task> work)
    {
        try
        {
            work().GetAwaiter().GetResult();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    public static void RunFonts()
    {
        var file = TestFont.Make("My Font", Latin, 700, true);
        Assert.Check(FontFile.IsFont(file) && FontFile.Faces(new MemoryStream(file)) is [{ Family: "My Font", Weight: 700, Italic: true, Variable: false }], "a font says its name, weight and slant");
        Assert.Check(!FontFile.IsFont("<html>"u8.ToArray()) && !FontFile.IsFont(Array.Empty<byte>()), "a page isn't a font");
        for (var cut = 0; cut < file.Length; cut += 97)
            try
            {
                FontFile.Faces(new MemoryStream(file[..cut]));
                TextLayout.Build(Say("abc"), new TextFonts(new TextFace(file[..cut]), Array.Empty<TextFace>()));
            }
            catch (Exception ex) when (ex is not (NullReferenceException or IndexOutOfRangeException))
            {
            }
        Assert.Check(true, "one cut short is refused without harm");

        var folder = Folder();
        try
        {
            var net = new Library();
            using var store = Store(folder, net);
            var loose = Path.Combine(folder, "in");
            Directory.CreateDirectory(loose);
            File.WriteAllBytes(Path.Combine(loose, "a.ttf"), TestFont.Make("Alpha", Latin));
            File.WriteAllText(Path.Combine(loose, "fake.otf"), "not a font");
            using (var zip = ZipFile.Open(Path.Combine(loose, "pack.zip"), ZipArchiveMode.Create))
            {
                foreach (var (name, data) in new[] { ("Beta/beta.ttf", TestFont.Make("Beta", Latin)), ("Beta/beta-bold.ttf", TestFont.Make("Beta", Latin, 700)), ("readme.txt", new byte[5]), ("../../out.ttf", TestFont.Make("Outside", Latin)) })
                {
                    using var to = zip.CreateEntry(name).Open();
                    to.Write(data);
                }
            }
            var made = Now(store.Import(Directory.GetFiles(loose).Order().ToList()));
            Assert.Check(made.Families.Order().SequenceEqual(new[] { "Alpha", "Beta", "Outside" }) && made.Failed.SequenceEqual(new[] { "fake.otf" }), "fonts are imported loose and from a .zip, and what isn't one is told");
            Assert.Check(store.Mine.First(f => f.Family == "Beta").Weights.SequenceEqual(new[] { 400, 700 }), "the weights of a family go together");
            Assert.Check(Directory.GetFiles(folder, "*.ttf", SearchOption.AllDirectories).All(f => Path.GetFullPath(f).StartsWith(folder, StringComparison.Ordinal)) && !File.Exists(Path.Combine(folder, "..", "out.ttf")), "nothing is written out of the folder");
            var mine = new FontChoice { Source = FontSource.Mine, Id = "Alpha", Family = "Alpha" };
            Assert.Check(Now(store.Open(Say("abc") with { Font = mine })) is { Missing.Count: 0 } && net.Asked == 0, "a font of one's own needs no connection");
            store.Delete(store.Mine.First(f => f.Family == "Alpha"));
            Assert.Check(store.Mine.All(f => f.Family != "Alpha") && Fails(() => store.Open(Say("abc") with { Font = mine })) is NoFontException, "a deleted font is gone");

            store.Prepare();
            store.Retry().Wait();
            SpinWait.SpinUntil(() => !store.Samples.Coming, 20000);
            Assert.Check(store.Online.Count == 1 && store.Online[0] is { Id: "boxy", Family: "Boxy" }, "the online list, without what isn't letters or has a strange name");
            net.Broken = 2;
            var open = Now(store.Open(Say("abc Ā") with { Font = Boxy }));
            Assert.Check(open.Missing.Count == 0 && open.Fonts.Others.Count == 1, "an online font, with the file of its other letters");
            Assert.Check(net.Urls.Count(u => u.Contains("/latin-400")) == 3, "the server answers with a page now and then: it is asked again");
            Assert.Check(net.Urls.All(u => !u.Contains("abc", StringComparison.Ordinal)), "what is written is never sent");
            var asked = net.Asked;
            Assert.Check(Now(store.Open(Say("abc") with { Font = new FontChoice { Id = "fresh", Family = "Fresh" } })).Missing.Count == 0,
                         "a font whose files aren't listed yet, and is only there compressed");
            asked = net.Asked;
            net.Down = true;
            using (var again = Store(folder, net))
                Assert.Check(Now(again.Open(Say("abc") with { Font = Boxy })).Missing.Count == 0 && net.Asked == asked, "what was downloaded works without a connection");
            Assert.Check(store.Library.Size() > 0, "it says how much the downloads take");
            store.Library.Clear();
            using (var gone = Store(folder, net))
                Assert.Check(Fails(() => gone.Open(Say("abc") with { Font = Boxy })) is NoFontException { NotAllowed: false }, "and can clear them");
            using (var off = Store(folder, net, () => false))
            {
                asked = net.Asked;
                Assert.Check(Fails(() => off.Open(Say("abc") with { Font = Boxy })) is NoFontException { NotAllowed: true } && net.Asked == asked, "with downloads off nothing is asked for");
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // The same font in both formats, made for this: a triangle, curves with near and far points, and a letter made of the other two.
    private const string SmallWoff =
        "d09GRgABAAAAAAKQAAoAAAAAArAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAABPUy8yAAABaAAAACQAAABgQRdB32NtYXAAAAGYAAAANQAAADwAdgBcZ2x5ZgAAAdwAAABgAAAAYBLuC0ZoZWFkAAAA9AAAADYAAAA2MAlxW2hoZWEAAAEsAAAA" +
        "IAAAACQFZwF+aG10eAAAAYwAAAAMAAAADAIwAGRsb2NhAAAB0AAAAAwAAAAMACMAPG1heHAAAAFMAAAAHAAAACAADQAWbmFtZQAAAjwAAABIAAAAVOcYJZpwb3N0AAAChAAAAAwAAAAgAAMAAAABAAAAAQAAvsrOgV8PPPUAAwPoAAAAAOdX" +
        "FJYAAAAA51cUl//Y/+ICbAdsAAAAAwACAAAAAAAAeJxjYGRgYFb4b8HAwBTx/8b/N0w5DEARFMAIAI5hBeh4nGNgZGBgYGXgYGBi4GZgBpLIgImBEQADBQAkeJxjYGaKYJzAwMrAwkAYMCJz7IEASCkwOONUr8DAAACIzgJ4AlgAAAAAADL/" +
        "2AAyeJxjYGBgYmBgYAZiESDJCKZZGDSANBuQZgTKKjA4//8P5CswOP7////h/4NgVUAAAIw7CMwAAAAAAAAAAAAADAAjADAAAQAyAAACJgK8AAIAADMTEzL6+gK8/UQAAv/Y/+ICbAdsAAQABwAAIxIFEgMlNxMoZAG4eIz+6AoKA4TI/nD+" +
        "tuYFBp8A//8AMgAAAmIDygAmAAIAAAAPAAMBLAAUIAB4nC2IwQnAIBTF8lUUPZRO00HEBTyIF0EQxPWrpTk88gIYHoSDoL89KNx+GjF+F0v4XXFxp9VjqbPlQWLRiRQqk0ZmvLHLCLh4nGNgZsALAAB9AAQ=";

    private const string SmallWoff2 =
        "d09GMgABAAAAAAFYAAoAAAAAArQAAAEQAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAABmAAPApkbwE2AiRDDAMLDAAEIAVUByAb+wHILgfiMTdR0gqNFJSJebtPQCjX7vHrIoj2+83efhWkvoQnrRqqSvRSSJnaSRAK+U1eW4COaPwgr81RIRCJ" +
        "WOIvsPvG+cTOVl//tXhbCLsZLM7uBqdFFIDkGhBEMOBgg+qwAQdJYMO4yRtluYxJU4MK8MCFyolHVKAgsSAFFjSsoaUhFJWTOipH9fqnJgDQBD0k+ljGBAMAodSzmf2Hu96vfakvD5RlwVrr5OvVjPjlb/MtsKJgLGPLQqUD25TnfAWCl6fJ" +
        "acz9y/yDX5Ucac/VlbAdAlIBQVY1lMuBp4MAgMhyCaKpo+hLBQAUgYZ9AUIiQNGWUjS6QkuvUYxMTpvPy9T1JI2EwOKohDQ5DAA=";

    public static void RunCompressed()
    {
        var packed = Convert.FromBase64String(SmallWoff2);
        RgbaImage Drawn(byte[] font) => TextDrawing.Draw(Say("ABC CBA"), new TextFonts(new TextFace(font), Array.Empty<TextFace>()), 512, true, default, 64)!.Image;
        var (one, two) = (Drawn(Convert.FromBase64String(SmallWoff)), Drawn(packed));
        Assert.Check(one.Width == two.Width && one.Height == two.Height && one.Pixels.SequenceEqual(two.Pixels) && one.Pixels.Any(p => p > 0), "a .woff2 has the same letters as the .woff");
        Assert.Check(FontFile.IsFont(packed) && FontFile.Faces(new MemoryStream(FontFile.Unpacked(packed))) is [{ Family: "Two" }], "and says its name");
        var random = new Random(5);
        var strange = 0;
        for (var i = 0; i < 3000; i++)
        {
            var broken = i < packed.Length ? packed[..i] : (byte[])packed.Clone();
            for (var n = i < packed.Length ? 0 : 2; n > 0; n--)
                broken[random.Next(broken.Length)] = (byte)random.Next(256);
            try
            {
                FontFile.Unpacked(broken);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or OverflowException or KeyNotFoundException or ArgumentException)
            {
            }
            catch (Exception)
            {
                strange++;
            }
        }
        Assert.Check(strange == 0, "a broken .woff2 is refused without harm");
    }

    /// <summary>The names of the fonts, drawn beforehand.</summary>
    public static void RunSamples()
    {
        var picture = TextDrawing.Draw(Say("Boxy"), Fonts.Value, FontSamples.MaxWidth, true, default, FontSamples.PerEm)!.Image;
        var file = FontSamples.Write(new[] { ("boxy", picture), ("alpha", picture) });
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
        var folder = Folder();
        try
        {
            var path = Path.Combine(folder, "samples.bin");
            var asked = 0;
            FontSamples Open(byte[] server)
            {
                var made = new FontSamples(path, (_, _, good) =>
                {
                    asked++;
                    return good(server) ? Task.FromResult(server) : Task.FromException<byte[]>(new InvalidDataException());
                }, hash);
                made.Prepare();
                SpinWait.SpinUntil(() => !made.Coming, 20000);
                return made;
            }
            var other = (byte[])file.Clone();
            other[^1] ^= 1;
            Assert.Check(!Open(other).Has("boxy") && !File.Exists(path), "samples: another file is never taken for it");
            var samples = Open(file);
            var back = samples.Get("boxy")!;
            var worst = 0;
            for (var i = 3; i < picture.Pixels.Length; i += 4)
                worst = Math.Max(worst, Math.Abs(picture.Pixels[i] - back.Pixels[i]));
            Assert.Check(samples.Has("alpha") && !samples.Has("gamma") && samples.Get("gamma") == null && back.Width == picture.Width && back.Height == picture.Height && worst <= 9, $"samples: the names come out as they were drawn ({worst})");
            asked = 0;
            Assert.Check(Open(file).Has("boxy") && asked == 0, "samples: downloaded once");
            File.WriteAllBytes(path, file[..^10]);
            Assert.Check(Open(file).Has("boxy") && asked == 1, "samples: a damaged file is downloaded again");
            var refused = true;
            for (var cut = 0; cut < file.Length; cut += 7)
                try
                {
                    FontSamples.Read(file[..cut]);
                    refused = false;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                }
            Assert.Check(refused, "samples: one cut short is refused");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    public static void RunLayers()
    {
        var folder = Folder();
        try
        {
            var net = new Library();
            using var store = Store(folder, net);
            var now = new DateTime(2026, 1, 1);
            var drawn = new List<bool>();
            using var painter = new TextPainter(store, Path.Combine(folder, "texts"), (_, last) => drawn.Add(last), () => now);
            var layer = new Layer { Text = Say("abc") with { Font = Boxy, Detail = TextDetail.High }, Size = Vector2.Zero };
            var layers = new List<Layer> { layer };
            void Wait(Func<bool> until)
            {
                var end = DateTime.UtcNow.AddSeconds(20);
                while (!until() && DateTime.UtcNow < end)
                {
                    painter.Tick(layers);
                    Thread.Sleep(2);
                }
            }
            Assert.Check(painter.Waits(layer), "a new text waits for its picture");
            Wait(() => drawn.Count > 0);
            Assert.Check(drawn.SequenceEqual(new[] { false }) && layer.Image is { Width: <= 1024 } && layer.ImagePath.Length == 0, "first a small one, at once and without a file");
            for (var i = 0; i < 20; i++)
                painter.Tick(layers);
            Assert.Check(!painter.Of(layer).Busy, "the large one waits for the writing to stop");
            now = now.AddSeconds(1);
            Wait(() => !painter.Waits(layer));
            Assert.Check(drawn[^1] && layer.Image!.Width > 1024 && File.Exists(layer.ImagePath), "then the large one, in a file");
            var pictures = new Dictionary<string, DalamudPlugins.Shared.Textures.RgbaImage> { [layer.ImagePath] = layer.Image! };

            layer.Size = layer.TextSize * 0.1f;
            layer.WorldSize = layer.TextSize * 0.02f;
            var history = new UndoStack();
            var before = layer.TextSize;
            history.Push(layers);
            layer.Text = layer.Text with { Text = "abcdef" };
            now = now.AddSeconds(1);
            painter.Tick(layers);
            now = now.AddSeconds(1);
            Wait(() => !painter.Waits(layer));
            Assert.Check(layer.TextSize.X > before.X * 1.7f && Assert.Near(layer.Size.Y / layer.TextSize.Y, 0.1f) && Assert.Near(layer.Size.X / layer.TextSize.X, 0.1f) && Assert.Near(layer.WorldSize.X / layer.TextSize.X, 0.02f),
                         "a longer text grows, and its letters stay the same size");

            pictures[layer.ImagePath] = layer.Image!;
            var back = history.Undo(layers)!;
            Assert.Check(back[0].Text!.Text == "abc" && back[0].TextSize == before && Assert.Near(back[0].Size.X, before.X * 0.1f), "undoing brings back the text and its size");
            back[0].Image = pictures[back[0].ImagePath];
            layers = back;
            Assert.Check(!painter.Waits(back[0]), "with the picture it had");
            Assert.Check(history.CanRedo(layers), "and it can be redone");
            // The picture of a text that is drawn again is not a change of the user's.
            var same = back[0].Snapshot();
            (same.TextKey, same.TextSize, same.Size, same.WorldSize, same.ImagePath) = ("other", same.TextSize * 2, same.Size * 2, same.WorldSize * 2, "elsewhere.png");
            Assert.Check(UndoStack.Same(layers, new[] { same }), "a picture drawn again is no change");
            same.Size *= 1.1f;
            Assert.Check(!UndoStack.Same(layers, new[] { same }), "but letters of another size are");
            var redo = history.Redo(layers)!;
            Assert.Check(redo[0].Text!.Text == "abcdef", "and redoing brings back the other");

            layer = redo[0];
            layers = redo;
            layer.Image = pictures[layer.ImagePath];
            var mask = LayerMask.For(layer.Image.Width, layer.Image.Height);
            for (var y = 0; y < mask.Height; y++)
                for (var x = 0; x < mask.Width / 2; x++)
                    mask.Alpha[y * mask.Width + x] = 0;
            mask.Revision++;
            layer.Mask = mask;
            layer.Text = layer.Text! with { Text = "abcdefabcdef" };
            painter.Tick(layers);
            now = now.AddSeconds(1);
            Wait(() => !painter.Waits(layer));
            Assert.Check(layer.Mask is { } m && m.Sample(new Vector2(0.4f, 0.5f)) < 0.1f && m.Sample(new Vector2(0.6f, 0.5f)) > 0.9f && m.Sample(new Vector2(0.1f, 0.5f)) > 0.9f, "what was erased stays in its place on the skin");
            layer.Mask = null;

            layer.Kind = LayerKind.Normal;
            painter.Tick(layers);
            now = now.AddSeconds(1);
            Wait(() => !painter.Waits(layer));
            Assert.Check(Enumerable.Range(0, layer.Image!.Width * layer.Image.Height).Any(i => layer.Image.Pixels[i * 4] == 255 && layer.Image.Pixels[i * 4 + 3] == 255), "as relief it is drawn in white");
            layer.Kind = LayerKind.Color;

            var kept = layer.Image;
            layer.Text = layer.Text with { Font = new FontChoice { Source = FontSource.Mine, Id = "None", Family = "None" } };
            painter.Tick(layers);
            now = now.AddSeconds(1);
            Wait(() => painter.Of(layer).NoFont);
            Assert.Check(painter.Of(layer).NoFont && ReferenceEquals(layer.Image, kept) && !painter.Waits(layer), "without its font it stays as it was, and says so");
            File.WriteAllBytes(Path.Combine(folder, "none.ttf"), TestFont.Make("None", Latin));
            Now(store.Import(new[] { Path.Combine(folder, "none.ttf") }));
            Wait(() => !painter.Of(layer).NoFont && !painter.Waits(layer) && !painter.Of(layer).Busy);
            Assert.Check(!ReferenceEquals(layer.Image, kept), "once the font is there it is drawn");

            var fresh = new Layer { Text = Say("ab") with { Font = Boxy } };
            layers = new List<Layer> { layer, fresh };
            painter.Settle(f => Task.FromResult(Do(f)), () => layers).Wait();
            bool Do(Func<bool> f)
            {
                var more = f();
                painter.Tick(layers);
                return more;
            }
            Assert.Check(fresh.Image != null && File.Exists(fresh.ImagePath) && !painter.Waits(fresh), "saving waits for the text at its full size");
            fresh.Text = fresh.Text! with { Text = "" };
            var size = fresh.Size;
            painter.Tick(layers);
            now = now.AddSeconds(1);
            Wait(() => !painter.Waits(fresh));
            Assert.Check(fresh.Image!.Pixels.All(p => p == 0) && fresh.Size == size, "with all its text deleted it is clear, and keeps its size for the next");

            painter.RemoveOrphans(layers);
            Assert.Check(Directory.GetFiles(Path.Combine(folder, "texts")).Length == 2, "pictures no longer used are deleted");
            var shared = JsonConvert.DeserializeObject<Layer>(JsonConvert.SerializeObject(layer))!;
            Assert.Check(shared.Text == layer.Text && shared.TextKey == layer.TextKey && !painter.Waits(shared), "in a shared project it needs neither its font nor drawing");
            layer.FixText();
            Assert.Check(layer.Text == null && layer.Image != null && !painter.Waits(layer), "turned into a picture it is one like any other");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
