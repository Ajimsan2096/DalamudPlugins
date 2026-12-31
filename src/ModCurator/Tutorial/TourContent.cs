using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Interface;
using ModCurator.Windows;
using static ModCurator.Text;
using Tab = ModCurator.Windows.MainWindow.Tab;

namespace ModCurator.Tutorial;

/// <summary>Which window a bubble points at (the tour opens it).</summary>
public enum TourWindow
{
    /// <summary>No window: the bubble is shown in the middle of the screen.</summary>
    None,
    Main,
    Preview,
}

/// <summary>One bubble of a guided tour.</summary>
/// <param name="Title">Bubble title.</param>
/// <param name="Body">Explanation (wrapped).</param>
/// <param name="Section">Section of the main window to open when the step starts (the main window is opened).</param>
/// <param name="Sub">Sub-tab of that section to select, or null.</param>
/// <param name="Anchor">UI element to highlight (see <see cref="TutorialService.Anchor"/>), or null.</param>
/// <param name="TryIt">Optional small task ("Try it: ..."): shown with a check mark once <see cref="Done"/> is true.</param>
/// <param name="Done">Condition for <see cref="TryIt"/>.</param>
public sealed record TourStep(
    string Title,
    string Body,
    Tab? Section = null,
    string? Sub = null,
    string? Anchor = null,
    string? TryIt = null,
    Func<Plugin, bool>? Done = null)
{
    public TourWindow Window => Section != null || Anchor != null ? TourWindow.Main : TourWindow.None;
}

/// <summary>A guided tour: an id (for /curator tour and the settings), a name, an icon and its steps.</summary>
public sealed record Tour(string Id, string Name, FontAwesomeIcon Icon, IReadOnlyList<TourStep> Steps);

/// <summary>One-time hint, shown the first time something happens (or an offer to start a tour).</summary>
public sealed record Tip(string Id, string Title, string Body, TourWindow Window = TourWindow.None, string? Anchor = null,
                         string? OfferTour = null);

/// <summary>
/// All the texts of the guided tours and tips. They are built in the interface language (and built again when it
/// changes), so a tour started in one language follows a language change at once.
/// </summary>
public static class TourContent
{
    public const string MainTourId = "main";
    public const string IssuesTourId = "issues";
    public const string ModsTourId = "mods";
    public const string FoldersTourId = "folders";
    public const string CollectionsTourId = "collections";
    public const string WardrobeTourId = "wardrobe";
    public const string DesignsTourId = "designs";
    public const string ToolsTourId = "tools";
    public const string SettingsTourId = "settings";

    public const string FirstPreviewTip = "first.preview";
    public const string FirstUndoTip = "first.undo";

    /// <summary>The tour offered (and started by the header button) in each section.</summary>
    public static string? TourFor(Tab section) => section switch
    {
        Tab.Home or Tab.Guide => MainTourId,
        Tab.Issues => IssuesTourId,
        Tab.Mods => ModsTourId,
        Tab.Folders => FoldersTourId,
        Tab.Collections => CollectionsTourId,
        Tab.Wardrobe => WardrobeTourId,
        Tab.Designs or Tab.Automation => DesignsTourId,
        Tab.Tools => ToolsTourId,
        Tab.Settings => SettingsTourId,
        _ => null,
    };

    /// <summary>Id of the tip that offers a tour.</summary>
    public static string OfferId(string tourId) => "offer." + tourId;

    private static UiLang builtFor = (UiLang)(-1);
    private static IReadOnlyList<Tour> tours = Array.Empty<Tour>();
    private static Dictionary<string, Tip> tips = new();

    /// <summary>Every tour, in the order shown in the settings.</summary>
    public static IReadOnlyList<Tour> Tours
    {
        get
        {
            Build();
            return tours;
        }
    }

    public static Tour? Get(string id) => Tours.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static Tip? GetTip(string id)
    {
        Build();
        if (tips.TryGetValue(id, out var tip))
            return tip;
        // Offers are made from the tour they offer.
        if (id.StartsWith("offer.", StringComparison.Ordinal) && Get(id[6..]) is { } tour)
            return Offer(tour);
        return null;
    }

    private static void Build()
    {
        if (builtFor == Text.Language)
            return;
        builtFor = Text.Language;
        tours = new[] { BuildMain(), BuildIssues(), BuildMods(), BuildFolders(), BuildCollections(), BuildWardrobe(), BuildDesigns(), BuildTools(), BuildSettings() };
        tips = BuildTips().ToDictionary(t => t.Id);
    }

    private static Tip Offer(Tour tour) => tour.Id == MainTourId
        ? new Tip(OfferId(tour.Id), T("New to Mod Curator?", "¿Primera vez en Mod Curator?"),
                  T("Want a guided tour? Bubbles point at each part of the window and explain what it does and what every button is for. About two minutes; you can skip it at any moment.",
                    "¿Quieres una visita guiada? Unas burbujas señalan cada parte de la ventana y explican para qué sirve y qué hace cada botón. Unos dos minutos; puedes saltarla en cualquier momento."),
                  TourWindow.Main, "main.window", tour.Id)
        : new Tip(OfferId(tour.Id), TF("First time in {0}?", "¿Primera vez en {0}?", tour.Name),
                  TF("A short tour of this section shows every button and what it does ({0} steps).",
                     "Una visita corta por esta sección te enseña cada botón y lo que hace ({0} pasos).", tour.Steps.Count),
                  TourWindow.Main, "header.tour", tour.Id);

    // ================================================================== main tour

