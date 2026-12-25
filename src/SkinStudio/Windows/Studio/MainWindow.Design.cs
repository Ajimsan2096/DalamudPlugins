using System;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private Task? exportingDesign;

    private bool ExportingDesign => exportingDesign is { IsCompleted: false };

    private void ExportDesign() =>
        fileDialog.OpenFolderDialog(T("Folder for the design", "Carpeta para el diseño"), (ok, folder) =>
        {
            if (!ok || string.IsNullOrEmpty(folder) || ExportingDesign || Ws.Scan is not { } scan)
                return;
            Ws.Settle();
            var layers = Layers.Select(l => l.Snapshot()).ToList();
            var size = Cfg.TextureSize;
            var name = TF("{0} - design", "{0} - diseño", ModFolder.DisplayName(Cfg.ModName));
            exportingDesign = Task.Run(() =>
            {
                string result;
                var failed = true;
                try
                {
                    var (made, count) = DesignFiles.Write(folder, name, Design.Paint(scan.Skins, layers, size), NameOf);
                    failed = count == 0;
                    result = failed
                        ? T("There is nothing to export: no layer paints on this body.", "No hay nada que exportar: ninguna capa pinta en este cuerpo.")
                        : TF("Design exported: {0} picture(s) in {1}", "Diseño exportado: {0} imagen(es) en {1}", count, made);
                    if (count > 0 && layers.Count(Design.NeedsSkin) is > 0 and var mixed)
                        result += "\n" + TF("{0} layer(s) use Multiply, Screen or Overlay: the picture has their own colour, not the mix with the skin.",
                                            "{0} capa(s) usan Multiplicar, Trama o Superponer: la imagen lleva su propio color, no la mezcla con la piel.", mixed);
                    if (layers.Count(l => l.Visible && !l.IsGuide && !Design.Holds(l)) is > 0 and var left)
                        result += "\n" + TF("{0} layer(s) left out: materials are not pictures, and the Drenched wet patterns can only be shared inside a mod.",
                                            "{0} capa(s) sin incluir: los materiales no son imágenes, y los patrones mojados de Drenched solo se pueden compartir dentro de un mod.", left);
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: could not export the design");
                    result = TF("Could not export the design: {0}", "No se pudo exportar el diseño: {0}", ex.Message);
                }
                Plugin.Framework.RunOnFrameworkThread(() => Plugin.Notify(result, failed));
            });
        }, StartFolder);

    private static string NameOf(DesignPicture p) =>
        string.Join(" + ", p.Skin.Slots.Select(SlotName)) + " - " + (p.Light ? T("light", "luz") : KindFileWord(p.Kind)) + (p.Channel is { } c ? $" ({ChannelName(c)})" : string.Empty);
}
