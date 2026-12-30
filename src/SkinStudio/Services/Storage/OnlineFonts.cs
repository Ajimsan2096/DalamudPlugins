using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Security;
using Newtonsoft.Json.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>A family of the font library.</summary>
internal sealed record FontFamilyInfo
{
    public FontSource Source { get; init; }
    public string Id { get; init; } = string.Empty;
    public string Family { get; init; } = string.Empty;
    /// <summary>display, handwriting, serif, sans-serif, monospace… Empty when the font doesn't say.</summary>
    public string Category { get; init; } = string.Empty;
    public IReadOnlyList<string> Scripts { get; init; } = Array.Empty<string>();
    public IReadOnlyList<int> Weights { get; init; } = Array.Empty<int>();
    public bool HasItalic { get; init; }
    public string License { get; init; } = string.Empty;
}

/// <summary>
/// Fontsource: thousands of free fonts, each downloaded the first time it is used and kept. A family comes in several files with
/// some characters each, so writing a word doesn't bring all of Chinese.
/// </summary>
internal sealed partial class OnlineFonts : IDisposable
{
    private const string Api = "https://api.fontsource.org/v1/fonts";
    private const string Files = "https://cdn.jsdelivr.net/fontsource/fonts/";
    private const int MaxList = 16 * 1024 * 1024, MaxFont = 40 * 1024 * 1024;
    private static readonly TimeSpan ListAge = TimeSpan.FromDays(7);

    private readonly string folder;
    private readonly HttpClient http;
    private readonly SemaphoreSlim slots = new(10);
    private readonly Dictionary<string, Task<byte[]>> running = new();
    private readonly Dictionary<string, Detail> details = new();

    /// <summary>Waiting between tries. Tests don't.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(0.6);

    public Func<bool> Allowed { get; init; } = () => true;

