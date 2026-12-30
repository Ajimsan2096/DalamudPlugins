using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private enum MakeupFrom { Worn, File, Installed }

    private readonly MakeupImport makeup = new();
    private readonly LazyPicture makeupPicture = new();
    private bool makeupOpen, makeupRaise, makeupAlone, makeupListed, makeupRecalled;
    private MakeupFrom makeupFrom;
    private string makeupSearch = string.Empty, makeupModSearch = string.Empty;
    private MakeupLook? makeupLook;
    private MakeupPiece? makeupColour, makeupShine, makeupRelief;
    private string? makeupBareFile, makeupInstalledName;
    private MakeupChoices makeupChoices = new();
    /// <summary>Whether to take off what is worn, when the user said so; otherwise it follows the make-up.</summary>
    private bool? makeupBare;
    private float makeupApart;
    private Task<List<MakeupLayer>>? makeupMaking;
    private (string Name, MakeupChoices Choices, string Face, bool Edit)? makeupAdding;

    private void DisposeMakeup()
    {
        makeup.Dispose();
        makeupPicture.Dispose();
    }

    private void OpenMakeup()
    {
        makeupRaise = true;
        if (makeupOpen)
            return;
        makeupOpen = true;
        makeupEditing = false;
        if (!makeupRecalled && Cfg.Makeup is { } last)
            makeupChoices = last with { Threshold = Math.Clamp(last.Threshold, 0, MakeupExtract.MaxThreshold) };
        makeupRecalled = true;
        if (makeupLook == null && makeup.Looks.Count == 0)
            makeupFrom = MakeupFrom.Worn;
    }

    private void DrawMakeupWindow()
    {
        FinishMakeup();
        makeup.Tick();
        if (!makeupOpen)
        {
            if (makeupAdding == null && makeupMaking == null)
                makeup.LetGo(Ws.Scan);
            return;
        }
        if (makeupGrow)
            ImGui.SetNextWindowSize(Vector2.Min(Vector2.Max(makeupSize, Ui.S(1240, 780)), ImGui.GetMainViewport().WorkSize));
        else
            ImGui.SetNextWindowSize(Ui.S(940, 640), ImGuiCond.FirstUseEver);
        makeupGrow = false;
        ImGui.SetNextWindowSizeConstraints(Ui.S(680, 440), new Vector2(float.MaxValue, float.MaxValue));
        if (makeupRaise)
            ImGui.SetNextWindowFocus();
        makeupRaise = false;
        if (ImGui.Begin(T("Make-up", "Maquillaje") + "###SkinStudioMakeup", ref makeupOpen, ImGuiWindowFlags.NoCollapse))
        {
            makeupSize = ImGui.GetWindowSize();
            if (MakeupImport.FaceOf(Ws.Scan) is null)
                Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, null, Ws.Scanning
                               ? T("Reading your body…", "Leyendo tu cuerpo…")
                               : T("Your face has not been read. Read your body first.", "No se ha leído tu cara. Primero lee tu cuerpo."));
            else
            {
                DrawMakeupTabs();
                if (!makeupEditing)
                    DrawMakeup(Ws.Scan!);
                else if (!viewDrawn)
                    DrawFaceEditor(Ws.Scan!);
            }
        }
        ImGui.End();
    }

    private void DrawMakeup(BodyScan scan)
    {
        DrawMakeupSources(scan);
        ImGui.Dummy(Ui.S(0, 2));
        var showList = makeupFrom != MakeupFrom.Worn;
        if (showList)
        {
            using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.30f }))
            using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
            using (var list = ImRaii.Child("##mkList", new Vector2(MathF.Min(S(300), ImGui.GetContentRegionAvail().X * 0.4f), 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
            {
                if (list)
                {
                    if (makeupFrom == MakeupFrom.Installed && makeupInstalledName == null)
                        DrawInstalledMods(scan);
                    else
                        DrawMakeupLooks(scan);
                }
            }
            ImGui.SameLine();
        }
        using var right = ImRaii.Child("##mkRight", Vector2.Zero, false);
        if (right)
            DrawMakeupPick(scan);
    }

    private void DrawMakeupSources(BodyScan scan)
    {
        if (Ui.IconButtonWithState(FontAwesomeIcon.UserCheck, T("What I'm wearing", "Lo que llevo puesto"), makeupFrom == MakeupFrom.Worn,
                                   T("Takes the make-up out of the face texture you are wearing now, to change its strength or edit it.",
                                     "Saca el maquillaje de la textura de cara que llevas ahora, para cambiar su intensidad o editarlo.")))
            SetMakeupSource(MakeupFrom.Worn);
        ImGui.SameLine();
        if (Ui.IconButtonWithState(FontAwesomeIcon.FileImport, T("Open files", "Abrir archivos"), makeupFrom == MakeupFrom.File,
                                   T("A make-up mod or loose textures: .pmp, .ttmp2, zip, RAR and 7z (no need to extract), .tex, .dds, .png… Your mods are not changed and nothing is installed.",
                                     "Un mod de maquillaje o texturas sueltas: .pmp, .ttmp2, zip, RAR y 7z (sin extraer), .tex, .dds, .png… Tus mods no se cambian y no se instala nada.")))
            fileDialog.OpenFileDialog(T("Open make-up", "Abrir maquillaje"), T("Mods and pictures", "Mods e imágenes") + "{" + string.Join(',', ModPack.Extensions) + "}", (ok, files) =>
            {
                if (!ok || files.Count == 0)
                    return;
                Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
                OpenMakeupMod(files);
            }, 64, StartFolder, true);
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.FolderOpen, T("Open a folder", "Abrir una carpeta"),
                      tooltip: T("A folder with loose textures or mods in it.", "Una carpeta con texturas sueltas o mods dentro.")))
            fileDialog.OpenFolderDialog(T("Open a folder of make-up", "Abrir una carpeta de maquillaje"), (ok, folder) =>
            {
                if (!ok || string.IsNullOrEmpty(folder))
                    return;
                Cfg.LastImageFolder = folder;
                OpenMakeupMod(new[] { folder });
            }, StartFolder);
        ImGui.SameLine();
        if (Ui.IconButtonWithState(FontAwesomeIcon.Cubes, T("My Penumbra mods", "Mis mods de Penumbra"), makeupFrom == MakeupFrom.Installed,
                                   T("The mods you have in Penumbra that change a face or a face paint, whether they are on or not.",
                                     "Los mods que tienes en Penumbra que cambian una cara o una pintura facial, estén activados o no.")))
            SetMakeupSource(MakeupFrom.Installed);
        if (MakeupImport.FaceId(scan) is { } id)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Muted, TF("Your face: {0}", "Tu cara: {0}", FaceName(id)));
            Tooltip(id);
        }
    }

    private void SetMakeupSource(MakeupFrom from)
    {
        makeup.Close();
        ForgetMakeupPick();
        makeupFrom = from;
        makeupInstalledName = null;
    }

    private void OpenMakeupMod(IReadOnlyList<string> paths, InstalledMod? installed = null)
    {
        ForgetMakeupPick();
        makeupFrom = installed != null ? MakeupFrom.Installed : MakeupFrom.File;
        makeupInstalledName = installed?.Name;
        makeupSearch = string.Empty;
        makeup.Open(paths, MakeupImport.FaceId(Ws.Scan));
    }

    private void ForgetMakeupPick()
    {
        makeupLook = null;
        makeupColour = makeupShine = makeupRelief = null;
        makeupListed = false;
        makeupBare = null;
        makeupChoices = makeupChoices with { Texture = MakeupTexture.Auto };
    }

    private void PickMakeup(MakeupLook look, MakeupPiece? colour = null)
    {
        makeupLook = look;
        makeupColour = colour ?? look.Colour;
        makeupShine = look.Own(makeupColour, TextureRole.Mask);
        makeupRelief = look.Own(makeupColour, TextureRole.Normal);
        makeupBare = null;
    }

    private void DrawInstalledMods(BodyScan scan)
    {
        if (!plugin.Penumbra.Available)
        {
            Ui.Hint(T("Penumbra is not loaded.", "Penumbra no está cargado."));
            return;
        }
        if (makeup.Installed == null && !makeup.Listing && makeup.Error == null)
            ListInstalled();
        ImGui.SetNextItemWidth(-Ui.IconButtonWidth(FontAwesomeIcon.Sync) - ImGui.GetStyle().ItemSpacing.X);
        ImGui.InputTextWithHint("##mkModSearch", T("Search…", "Buscar…"), ref makeupModSearch, 80);
        ImGui.SameLine();
        using (ImRaii.Disabled(makeup.Listing))
            if (Ui.GhostButton("mkRefresh", FontAwesomeIcon.Sync, T("Look for mods again", "Volver a buscar mods")))
                ListInstalled();
        if (makeup.Listing)
        {
            Ui.Status(T("Looking through your mods…", "Buscando entre tus mods…"), StatusKind.Busy);
            return;
        }
        if (makeup.Installed is not { } mods)
        {
            if (makeup.Error is { } error)
                Ui.Status(error, StatusKind.Error, true);
            return;
        }
        var shown = mods.Where(m => Matches(m.Name, makeupModSearch)).ToList();
        ImGui.TextColored(Muted, TF("{0} mod(s) with faces or face paints", "{0} mod(s) con caras o pinturas faciales", shown.Count));
        foreach (var mod in shown)
            if (ImGui.Selectable($"{mod.Name}##{mod.Folder}"))
            {
                OpenMakeupMod(new[] { mod.Folder }, mod);
                break;
            }
    }

    private void ListInstalled()
    {
        if (plugin.Penumbra.Available)
            makeup.List(plugin.Penumbra.ModDirectory());
    }

    private static bool Matches(string text, string search) =>
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    private void DrawMakeupLooks(BodyScan scan)
    {
        if (makeupInstalledName != null)
        {
            if (Ui.GhostButton("mkBack", FontAwesomeIcon.ArrowLeft, T("Back to your mods", "Volver a tus mods")))
            {
                SetMakeupSource(MakeupFrom.Installed);
                return;
            }
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
        }
        if (makeup.Opening)
        {
            Ui.Status(T("Opening… (big archives take a little)", "Abriendo… (los archivos grandes tardan un poco)"), StatusKind.Busy, true);
            return;
        }
        if (makeup.PackName is not { } name)
        {
            if (makeup.Error is { } error)
                Ui.Status(error, StatusKind.Error, true);
            else
                Ui.Hint(T("Open a make-up mod or its loose textures.", "Abre un mod de maquillaje o sus texturas sueltas."));
            return;
        }
        ImGui.TextWrapped(name);
        if (!makeupListed)
        {
            makeupListed = true;
            if (makeup.Looks.FirstOrDefault(l => !l.Photo) is { } first)
                PickMakeup(first);
        }
        if (makeup.Problems.Count > 0)
        {
            Ui.Status(TF("{0} file(s) could not be read", "No se pudieron leer {0} archivo(s)", makeup.Problems.Count), StatusKind.Warning, true);
            Tooltip(string.Join("\n", makeup.Problems.Take(12)));
        }
        if (makeup.Looks.Count == 0)
        {
            Ui.Hint(T("There is no face texture or face paint in here.", "Aquí no hay ninguna textura de cara ni pintura facial."));
            return;
        }
        if (makeup.Looks.Count > 8)
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##mkSearch", T("Search…", "Buscar…"), ref makeupSearch, 80);
        }
        var face = MakeupImport.FaceId(scan);
        var single = makeup.Looks.Select(l => l.From).Distinct().Count() == 1;
        var number = 0;
        foreach (var group in makeup.Looks.Where(l => Matches($"{l.From} {l.Name}", makeupSearch)).GroupBy(l => l.From))
        {
            using var id = ImRaii.PushId(number++);
            var looks = group.ToList();
            if (!single && looks.Count > 1 &&
                !ImGui.CollapsingHeader($"{group.Key} ({looks.Count})###from", number == 1 || makeupSearch.Length > 0 || looks.Contains(makeupLook!) ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
                continue;
            for (var i = 0; i < looks.Count; i++)
            {
                using var row = ImRaii.PushId(i);
                DrawMakeupLook(looks[i], face);
            }
        }
    }

    private void DrawMakeupLook(MakeupLook look, string? face)
    {
        var mine = look.Colours.Any(c => c.For(face));
        using (ImRaii.PushColor(ImGuiCol.Text, Muted, look.Photo))
        {
            if (mine)
                Ui.Icon(FontAwesomeIcon.Check, Ui.Success);
            else
                Ui.Icon(look.Colour.FacePaint ? FontAwesomeIcon.PaintBrush : look.Photo ? FontAwesomeIcon.Camera : FontAwesomeIcon.Image, Muted);
            ImGui.SameLine();
            if (ImGui.Selectable(look.Name + "##look", look == makeupLook))
                PickMakeup(look);
        }
        var made = look.Colours.SelectMany(c => c.Faces).Distinct().ToList();
        Tooltip(look.Name + "\n" +
                (look.Photo ? T("It looks like a photo of the make-up, not a texture.", "Parece una foto del maquillaje, no una textura.")
                 : look.Colour.FacePaint ? T("Face paint", "Pintura facial")
                 : mine ? T("Made for your face.", "Hecho para tu cara.")
                 : made.Count > 0 ? TF("Made for: {0}", "Hecho para: {0}", string.Join(", ", made.Take(8).Select(FaceName)))
                 : T("A loose picture.", "Una imagen suelta.")));
    }

    private void DrawMakeupPick(BodyScan scan)
    {
        if (makeupFrom != MakeupFrom.Worn && makeupColour == null)
        {
            Ui.Hint(makeupFrom == MakeupFrom.Installed && makeupInstalledName == null
                        ? T("Choose a mod on the left.", "Elige un mod a la izquierda.") : T("Choose a make-up on the left.", "Elige un maquillaje a la izquierda."));
            return;
        }
        var pick = new MakeupPick(makeupFrom == MakeupFrom.Worn ? null : makeupColour, makeupShine, makeupRelief, makeupBareFile, scan);
        makeup.Want(pick);
        var work = makeup.Work;
        var ready = work != null && pick.Equals(makeup.Loaded);
        if (makeup.Error is { } error && !makeup.Loading)
            Ui.Callout(FontAwesomeIcon.TimesCircle, Ui.Danger, T("It could not be read", "No se pudo leer"), error);
        if (work == null)
        {
            if (makeup.Loading)
                Ui.Status(T("Comparing it with your face…", "Comparándolo con tu cara…"), StatusKind.Busy);
            if (makeup.Error != null && makeupBareFile != null && ImGui.SmallButton(T("Forget the bare face file", "Olvidar el archivo de cara limpia")))
                makeupBareFile = null;
            return;
        }

        var choices = makeupChoices with { Bare = makeupBare ?? work.Wearing };
        var settings = MathF.Max(S(300), ImGui.GetContentRegionAvail().X * 0.46f);
        var size = new Vector2(MathF.Max(S(140), ImGui.GetContentRegionAvail().X - settings - ImGui.GetStyle().ItemSpacing.X), ImGui.GetContentRegionAvail().Y);
        using (var shown = ImRaii.Child("##mkPreview", size, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            if (shown)
                DrawMakeupPreview(work, choices, ready);
        ImGui.SameLine();
        using var side = ImRaii.Child("##mkSettings", Vector2.Zero, false);
        if (side)
            DrawMakeupSettings(work, choices, ready, scan);
    }

    private void DrawMakeupPreview(MakeupWork work, MakeupChoices choices, bool ready)
    {
        var alone = makeupAlone ? 1 : 0;
        if (Ui.Segmented("mkView", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.User, T("On the face", "En la cara"), T("The make-up over the skin it will be painted on.", "El maquillaje sobre la piel en la que se va a pintar.")),
                (FontAwesomeIcon.Magic, T("Only the make-up", "Solo el maquillaje"), T("What was taken out, on a clear background.", "Lo que se ha sacado, sobre fondo transparente.")),
            }, ref alone, true))
            makeupAlone = alone == 1;
        if (!ready || makeup.Loading)
        {
            ImGui.SameLine();
            Ui.Spinner(Ui.Accent);
        }
        var only = makeupAlone;
        var wrap = makeupPicture.Show((work, choices, only), "SkinStudio make-up", () =>
        {
            makeupApart = work.Apart(choices);
            return work.Preview(choices, only);
        });
        if (wrap == null)
            return;
        var room = ImGui.GetContentRegionAvail();
        var fit = MathF.Min(room.X / wrap.Width, room.Y / wrap.Height);
        var shown = new Vector2(wrap.Width, wrap.Height) * MathF.Max(fit, 0.01f);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (room.X - shown.X) / 2);
        ImGui.Image(wrap.Handle, shown);
    }

    private void DrawMakeupSettings(MakeupWork work, MakeupChoices choices, bool ready, BodyScan scan)
    {
        var face = MakeupImport.FaceId(scan);
        if (makeupFrom == MakeupFrom.Worn)
            ImGui.TextWrapped(T("The make-up on your face now", "El maquillaje que llevas en la cara"));
        else
        {
            ImGui.TextWrapped(makeupLook!.Name);
            DrawMakeupMadeFor(face);
        }
        ImGui.TextColored(Muted, $"{work.Size.Width}×{work.Size.Height}");
        if (work.Wearing && makeupFrom != MakeupFrom.Worn)
        {
            ImGui.SameLine();
            Ui.Chip(T("You are wearing it", "Lo llevas puesto"), Ui.Success, FontAwesomeIcon.Check);
        }
        DrawMakeupWarnings(work, choices);

        Ui.Section(T("Make-up", "Maquillaje"), FontAwesomeIcon.Magic);
        var whole = work.KeepsWhole(choices);
        if (!work.TakenAsOverlay(choices))
        {
            var bring = whole ? 1 : 0;
            if (Ui.Segmented("mkWhole", new (FontAwesomeIcon?, string, string?)[]
                {
                    (FontAwesomeIcon.Magic, T("Only the make-up", "Solo el maquillaje"),
                     T("Takes the make-up out of the skin and leaves your own face under it.", "Saca el maquillaje de la piel y deja tu propia cara debajo.")),
                    (FontAwesomeIcon.User, T("The whole face", "La cara entera"),
                     T("Brings the mod's face as it is, skin included, as one layer to paint on, erase and recolour. Good when the make-up doesn't come out clean.",
                       "Trae la cara del mod tal cual, con su piel, como una sola capa para pintar, borrar y cambiar de color. Va bien si el maquillaje no sale limpio.")),
                }, ref bring, true))
                makeupChoices = makeupChoices with { Whole = bring == 1 };
        }
        var parts = work.HasParts && choices.ByParts && !whole;
        void Strength(string label, float now, Func<MakeupChoices, float, MakeupChoices> set)
        {
            MakeupSlider(label, now * 100, 0, 100, "%.0f%%", v => makeupChoices = set(makeupChoices, v / 100));
            Tooltip(T("How strong it starts; the preview shows it. It can still be changed afterwards, as the opacity of its layer.",
                      "Con qué intensidad empieza; se ve en la vista previa. Después se puede seguir cambiando: es la opacidad de su capa."));
        }
        if (parts)
        {
            Strength(T("Eyes", "Ojos"), choices.EyesStrength, (c, v) => c with { EyesStrength = v });
            Strength(T("Lips", "Labios"), choices.LipsStrength, (c, v) => c with { LipsStrength = v });
        }
        Strength(parts ? T("The rest", "El resto") : T("Strength", "Intensidad"), choices.RestStrength, (c, v) => c with { RestStrength = v });
        if (work.HasParts && !whole)
        {
            Check(T("Eyes, lips and the rest apart", "Ojos, labios y el resto por separado"), makeupChoices.ByParts, v => makeupChoices = makeupChoices with { ByParts = v },
                  T("Makes a layer for each, so you can soften only the eyes, recolour only the lips or delete one of them.",
                    "Hace una capa para cada uno, para suavizar solo los ojos, cambiar el color solo de los labios o borrar alguno."));
        }
        if (!whole)
            Check(T("Take off the make-up you are wearing", "Quitar el maquillaje que llevas puesto"), choices.Bare, v => makeupBare = v,
                  T("Paints the bare face under the make-up. It is needed when your face texture already has make-up, or lowering the opacity would show that one.",
                    "Pinta la cara limpia debajo del maquillaje. Hace falta si tu textura de cara ya lleva maquillaje; si no, al bajar la opacidad se vería ese."));

        DrawMakeupExtras(work);

        if (!work.TakenAsOverlay(choices) && !whole)
        {
            Ui.Section(T("How it is taken out", "Cómo se saca"), FontAwesomeIcon.Cut);
            MakeupSlider(T("Ignore changes under", "Ignorar cambios menores de"), makeupChoices.Threshold, 0, MakeupExtract.MaxThreshold, "%.0f", v => makeupChoices = makeupChoices with { Threshold = v });
            Tooltip(T("Leaves out small differences with the bare face. Raise it if skin shading comes along; lower it if a soft blush is lost.",
                      "Deja fuera las diferencias pequeñas con la cara limpia. Súbelo si se cuela sombreado de la piel; bájalo si se pierde un colorete suave."));
            Check(T("Ignore a different skin tone", "Ignorar otro tono de piel"), makeupChoices.MatchTone, v => makeupChoices = makeupChoices with { MatchTone = v },
                  T("The mod may be painted on lighter or darker skin than the face it is compared with: that is not taken for make-up.",
                    "El mod puede estar pintado sobre una piel más clara o más oscura que la cara con la que se compara: eso no se toma por maquillaje."));
            DrawMakeupCompare(work, choices);
        }
        if (makeupFrom != MakeupFrom.Worn && makeupColour is { FacePaint: false, File.GamePath.Length: 0 })
        {
            ImGui.TextUnformatted(T("This picture is", "Esta imagen es"));
            var kind = work.TakenAsOverlay(choices) ? 1 : 0;
            if (Ui.Segmented("mkKind", new (FontAwesomeIcon?, string, string?)[]
                {
                    (null, T("A whole face", "Una cara entera"), T("The skin is in the picture too: the make-up is taken out of it.", "La piel también está en la imagen: se saca el maquillaje de ella.")),
                    (null, T("Only make-up", "Solo maquillaje"), T("Make-up on a clear background: it is used as it is.", "Maquillaje sobre fondo transparente: se usa tal cual.")),
                }, ref kind, true))
                makeupChoices = makeupChoices with { Texture = kind == 1 ? MakeupTexture.OnlyMakeup : MakeupTexture.WholeFace };
        }

        ImGui.Dummy(Ui.S(0, 6));
        var busy = makeupMaking != null;
        var nothing = work.Empty && !choices.Bare && !work.HasShine && !work.HasRelief;
        using (ImRaii.Disabled(!ready || busy || nothing))
        {
            if (Ui.Button(FontAwesomeIcon.PaintBrush, busy ? T("Adding…", "Añadiendo…") : T("Edit it here", "Editarlo aquí"), true,
                          T("Adds it to your layers and opens the editor in this window: brushes, eraser, colours and strength, on the texture or on your face in 3D.",
                            "Lo añade a tus capas y abre el editor en esta ventana: pinceles, borrador, colores e intensidad, en la textura o en tu cara en 3D.")))
                AddMakeup(work, choices, scan, true);
            ImGui.SameLine();
            if (Ui.Button(FontAwesomeIcon.Plus, T("Add to my layers", "Añadir a mis capas")))
                AddMakeup(work, choices, scan, false);
        }
        Tooltip(T("Adds it as a group of layers you can edit like any other: opacity, colour, brush, eraser… Ctrl+Z takes it back.",
                  "Lo añade como un grupo de capas que puedes editar como cualquier otra: opacidad, color, pincel, borrador… Ctrl+Z lo deshace."));
    }

    private void DrawMakeupMadeFor(string? face)
    {
        if (makeupLook is not { } look || makeupColour is not { } colour)
            return;
        if (colour.FacePaint)
            Ui.Chip(T("Face paint", "Pintura facial"), Ui.Ink, FontAwesomeIcon.PaintBrush);
        else if (look.Colours.Count > 1)
        {
            using var combo = ImRaii.Combo(Field(T("Made for", "Hecho para")), string.Join(", ", colour.Faces.Select(FaceName)));
            if (!combo)
                return;
            for (var i = 0; i < look.Colours.Count; i++)
            {
                var c = look.Colours[i];
                if (ImGui.Selectable($"{string.Join(", ", c.Faces.Select(FaceName))}{(c.For(face) ? " ✓" : string.Empty)}##{i}", c == colour))
                    PickMakeup(look, c);
            }
        }
        else if (colour.For(face))
            Ui.Chip(T("Made for your face", "Hecho para tu cara"), Ui.Success, FontAwesomeIcon.Check);
        else if (colour.Faces.Count > 0)
            Ui.Chip(TF("Made for {0}", "Hecho para {0}", string.Join(", ", colour.Faces.Take(3).Select(FaceName))), Ui.Warning, null,
                    T("The faces since Dawntrail share their layout, so it usually fits, but the eyes and lips may be a little off.",
                      "Las caras desde Dawntrail comparten la disposición, así que suele encajar, pero los ojos y los labios pueden quedar algo desplazados."));
    }

    private void DrawMakeupWarnings(MakeupWork work, MakeupChoices choices)
    {
        if (makeupColour is { Old: true } || makeupApart > MakeupWork.MaxApart)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("It may not fit", "Puede que no encaje"),
                       T("Its skin is very different from your face's: it may be made for faces from before Dawntrail (whose textures had another layout) or for another kind of face. Look at the preview; if the eyes and mouth are out of place, it won't work on your face.",
                         "Su piel es muy distinta de la de tu cara: puede estar hecho para las caras de antes de Dawntrail (cuyas texturas tenían otra disposición) o para otro tipo de cara. Mira la vista previa; si los ojos y la boca no están en su sitio, no servirá en tu cara."));
        else if (work.Empty)
            Ui.Callout(FontAwesomeIcon.InfoCircle, Ui.Accent, T("No make-up found", "No hay maquillaje"),
                       work.ComparedWith(choices) == MakeupCompare.Worn
                           ? T("It is the same as the face it is compared with. Compare it with the game's face or with a file of the same face without make-up.",
                               "Es igual que la cara con la que se compara. Compárala con la cara del juego o con un archivo de la misma cara sin maquillaje.")
                           : T("It is the same as the bare face, at least over the limit below.", "Es igual que la cara limpia, al menos por encima del límite de abajo."));
    }

    private void DrawMakeupExtras(MakeupWork work)
    {
        if (makeupLook is not { } look || makeupColour is not { } colour || makeupFrom == MakeupFrom.Worn)
            return;
        void Choose(string label, string tip, TextureRole role, MakeupPiece? now, Action<MakeupPiece?> set, bool changes)
        {
            var all = look.With(colour, role);
            if (all.Count == 0)
                return;
            string Called(MakeupPiece p) => p.File.Option.Length > 0 ? p.File.Option : Path.GetFileNameWithoutExtension(p.File.Name);
            using (var combo = ImRaii.Combo(Field(label), now == null ? T("None", "Ninguno") : Called(now)))
                if (combo)
                {
                    if (ImGui.Selectable(T("None", "Ninguno"), now == null))
                        set(null);
                    for (var i = 0; i < all.Count; i++)
                        if (ImGui.Selectable($"{Called(all[i])}##{i}", all[i] == now))
                            set(all[i]);
                }
            Tooltip(tip);
            if (now != null && !changes && !makeup.Loading)
                Ui.Hint(T("Your face already has it, or there is nothing to compare it with.", "Tu cara ya lo tiene, o no hay con qué compararlo."));
        }
        Choose(T("Shine", "Brillo"), T("The mod's own finish (glossy lips, matte skin…), added as shine layers.", "El acabado del mod (labios brillantes, piel mate…), añadido como capas de brillo."),
               TextureRole.Mask, makeupShine, v => makeupShine = v, work.HasShine);
        Choose(T("Relief", "Relieve"), T("The mod's own normal map, added as a relief layer with only what it changes.", "El normal map del mod, añadido como una capa de relieve solo con lo que cambia."),
               TextureRole.Normal, makeupRelief, v => makeupRelief = v, work.HasRelief);
    }

    private void DrawMakeupCompare(MakeupWork work, MakeupChoices choices)
    {
        ImGui.TextUnformatted(T("Compare with", "Comparar con"));
        var with = work.ComparedWith(choices);
        var at = with == MakeupCompare.Game ? 0 : with == MakeupCompare.Worn ? 1 : 2;
        var before = at;
        if (Ui.Segmented("mkWith", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Gamepad, T("The game's face", "La cara del juego"), T("Your face as the game has it, without mods.", "Tu cara como viene en el juego, sin mods.")),
                (FontAwesomeIcon.User, T("The face I'm wearing", "La cara que llevo"),
                 T("Good when you wear a skin mod without make-up and this make-up is made for it.", "Va bien si llevas un mod de piel sin maquillaje y este maquillaje está hecho para él.")),
                (FontAwesomeIcon.File, T("A file…", "Un archivo…"),
                 T("A texture of the same face without make-up. Many mods come with one, and it gives the cleanest result.", "Una textura de la misma cara sin maquillaje. Muchos mods traen una, y es la que mejor resultado da.")),
            }, ref at, true) || at == 2 && before == 2 && makeupBareFile != null && ImGui.SmallButton(T("Another file…", "Otro archivo…")))
        {
            if (at == 2 && (makeupBareFile == null || before == 2))
                fileDialog.OpenFileDialog(T("A face without make-up", "Una cara sin maquillaje"), PictureFilter(LayerKind.Color), (ok, files) =>
                {
                    if (!ok || files.Count == 0)
                        return;
                    Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
                    makeupBareFile = files[0];
                    makeupChoices = makeupChoices with { Compare = MakeupCompare.File };
                }, 1, StartFolder, true);
            else
                makeupChoices = makeupChoices with { Compare = at == 0 ? MakeupCompare.Game : at == 1 ? MakeupCompare.Worn : MakeupCompare.File };
        }
        if (with == MakeupCompare.File && makeupBareFile != null)
            ImGui.TextColored(Muted, Path.GetFileName(makeupBareFile));
        if (!work.HasGame)
            Ui.Hint(T("The game's own face could not be read.", "No se pudo leer la cara propia del juego."));
    }

    private static void Check(string label, bool on, Action<bool> set, string tip)
    {
        if (ImGui.Checkbox(label, ref on))
            set(on);
        Tooltip(tip);
    }

    private static void MakeupSlider(string label, float value, float min, float max, string format, Action<float> set)
    {
        if (Ui.Slider(Field(label), ref value, min, max, format))
            set(Math.Clamp(value, min, max));
    }

    private void AddMakeup(MakeupWork work, MakeupChoices choices, BodyScan scan, bool edit)
    {
        var face = MakeupImport.FaceOf(scan)!.Key;
        if (choices.Bare && Layers.Any(l => l is { Makeup: MakeupPart.Bare, Visible: true } && l.GroupKey == face))
            choices = choices with { Bare = false };
        makeupAdding = (makeupFrom == MakeupFrom.Worn ? T("My make-up", "Mi maquillaje") : MakeupName(), choices, face, edit);
        // What to compare it with, and what to do with what is worn, depend on each make-up.
        Cfg.Makeup = makeupChoices with { Compare = MakeupCompare.Auto, Texture = MakeupTexture.Auto, Bare = false };
        plugin.SaveConfig();
        makeupMaking = Task.Run(() => work.Layers(choices));
    }

    private string MakeupName()
    {
        var name = makeupLook!.Name;
        if (name.Length < 4 && makeupLook.From.Length > 0)
            name = $"{makeupLook.From.Split('/')[^1]} {name}";
        return name.Length > 48 ? name[..48] : name;
    }

    /// <summary>Turns what was made in the background into layers.</summary>
    private void FinishMakeup()
    {
        if (makeupMaking is not { IsCompleted: true } made || makeupAdding is not { } adding)
            return;
        makeupMaking = null;
        makeupAdding = null;
        if (!made.IsCompletedSuccessfully)
        {
            DiagLog.Warning(made.Exception!, "Body Studio: could not add the make-up");
            Plugin.Notify(TF("Could not add the make-up: {0}", "No se pudo añadir el maquillaje: {0}", made.Exception!.GetBaseException().Message), true);
            return;
        }
        if (Ws.Group(adding.Face) is not { } group)
        {
            Plugin.Notify(T("Your face changed meanwhile. Add the make-up again.", "Tu cara ha cambiado mientras tanto. Vuelve a añadir el maquillaje."), true);
            return;
        }
        List<Layer> layers;
        try
        {
            layers = made.Result.Select(m => MakeupToLayer(m, group, adding.Name, adding.Choices.Strength(m.Part))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagLog.Warning(ex, "Body Studio: could not write the make-up");
            Plugin.Notify(T("Couldn't save the make-up's picture in the plugin's folder.", "No se pudo guardar la imagen del maquillaje en la carpeta del plugin."), true);
            return;
        }
        if (layers.Count == 0)
        {
            Plugin.Notify(T("There is no make-up left to add with these settings.", "Con estos ajustes no queda maquillaje que añadir."), true);
            return;
        }
        StartWithSaved(LookUse.Makeup, layers);
        var key = LayerGroups.NewGroup(Layers, layers, adding.Name);
        if (Layers.All(l => LayerGroups.KeyOf(l).Length == 0 || LayerGroups.NameOf(LayerGroups.Members(Layers, LayerGroups.KeyOf(l))) != adding.Name))
            LayerGroups.Rename(layers, adding.Name);
        if (layers[0].Makeup == MakeupPart.Bare || layers[0].Makeup == MakeupPart.Face && Layers.All(l => l.Makeup == MakeupPart.None || l.GroupKey != group.Key))
            Ed.AddBelow(layers);
        else
            Ed.Add(layers);
        foreach (var l in layers.Where(l => l.Image == null))
            _ = Ws.Pictures.Load(l);
        openGroups.Add(key);
        SelectGroup(key, layers);
        viewKind = LayerKind.Color;
        if (adding.Edit && makeupOpen)
        {
            OpenFaceEditor();
            SelectFaceLayer(layers.FirstOrDefault(l => l.Makeup == MakeupPart.Eyes) ?? layers.LastOrDefault(l => l.Kind == LayerKind.Color) ?? layers[^1]);
            return;
        }
        Plugin.Notify(TF("Make-up added in {0} layer(s): change the opacity of each one in the layer list.",
                         "Maquillaje añadido en {0} capa(s): cambia la opacidad de cada una en la lista de capas.", layers.Count), false);
    }

    private Layer MakeupToLayer(MakeupLayer made, SkinGroup group, string name, float strength)
    {
        var id = Guid.NewGuid();
        var layer = new Layer
        {
            Id = id,
            Name = name + " · " + MakeupPartName(made),
            Makeup = made.Part,
            Kind = made.Part switch { MakeupPart.Relief => LayerKind.Normal, MakeupPart.Shine => LayerKind.Mask, _ => LayerKind.Color },
            Blend = BlendMode.Normal,
            GroupKey = group.Key,
            Mode = PlacementMode.Uv,
            Center = new Vector2(0.5f, 0.5f),
            Size = Vector2.One,
            Channel = made.Channel,
            Opacity = strength,
        };
        if (made.Part == MakeupPart.Relief)
            layer.ImagePath = MakeupFiles.Write(made.Image);
        else
        {
            layer.Painted = true;
            layer.Image = made.Image;
            layer.ImagePath = Ws.Paintings.FileOf(id);
        }
        return layer;
    }

    private static string MakeupPartName(MakeupLayer made) => made.Part switch
    {
        MakeupPart.Bare => T("bare face", "cara limpia"),
        MakeupPart.Eyes => T("eyes", "ojos"),
        MakeupPart.Lips => T("lips", "labios"),
        MakeupPart.Shine => T("shine", "brillo") + $" ({ChannelName(made.Channel)})",
        MakeupPart.Relief => T("relief", "relieve"),
        MakeupPart.Face => T("whole face", "cara entera"),
        _ => T("make-up", "maquillaje"),
    };

    /// <summary>A face as people call it: "Miqo'te F, face 1", from "c0801f0001".</summary>
    private static string FaceName(string id)
    {
        if (id.Length != 10 || !int.TryParse(id.AsSpan(1, 2), out var body) || !int.TryParse(id.AsSpan(6, 4), out var face))
            return id;
        var race = ((body + 1) / 2) switch
        {
            1 => "Midlander",
            2 => "Highlander",
            3 => "Elezen",
            4 => "Miqo'te",
            5 => "Roegadyn",
            6 => "Lalafell",
            7 => "Au Ra",
            8 => "Hrothgar",
            9 => "Viera",
            _ => id[..5],
        };
        return TF("{0} {1}, face {2}", "{0} {1}, cara {2}", race, body % 2 == 0 ? "♀" : "♂", face);
    }
}
