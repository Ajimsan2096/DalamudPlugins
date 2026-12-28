using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;

namespace SkinStudio
{
    /// <summary>Stand in for the parts of the plugin that need the game.</summary>
    internal sealed class Configuration
    {
        public bool GameNormalGreenDown = true, LivePreview = true;
        public Core.TextureSize TextureSize = Core.TextureSize.Sharp;
        public int PreviewDivisor = 1;
    }

    internal static class Plugin
    {
        public static readonly GameThread Framework = new();
        public static readonly GameData Data = new();

        /// <summary>The game's own files, by path.</summary>
        internal sealed class GameData
        {
            public sealed record GameFile(byte[] Data);

            public readonly Dictionary<string, byte[]> Files = new(StringComparer.OrdinalIgnoreCase);

            public GameFile? GetFile(string path) => Files.TryGetValue(path, out var data) ? new GameFile(data) : null;
        }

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
        public Dictionary<string, byte[]> Textures = new(), Materials = new();

        public Dictionary<string, string> Write(IReadOnlyDictionary<string, RgbaImage> textures, IReadOnlyDictionary<string, byte[]> materials, int divisor, FaceFiles? face,
                                                IReadOnlySet<string>? facePaints = null, IReadOnlyDictionary<string, System.Numerics.Vector3>? lights = null)
        {
            Textures = textures.ToDictionary(t => t.Key, t => (byte[])t.Value.Pixels.Clone());
            Materials = new(materials);
            return new();
        }

        public void Show(Guid target, Dictionary<string, string> files) => Shown++;

        public void Stop() { }

        public void LetGo() { }

        public void Clean(Dictionary<string, string>? keep) { }
    }
}
