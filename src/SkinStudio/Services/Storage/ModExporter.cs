using DalamudPlugins.Shared.Security;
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

internal sealed class ModExporter
{
    private readonly Plugin plugin;

    private string? status;
    private DateTime statusAt;

    public ModExporter(Plugin plugin) => this.plugin = plugin;

    public bool Saving { get; private set; }

    public string? Status =>
        status != null && (Saving || DateTime.UtcNow - statusAt < (StatusIsError ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(12))) ? status : null;

    public bool StatusIsError { get; private set; }
    public float Progress { get; private set; }

    private void SetStatus(string text, bool error = false, float progress = -1)
    {
        status = text;
        StatusIsError = error;
        statusAt = DateTime.UtcNow;
        if (progress >= 0)
            Progress = progress;
    }

    public string? Blocker =>
        Saving ? Text.T("Saving…", "Guardando…")
        : plugin.Workspace.Scan == null ? Text.T("Read your body first.", "Primero lee tu cuerpo.")
        : !plugin.Workspace.Layers.Any(l => l.Visible) ? Text.T("Add a visible layer first.", "Primero añade una capa visible.")
        : null;

    public async Task Save()
    {
        if (Saving)
            return;
        Saving = true;
        SetStatus(Text.T("Painting at full size…", "Pintando a tamaño completo…"), progress: 0.05f);
        try
        {
            var cfg = plugin.Configuration;
            var name = ModFolder.DisplayName(cfg.ModName);
            var results = await plugin.Workspace.PaintForSave();
            var materials = await Plugin.Framework.RunOnFrameworkThread(() => plugin.Workspace.MaterialsForSave());
            if (results.Count == 0 && materials.Count == 0)
                throw new InvalidOperationException(Text.T("There is nothing to save: add a layer first.", "No hay nada que guardar: añade una capa primero."));

            var finish = materials.Count > 0;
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

            var folderName = ModFolder.For(modRoot, name, out var existing);
            DiagLog.Info($"Body Studio: saving '{name}' to '{folderName}' ({(existing ? "update" : "new")}): {results.Count} texture(s), {materials.Count} material(s)");
            var dir = Path.Combine(modRoot, folderName);
            Directory.CreateDirectory(dir);
            if (existing)
                RemoveOldTextures(dir);

            var files = new Dictionary<string, string>();
            var i = 0;
            foreach (var (gamePath, image) in textures)
            {
                i++;
                SetStatus(Text.TF("Compressing texture {0} of {1}…", "Comprimiendo textura {0} de {1}…", i, textures.Count),
                          progress: 0.15f + 0.65f * (i - 1) / textures.Count);
                var file = ModFolder.FileFor(dir, gamePath);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                try
                {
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
                files[gamePath] = gamePath.Replace('/', '\\');
                DiagLog.Debug($"Body Studio: wrote {gamePath} ({image.Width}×{image.Height})");
            }

            SetStatus(Text.T("Writing the mod…", "Escribiendo el mod…"), progress: 0.82f);
            void Copy(string game, byte[] data)
            {
                var file = ModFolder.FileFor(dir, game);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, data);
                files[game] = game.Replace('/', '\\');
            }
            foreach (var (game, data) in materials)
                Copy(game, data);
            if (face != null)
                Copy(face.ModelGamePath, face.Model);
            WriteJson(Path.Combine(dir, "meta.json"), new JObject
            {
                ["FileVersion"] = 3,
                ["Name"] = name,
                ["Author"] = cfg.ModAuthor,
                ["Description"] = Text.T("Made with Body Studio.", "Hecho con Body Studio.") +
                                  (cfg.Layers.Any(l => l.Visible && WetSkin.Find(l.PatternId) != null)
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
                // The last pack is only replaced once the new one is whole.
                var part = pmp + ".part";
                try
                {
                    File.Delete(part);
                    ZipFile.CreateFromDirectory(dir, part, CompressionLevel.Optimal, false);
                    File.Move(part, pmp, true);
                }
                finally
                {
                    File.Delete(part);
                }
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

    private static void WriteJson(string file, JObject obj) => AtomicFile.WriteAllText(file, obj.ToString(Formatting.Indented));

    private void SaveProject(string modDir)
    {
        var dir = Path.Combine(modDir, ProjectFile.Folder);
        Directory.CreateDirectory(dir);
        var layers = plugin.Configuration.Layers.Select(l => l.Snapshot()).ToList();
        try
        {
            var ids = layers.Select(l => l.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(dir))
                if (!Path.GetFileName(f).Equals(ProjectFile.File, StringComparison.OrdinalIgnoreCase) && !ids.Contains(Path.GetFileNameWithoutExtension(f)))
                    File.Delete(f);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the project folder");
        }
        foreach (var l in layers)
        {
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
                DiagLog.Debug(ex, $"Body Studio: could not write the mask of the layer {l.Id}");
            }
            // The project goes with the mod to whoever it is shared with: never where the picture is on this computer.
            var picture = l.ImagePath;
            l.ImagePath = Path.GetFileName(picture);
            if (!File.Exists(picture))
                continue;
            var copy = $"{l.Id:N}{Path.GetExtension(picture)}";
            try
            {
                var target = Path.Combine(dir, copy);
                if (!string.Equals(Path.GetFullPath(picture), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    File.Copy(picture, target, true);
                l.ImagePath = copy;
            }
            catch (Exception ex)
            {
                DiagLog.Debug(ex, $"Body Studio: could not copy {l.ImagePath}");
            }
        }
        AtomicFile.WriteAllText(Path.Combine(dir, ProjectFile.File), JsonConvert.SerializeObject(new { Version = 1, Layers = layers }, Formatting.Indented));
    }
}
