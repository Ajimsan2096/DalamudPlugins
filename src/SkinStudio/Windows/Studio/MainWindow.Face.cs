using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private void DrawFaceShape(BodyScan scan)
    {
        if (scan.Face is not { } face)
            return;
        using var id = ImRaii.PushId("faceShape");
        var withCPlus = Cfg.FaceWithCustomizePlus;
        using (ImRaii.Disabled(Ws.Scanning))
        {
            if (ImGui.Checkbox(T("Face with Customize+", "Cara con Customize+"), ref withCPlus))
            {
                Cfg.FaceWithCustomizePlus = withCPlus;
                plugin.SaveConfig();
                Ws.Rescan();
            }
            Tooltip(T("On: the face is shaped like your character's, with the changes Customize+ makes to it (read from your character when the body is read).\nOff: the face as its model is made (your sculpt mod's, if you use one).\nLayers placed on the body in 3D follow the shape shown.",
                      "Activado: la cara toma la forma de la de tu personaje, con los cambios que le hace Customize+ (se lee de tu personaje al leer el cuerpo).\nDesactivado: la cara tal como está hecho su modelo (el de tu mod de sculpt, si usas uno).\nLas capas puestas en 3D sobre el cuerpo siguen la forma que se muestra."));
            ImGui.SameLine();
            if (Ui.GhostButton("refresh", FontAwesomeIcon.SyncAlt,
                               T("Read the face's shape again (after changing your Customize+ profile)", "Volver a leer la forma de la cara (tras cambiar tu perfil de Customize+)")))
                Ws.Rescan();
            ImGui.SameLine();
            if (Ui.GhostButton("focus", FontAwesomeIcon.SearchPlus, T("Show the face up close in the 3D view", "Ver la cara de cerca en la vista 3D")))
                FocusFace();
        }

        var model = face.Parts.FirstOrDefault()?.ModelSource ?? string.Empty;
        var sculpt = face.Parts.Any(p => !string.Equals(p.ModelSource, p.ModelGamePath, StringComparison.OrdinalIgnoreCase));
        if (sculpt)
            DrawFaceSculpt(scan);
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX());
        ImGui.TextColored(Muted, scan.PlainFace
            ? TF("Shown without your mod ({0}). In game and in what you save, your face keeps it.",
                 "Se muestra sin tu mod ({0}). En el juego y en lo que guardas, tu cara lo conserva.", System.IO.Path.GetFileName(model))
            : sculpt
            ? TF("Face model from a mod: {0}", "Modelo de cara de un mod: {0}", System.IO.Path.GetFileName(model))
            : T("Face model: the game's own.", "Modelo de cara: el del juego."));
        ImGui.PopTextWrapPos();
        DrawFaceSides(scan);
        if (!scan.FaceWithCustomizePlus)
            return;
        switch (scan.FaceShape)
        {
            case FaceShape.CustomizePlus:
                Ui.Status(T("Shaped with your Customize+ changes (your expression left out).", "Con la forma de tus cambios de Customize+ (sin tu expresión)."), StatusKind.Success, true);
                break;
            case FaceShape.Live:
                Ui.Status(T("Shaped as your character looked when read (Customize+ and the expression of that moment). Read again with a calm face if it was mid-blink.",
                            "Con la forma que tenía tu personaje al leerlo (Customize+ y la expresión de ese momento). Vuelve a leer con la cara tranquila si pilló un parpadeo."),
                          StatusKind.Info, true);
                break;
            default:
                Ui.Hint(!scan.CustomizePlus
                    ? T("Customize+ is not loaded: the face as its model is made.", "Customize+ no está cargado: la cara tal como está hecho su modelo.")
                    : face.Surfaces.All(s => s.Skin == null)
                        ? T("This face model has no bone weights: shown as it is made.", "Este modelo de cara no tiene pesos de huesos: se muestra tal como está hecho.")
                        : T("Customize+ does not change your face: shown as it is made.", "Customize+ no cambia tu cara: se muestra tal como está hecha."));
                break;
        }
    }

    private void DrawFaceSculpt(BodyScan scan)
    {
        var with = Cfg.FaceWithSculpt;
        using (ImRaii.Disabled(Ws.Scanning))
            if (ImGui.Checkbox(T("Face with my sculpt mod", "Cara con mi mod de sculpt"), ref with))
            {
                Cfg.FaceWithSculpt = with;
                plugin.SaveConfig();
                Ws.Rescan();
            }
        Tooltip(T("On: the face as your sculpt mod makes it.\nOff: the game's own face, to work on it without the sculpt. Only Body Studio's view changes: your mod stays on in game and in what you save.\nLayers placed on the body in 3D follow the shape shown.",
                  "Activado: la cara como la hace tu mod de sculpt.\nDesactivado: la cara original del juego, para trabajar sin el sculpt. Solo cambia la vista de Body Studio: tu mod sigue puesto en el juego y en lo que guardas.\nLas capas puestas en 3D sobre el cuerpo siguen la forma que se muestra."));
        if (scan.PlainFaceProblem is { } problem && !with)
            Ui.Status(TF("The game's own face can't be shown with this mod. ({0})", "Con este mod no se puede mostrar la cara original del juego. ({0})", problem), StatusKind.Warning, true);
    }

    private void DrawFaceSides(BodyScan scan)
    {
        var own = Cfg.SplitFaceSides;
        using (ImRaii.Disabled(Ws.Scanning))
            if (ImGui.Checkbox(T("Each side of the face on its own", "Cada lado de la cara por separado"), ref own))
                SetFaceSides(own);
        Tooltip(T("The game's faces hold half a face in their texture and draw it on both sides, so everything painted there shows twice.\nOn: Body Studio gives each side its own half of a wider texture, so paint, scars, relief, shine and stickers stay on the side you put them on. To paint both sides at once, turn on mirror strokes (M).\nOnly when something is painted on the face, the preview and the saved mod also carry your face model (your sculpt mod's, if you use one): save again if you change it.\nOff: the face as the game has it. Paint on the two sides is put together.",
                  "Las caras del juego tienen media cara en su textura y la dibujan en los dos lados, así que todo lo que se pinta ahí sale dos veces.\nActivado: Body Studio da a cada lado su propia mitad de una textura más ancha, y así pintura, cicatrices, relieve, brillo y calcomanías se quedan en el lado donde los pones. Para pintar los dos lados a la vez, activa los trazos en espejo (M).\nSolo si pintas algo en la cara, la vista previa y el mod guardado llevan también tu modelo de cara (el de tu mod de sculpt, si usas uno): guarda otra vez si lo cambias.\nDesactivado: la cara como la tiene el juego. Lo pintado en los dos lados se junta."));
        if (scan.FaceSplitProblem is { } problem && own)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("The sides of this face could not be separated", "No se pudieron separar los lados de esta cara"),
                       TF("What you paint on it shows on both sides. Send the diagnostic report so it can be fixed. ({0})",
                          "Lo que pintes en ella sale en los dos lados. Envía el informe de diagnóstico para poder arreglarlo. ({0})", problem));
    }

    private void SetFaceSides(bool own)
    {
        Cfg.SplitFaceSides = own;
        plugin.SaveConfig();
        Ws.Rescan();
    }

    private void FocusFace()
    {
        if (Ws.Scan?.Face is not { } face)
            return;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var s in Ws.Scan.Groups.Where(g => g.IsFace).SelectMany(g => g.Surfaces))
            foreach (var p in s.Positions)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        if (min.X > max.X)
            return;
        view = View.Body;
        EnsureScene();
        cam = OrbitCamera.Fit(min, max);
        selectedGroup = face.Key;
    }
}
