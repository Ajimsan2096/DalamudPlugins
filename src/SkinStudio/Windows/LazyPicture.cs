using System;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;

namespace SkinStudio.Windows;

/// <summary>A picture drawn and uploaded in the background; the last one stays until the next is ready.</summary>
internal sealed class LazyPicture : IDisposable
{
    private Task<IDalamudTextureWrap>? task;
    private object? key, asked;
    private bool disposed;

    public IDalamudTextureWrap? Wrap { get; private set; }

    public static async Task<IDalamudTextureWrap> Upload(int width, int height, ReadOnlyMemory<byte> rgba, string name)
    {
        using var time = Perf.Time(Job.Upload);
        Perf.Uploaded(width * 4L * height);
        return await Plugin.TextureProvider.CreateFromRawAsync(RawImageSpecification.Rgba32(width, height), rgba, name).ConfigureAwait(false);
    }

    public IDalamudTextureWrap? Show(object wanted, string name, Func<RgbaImage> draw)
    {
        if (task is { IsCompleted: true } done)
        {
            task = null;
            key = asked;
            if (done.IsCompletedSuccessfully)
            {
                Wrap?.Dispose();
                Wrap = done.Result;
            }
            else
                DiagLog.Debug(done.Exception!, $"Body Studio: could not draw {name}");
        }
        if (task == null && !disposed && !wanted.Equals(key))
        {
            asked = wanted;
            task = Task.Run(async () =>
            {
                var img = draw();
                return await Upload(img.Width, img.Height, img.Pixels, name).ConfigureAwait(false);
            });
        }
        return Wrap;
    }

    public void Dispose()
    {
        disposed = true;
        Wrap?.Dispose();
        Wrap = null;
        task?.ContinueWith(t => t.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
        task = null;
    }
}
