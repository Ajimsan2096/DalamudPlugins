using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;

namespace SkinStudio
{
    /// <summary>Stand in for the parts of the plugin that need the game.</summary>
    internal sealed class Configuration
    {
        public bool GameNormalGreenDown = true, SharpTextures = true, LivePreview = true;
        public int PreviewDivisor = 1;
    }

    internal static class Plugin
    {
        public static readonly GameThread Framework = new();

        internal sealed class GameThread
        {
            public Task RunOnFrameworkThread(Action work)
            {
                work();
                return Task.CompletedTask;
            }
        }
    }
}

namespace SkinStudio.Services
{
    internal sealed class LivePreview
    {
        public int Shown;

        public Dictionary<string, string> Write(IReadOnlyDictionary<string, RgbaImage> textures, IReadOnlyDictionary<string, byte[]> materials, int divisor, FaceFiles? face) => new();

        public void Show(Guid target, Dictionary<string, string> files) => Shown++;

        public void Stop() { }

        public void Clean(Dictionary<string, string>? keep) { }
    }
}
