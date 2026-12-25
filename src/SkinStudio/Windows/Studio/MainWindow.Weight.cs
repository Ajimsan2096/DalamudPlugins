using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Interface;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private IReadOnlyList<ModWeight>? weights;
    private Task<IReadOnlyList<ModWeight>?>? weighing;
    private int weighed = -1;

    /// <summary>Weighs the mod again, in the background, when the painting changed.</summary>
    private void Weigh()
    {
        if (weighing is { IsCompleted: true } done)
        {
            weighing = null;
            weights = done.IsCompletedSuccessfully ? done.Result : null;
            if (done.Exception is { } ex)
                DiagLog.Warning(ex, "Body Studio: could not weigh the mod");
        }
        var painter = Ws.Painter;
        if (weighing != null || weighed == painter.Revision)
            return;
        weighed = painter.Revision;
        var copy = Layers.Select(l => l.Snapshot()).ToList();
        weighing = Task.Run(() => painter.Weigh(copy));
    }

    /// <summary>The size of the textures, with what the mod would weigh at each. The same choice in the settings and when saving.</summary>
    private void DrawTextureSize()
    {
        Weigh();
        (FontAwesomeIcon?, string, string?) Option(TextureSize size, string label, string tip) =>
            (null, weights is { } w && w[(int)size].Bytes > 0 ? $"{label} · {TextureWeight.Text(w[(int)size].Bytes)}" : label, tip);
        var chosen = (int)Cfg.TextureSize;
        if (Ui.Segmented("textureSize", new[]
            {
                Option(TextureSize.Original, T("Original", "Original"),
                       T("Each texture stays the size your body has it. The lightest, but what is painted on small ones (a face's is often 1024×2048, its normal map 512×1024) looks soft in game.",
                         "Cada textura se queda del tamaño que tiene en tu cuerpo. Lo más ligero, pero lo que se pinta en las pequeñas (la de una cara suele ser 1024×2048, su normal map 512×1024) se ve borroso en el juego.")),
                Option(TextureSize.Balanced, T("Balanced", "Equilibrado"),
                       T("Small textures are painted at twice their size, never over 4096: sharper than the original and much lighter than Sharp.",
                         "Las texturas pequeñas se pintan al doble de su tamaño, sin pasar de 4096: más nítido que el original y mucho más ligero que Nítido.")),
                Option(TextureSize.Sharp, T("Sharp", "Nítido"),
                       T("Small textures are painted enlarged until they reach 4096. The sharpest, the heaviest and the slowest to paint.",
                         "Las texturas pequeñas se pintan ampliadas hasta llegar a 4096. Lo más nítido, lo más pesado y lo más lento de pintar.")),
            }, ref chosen))
        {
            Cfg.TextureSize = (TextureSize)chosen;
            plugin.SaveConfig();
            Ws.Painter.MarkDirty();
        }
        if (weights?[chosen] is not { Textures.Count: > 0 } now)
            return;
        Ui.Hint(TF("About {0}, in {1} texture(s).", "Unos {0}, en {1} textura(s).", TextureWeight.Text(now.Bytes), now.Textures.Count));
        Ui.Tooltip(T("What the mod will take on your disk and in the graphics memory of everyone who sees it, also through sync plugins. The skin itself looks the same at any size.",
                     "Lo que ocupará el mod en tu disco y en la memoria gráfica de quienes lo vean, también a través de los plugins de sincronización. La piel en sí se ve igual con cualquier tamaño.") + "\n\n" +
                   string.Join("\n", now.Textures.OrderByDescending(t => t.Bytes).Select(t =>
                       $"{Path.GetFileName(t.GamePath)}  ·  {t.Width}×{t.Height}  ·  {TextureWeight.Text(t.Bytes)}" +
                       (t.Painted ? string.Empty : "  ·  " + T("copied for the other side of the face", "copiada para el otro lado de la cara")))));
        if (now.Heavy)
            Ui.Status(T("Heavy for others: some sync plugin users hide characters over a limit. A smaller size helps.",
                        "Pesado para los demás: hay quien oculta a los personajes que pasan de un límite en los plugins de sincronización. Un tamaño menor ayuda."), StatusKind.Warning, true);
    }
}
