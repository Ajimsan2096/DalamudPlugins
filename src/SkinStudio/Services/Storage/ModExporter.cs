using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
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
            var ws = plugin.Workspace;
            var name = ModFolder.DisplayName(cfg.ModName);
            for (var tries = 0; !await Plugin.Framework.RunOnFrameworkThread(() => ws.ReadForProject); tries++)
            {
                if (tries == 2)
                    throw new InvalidOperationException(ws.ScanError ?? Text.T("Read your body first.", "Primero lee tu cuerpo."));
                SetStatus(Text.T("Reading the skin under your own mod…", "Leyendo la piel que hay debajo de tu propio mod…"), progress: 0.02f);
                await ws.Rescan();
            }
            SetStatus(Text.T("Painting at full size…", "Pintando a tamaño completo…"), progress: 0.05f);
            await ws.Texts.Settle(f => Plugin.Framework.RunOnFrameworkThread(f), () => ws.Layers);
            BodyScan? scan = null;
            List<Layer> layers = new();
            Task<PaintedSkin>? painting = null;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                scan = ws.Scan;
                painting = ws.PaintForSave();
                layers = ws.Layers.Select(l => l.Snapshot()).ToList();
                cfg.LayersKept = true;
            });
            var (results, materials) = await painting!;
            if (results.Count == 0 && materials.Count == 0)
                throw new InvalidOperationException(Text.T("There is nothing to save: no layer paints on this body.", "No hay nada que guardar: ninguna capa pinta en este cuerpo."));

            var finish = materials.Count > 0 && layers.Any(l => l.Visible && l.Kind == LayerKind.Material);
            var split = scan?.FaceSplit;
            var face = split?.Complete(results.Select(r => r.Job.Texture.GamePath), materials.Keys);
            var textures = results.Select(r => (r.Job.Texture.GamePath, Image: r.Job.Texture.Overlay ? FacePaintSkin.ForGame(r.Image) : r.Image, r.Job.Dazzle)).ToList();
            if (face != null)
            {
                textures.AddRange(face.Textures.Select(t => (t.Key, t.Value, (float?)null)));
                foreach (var (game, data) in face.Materials)
                    materials[game] = data;
            }

            var (modRoot, collection) = await Plugin.Framework.RunOnFrameworkThread(() =>
                (plugin.Penumbra.ModDirectory(), scan?.Collection ?? Guid.Empty));
            if (string.IsNullOrEmpty(modRoot) || !Directory.Exists(modRoot))
                throw new InvalidOperationException(Text.T("Penumbra's mod folder was not found.", "No se encontró la carpeta de mods de Penumbra."));

            var folderName = ModFolder.For(modRoot, name, out var existing);
            DiagLog.Info($"Body Studio: saving '{name}' to '{folderName}' ({(existing ? "update" : "new")}): {results.Count} texture(s), {materials.Count} material(s)");
            var dir = Path.Combine(modRoot, folderName);
            using var mod = new ModWriter(dir);
            var i = 0;
            long bytes = 0;
            foreach (var (gamePath, image, dazzle) in textures)
            {
                i++;
                SetStatus(Text.TF("Compressing texture {0} of {1}…", "Comprimiendo textura {0} de {1}…", i, textures.Count),
                          progress: 0.15f + 0.65f * (i - 1) / textures.Count);
                var file = mod.Stage(gamePath);
                try
                {
                    Task? conversion = null;
                    await Plugin.Framework.RunOnFrameworkThread(() =>
                    {
                        conversion = plugin.Penumbra.ConvertTextureData(image.Pixels, image.Width, file, PenumbraIpc.TexBc7Tex, true);
                    });
                    await conversion!;
                    await Task.Run(() =>
                    {
                        var data = File.ReadAllBytes(file);
                        var repaired = Bc7Light.Repair(data, image, dazzle);
                        if (repaired == 0)
                            return;
                        File.WriteAllBytes(file, data);
                        DiagLog.Debug($"Body Studio: {repaired} block(s) had light the compression got wrong");
                    });
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: BC7 conversion failed, saving uncompressed");
                    TexWriter.Write(file, image, dazzle ?? 0f);
                }
                var size = new FileInfo(file).Length;
                bytes += size;
                DiagLog.Debug($"Body Studio: wrote {gamePath} ({image.Width}×{image.Height}, {TextureWeight.Text(size)})");
            }

            SetStatus(Text.T("Writing the mod…", "Escribiendo el mod…"), progress: 0.82f);
            foreach (var (game, data) in materials)
                File.WriteAllBytes(mod.Stage(game), data);
            bytes += materials.Values.Sum(m => (long)m.Length);
            if (face != null)
            {
                File.WriteAllBytes(mod.Stage(face.ModelGamePath), face.Model);
                bytes += face.Model.Length;
            }
            foreach (var lost in ProjectWriter.Write(dir, layers, cfg.LayersBody, layers.Select(l => l.ImagePath)))
                DiagLog.Warning($"Body Studio: the picture of the layer {lost.Id} is not there and could not be kept with the project");
            mod.Commit(new JObject
            {
                ["FileVersion"] = 3,
                ["Name"] = name,
                ["Author"] = cfg.ModAuthor,
                ["Description"] = Text.T("Made with Body Studio.", "Hecho con Body Studio.") +
                                  (layers.Any(l => l.Visible && WetSkin.Find(l.PatternId) != null)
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
            // Before Penumbra has it: a new mod's files are taken by its compression right after.
            string? unpacked = null;
            if (!string.IsNullOrWhiteSpace(cfg.PmpFolder))
            {
                SetStatus(Text.T("Packing the .pmp…", "Empaquetando el .pmp…"), progress: 0.86f);
                try
                {
                    var pmp = Path.Combine(cfg.PmpFolder, folderName + ".pmp");
                    await Task.Run(() =>
                    {
                        Directory.CreateDirectory(cfg.PmpFolder);
                        PmpFile.Write(dir, pmp, cfg.PmpWithLayers);
                    });
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: the .pmp could not be made");
                    unpacked = Text.TF("The mod was saved, but its .pmp could not be made: {0}", "El mod se guardó, pero no se pudo crear su .pmp: {0}", ex.Message);
                }
            }

            SetStatus(Text.T("Loading it in Penumbra…", "Cargándolo en Penumbra…"), progress: 0.95f);
            var message = await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                scan?.Saved(new SavedMod(folderName, layers.Select(l => l.Id).ToHashSet()));
                cfg.LastSavedFolder = folderName;
                plugin.SaveConfig();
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

            DiagLog.Info($"Body Studio: saved '{folderName}'{(message != null ? ": " + message : string.Empty)}");
            if (unpacked != null)
                message = message == null ? unpacked : $"{message} {unpacked}";
            SetStatus(message ?? Text.TF("Saved as “{0}” ({1}).", "Guardado como “{0}” ({1}).", folderName, TextureWeight.Text(bytes)), message != null, 1f);
            Plugin.Notify(status!, message != null);
        }
        catch (Exception ex)
        {
            plugin.Configuration.LayersKept = false;
            DiagLog.Warning(ex, "Body Studio: saving the mod failed");
            SetStatus(Text.TF("Could not save: {0}", "No se pudo guardar: {0}", ex.Message), true);
            Plugin.Notify(status!, true);
        }
        finally
        {
            Saving = false;
        }
    }
}