    private static Tour BuildMain() => new(MainTourId, T("Mod Curator", "Mod Curator"), FontAwesomeIcon.Home, new TourStep[]
    {
        new(T("Welcome to Mod Curator!", "¡Bienvenido a Mod Curator!"),
            T("This tour shows you around the whole window: each section, the buttons that are always there, and how changes work.\n\nMove with Next / Back, or press “Skip tour” at any time. You can start it again with /curator tour, from Settings › Guided tours, or with the graduation cap next to each section's title (that one starts the tour of that section).",
              "Esta visita te enseña toda la ventana: cada sección, los botones que siempre están y cómo funcionan los cambios.\n\nAvanza con Siguiente / Atrás, o pulsa “Saltar visita” cuando quieras. Puedes volver a empezarla con /curator tour, desde Ajustes › Visitas guiadas o con el birrete junto al título de cada sección (ese empieza la visita de esa sección)."),
            Tab.Home, Anchor: "main.window"),
        new(T("It only reads until you say so", "Solo lee hasta que tú digas"),
            T("Mod Curator reads Penumbra and Glamourer through their official APIs and looks inside your mod files, but it changes nothing on its own.\n\nEvery change (moving, renaming, disabling, converting hair…) is shown first in a preview window, where you pick what to apply. And everything can be undone later, even after restarting the game.",
              "Mod Curator lee Penumbra y Glamourer por sus APIs oficiales y mira dentro de los archivos de tus mods, pero no cambia nada por su cuenta.\n\nCada cambio (mover, renombrar, desactivar, convertir pelo…) se enseña antes en una ventana de vista previa, donde eliges qué aplicar. Y todo se puede deshacer después, incluso tras reiniciar el juego."),
            Tab.Home, Anchor: "section"),
        new(T("The sidebar", "La barra lateral"),
            T("Sections grouped by plugin: Penumbra (mods, folders, collections) and Glamourer (wardrobe, designs, automation). A section is dimmed while its plugin isn't loaded.\n\nThe number on the right of an entry is how many things are pending there, coloured by the worst one: red = problem, orange = warning, blue = suggestion.",
              "Secciones agrupadas por plugin: Penumbra (mods, carpetas, colecciones) y Glamourer (vestidor, diseños, automatización). Una sección se ve apagada mientras su plugin no está cargado.\n\nEl número a la derecha de cada entrada es cuánto hay pendiente allí, con el color del más grave: rojo = problema, naranja = aviso, azul = sugerencia."),
            Tab.Home, Anchor: "sidebar"),
        new(T("Home", "Inicio"),
            T("A summary of Penumbra and Glamourer: versions, how many mods and designs, the tidiness score and statistics (disk use, heaviest mods, authors, races…).\n\n“What to look at first” lists the most important kinds of issue: click one to jump to it, with its fix. “See all issues” opens the full list.",
              "Un resumen de Penumbra y Glamourer: versiones, cuántos mods y diseños, la nota de orden y estadísticas (espacio en disco, mods más pesados, autores, razas…).\n\n“Qué mirar primero” muestra los tipos de pendiente más importantes: pulsa uno para ir a él, con su arreglo. “Ver todos los pendientes” abre la lista completa."),
            Tab.Home, Anchor: "home.first"),
        new(T("Problems, warnings, suggestions and reminders", "Problemas, avisos, sugerencias y recordatorios"),
            T("Each thing Mod Curator finds has a severity:\n• Problem (red): something is broken or doesn't work.\n• Warning (orange): it works, but will cause trouble.\n• Suggestion (blue): tidier this way.\n• Reminder (bell): just something to keep in mind; it never lowers the score.\n\nIf you do something on purpose, “Ignore” it and it stops counting.",
              "Cada cosa que encuentra Mod Curator tiene una gravedad:\n• Problema (rojo): algo está roto o no funciona.\n• Aviso (naranja): funciona, pero dará guerra.\n• Sugerencia (azul): así queda más ordenado.\n• Recordatorio (campana): solo algo a tener en cuenta; nunca baja la nota.\n\nSi algo lo haces a propósito, “Ignóralo” y deja de contar."),
            Tab.Home, Anchor: "home.allissues"),
        new(T("Mods", "Mods"),
            T("Every Penumbra mod in a table: what it changes, its folder, size, author, the folder it should go to and whether it is on in your collection. Select mods and move them to their suggested folder in one go.",
              "Todos los mods de Penumbra en una tabla: qué cambian, su carpeta, tamaño, autor, la carpeta donde deberían ir y si están activos en tu colección. Selecciona mods y muévelos a su carpeta sugerida de una vez."),
            Tab.Mods, Anchor: "nav." + Tab.Mods),
        new(T("Folders", "Carpetas"),
            T("“Organize” learns what each of your folders is for and puts every mod in the right one, showing the resulting tree before anything moves. “Current folders” shows what each folder holds now. Big or mixed folders can be split into subfolders.",
              "“Ordenar” aprende para qué usas cada carpeta y pone cada mod en la suya, enseñando el árbol resultante antes de mover nada. “Carpetas actuales” muestra qué tiene ahora cada carpeta. Las carpetas grandes o mezcladas se pueden dividir en subcarpetas."),
            Tab.Folders, Anchor: "nav." + Tab.Folders),
        new(T("Collections", "Colecciones"),
            T("Penumbra's collections as cards: who uses each one (you, Base, interface…), how many mods it enables and what it inherits. Warns about collections nothing uses, generic names and long inheritance chains.",
              "Las colecciones de Penumbra como tarjetas: quién usa cada una (tú, Base, interfaz…), cuántos mods activa y de cuál hereda. Avisa de colecciones que nada usa, nombres genéricos y herencias largas."),
            Tab.Collections, Anchor: "nav." + Tab.Collections),
        new(T("Wardrobe", "Vestidor"),
            T("Your Glamourer designs as cards with a picture, by folder. Click a picture to try a design on, “Wear this” to keep it, star your favourites, take the pictures in the game's fitting room, compare two designs or make a collage.",
              "Tus diseños de Glamourer como tarjetas con foto, por carpetas. Pulsa una foto para probarte un diseño, “Ponérmelo” para quedártelo, marca favoritos con la estrella, haz las fotos en el probador del juego, compara dos diseños o haz un collage."),
            Tab.Wardrobe, Anchor: "nav." + Tab.Wardrobe),
        new(T("Designs and automation", "Diseños y automatización"),
            T("Designs: the list of designs with their type, folder, tags and mods, and “Organize” to sort them into folders by type and race. Automation: Glamourer's automation sets, which are on and which designs they use.",
              "Diseños: la lista de diseños con su tipo, carpeta, etiquetas y mods, y “Ordenar” para colocarlos en carpetas por tipo y raza. Automatización: los sets de automatización de Glamourer, cuáles están activos y qué diseños usan."),
            Tab.Designs, Anchor: "nav." + Tab.Designs),
        new(T("Tools", "Herramientas"),
            T("The Dawntrail hair converter (for hair mods made before Dawntrail) and its backups, the fitting room used for pictures, and “What you share”: how heavy your look is for others with Player Sync or Lightless.",
              "El conversor de pelo Dawntrail (para mods de pelo de antes de Dawntrail) y sus copias, el probador que se usa para las fotos y “Lo que compartes”: cuánto pesa tu aspecto para los demás con Player Sync o Lightless."),
            Tab.Tools, Anchor: "nav." + Tab.Tools),
        new(T("Each section's header", "La cabecera de cada sección"),
            T("Title and a line about the section. On the right, a coloured button with the section's pending issues takes you to its Issues tab, where each one has its fix.\n\nThe graduation cap next to the title starts the guided tour of that section: every button of it, step by step.",
              "Título y una línea sobre la sección. A la derecha, un botón de color con lo pendiente de la sección te lleva a su pestaña Pendientes, donde cada cosa tiene su arreglo.\n\nEl birrete junto al título empieza la visita guiada de esa sección: cada botón, paso a paso."),
            Tab.Mods, Anchor: "header.tour"),
        new(T("The preview window", "La ventana de vista previa"),
            T("Every button that changes something (“Move…”, “Rename…”, “Split into subfolders…”, “Apply…”) opens a preview first: the full list of changes, with a filter and pages for long lists.\n\nTick or untick each change, a page or all of them, edit the destination where allowed, then “Apply” or “Cancel”. Nothing happens until you apply.",
              "Cada botón que cambia algo (“Mover…”, “Renombrar…”, “Dividir en subcarpetas…”, “Aplicar…”) abre antes una vista previa: la lista completa de cambios, con filtro y páginas para las listas largas.\n\nMarca o desmarca cada cambio, una página o todos, edita el destino donde se pueda, y luego “Aplicar” o “Cancelar”. No pasa nada hasta que aplicas."),
            Tab.Mods, Anchor: "main.window"),
        new(T("Analysis", "Análisis"),
            T("The dot and the text say when the results are from (green: up to date, orange: something changed since, blue: analysing, red: error). “Analyse” reads everything again (also /curator scan).\n\nWith “Auto” on, Mod Curator analyses by itself a moment after you install, move or change mods or edit designs, and tells you where a new mod would go.",
              "El punto y el texto dicen de cuándo son los resultados (verde: al día, naranja: algo ha cambiado, azul: analizando, rojo: error). “Analizar” lo vuelve a leer todo (también /curator scan).\n\nCon “Auto” activado, Mod Curator analiza solo poco después de instalar, mover o cambiar mods o editar diseños, y te dice dónde iría un mod nuevo."),
            Anchor: "bottom.analyse"),
        new(T("Undo", "Deshacer"),
            T("Every change made from Mod Curator is saved here, one list per kind: mod moves, renames, disabled mods, design moves, renames, removed associations and deleted designs. Undoing one kind never touches the others (undoing a move only puts the folder back).\n\nThe history is kept on disk, so it is still there after restarting the game. Tasks in progress (moving, hair, pictures) show as small bars next to it.",
              "Cada cambio hecho desde Mod Curator se guarda aquí, una lista por tipo: movimientos de mods, renombrados, mods desactivados, movimientos de diseños, renombrados, asociaciones quitadas y diseños borrados. Deshacer un tipo nunca toca los demás (deshacer un movimiento solo devuelve la carpeta).\n\nEl historial se guarda en disco, así que sigue ahí tras reiniciar el juego. Las tareas en curso (mover, pelo, fotos) se ven como barritas al lado."),
            Anchor: "bottom.undo"),
        new(T("Settings", "Ajustes"),
            T("Interface language (English, Español, Deutsch, Français, 日本語), automatic analysis and notices, your folder names and sizes, the races you play, what you ignored, the limits for sync plugins… and these guided tours and tips.",
              "Idioma de la interfaz (English, Español, Deutsch, Français, 日本語), análisis y avisos automáticos, los nombres y tamaños de tus carpetas, las razas que juegas, lo que has ignorado, los límites para los plugins de sincronización… y estas visitas guiadas y consejos."),
            Tab.Settings, Anchor: "settings.tutorial"),
        new(T("Guide", "Guía"),
            T("Short rules to keep Penumbra and Glamourer tidy as they grow: folders, names, collections and priorities, designs, what to check when installing a mod, and maintenance.\n\nThat's the tour! Each section has its own, with every button explained: start one below, or later with the graduation cap next to a section's title.",
              "Reglas cortas para tener Penumbra y Glamourer en orden cuando crecen: carpetas, nombres, colecciones y prioridades, diseños, qué mirar al instalar un mod y mantenimiento.\n\n¡Eso es todo! Cada sección tiene su propia visita, con cada botón explicado: empieza una abajo, o más tarde con el birrete junto al título de una sección."),
            Tab.Guide, Anchor: "nav." + Tab.Guide),
    });

