using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    /// <summary>Over the layers: all those of another body at once.</summary>
    private void DrawFromOtherBody()
    {
        var other = Ws.OtherBody;
        if (other.Working)
        {
            Ui.Hint(T("Bringing the layers to this body…", "Trayendo las capas a este cuerpo…"));
            return;
        }
        var waiting = other.Waiting;
        if (waiting.Count == 0)
            return;
        var names = waiting.Select(l => other.NameOf(other.Origin(l)!.Value.Body)).Distinct().ToList();
        Ui.Callout(FontAwesomeIcon.MapMarkerAlt, Ui.Warning, null, () =>
        {
            ImGui.TextWrapped(TF("{0} layer(s) are still placed as on another body: {1}.", "{0} capa(s) siguen colocadas como en otro cuerpo: {1}.", waiting.Count, string.Join(", ", names)));
            if (Ui.Button(FontAwesomeIcon.StreetView, T("Bring them to this body", "Traerlas a este cuerpo"), tooltip: BringTip))
                afterLayerList = () => other.Bring(waiting);
        });
    }

    private static string BringTip => T("Puts each layer in the same place of this body, though its texture is laid out in another way. Pictures stay pictures when they only have to be moved, turned or resized; the rest is painted again on the new texture. Ctrl+Z takes it back.",
                                        "Pone cada capa en el mismo sitio de este cuerpo, aunque su textura esté repartida de otra forma. Las imágenes siguen siendo imágenes si solo hay que moverlas, girarlas o cambiarles el tamaño; el resto se vuelve a pintar en la textura nueva. Ctrl+Z lo deshace.");

    /// <summary>For a layer made on another body: bring it, choose its skin here, or say that it is fine where it went.</summary>
    private bool DrawOtherBody(Layer l)
    {
        var origin = Ws.OtherBody.Origin(l);
        void BringButton()
        {
            if (origin == null)
                return;
            using (ImRaii.Disabled(Ws.OtherBody.Working || l.Image == null))
                if (ImGui.SmallButton(T("Bring it to this body", "Traerla a este cuerpo")))
                    afterLayerList = () => Ws.OtherBody.Bring(new[] { l });
            Tooltip(BringTip);
            ImGui.SameLine();
        }
        if (HasNoSkin(l) && Ws.Scan is { } scan)
        {
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Not painted on this body", "No se pinta en este cuerpo"), () =>
            {
                if (origin != null)
                {
                    BringButton();
                    ImGui.NewLine();
                }
                ImGui.TextWrapped(T("Your body doesn't have the skin this layer was made for. Choose the one it goes on:",
                                    "Tu cuerpo no tiene la piel para la que se hizo esta capa. Elige en cuál va:"));
                var skins = l.Kind == LayerKind.Color ? scan.Skins : scan.Groups;
                var labels = skins.Select(GroupLabel).ToArray();
                var chosen = -1;
                ImGui.SetNextItemWidth(FieldWidth);
                if (ImGui.Combo("##otherSkin", ref chosen, labels, labels.Length) && chosen >= 0)
                    Edit(() =>
                    {
                        l.GroupKey = skins[chosen].Key;
                        (l.From, l.CheckPlace) = (string.Empty, false);
                    });
            });
            return true;
        }
        if (!l.CheckPlace)
            return false;
        Ui.Callout(FontAwesomeIcon.MapMarkerAlt, Ui.Warning, null, () =>
        {
            ImGui.TextWrapped(T("This layer was placed on another body: check where it is on this one.",
                                "Esta capa se colocó en otro cuerpo: comprueba dónde queda en este."));
            if (l.From.Length > 0 && origin == null)
                ImGui.TextWrapped(T("Body Studio could bring it if it knew that body: put it on once, read your body, and come back to this one.",
                                    "Body Studio podría traerla si conociera ese cuerpo: póntelo una vez, lee tu cuerpo y vuelve a este."));
            BringButton();
            if (ImGui.SmallButton(T("It is fine there", "Ahí está bien")))
                Edit(() => (l.From, l.CheckPlace) = (string.Empty, false));
        });
        return true;
    }

    /// <summary>For an overlay made for a body with another layout.</summary>
    private void DrawMadeForAnother(Layer l)
    {
        if (l.Image == null || !SkinStudio.Body.BodyMove.CanMove(l) || l.IsGuide || Ws.Group(l.GroupKey) is not { IsFace: false } skin)
            return;
        using (ImRaii.Disabled(Ws.OtherBody.Working))
            if (Ui.Button(FontAwesomeIcon.StreetView, T("Made for another body…", "Hecha para otro cuerpo…"),
                          tooltip: T("For a picture that covers the whole skin texture of a body laid out in another way (an overlay for Bibo+, Gen3, TBSE…): puts it in its place on yours.",
                                     "Para una imagen que cubre toda la textura de piel de un cuerpo repartido de otra forma (un overlay para Bibo+, Gen3, TBSE…): la pone en su sitio en el tuyo.")))
                ImGui.OpenPopup("##madeFor");
        using var popup = ImRaii.Popup("##madeFor");
        if (!popup)
            return;
        var others = Ws.OtherBody.Others(skin);
        if (others.Count == 0)
        {
            using (ImRaii.TextWrapPos(S(320)))
                ImGui.TextUnformatted(T("Body Studio doesn't know any other body yet. Put on the one the picture was made for, read your body once, and come back to this one: it remembers each body it reads.",
                                        "Body Studio todavía no conoce otro cuerpo. Ponte aquel para el que se hizo la imagen, lee tu cuerpo una vez y vuelve a este: recuerda cada cuerpo que lee."));
            return;
        }
        ImGui.TextColored(Muted, T("Which body was it made for?", "¿Para qué cuerpo se hizo?"));
        foreach (var (body, key) in others)
        {
            using var id = ImRaii.PushId(body.File);
            if (ImGui.Selectable(Ws.OtherBody.NameOf(body)))
                Ws.OtherBody.Bring(l, body, key);
            Tooltip(string.Join(", ", body.Skins.Select(s => System.IO.Path.GetFileName(s.Key.Split('|')[0])).Distinct()));
        }
    }
}
