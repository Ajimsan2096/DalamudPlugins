using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class WetLibrary : IDisposable
{
    private const long MaxFile = 64L * 1024 * 1024;

    private readonly string folder;
    private readonly HttpClient http = new(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromMinutes(5) };
    private readonly Dictionary<string, Task<string>> downloads = new(StringComparer.OrdinalIgnoreCase);

    public float? Progress { get; private set; }

    public WetLibrary(string folder)
    {
        this.folder = folder;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SkinStudio-DalamudPlugin");
    }

    public void Dispose() => http.Dispose();

    public string PathOf(string file) => Path.Combine(folder, file);

    public bool Has(string file) => File.Exists(PathOf(file));

    public Task<string> Get(string file, CancellationToken ct = default)
    {
        if (!WetSkin.Hashes.ContainsKey(file))
            throw new ArgumentException("Not a wet skin pattern: " + file);
        lock (downloads)
        {
            if (downloads.TryGetValue(file, out var running) && !running.IsFaulted && !running.IsCanceled)
                return running;
            var task = Fetch(file, ct);
            downloads[file] = task;
            return task;
        }
    }

    private async Task<string> Fetch(string file, CancellationToken ct)
    {
        var path = PathOf(file);
        if (File.Exists(path))
            return path;
        Directory.CreateDirectory(folder);
        var temp = path + ".part";
        Progress = 0f;
        try
        {
            using (var response = await http.GetAsync(WetSkin.BaseUrl + file, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                await using var src = await response.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(temp);
                var buffer = new byte[1 << 16];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    if (read + n > MaxFile)
                        throw new InvalidDataException("the file is too big");
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    if (total > 0)
                        Progress = Math.Clamp(read / (float)total.Value, 0f, 1f);
                }
            }
            string hash;
            await using (var check = File.OpenRead(temp))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(check, ct)).ToLowerInvariant();
            if (hash != WetSkin.Hashes[file])
                throw new InvalidDataException(Text.TF("The download of {0} is damaged (it does not match). Try again.",
                                                       "La descarga de {0} está dañada (no coincide). Vuelve a intentarlo.", file));
            File.Move(temp, path, true);
            return path;
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
            Progress = null;
        }
    }
}