    // ================================================================== issues

    private static Tour BuildIssues() => new(IssuesTourId, T("Issues", "Pendientes"), FontAwesomeIcon.ListUl, new TourStep[]
    {
        new(T("All issues", "Todos los pendientes"),
            T("Everything Mod Curator found, in one place. Each section also has its own “Issues” tab with only its part (Mods, Folders, Designs…); they work the same way.",
              "Todo lo que ha encontrado Mod Curator, en un sitio. Cada sección tiene además su propia pestaña “Pendientes” solo con lo suyo (Mods, Carpetas, Diseños…); funcionan igual."),
            Tab.Issues, Anchor: "section"),
        new(T("Search", "Buscar"),
            T("Type part of a mod, design, folder or collection name to see only its issues.",
              "Escribe parte del nombre de un mod, diseño, carpeta o colección para ver solo lo suyo."),
            Tab.Issues, Anchor: "issues.search"),
        new(T("Severity and area", "Gravedad y área"),
            T("Show everything, or only from a severity up: suggestions and above, warnings and above, or only problems. In “All issues” the list next to it filters by area (mods, folders, collections, designs…).",
              "Muestra todo, o solo desde una gravedad: sugerencias o más, avisos o más, o solo problemas. En “Todos los pendientes” la lista de al lado filtra por área (mods, carpetas, colecciones, diseños…)."),
            Tab.Issues, Anchor: "issues.severity"),
        new(T("Ignored", "Ignorados"),
            T("Issues you ignored are hidden and don't lower the score. Tick “Show ignored” to see them again (and stop ignoring one). Settings › Ignored lists them all.",
              "Lo que ignoras se oculta y no baja la nota. Marca “Ver ignorados” para verlo de nuevo (y dejar de ignorar algo). Ajustes › Ignorados los lista todos."),
            Tab.Issues, Anchor: "issues.ignored"),
        new(T("Kinds of issue", "Tipos de pendiente"),
            T("On the left, each kind of issue with its severity icon and how many there are, the most serious first. Click one to see its issues on the right; hover it to read why it matters.",
              "A la izquierda, cada tipo de pendiente con su icono de gravedad y cuántos hay, primero los más graves. Pulsa uno para ver sus pendientes a la derecha; pasa el ratón por encima para leer por qué importa."),
            Tab.Issues, Anchor: "issues.rules"),
        new(T("The issues and their fixes", "Los pendientes y sus arreglos"),
            T("Each row is one mod, design, folder or collection. Click it to unfold: what is wrong, the fix (in green, with the wrench) and the buttons that do it, like “Move to…”, “Rename…”, “Split into subfolders…”, “Disable in…” or “Fix hair…”. They all open the preview first.\n\nLong lists show the first ones: “Show more” and “Show all” are at the bottom. Kinds that apply to many items have a button for all of them at the top.",
              "Cada fila es un mod, diseño, carpeta o colección. Púlsala para desplegarla: qué pasa, el arreglo (en verde, con la llave inglesa) y los botones que lo hacen, como “Mover a…”, “Renombrar…”, “Dividir en subcarpetas…”, “Desactivar en…” o “Arreglar pelo…”. Todos abren antes la vista previa.\n\nLas listas largas enseñan los primeros: “Mostrar más” y “Mostrar todo” están abajo. Los tipos con muchos elementos tienen arriba un botón para todos a la vez."),
            Tab.Issues, Anchor: "issues.findings",
            TryIt: T("Click a row to unfold it.", "Pulsa una fila para desplegarla."),
            Done: p => p.MainWin.TourFindingOpen),
        new(T("Quick buttons", "Botones rápidos"),
            T("At the end of each row:\n• Arrow out of a box: open the mod in Penumbra (or the design in Glamourer).\n• Crossed eye: ignore it (the open eye stops ignoring).\n• Two sheets: copy the issue and its fix as text, to ask for help or keep a note.",
              "Al final de cada fila:\n• Flecha saliendo de una caja: abre el mod en Penumbra (o el diseño en Glamourer).\n• Ojo tachado: ignorarlo (el ojo abierto deja de ignorarlo).\n• Dos hojas: copia el pendiente y su arreglo como texto, para pedir ayuda o apuntarlo."),
            Tab.Issues, Anchor: "issues.quick"),
    });

