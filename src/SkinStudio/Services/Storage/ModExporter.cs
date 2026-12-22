using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

/// <summary>
/// Saves the painted textures as a Penumbra mod: a folder in Penumbra's mod directory (meta.json, default_mod.json
/// and the textures, BC7 with mipmaps), loaded into Penumbra, enabled above your other mods in your collection, and
/// optionally packed as a .pmp to share. The layers are saved in the mod too (skinstudio/project.json and the
/// pictures), so the project can be opened again later.
/// </summary>
internal sealed class ModExporter
{
    public const string ProjectFolder = "skinstudio";

    private readonly Plugin plugin;

    public ModExporter(Plugin plugin) => this.plugin = plugin;

    public bool Saving { get; private set; }

    /// <summary>What saving is doing, or how the last save ended (shown for a while, longer for an error).</summary>
    public string? Status =>
        status != null && (Saving || DateTime.UtcNow - statusAt < (StatusIsError ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(12))) ? status : null;

    public bool StatusIsError { get; private set; }
    /// <summary>0–1 while saving (painting counts as the first step), for a progress bar.</summary>
    public float Progress { get; private set; }

    private string? status;
    private DateTime statusAt;

    private void SetStatus(string text, bool error = false, float progress = -1)
    {
        status = text;
        StatusIsError = error;
        statusAt = DateTime.UtcNow;
        if (progress >= 0)
            Progress = progress;
    }