    public OnlineFonts(string folder, HttpMessageHandler? handler = null)
    {
        this.folder = folder;
        http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All, EnableMultipleHttp2Connections = true })
        {
            Timeout = TimeSpan.FromSeconds(60),
            // Many small files at once over the same connection.
            DefaultRequestVersion = HttpVersion.Version20,
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SkinStudio-DalamudPlugin");
    }

    public void Dispose() => http.Dispose();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,80}$")]
    private static partial Regex Name();

    [GeneratedRegex(@"@([0-9]{1,4}(?:\.[0-9]{1,6}){0,3})/")]
    private static partial Regex VersionInUrl();

    public static bool IsId(string id) => Name().IsMatch(id);

    /// <summary>What each file of a family has.</summary>
    public sealed record Detail(string Id, string Version, bool Serif, IReadOnlyList<int> Weights, bool HasItalic, bool OnlyItalic, IReadOnlyList<Chunk> Chunks)
    {
        /// <summary>Where its Latin letters are, or whatever it was made for.</summary>
        public Chunk Main => Chunks.FirstOrDefault(c => c.Name == "latin") ?? Chunks.FirstOrDefault(c => !char.IsAsciiDigit(c.Name[0])) ?? Chunks[0];

        public IEnumerable<Chunk> With(int c) => Chunks.Where(k => FontFallbacks.Within(k.Ranges, c)).OrderBy(k => k.Name switch { "latin" => 0, "latin-ext" => 1, _ => 2 });
    }

    public sealed record Chunk(string Name, (int From, int To)[] Ranges);

    // ---------------------------------------------------------------- the list

    private string ListPath => Path.Combine(folder, "list.json");

    /// <summary>The list as it was last downloaded, or null.</summary>
    public IReadOnlyList<FontFamilyInfo>? SavedList(out bool old)
    {
        old = true;
        try
        {
            var file = new FileInfo(ListPath);
            if (!file.Exists || file.Length > MaxList)
                return null;
            old = DateTime.UtcNow - file.LastWriteTimeUtc > ListAge;
            return ReadList(File.ReadAllBytes(ListPath));
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: the saved list of fonts can't be read");
            return null;
        }
    }

    public async Task<IReadOnlyList<FontFamilyInfo>> List(CancellationToken ct = default)
    {
        IReadOnlyList<FontFamilyInfo>? read = null;
        var data = await Download(Api, MaxList, d => (read = ReadList(d)).Count > 0, ct).ConfigureAwait(false);
        Keep(ListPath, data);
        return read!;
    }

    private static IReadOnlyList<FontFamilyInfo> ReadList(byte[] data)
    {
        var made = new List<FontFamilyInfo>();
        foreach (var f in JArray.Parse(System.Text.Encoding.UTF8.GetString(data)).OfType<JObject>())
        {
            var id = (string?)f["id"] ?? string.Empty;
            var category = (string?)f["category"] ?? string.Empty;
            if (!IsId(id) || category == "icons" || id == "adobe-blank")
                continue;
            made.Add(new FontFamilyInfo
            {
                Source = FontSource.Online,
                Id = id,
                Family = Short((string?)f["family"], id),
                Category = category,
                Scripts = Words(f["subsets"]).Where(s => s != "extra").ToArray(),
                Weights = Weights(f),
                HasItalic = Words(f["styles"]).Contains("italic"),
                License = Short((string?)f["license"], string.Empty),
            });
        }
        return made;
    }

    private static string Short(string? s, string otherwise) => string.IsNullOrWhiteSpace(s) ? otherwise : s.Length > 100 ? s[..100] : s;

    private static IEnumerable<string> Words(JToken? t) => (t as JArray)?.Where(x => x.Type == JTokenType.String).Select(x => (string)x!) ?? Enumerable.Empty<string>();

    private static int[] Weights(JObject f) => (f["weights"] as JArray)?.Where(x => x.Type == JTokenType.Integer).Select(x => (int)x).Where(x => x is > 0 and <= 1000).Order().ToArray() is { Length: > 0 } w ? w : new[] { 400 };

    // ---------------------------------------------------------------- a family

    public async Task<Detail> Family(string id, CancellationToken ct = default)
    {
        if (!IsId(id))
            throw new InvalidDataException("not the name of a font");
        lock (details)
            if (details.TryGetValue(id, out var known))
                return known;
        var path = Path.Combine(folder, id, "family.json");
        Detail? detail = null;
        if (File.Exists(path))
            try
            {
                detail = ReadFamily(id, await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                DiagLog.Debug(ex, $"Body Studio: {id} will be downloaded again");
            }
        if (detail == null)
            Keep(path, await Download($"{Api}/{id}", MaxList, d => (detail = ReadFamily(id, d)) != null, ct).ConfigureAwait(false));
        lock (details)
            details[id] = detail!;
        return detail!;
    }

    private static Detail ReadFamily(string id, byte[] data)
    {
        var f = JObject.Parse(System.Text.Encoding.UTF8.GetString(data));
        var variants = f["variants"] as JObject ?? throw new InvalidDataException("the font has no files");
        var version = VersionInUrl().Match(variants.ToString()).Groups[1].Value;
        // The newest ones come without the list of their files, that are in their last version.
        var listed = version.Length > 0;
        if (!listed && (string?)f["npmVersion"] is { } last && VersionInUrl().Match($"@{last}/") is { Success: true } same)
            version = same.Groups[1].Value;
        if (version.Length == 0)
            throw new InvalidDataException("the font has no version");
        var names = variants.Properties().SelectMany(w => (w.Value as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                            .SelectMany(s => (s.Value as JObject)?.Properties() ?? Enumerable.Empty<JProperty>()).Select(c => c.Name).Where(IsId).ToHashSet();
        if (!listed)
            names.UnionWith(Words(f["subsets"]).Where(IsId));
        var chunks = new List<Chunk>();
        foreach (var r in (f["unicodeRange"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
            if (r.Name.Trim('[', ']') is var name && names.Contains(name) && r.Value.Type == JTokenType.String)
                chunks.Add(new Chunk(name, FontFallbacks.Ranges((string)r.Value!)));
        // Some say which files they have, but not what is in them.
        var preferred = (string?)f["defSubset"] ?? string.Empty;
        if (chunks.Count == 0)
            chunks.AddRange(names.Order().OrderByDescending(n => n == preferred).Select(n => new Chunk(n, Array.Empty<(int, int)>())));
        if (chunks.Count == 0)
            throw new InvalidDataException("the font has no files");
        var styles = Words(f["styles"]).ToArray();
        return new Detail(id, version, (string?)f["category"] == "serif", Weights(f), styles.Contains("italic"), styles.Length > 0 && !styles.Contains("normal"), chunks);
    }

    /// <summary>One file of a family.</summary>
    public async Task<byte[]> Font(Detail family, Chunk chunk, int weight, bool italic, CancellationToken ct = default)
    {
        var name = $"{chunk.Name}-{weight}-{(italic ? "italic" : "normal")}.ttf";
        var path = Path.Combine(folder, family.Id, family.Version, name);
        if (File.Exists(path) && await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false) is var saved && FontFile.IsFont(saved))
            return saved;
        Task<byte[]> task;
        lock (running)
            if (!running.TryGetValue(path, out task!))
                // Several wait for the same one, so none of them can stop it.
                running[path] = task = Task.Run(async () =>
                {
                    try
                    {
                        var url = $"{Files}{family.Id}@{family.Version}/{name}";
                        byte[] data;
                        try
                        {
                            data = await Download(url, MaxFont, d => FontFile.IsFont(d), CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (FileNotFoundException)
                        {
                            // Some are only there compressed.
                            data = FontFile.Unpacked(await Download(url[..^4] + ".woff2", MaxFont, d => FontFile.IsFont(d), CancellationToken.None).ConfigureAwait(false));
                        }
                        Keep(path, data);
                        return data;
                    }
                    finally
                    {
                        lock (running)
                            running.Remove(path);
                    }
                }, CancellationToken.None);
        return await task.WaitAsync(ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- files

    private static void Keep(string path, byte[] data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllBytes(path, data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagLog.Warning(ex, "Body Studio: a downloaded font could not be kept");
        }
    }

    /// <summary>The server now and then answers with a page of its own instead of the file, and the next time gives it.</summary>
    public async Task<byte[]> Download(string url, int most, Func<byte[], bool> good, CancellationToken ct = default)
    {
        if (!Allowed())
            throw new FontsNotAllowedException();
        await slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var tries = 1; ; tries++)
            {
                try
                {
                    using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.NotFound)
                        throw new FileNotFoundException("the server doesn't have " + url);
                    response.EnsureSuccessStatusCode();
                    await using var from = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    using var to = new MemoryStream();
                    var buffer = new byte[1 << 16];
                    int n;
                    while ((n = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        if (to.Length + n > most)
                            throw new InvalidDataException("the file is too big");
                        to.Write(buffer, 0, n);
                    }
                    var data = to.ToArray();
                    return good(data) ? data : throw new InvalidDataException("the server answered with something else");
                }
                catch (Exception ex) when (tries < 5 && !ct.IsCancellationRequested && ex is not (FileNotFoundException or ObjectDisposedException))
                {
                    DiagLog.Debug(ex, $"Body Studio: {url} failed {tries} time(s)");
                    await Task.Delay(Pause * tries, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            slots.Release();
        }
    }

    public long Size() => !Directory.Exists(folder) ? 0 : new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    /// <summary>Deletes the downloaded fonts. Those that are used come back.</summary>
    public void Clear()
    {
        lock (details)
            details.Clear();
        if (Directory.Exists(folder))
            foreach (var d in Directory.EnumerateDirectories(folder))
                if (File.Exists(Path.Combine(d, "family.json")))
                    Directory.Delete(d, true);
    }
}

internal sealed class FontsNotAllowedException : Exception
{
    public FontsNotAllowedException() : base("downloading fonts is off")
    {
    }
}