    // ================================================================== mods

    private static Tour BuildMods() => new(ModsTourId, T("Mods", "Mods"), FontAwesomeIcon.Cubes, new TourStep[]
    {
        new(T("The mod list", "La lista de mods"),
            T("Every mod in Penumbra with what it changes, where it is and where it should go. The “Issues” tab next to “List” has the checks for mods: duplicates, names to clean, mods for races you don't play, empty or broken mods, conflicts and mods hidden by others.",
              "Todos los mods de Penumbra con lo que cambian, dónde están y dónde deberían ir. La pestaña “Pendientes” al lado de “Lista” tiene las comprobaciones de mods: duplicados, nombres que limpiar, mods para razas que no juegas, mods vacíos o rotos, conflictos y mods tapados por otros."),
            Tab.Mods, MainWindow.ListSub, "section"),
        new(T("Filter", "Filtrar"),
            T("Type part of a name, folder, type (Hair, Body, VFX…) or author. “Only outside their suggested folder” leaves the mods that would move, and “Hide _Archive” hides the mods you keep but don't use.",
              "Escribe parte de un nombre, carpeta, tipo (Hair, Body, VFX…) o autor. “Solo fuera de su carpeta sugerida” deja los mods que se moverían, y “Ocultar _Archive” esconde los mods que guardas pero no usas."),
            Tab.Mods, MainWindow.ListSub, "mods.filter",
            TryIt: T("Type something in the filter.", "Escribe algo en el filtro."),
            Done: p => p.MainWin.TourModFilterUsed),
        new(T("The table", "La tabla"),
            T("• Click a column title to sort by it; right-click the titles to hide or show columns, and drag their edges to resize them.\n• Click a mod's name to open it in Penumbra, and an author to see only their mods.\n• “Suggested” is the folder the mod should be in.\n• The last column is whether it is on in your collection: tick or untick it to turn the mod on or off there.\n• The bell shows the mod's issues.",
              "• Pulsa el título de una columna para ordenar por ella; clic derecho en los títulos para ocultar o mostrar columnas, y arrastra sus bordes para cambiar el ancho.\n• Pulsa el nombre de un mod para abrirlo en Penumbra, y un autor para ver solo sus mods.\n• “Sugerida” es la carpeta donde debería estar el mod.\n• La última columna dice si está activo en tu colección: márcala o desmárcala para activarlo o desactivarlo ahí.\n• La campana enseña los pendientes del mod."),
            Tab.Mods, MainWindow.ListSub, "mods.table"),
        new(T("Select and move", "Seleccionar y mover"),
            T("Tick the box at the start of a row to select a mod. “Select shown” selects everything the filter leaves, “Clear selection” empties it, and “Move N to their suggested folder…” moves the selected mods that aren't in their folder yet (with the preview first).",
              "Marca la casilla al principio de una fila para seleccionar un mod. “Seleccionar los visibles” selecciona todo lo que deja el filtro, “Quitar selección” la vacía y “Mover N a su carpeta sugerida…” mueve los mods seleccionados que aún no están en su carpeta (con vista previa antes)."),
            Tab.Mods, MainWindow.ListSub, "mods.select"),
        new(T("Issues of mods", "Pendientes de mods"),
            T("Here are the mod checks, each with its button: “Rename…” for names with versions or “copy”, “Disable in…” for mods completely hidden by others, priorities to fix, and more. A new mod is checked as soon as you install it.",
              "Aquí están las comprobaciones de mods, cada una con su botón: “Renombrar…” para nombres con versiones o “copy”, “Desactivar en…” para mods tapados del todo por otros, prioridades que arreglar y más. Un mod nuevo se comprueba en cuanto lo instalas."),
            Tab.Mods, MainWindow.IssuesSub, "section"),
    });