    public async Task Save()
    {
        if (Saving)
            return;
        Saving = true;
        SetStatus(Text.T("Painting at full size…", "Pintando a tamaño completo…"), progress: 0.05f);
        try
        {
            var cfg = plugin.Configuration;
            var name = DisplayName(cfg.ModName);
            var results = await plugin.Workspace.PaintForSave();
            var materials = await Plugin.Framework.RunOnFrameworkThread(() => plugin.Workspace.MaterialsForSave());
            if (results.Count == 0 && materials.Count == 0)
                throw new InvalidOperationException(Text.T("There is nothing to save: add a layer first.", "No hay nada que guardar: añade una capa primero."));

            var finish = materials.Count > 0;
            // A painted face with its sides split needs its model, materials and every texture, painted or not.
            var split = plugin.Workspace.Scan?.FaceSplit;
            var face = split?.Complete(results.Select(r => r.Job.Texture.GamePath), materials.Keys);
            var textures = results.Select(r => (r.Job.Texture.GamePath, r.Image)).ToList();
            if (face != null)
            {
                textures.AddRange(face.Textures.Select(t => (t.Key, t.Value)));
                foreach (var (game, data) in face.Materials)
                    materials[game] = data;
            }

            var (modRoot, collection) = await Plugin.Framework.RunOnFrameworkThread(() =>
                (plugin.Penumbra.ModDirectory(), plugin.Workspace.Scan?.Collection ?? Guid.Empty));
            if (string.IsNullOrEmpty(modRoot) || !Directory.Exists(modRoot))
                throw new InvalidOperationException(Text.T("Penumbra's mod folder was not found.", "No se encontró la carpeta de mods de Penumbra."));

            var folderName = FolderName(modRoot, name, out var existing);
            DiagLog.Info($"Body Studio: saving '{name}' to '{folderName}' ({(existing ? "update" : "new")}): {results.Count} texture(s), {materials.Count} material(s)");
            var dir = Path.Combine(modRoot, folderName);
            Directory.CreateDirectory(dir);
            // Saving again over a Body Studio mod: the textures of the last save go first, so a skin no layer reaches
            // any more is not left behind (and not packed into the .pmp).
            if (existing)
                RemoveOldTextures(dir);

            // Textures: BC7 through Penumbra; an uncompressed texture if that fails.
            var files = new Dictionary<string, string>();
            var i = 0;
            foreach (var (gamePath, image) in textures)
            {
                i++;
                SetStatus(Text.TF("Compressing texture {0} of {1}…", "Comprimiendo textura {0} de {1}…", i, textures.Count),
                          progress: 0.15f + 0.65f * (i - 1) / textures.Count);
                var relative = gamePath.Replace('/', Path.DirectorySeparatorChar);
                var file = Path.Combine(dir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                try
                {
                    // Started on the framework thread (IPC), awaited here.
                    Task? conversion = null;
                    await Plugin.Framework.RunOnFrameworkThread(() =>
                    {
                        conversion = plugin.Penumbra.ConvertTextureData(image.Pixels, image.Width, file, PenumbraIpc.TexBc7Tex, true);
                    });
                    await conversion!;
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: BC7 conversion failed, saving uncompressed");
                    TexWriter.Write(file, image);
                }
                files[gamePath] = relative.Replace('/', '\\');
                DiagLog.Debug($"Body Studio: wrote {gamePath} ({image.Width}×{image.Height})");
            }

            SetStatus(Text.T("Writing the mod…", "Escribiendo el mod…"), progress: 0.82f);
            // Materials (wet or oily skin): your material with only its finish changed.
            foreach (var (game, data) in materials)
            {
                var relative = game.Replace('/', Path.DirectorySeparatorChar);
                var file = Path.Combine(dir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, data);
                files[game] = relative.Replace('/', '\\');
            }
            if (face != null)
            {
                var relative = face.ModelGamePath.Replace('/', Path.DirectorySeparatorChar);
                var file = Path.Combine(dir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, face.Model);
                files[face.ModelGamePath] = relative.Replace('/', '\\');
            }
            WriteJson(Path.Combine(dir, "meta.json"), new JObject
            {
                ["FileVersion"] = 3,
                ["Name"] = name,
                ["Author"] = cfg.ModAuthor,
                ["Description"] = Text.T("Made with Body Studio.", "Hecho con Body Studio.") +
                                  (plugin.Configuration.Layers.Any(l => l.Visible && WetSkin.Find(l.PatternId) != null)
                                      ? "\n" + Text.TF("Wet skin patterns: {0}.", "Patrones de piel mojada: {0}.", WetSkin.Credit)
                                      : string.Empty) +
                                  (face != null
                                      ? "\n" + Text.T("Contains a copy of the face model it was made on, with a texture for each side of the face.",
                                                      "Contiene una copia del modelo de cara sobre el que se hizo, con una textura para cada lado de la cara.")
                                      : string.Empty) +
                                  (finish
                                      ? "\n" + Text.TF("Wet or oily skin material: values from {0}.", "Material de piel mojada o aceitosa: valores de {0}.", SkinFinish.Credit)
                                      : string.Empty),
                ["Version"] = DateTime.Now.ToString("yyyy.MM.dd.HHmm"),
                ["Website"] = string.Empty,
                ["ModTags"] = new JArray("Body Studio"),
            });
            WriteJson(Path.Combine(dir, "default_mod.json"), new JObject
            {
                ["Name"] = string.Empty,
                ["Priority"] = 0,
                ["Files"] = JObject.FromObject(files),
                ["FileSwaps"] = new JObject(),
                ["Manipulations"] = new JArray(),
            });
            SaveProject(dir);

            SetStatus(Text.T("Loading it in Penumbra…", "Cargándolo en Penumbra…"), progress: 0.88f);
            var message = await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                var ec = existing ? plugin.Penumbra.ReloadMod(folderName) : plugin.Penumbra.AddMod(folderName);
                if (ec != 0)
                    return Text.TF("The mod was written, but Penumbra answered error {0}: reload mods in Penumbra.",
                                   "El mod se escribió, pero Penumbra respondió el error {0}: recarga los mods en Penumbra.", ec);
                if (cfg.EnableAfterSave && collection != Guid.Empty)
                {
                    // Above every other mod; its own priority doesn't count, so saving again doesn't keep raising it.
                    var top = plugin.Penumbra.HighestPriority(collection, folderName);
                    plugin.Penumbra.SetEnabled(collection, folderName, true);
                    plugin.Penumbra.SetPriority(collection, folderName, top + 1);
                    plugin.Workspace.Preview.Stop();
                    plugin.Penumbra.RedrawPlayer();
                }
                return null;
            });

            if (!string.IsNullOrWhiteSpace(cfg.PmpFolder))
            {
                SetStatus(Text.T("Packing the .pmp…", "Empaquetando el .pmp…"), progress: 0.94f);
                Directory.CreateDirectory(cfg.PmpFolder);
                var pmp = Path.Combine(cfg.PmpFolder, folderName + ".pmp");
                if (File.Exists(pmp))
                    File.Delete(pmp);
                ZipFile.CreateFromDirectory(dir, pmp, CompressionLevel.Optimal, false);
            }

            DiagLog.Info($"Body Studio: saved '{folderName}'{(message != null ? ": " + message : string.Empty)}");
            cfg.LastSavedFolder = folderName;
            plugin.SaveConfig();
            SetStatus(message ?? Text.TF("Saved as “{0}”.", "Guardado como “{0}”.", folderName), message != null, 1f);
            Plugin.Notify(status!, message != null);
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: saving the mod failed");
            SetStatus(Text.TF("Could not save: {0}", "No se pudo guardar: {0}", ex.Message), true);
            Plugin.Notify(status!, true);
        }
        finally
        {
            Saving = false;
        }
    }

    /// <summary>The mod's name as saved: the one typed, or "Body Studio" when it is empty.</summary>
    internal static string DisplayName(string typed) => string.IsNullOrWhiteSpace(typed) ? "Body Studio" : typed.Trim();

    /// <summary>
    /// A folder for the mod: the same folder again when it was made by Body Studio (saving again updates the mod),
    /// otherwise a free name.
    /// </summary>
    internal static string FolderName(string root, string name, out bool existing)
    {
        var clean = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (clean.Length == 0)
            clean = "Body Studio";
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? clean : $"{clean} ({n})";
            var dir = Path.Combine(root, candidate);
            if (!Directory.Exists(dir))
            {
                existing = false;
                return candidate;
            }
            if (File.Exists(Path.Combine(dir, ProjectFolder, "project.json")))
            {
                existing = true;
                return candidate;
            }
        }
    }

    /// <summary>The game textures written by the last save of a Body Studio mod (its "chara" folder).</summary>
    private static void RemoveOldTextures(string dir)
    {
        try
        {
            var chara = Path.Combine(dir, "chara");
            if (Directory.Exists(chara))
                Directory.Delete(chara, true);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not remove the textures of the last save");
        }
    }

    private static void WriteJson(string file, JObject obj) => File.WriteAllText(file, obj.ToString(Formatting.Indented));

    /// <summary>The layers and copies of their pictures, inside the mod.</summary>
    private void SaveProject(string modDir)
    {
        var dir = Path.Combine(modDir, ProjectFolder);
        Directory.CreateDirectory(dir);
        var layers = plugin.Configuration.Layers.Select(l => l.Snapshot()).ToList();
        // Pictures and masks of layers deleted since the last save go away.
        try
        {
            var ids = layers.Select(l => l.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(dir))
                if (!Path.GetFileName(f).Equals("project.json", StringComparison.OrdinalIgnoreCase) && !ids.Contains(Path.GetFileNameWithoutExtension(f)))
                    File.Delete(f);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the project folder");
        }
        foreach (var l in layers)
        {
            // The eraser and brush: {id}.mask beside the picture.
            var maskFile = Path.Combine(dir, $"{l.Id:N}.mask");
            try
            {
                if (l.Mask is { } m && !m.IsFull)
                    File.WriteAllBytes(maskFile, m.ToBytes());
                else if (File.Exists(maskFile))
                    File.Delete(maskFile);
            }
            catch (Exception ex)
            {
                DiagLog.Debug(ex, $"Body Studio: could not write the mask of {l.Name}");
            }
            if (!File.Exists(l.ImagePath))
                continue;
            var copy = $"{l.Id:N}{Path.GetExtension(l.ImagePath)}";
            try
            {
                var target = Path.Combine(dir, copy);
                if (!string.Equals(Path.GetFullPath(l.ImagePath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    File.Copy(l.ImagePath, target, true);
                l.ImagePath = copy;
            }
            catch (Exception ex)
            {
                DiagLog.Debug(ex, $"Body Studio: could not copy {l.ImagePath}");
            }
        }
        File.WriteAllText(Path.Combine(dir, "project.json"), JsonConvert.SerializeObject(new { Version = 1, Layers = layers }, Formatting.Indented));
    }
}
