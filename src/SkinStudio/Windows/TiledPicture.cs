using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;

namespace SkinStudio.Windows;

/// <summary>A big texture kept on the graphics card in pieces, so that a brush stroke only uploads the pieces it touches.</summary>
internal sealed class TiledPicture : IDisposable
{
    private const int Side = 256, RetryAfter = 1000;

    /// <summary>Writes the given part of the picture as opaque or see-through RGBA.</summary>
    public delegate void Fill(Span<byte> rgba, int x0, int y0, int width, int height);

    private sealed record Look(string Texture, object? Style, int Width, int Height, Seen[] Sources);

    private readonly string name;
    private IDalamudTextureWrap?[] pieces = Array.Empty<IDalamudTextureWrap?>();
    private Look? shown;
    private Task<List<(int At, IDalamudTextureWrap Wrap)>>? task;
    private Look? asked;
    private bool disposed;
    /// <summary>When it may be tried again after a failure: every frame would only make things worse for a graphics card without memory.</summary>
    private long retryAt;

    public TiledPicture(string name) => this.name = name;

    private static int Count(int size) => (size + Side - 1) / Side;

    public void Update(string texture, object? style, int width, int height, IReadOnlyList<RgbaImage> sources, Fill fill)
    {
        if (task is { IsCompleted: true } done)
            Adopt(done);
        if (shown is { } old && (old.Texture != texture || old.Width != width || old.Height != height))
            Clear();
        if (task != null || disposed || Environment.TickCount64 < retryAt)
            return;
        var now = new Look(texture, style, width, height, sources.Select(s => Seen.Now(s.Pixels)).ToArray());
        var tiles = Changed(now, sources);
        if (!tiles.Any)
        {
            shown = now;
            return;
        }
        asked = now;
        task = Task.Run(() => Make(tiles, width, height, fill));
    }

    private TileSet Changed(Look now, IReadOnlyList<RgbaImage> sources)
    {
        var all = new TileSet(now.Width, now.Height, true);
        if (shown is not { } old || !Equals(old.Style, now.Style) || old.Sources.Length != now.Sources.Length)
            return all;
        var tiles = new TileSet(now.Width, now.Height);
        for (var i = 0; i < sources.Count; i++)
        {
            if (now.Sources[i].Same(old.Sources[i]))
                continue;
            if (now.Sources[i].Since(old.Sources[i], sources[i].Width, sources[i].Height) is not { } changed)
                return all;
            tiles.Add(changed.Scaled(now.Width, now.Height, 1));
        }
        return tiles;
    }

    private async Task<List<(int, IDalamudTextureWrap)>> Make(TileSet tiles, int width, int height, Fill fill)
    {
        var uploads = new List<(int At, Task<IDalamudTextureWrap> Wrap)>();
        var columns = Count(width);
        for (var i = 0; i < columns * Count(height); i++)
        {
            var (x0, y0, x1, y1) = Box(i, width, height);
            if (!tiles.TouchesWrapped(x0, y0, x1 - 1, y1 - 1))
                continue;
            uploads.Add((i, Piece(x0, y0, x1 - x0, y1 - y0, fill)));
        }
        try
        {
            await Task.WhenAll(uploads.Select(u => u.Wrap)).ConfigureAwait(false);
        }
        catch
        {
            foreach (var u in uploads.Where(u => u.Wrap.IsCompletedSuccessfully))
                u.Wrap.Result.Dispose();
            throw;
        }
        return uploads.Select(u => (u.At, u.Wrap.Result)).ToList();
    }

    private async Task<IDalamudTextureWrap> Piece(int x0, int y0, int w, int h, Fill fill)
    {
        var bytes = w * h * 4;
        var rgba = ArrayPool<byte>.Shared.Rent(bytes);
        try
        {
            fill(rgba.AsSpan(0, bytes), x0, y0, w, h);
            return await LazyPicture.Upload(w, h, rgba.AsMemory(0, bytes), name).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rgba);
        }
    }

    /// <summary>The part a piece holds: its square and one pixel more on each side, so that no seam shows when it is stretched.</summary>
    private static (int X0, int Y0, int X1, int Y1) Box(int i, int width, int height)
    {
        int c = i % Count(width), r = i / Count(width);
        return (Math.Max(0, c * Side - 1), Math.Max(0, r * Side - 1), Math.Min(width, (c + 1) * Side + 1), Math.Min(height, (r + 1) * Side + 1));
    }

    private void Adopt(Task<List<(int At, IDalamudTextureWrap Wrap)>> done)
    {
        task = null;
        if (!done.IsCompletedSuccessfully)
        {
            retryAt = Environment.TickCount64 + RetryAfter;
            DiagLog.Debug(done.Exception!, $"Body Studio: could not draw {name}");
            return;
        }
        var look = asked!;
        if (shown is { } old && (old.Texture != look.Texture || old.Width != look.Width || old.Height != look.Height))
            Clear();
        var count = Count(look.Width) * Count(look.Height);
        if (pieces.Length != count)
            pieces = new IDalamudTextureWrap?[count];
        foreach (var (at, wrap) in done.Result)
        {
            pieces[at]?.Dispose();
            pieces[at] = wrap;
        }
        shown = look;
    }

    public void Draw(ImDrawListPtr dl, Vector2 from, Vector2 to, uint colour = 0xFFFFFFFF)
    {
        if (shown is not { } look)
            return;
        var size = new Vector2(look.Width, look.Height);
        Vector2 clipMin = dl.GetClipRectMin(), clipMax = dl.GetClipRectMax();
        for (var i = 0; i < pieces.Length; i++)
        {
            if (pieces[i] is not { } wrap)
                continue;
            int c = i % Count(look.Width), r = i / Count(look.Width);
            var p0 = new Vector2(c * Side, r * Side);
            var p1 = Vector2.Min(size, new Vector2((c + 1) * Side, (r + 1) * Side));
            Vector2 a = from + (to - from) * (p0 / size), b = from + (to - from) * (p1 / size);
            if (b.X < clipMin.X || b.Y < clipMin.Y || a.X > clipMax.X || a.Y > clipMax.Y)
                continue;
            var (x0, y0, x1, y1) = Box(i, look.Width, look.Height);
            Vector2 start = new(x0, y0), held = new(x1 - x0, y1 - y0);
            dl.AddImage(wrap.Handle, a, b, (p0 - start) / held, (p1 - start) / held, colour);
        }
    }

    private void Clear()
    {
        foreach (var p in pieces)
            p?.Dispose();
        pieces = Array.Empty<IDalamudTextureWrap?>();
        shown = null;
    }

    public void Dispose()
    {
        disposed = true;
        Clear();
        task?.ContinueWith(t => t.Result.ForEach(p => p.Wrap.Dispose()), TaskContinuationOptions.OnlyOnRanToCompletion);
        task = null;
    }
}