    // ================================================================== folders

    private static Tour BuildFolders() => new(FoldersTourId, T("Folders", "Carpetas"), FontAwesomeIcon.FolderTree, new TourStep[]
    {
        new(T("Organize automatically", "Ordenar automáticamente"),
            T("Mod Curator learns what each of your folders is for (from what is inside), and proposes a place for every mod: your own folders first, and only the missing folders are created. Your subfolders, _Archive and theme folders (venue, NSFW, WIP…) are respected.\n\nThe options at the top choose what to sort (only the root, also mods in a folder of another type, or everything), whether to use your folders and whether to add race subfolders.",
              "Mod Curator aprende para qué usas cada carpeta (por lo que hay dentro) y propone un sitio para cada mod: primero tus carpetas, y solo crea las que faltan. Respeta tus subcarpetas, _Archive y las carpetas temáticas (venue, NSFW, WIP…).\n\nLas opciones de arriba eligen qué ordenar (solo la raíz, también los mods en una carpeta de otro tipo, o todo), si usar tus carpetas y si añadir subcarpetas por raza."),
            Tab.Folders, MainWindow.OrganizeSub, "section"),
        new(T("The numbers", "Las cifras"),
            T("Moves proposed, how many you accepted, new folders that would be created and how many mods stay in the root before and after. Nothing changes until you press Apply.",
              "Movimientos propuestos, cuántos has aceptado, carpetas nuevas que se crearían y cuántos mods quedan en la raíz antes y después. No cambia nada hasta que pulses Aplicar."),
            Tab.Folders, MainWindow.OrganizeSub, "org.tiles"),
        new(T("The resulting tree", "El árbol resultante"),
            T("Your folder list as it would look: new folders are marked, with how many mods come in and go out, and folders that would be left empty. Click a folder to see only the moves into it.",
              "Tu lista de carpetas tal como quedaría: las carpetas nuevas van marcadas, con cuántos mods entran y salen, y las carpetas que quedarían vacías. Pulsa una carpeta para ver solo los movimientos hacia ella."),
            Tab.Folders, MainWindow.OrganizeSub, "org.tree"),
        new(T("The moves", "Los movimientos"),
            T("Grouped by destination (fold a group with its arrow). For each mod:\n• The box accepts or rejects it (a whole folder at once in its title).\n• The pen changes its destination.\n• The ban sign never moves that mod again (undo it in Settings › Ignored).\nMoves that would clash with a mod of the same name stay unticked.",
              "Agrupados por destino (pliega un grupo con su flecha). Para cada mod:\n• La casilla lo acepta o lo rechaza (una carpeta entera desde su título).\n• El lápiz cambia su destino.\n• La señal de prohibido no vuelve a mover ese mod nunca (se quita en Ajustes › Ignorados).\nLos movimientos que chocarían con un mod del mismo nombre se quedan sin marcar."),
            Tab.Folders, MainWindow.OrganizeSub, "org.changes"),
        new(T("Accept or reject everything", "Aceptar o rechazar todo"),
            T("“Accept all” ticks every move (except clashes) and “Reject all” unticks them, so you can start from zero and pick a few.",
              "“Aceptar todos” marca todos los movimientos (menos los que chocan) y “Rechazar todos” los desmarca, para empezar de cero y elegir unos pocos."),
            Tab.Folders, MainWindow.OrganizeSub, "org.accept"),
        new(T("Apply", "Aplicar"),
            T("Shows the accepted moves in the preview, then moves the mods a few at a time so the game never freezes. Undo them from the menu at the bottom right.",
              "Muestra los movimientos aceptados en la vista previa y luego mueve los mods poco a poco para que el juego no se congele. Se deshacen desde el menú de abajo a la derecha."),
            Tab.Folders, MainWindow.OrganizeSub, "org.apply"),
        new(T("Current folders", "Carpetas actuales"),
            T("Each folder with its mods (directly and with subfolders), the types it holds, its size on disk and its issues. Sort by tree, mods, size or issues, unfold folders with the arrows (or all at once), and the list icon opens that folder in the Mods list.",
              "Cada carpeta con sus mods (directos y con subcarpetas), los tipos que contiene, lo que ocupa en disco y sus pendientes. Ordena por árbol, mods, tamaño o pendientes, despliega carpetas con las flechas (o todas a la vez) y el icono de lista abre esa carpeta en la lista de Mods."),
            Tab.Folders, MainWindow.TreeSub, "section"),
        new(T("Folder issues", "Pendientes de carpetas"),
            T("Loose mods in the root, mods in a folder of another type, folders too deep, with a single mod, too big or mixing types (“Split into subfolders…”: by gear piece, by type or by race), and the same folder written with different capitals. The sizes that count as big or mixed are in Settings.",
              "Mods sueltos en la raíz, mods en una carpeta de otro tipo, carpetas demasiado anidadas, con un solo mod, enormes o que mezclan tipos (“Dividir en subcarpetas…”: por pieza de equipo, por tipo o por raza) y la misma carpeta escrita con mayúsculas distintas. Los tamaños que cuentan como grande o mezclada están en Ajustes."),
            Tab.Folders, MainWindow.IssuesSub, "section"),
    });

