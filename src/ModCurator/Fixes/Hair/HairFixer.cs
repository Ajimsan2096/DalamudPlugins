using DalamudPlugins.Shared.Security;
using DalamudPlugins.Shared.Textures;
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

    public static List<HairPair> Pairs(string modDirectory, ModEntry m) => HairPairs.Find(modDirectory, m);

    private const uint FormatBc7 = 0x6432;

    /// <summary>
    /// Whether Mod Curator's BC7 reader gave the same pixels as Penumbra's on the first BC7 texture of this session
    /// (null: not compared yet). BC7 is the most complex format; if they ever disagree, Penumbra reads BC7 from then on.
    /// </summary>
    private bool? bc7Agrees;

    /// <summary>Reads a texture with Mod Curator's own reader; only formats it doesn't know go through Penumbra.</summary>
    private async Task<RgbaImage> Decode(string tex)
    {
        RgbaImage own;
        try
        {
            if (bc7Agrees == false && HairMath.TexInfo(tex).Format == FormatBc7)
                return await DecodeWithPenumbra(tex);
            own = TexReader.Read(await File.ReadAllBytesAsync(tex));
        }
        catch (NotSupportedException)
        {
            return await DecodeWithPenumbra(tex);
        }
        if (bc7Agrees == null && HairMath.TexInfo(tex).Format == FormatBc7)
        {
            try
            {
                var theirs = await DecodeWithPenumbra(tex);
                var diff = HairMath.MeanDifference(own, theirs);
                bc7Agrees = diff <= 3;
                if (bc7Agrees == false)
                {
                    Plugin.Log.Warning($"Mod Curator's BC7 reader differs from Penumbra's on {Path.GetFileName(tex)} (mean difference {diff:0.0}); using Penumbra for BC7.");
                    return theirs;
                }
            }
            catch (Exception ex)
            {
                // Penumbra could not read it either: keep Mod Curator's result and compare on the next BC7 texture.
                Plugin.Log.Debug(ex, "BC7 comparison with Penumbra failed");
            }
        }
        return own;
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
            AtomicFile.WriteAllBytes(target, await File.ReadAllBytesAsync(tmp));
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
                        Plugin.Log.Warning(ex, $"Mod Curator could not check {Path.GetFileName(todo[i])}");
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

    /// <summary>Tries again the textures that could not be checked (after an update of the reader or of the mod).</summary>
    public void RetryFailed(Report report)
    {
        if (Checking || Fixing)
            return;
        HairChecks.ClearFailed();
        CheckPending(report);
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
                        ? TF("Hair converted: {0} textures in {1} mods. The originals are saved (Tools → Hair backups).",
                             "Pelo convertido: {0} texturas en {1} mods. Los originales están guardados (Herramientas → Copias del pelo).", done, mods.Count)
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
                // The list comes from the settings file: it may only copy from a backup folder into that mod's folder.
                if (!IsBackup(b.Folder))
                    throw new IOException("the backup folder is not one of Mod Curator's");
                var copies = b.Files.Select(local => (From: SafePath.Resolve(b.Folder, local), To: HairPairs.Full(modDir, b.Dir, local))).ToList();
                if (copies.Any(c => c.From == null || c.To == null))
                    throw new IOException("the backup names a file outside the mod's folder");
                foreach (var (from, to) in copies)
                    File.Copy(from!, to!, true);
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

    /// <summary>True for a folder inside Mod Curator's own backup folder: nothing else is ever read back or deleted.</summary>
    private bool IsBackup(string folder) => SafePath.IsInside(backupRoot, folder);

    /// <summary>Deletes a backup without restoring it (when the fix is fine).</summary>
    public void Forget(HairBackup b)
    {
        try
        {
            if (IsBackup(b.Folder) && Directory.Exists(b.Folder))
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
