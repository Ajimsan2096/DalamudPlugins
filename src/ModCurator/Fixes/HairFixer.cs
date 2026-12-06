using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Ipc;
using static ModCurator.Text;

namespace ModCurator.Fixes;

/// <summary>
/// Checks and fixes pre-Dawntrail hair. Checking only reads (Penumbra decodes each mask into a temporary file and the
/// alpha channel is measured). Fixing writes new textures into the mod folder after saving the originals, then has
/// Penumbra reload the mod; every fix can be undone from the backups.
/// </summary>
public sealed class HairFixer
{
    private readonly Plugin plugin;
    private readonly string tempDir;
    private readonly string backupRoot;
    private readonly HashSet<string> queued = new(StringComparer.OrdinalIgnoreCase);

    public bool Checking { get; private set; }
    public bool Fixing { get; private set; }
    public (int Done, int Total) Progress { get; private set; }

    /// <summary>A fix or a restore finished: message and whether it went wrong.</summary>
    public event Action<string, bool>? Finished;

    public HairFixer(Plugin plugin)
    {
        this.plugin = plugin;
        var dir = Plugin.PluginInterface.ConfigDirectory.FullName;
        tempDir = Path.Combine(dir, "temp");
        backupRoot = Path.Combine(dir, "hair-backups");
        // v2: results now come from Mod Curator's own texture reader; the old file (Penumbra's converter) is ignored.
        HairChecks.Load(Path.Combine(dir, "hair-checks-v2.json"));
        try
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not clear the temp folder");
        }
    }

    private static string Full(string modDirectory, string dir, string local) => HairPairs.Full(modDirectory, dir, local);

    public static List<HairPair> Pairs(string modDirectory, ModEntry m) => HairPairs.Find(modDirectory, m);

    /// <summary>Reads a texture with Mod Curator's own reader; only formats it doesn't know go through Penumbra.</summary>
    private async Task<RgbaImage> Decode(string tex)
    {
        try
        {
            return TexReader.Read(await File.ReadAllBytesAsync(tex));
        }
        catch (NotSupportedException)
        {
            return await DecodeWithPenumbra(tex);
        }
    }

    private async Task<RgbaImage> DecodeWithPenumbra(string tex)
    {
        Directory.CreateDirectory(tempDir);
        var tmp = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".dds");
        try
        {
            var task = await Plugin.Framework.RunOnFrameworkThread<Task>(() => plugin.Penumbra.ConvertTextureFile(tex, tmp, PenumbraIpc.TexRgbaDds, false));
            await task;
            return HairMath.ReadDds(await File.ReadAllBytesAsync(tmp));
        }
        finally
        {
            try { File.Delete(tmp); } catch (Exception) { /* temp file */ }
        }
    }

    private async Task Encode(RgbaImage img, string original, string target)
    {
        var (format, mips, _, _) = HairMath.TexInfo(original);
        Directory.CreateDirectory(tempDir);
        var tmp = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".tex");
        try
        {
            var task = await Plugin.Framework.RunOnFrameworkThread<Task>(() =>
                plugin.Penumbra.ConvertTextureData(img.Pixels, img.Width, tmp, HairMath.OutputType(format), mips > 1));
            await task;
            if (!File.Exists(tmp) || new FileInfo(tmp).Length < 80)
                throw new IOException("Penumbra did not write the texture");
            File.Copy(tmp, target, true);
        }
        finally
        {
            try { File.Delete(tmp); } catch (Exception) { /* temp file */ }
        }
    }

    /// <summary>Looks at the masks of every pre-Dawntrail hair mod that was not checked yet (in the background).</summary>
    public void CheckPending(Report report)
    {
        if (Checking || Fixing || report.Snapshot.Penumbra is not { } p || p.ModDirectory.Length == 0)
            return;
        var todo = p.Mods.Where(m => m.Files.LegacyHair).SelectMany(m => Pairs(p.ModDirectory, m))
            .Where(x => x.Lit == null && queued.Add(x.MaskFull)).Select(x => x.MaskFull)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (todo.Count == 0)
            return;
        Checking = true;
        Progress = (0, todo.Count);
        Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < todo.Count; i++)
                {
                    try
                    {
                        HairChecks.Set(todo[i], HairMath.LitShare(await Decode(todo[i])));
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.Warning(ex, $"Mod Curator could not check {todo[i]}");
                        HairChecks.SetError(todo[i], $"{ex.GetType().Name}: {ex.Message}");
                    }
                    Progress = (i + 1, todo.Count);
                }
                HairChecks.Save();
            }
            finally
            {
                Checking = false;
                queued.Clear();
                plugin.Scanner.Request(100);
            }
        });
    }

    /// <summary>Converts the given masks (and their normal maps) to Dawntrail, saving the originals first.</summary>
    public bool Fix(IReadOnlyList<HairPair> pairs, int shine)
    {
        if (Fixing || Checking || pairs.Count == 0)
            return false;
        Fixing = true;
        Progress = (0, pairs.Count);
        Task.Run(async () =>
        {
            var done = 0;
            string? error = null;
            var backups = new List<HairBackup>();
            var mods = new List<ModEntry>();
            try
            {
                foreach (var mod in pairs.GroupBy(x => x.Mod))
                {
                    var stamp = DateTime.Now;
                    var folder = Path.Combine(backupRoot, $"{stamp:yyyyMMdd-HHmmss}-{Safe(mod.Key.Dir)}");
                    var backup = new HairBackup { Time = stamp, Dir = mod.Key.Dir, Name = mod.Key.Name, Folder = folder };
                    var saved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    void Save(string local, string full)
                    {
                        if (!saved.Add(local))
                            return;
                        var dest = Path.Combine(folder, local.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.Copy(full, dest, true);
                        backup.Files.Add(local);
                    }
                    try
                    {
                        foreach (var pair in mod)
                        {
                            var mask = await Decode(pair.MaskFull);
                            var normal = pair.NormalFull != null ? await Decode(pair.NormalFull) : null;
                            HairMath.Convert(mask, normal, shine);
                            Save(pair.MaskLocal, pair.MaskFull);
                            if (pair.NormalLocal != null)
                                Save(pair.NormalLocal, pair.NormalFull!);
                            await Encode(mask, pair.MaskFull, pair.MaskFull);
                            if (normal != null)
                                await Encode(normal, pair.NormalFull!, pair.NormalFull!);
                            HairChecks.Set(pair.MaskFull, HairMath.LitShare(mask));
                            Progress = (++done, pairs.Count);
                        }
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.Warning(ex, $"Mod Curator: hair fix of {mod.Key.Name} failed");
                        error ??= $"{mod.Key.Name}: {ex.Message}";
                    }
                    if (backup.Files.Count > 0)
                    {
                        backups.Add(backup);
                        mods.Add(mod.Key);
                    }
                }
                HairChecks.Save();
            }
            finally
            {
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    plugin.Configuration.HairBackups.AddRange(backups);
                    plugin.SaveConfig();
                    foreach (var m in mods)
                        TryReload(m.Dir, m.Name);
                    if (mods.Count > 0)
                        plugin.Penumbra.RedrawAll();
                    Fixing = false;
                    plugin.Scanner.Request(300);
                    Finished?.Invoke(error == null
                        ? TF("Hair converted: {0} textures in {1} mods. The originals are saved (Settings → Hair backups).",
                             "Pelo convertido: {0} texturas en {1} mods. Los originales están guardados (Ajustes → Copias del pelo).", done, mods.Count)
                        : TF("{0} textures converted. Error: {1}", "{0} texturas convertidas. Error: {1}", done, error), error != null);
                });
            }
        });
        return true;
    }

    /// <summary>Puts the original textures of one fix back and forgets the backup.</summary>
    public bool Restore(HairBackup b)
    {
        if (Fixing)
            return false;
        Fixing = true;
        Task.Run(async () =>
        {
            string? error = null;
            try
            {
                var modDir = await Plugin.Framework.RunOnFrameworkThread(() => plugin.Penumbra.ModDirectory());
                foreach (var local in b.Files)
                {
                    var src = Path.Combine(b.Folder, local.Replace('/', Path.DirectorySeparatorChar));
                    File.Copy(src, Full(modDir, b.Dir, local), true);
                }
                Directory.Delete(b.Folder, true);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Mod Curator: restoring hair textures failed");
                error = ex.Message;
            }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (error == null)
                {
                    plugin.Configuration.HairBackups.Remove(b);
                    plugin.SaveConfig();
                }
                TryReload(b.Dir, b.Name);
                plugin.Penumbra.RedrawAll();
                Fixing = false;
                plugin.Scanner.Request(300);
                Finished?.Invoke(error == null
                    ? TF("Original textures of {0} restored.", "Texturas originales de {0} restauradas.", b.Name)
                    : TF("Could not restore {0}: {1}", "No se pudo restaurar {0}: {1}", b.Name, error), error != null);
            });
        });
        return true;
    }

    /// <summary>Deletes a backup without restoring it (when the fix is fine).</summary>
    public void Forget(HairBackup b)
    {
        try
        {
            if (Directory.Exists(b.Folder))
                Directory.Delete(b.Folder, true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not delete a hair backup");
        }
        plugin.Configuration.HairBackups.Remove(b);
        plugin.SaveConfig();
    }

    private void TryReload(string dir, string name)
    {
        try { plugin.Penumbra.ReloadMod(dir, name); }
        catch (Exception ex) { Plugin.Log.Debug(ex, "Penumbra.ReloadMod failed"); }
    }

    private static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