    // ================================================================== collections

    private static Tour BuildCollections() => new(CollectionsTourId, T("Collections", "Colecciones"), FontAwesomeIcon.LayerGroup, new TourStep[]
    {
        new(T("Your collections", "Tus colecciones"),
            T("One card per Penumbra collection. The chips say who uses it: your character, Base (everybody without a collection of their own), Interface, the one selected in Penumbra, or inherited by others. The bar compares how many mods each one enables (+ inherited).",
              "Una tarjeta por colección de Penumbra. Las etiquetas dicen quién la usa: tu personaje, Base (todos los que no tienen colección propia), Interfaz, la seleccionada en Penumbra o la heredan otras. La barra compara cuántos mods activa cada una (+ heredados)."),
            Tab.Collections, MainWindow.ListSub, "section"),
        new(T("Collection issues", "Pendientes de colecciones"),
            T("Collections nothing uses, generic names (“New Collection”), appearance mods in Base when your character uses Base (other players would get them too), and long inheritance chains.",
              "Colecciones que nada usa, nombres genéricos (“New Collection”), mods de apariencia en Base cuando tu personaje usa Base (los demás jugadores también los verían) y herencias largas."),
            Tab.Collections, MainWindow.IssuesSub, "section"),
    });

    // ================================================================== wardrobe

    private static Tour BuildWardrobe() => new(WardrobeTourId, T("Wardrobe", "Vestidor"), FontAwesomeIcon.Tshirt, new TourStep[]
    {
        new(T("The wardrobe", "El vestidor"),
            T("Your Glamourer designs as cards with a picture of the design on your character, mods included. Folders on the left, the cards of the chosen folder on the right.",
              "Tus diseños de Glamourer como tarjetas con una foto del diseño en tu personaje, mods incluidos. Las carpetas a la izquierda y las tarjetas de la carpeta elegida a la derecha."),
            Tab.Wardrobe, Anchor: "section"),
        new(T("Search and filters", "Buscar y filtrar"),
            T("Search by name, folder, tag or mod, and use the chips to show only a type of design (outfits, appearance, full looks, hair, mod sets) or a race.",
              "Busca por nombre, carpeta, etiqueta o mod, y usa las etiquetas para ver solo un tipo de diseño (ropa, apariencia, looks completos, pelo, conjuntos de mods) o una raza."),
            Tab.Wardrobe, Anchor: "wardrobe.search"),
        new(T("Your look", "Tu aspecto"),
            T("• “Back to my look” (only while you are trying designs on) puts back what you wore before.\n• “Back to game gear” is Glamourer's revert to automation: your real gear plus your automation set.\n• “Random” tries on a random design from those shown.",
              "• “Volver a mi aspecto” (solo mientras te pruebas diseños) devuelve lo que llevabas antes.\n• “Volver al equipo del juego” es el volver a la automatización de Glamourer: tu equipo real más tu set de automatización.\n• “Al azar” te prueba un diseño al azar de los mostrados."),
            Tab.Wardrobe, Anchor: "wardrobe.revert"),
        new(T("Pictures", "Fotos"),
            T("“Missing pictures” takes the picture of every design shown that has none; “Retake all” takes them again. By default they are taken in the game's fitting room, dressed by Glamourer, without touching your character. Pictures are only for the folder chosen on the left (with its subfolders).",
              "“Fotos que faltan” hace la foto de cada diseño mostrado que no la tiene; “Repetir todas” las vuelve a hacer. Por defecto se hacen en el probador del juego, vestido por Glamourer, sin tocar a tu personaje. Las fotos son solo de la carpeta elegida a la izquierda (con sus subcarpetas)."),
            Tab.Wardrobe, Anchor: "wardrobe.pictures"),
        new(T("More picture options", "Más opciones de foto"),
            T("The camera button: retake only outdated pictures (the design changed after its picture), make a PNG collage of the pictures shown (saved in Pictures › Mod Curator), the wait before each picture, the framing, and whether to use the fitting room or your own character on screen.",
              "El botón de la cámara: repetir solo las fotos desfasadas (el diseño cambió después de su foto), hacer un collage PNG de las fotos mostradas (se guarda en Imágenes › Mod Curator), la espera antes de cada foto, el encuadre, y si usar el probador o tu propio personaje en pantalla."),
            Tab.Wardrobe, Anchor: "wardrobe.picmenu"),
        new(T("Folders", "Carpetas"),
            T("All designs, Favourites, the root and Glamourer's folders, with how many designs each has. Drag cards onto a folder to move them there.\n\nRight-click a folder to link it to a Penumbra collection: its pictures are then taken with that collection's mods. From the same menu you can create one subfolder per collection and sort designs into them.",
              "Todos los diseños, Favoritos, la raíz y las carpetas de Glamourer, con cuántos diseños tiene cada una. Arrastra tarjetas a una carpeta para moverlas allí.\n\nClic derecho en una carpeta para vincularla a una colección de Penumbra: sus fotos se harán con los mods de esa colección. Desde el mismo menú puedes crear una subcarpeta por colección y repartir los diseños en ellas."),
            Tab.Wardrobe, Anchor: "wardrobe.tree"),
        new(T("The cards", "Las tarjetas"),
            T("• Click a picture to try the design on; “Wear this” keeps it on.\n• The button with a file and an arrow puts the design on and saves it with its mods as an .mcdf, to share it.\n• The star marks a favourite (shown first).\n• Right-click a card: take its picture again, use your current look or a picture from your computer, open it in Glamourer or in the fitting room, compare it with the selected one.\n• Ctrl+click and Shift+click select several cards: then “Move to…”, “Delete…” (it can be undone) or “Compare” (two designs side by side).\n• The magnifier slider at the top right changes the card size.",
              "• Pulsa una foto para probarte el diseño; “Ponérmelo” lo deja puesto.\n• El botón del archivo con una flecha te pone el diseño y lo guarda con sus mods como .mcdf, para compartirlo.\n• La estrella lo marca como favorito (salen primero).\n• Clic derecho en una tarjeta: repetir su foto, usar tu aspecto actual o una foto de tu ordenador, abrirlo en Glamourer o en el probador, compararlo con el seleccionado.\n• Ctrl+clic y Mayús+clic seleccionan varias tarjetas: luego “Mover a…”, “Borrar…” (se puede deshacer) o “Comparar” (dos diseños lado a lado).\n• La lupa con el deslizador, arriba a la derecha, cambia el tamaño de las tarjetas."),
            Tab.Wardrobe, Anchor: "wardrobe.cards"),
    });

    // ================================================================== designs

    private static Tour BuildDesigns() => new(DesignsTourId, T("Designs", "Diseños"), FontAwesomeIcon.Swatchbook, new TourStep[]
    {
        new(T("The design list", "La lista de diseños"),
            T("Every Glamourer design with its type (worked out from what it applies: only gear, only appearance, only hair, a full look or only mods), race, folder, tags, associated mods and issues. Filter by name, folder, tag or mod.",
              "Todos los diseños de Glamourer con su tipo (sacado de lo que aplican: solo ropa, solo apariencia, solo pelo, look completo o solo mods), raza, carpeta, etiquetas, mods asociados y pendientes. Filtra por nombre, carpeta, etiqueta o mod."),
            Tab.Designs, MainWindow.ListSub, "designs.filter"),
        new(T("Organize designs", "Ordenar diseños"),
            T("Like the mods: Mod Curator learns your design folders (your outfits folder, each character's or race's…) and proposes where each loose design goes, or each appearance design sitting in another race's folder. Without a folder for a type it uses Outfits, Appearance, Full looks, Hair or Mod sets (names editable in Settings).\n\nGlamourer can't move designs through its API, so for moves Mod Curator closes Glamourer for a moment, edits the files (with a backup) and opens it again. Names and associations change live.",
              "Como con los mods: Mod Curator aprende tus carpetas de diseños (la de ropa, la de cada personaje o raza…) y propone dónde va cada diseño suelto, o cada diseño de apariencia metido en la carpeta de otra raza. Si no tienes carpeta para un tipo usa Outfits, Appearance, Full looks, Hair o Mod sets (nombres editables en Ajustes).\n\nGlamourer no permite mover diseños por su API, así que para moverlos Mod Curator cierra Glamourer un momento, edita los archivos (con copia) y lo vuelve a abrir. Los nombres y asociaciones cambian en vivo."),
            Tab.Designs, MainWindow.OrganizeSub, "designs.organize"),
        new(T("Design issues", "Pendientes de diseños"),
            T("Designs without a folder, with a default or repeated name, associations to mods that no longer exist or to renamed options, advanced hair colours that override the normal colour, and automation with deleted designs. Each with its button (rename, remove association…), preview and undo.",
              "Diseños sin carpeta, con nombre por defecto o repetido, asociaciones a mods que ya no existen o a opciones renombradas, colores de pelo avanzados que pisan el color normal y automatizaciones con diseños borrados. Cada uno con su botón (renombrar, quitar asociación…), vista previa y deshacer."),
            Tab.Designs, MainWindow.IssuesSub, "section"),
        new(T("Automation", "Automatización"),
            T("Glamourer's automation sets as cards: which character each one is for, whether it is on, and the designs it applies. Turn a set on or off here; the rest is edited in Glamourer.",
              "Los sets de automatización de Glamourer como tarjetas: para qué personaje es cada uno, si está activo y los diseños que aplica. Activa o desactiva un set aquí; lo demás se edita en Glamourer."),
            Tab.Automation, MainWindow.ListSub, "section"),
    });

    // ================================================================== tools

    private static Tour BuildTools() => new(ToolsTourId, T("Tools", "Herramientas"), FontAwesomeIcon.Toolbox, new TourStep[]
    {
        new(T("The tools", "Las herramientas"),
            T("A card per tool with its state and a button to open it: the Dawntrail hair converter, its backups, the fitting room and what you share with sync plugins.",
              "Una tarjeta por herramienta con su estado y un botón para abrirla: el conversor de pelo Dawntrail, sus copias, el probador y lo que compartes con los plugins de sincronización."),
            Tab.Tools, "overview", "section"),
        new(T("Dawntrail hair", "Pelo Dawntrail"),
            T("Hair mods made before Dawntrail look flat or too shiny. Mod Curator looks inside each hair mask texture (not just at file names) and lists the ones still in the old format. “Fix hair…” converts them with the shine you pick (Soft, Matte or Natural), saves the originals first and reloads the mod. “Check again” retries textures that could not be read.",
              "Los mods de pelo de antes de Dawntrail se ven planos o demasiado brillantes. Mod Curator mira dentro de cada máscara de pelo (no solo el nombre de los archivos) y lista las que siguen en el formato antiguo. “Arreglar pelo…” las convierte con el brillo que elijas (Soft, Matte o Natural), guarda antes los originales y recarga el mod. “Volver a comprobar” reintenta las texturas que no se pudieron leer."),
            Tab.Tools, MainWindow.IssuesSub, "section"),
        new(T("Hair backups", "Copias del pelo"),
            T("Every conversion keeps the original textures. Restore a mod as it was, or delete backups you no longer need to free space.",
              "Cada conversión guarda las texturas originales. Devuelve un mod a como estaba, o borra las copias que ya no necesites para liberar espacio."),
            Tab.Tools, "backups", "section"),
        new(T("What you share", "Lo que compartes"),
            T("Player Sync and Lightless send others the modded files your character wears. “Measure my character” adds up what you wear now: texture memory (VRAM), triangles and download size, against limits you can change in Settings, and lists the mods that weigh the most so you can review them.",
              "Player Sync y Lightless envían a los demás los archivos con mods que lleva tu personaje. “Medir mi personaje” suma lo que llevas ahora: memoria de texturas (VRAM), triángulos y tamaño de descarga, frente a límites que puedes cambiar en Ajustes, y lista los mods que más pesan para revisarlos."),
            Tab.Tools, "share", "section"),
    });

    // ================================================================== settings

    private static Tour BuildSettings() => new(SettingsTourId, T("Settings", "Ajustes"), FontAwesomeIcon.Cog, new TourStep[]
    {
        new(T("Language", "Idioma"),
            T("The interface language. The first time it follows Dalamud's language.", "El idioma de la interfaz. La primera vez sigue el idioma de Dalamud."),
            Tab.Settings, Anchor: "settings.language"),
        new(T("Analysis and live help", "Análisis y ayuda en directo"),
            T("Analyse automatically when Penumbra or Glamourer change, a notice when you install a new mod (where it goes, duplicates, problems) and whether to show reminders.",
              "Analizar automáticamente cuando cambian Penumbra o Glamourer, un aviso al instalar un mod nuevo (dónde va, duplicados, problemas) y si mostrar los recordatorios."),
            Tab.Settings, Anchor: "settings.analysis"),
        new(T("Suggested folders", "Carpetas sugeridas"),
            T("The names of the folders Mod Curator suggests for each type of mod and design, your archive folder, whether to use your own folders and race subfolders, and from how many mods a folder is big or mixed.",
              "Los nombres de las carpetas que sugiere Mod Curator para cada tipo de mod y diseño, tu carpeta de archivo, si usar tus propias carpetas y subcarpetas por raza, y desde cuántos mods una carpeta es grande o mezclada."),
            Tab.Settings, Anchor: "settings.folders"),
        new(T("Races you play", "Razas que juegas"),
            T("Hair, face and body mods for races you don't play are reported. Each character you log in with is added by itself; add or remove races here.",
              "Se avisa de mods de pelo, cara y cuerpo para razas que no juegas. Cada personaje con el que entras se añade solo; añade o quita razas aquí."),
            Tab.Settings, Anchor: "settings.races"),
        new(T("Ignored", "Ignorados"),
            T("Everything you ignored, and the mods and designs marked “never move”. Bring them back one by one or all at once.",
              "Todo lo que has ignorado, y los mods y diseños marcados “no mover nunca”. Recupéralos uno a uno o todos a la vez."),
            Tab.Settings, Anchor: "settings.ignored"),
        new(T("Guided tours and tips", "Visitas guiadas y consejos"),
            T("Start any tour again, turn the tips off (or on), or show every tip and tour offer again.\n\nThe same from the chat: /curator tour, /curator tour wardrobe (or mods, folders, designs…), /curator tips off.",
              "Vuelve a empezar cualquier visita, desactiva (o activa) los consejos, o vuelve a mostrar todos los consejos y ofertas de visita.\n\nLo mismo desde el chat: /curator tour, /curator tour wardrobe (o mods, folders, designs…), /curator tips off."),
            Tab.Settings, Anchor: "settings.tutorial"),
    });

    // ================================================================== tips

    private static IEnumerable<Tip> BuildTips() => new[]
    {
        new Tip(FirstPreviewTip, T("Your first preview", "Tu primera vista previa"),
            T("Nothing has changed yet. Untick what you don't want (or use the buttons to tick a whole page, all or none), change a destination where it can be edited, then press the button at the bottom right to apply it, or Cancel.\n\nWhatever you apply can be undone from Mod Curator's Undo menu.",
              "Aún no ha cambiado nada. Desmarca lo que no quieras (o usa los botones para marcar una página, todo o nada), cambia un destino donde se pueda editar, y pulsa el botón de abajo a la derecha para aplicarlo, o Cancelar.\n\nLo que apliques se puede deshacer desde el menú Deshacer de Mod Curator."),
            TourWindow.Preview, "preview.apply"),
        new Tip(FirstUndoTip, T("Changed your mind?", "¿Has cambiado de idea?"),
            T("The Undo menu puts back the last change of each kind: moves, renames, disabled mods, designs… Several steps are kept, also after restarting the game.",
              "El menú Deshacer devuelve el último cambio de cada tipo: movimientos, renombrados, mods desactivados, diseños… Se guardan varios pasos, también tras reiniciar el juego."),
            TourWindow.Main, "bottom.undo"),
    };
}
