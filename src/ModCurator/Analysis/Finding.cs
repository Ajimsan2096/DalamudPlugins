using System;
using System.Collections.Generic;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public enum Severity
{
    Info,
    Suggestion,
    Warning,
    Error,
}

public enum Area
{
    Mods,
    Collections,
    Designs,
}

/// <summary>One problem found, with why it matters and how to fix it.</summary>
public sealed class Finding
{
    /// <summary>Stable key (rule + item) used to remember which findings the user ignored.</summary>
    public required string Key { get; init; }
    public required string Rule { get; init; }
    public required Severity Severity { get; init; }
    public required Area Area { get; init; }
    /// <summary>The thing the finding is about (mod, design, collection or folder name).</summary>
    public required string Item { get; init; }
    public required string Detail { get; init; }
    public required string Fix { get; init; }

    public ModEntry? Mod { get; init; }
    public DesignEntry? Design { get; init; }
    public CollectionEntry? Collection { get; init; }
    /// <summary>For mods: full path the mod can be moved to with one click ("Folder/Name").</summary>
    public string? MoveTo { get; init; }
    /// <summary>For mod.name: the clean name to rename the mod to in Penumbra's list.</summary>
    public string? RenameTo { get; init; }
    /// <summary>For folder.big: the moves that split the folder into subfolders.</summary>
    public List<PlannedMove>? Split { get; init; }
    /// <summary>For mod.legacyhair: the masks (with their normal maps) that need the Dawntrail conversion.</summary>
    public List<Fixes.HairPair>? Hair { get; init; }

    public static string SeverityName(Severity s) => s switch
    {
        Severity.Error => T("Problem", "Problema"),
        Severity.Warning => T("Warning", "Aviso"),
        Severity.Suggestion => T("Suggestion", "Sugerencia"),
        _ => T("Info", "Info"),
    };

    public static string AreaName(Area a) => a switch
    {
        Area.Mods => T("Penumbra mods", "Mods de Penumbra"),
        Area.Collections => T("Penumbra collections", "Colecciones de Penumbra"),
        _ => T("Glamourer", "Glamourer"),
    };
}

/// <summary>Title and short description of each rule, shown as group headers.</summary>
public static class Rules
{
    public static (string Title, string About) Describe(string rule) => rule switch
    {
        "mod.root" => (T("Mods outside any folder", "Mods fuera de carpetas"),
            T("Mods in the root of the list are hard to find once you have many. Each one has a suggested folder based on what it changes, using your own folders when you have one for that type.",
              "Los mods sueltos en la raíz cuestan de encontrar cuando tienes muchos. Cada uno tiene una carpeta sugerida según lo que cambia, usando tus propias carpetas cuando tienes una para ese tipo.")),
        "mod.read" => (T("Mod contents could not be read", "No se pudo leer el contenido de los mods"),
            T("Without knowing what each mod changes, folder suggestions and most checks don't work.",
              "Sin saber qué cambia cada mod, no funcionan las carpetas sugeridas ni la mayoría de comprobaciones.")),
        "mod.misfiled" => (T("Mods in a folder of another type", "Mods en una carpeta de otro tipo"),
            T("The mod is inside a folder used for another type of content.",
              "El mod está en una carpeta que se usa para otro tipo de contenido.")),
        "mod.duplicate" => (T("Possible duplicate mods", "Posibles mods duplicados"),
            T("Mods with byte-for-byte identical files, or with the same name: usually an old version installed twice. Variants that only replace the same items (recolours) are not reported.",
              "Mods con archivos idénticos byte a byte, o con el mismo nombre: suele ser una versión vieja instalada dos veces. Las variantes que solo cambian los mismos objetos (recolores) no se avisan.")),
        "mod.name" => (T("Names to clean up", "Nombres para limpiar"),
            T("Versions, file extensions or extra spaces in the name make sorting and searching worse. “Rename” shows the clean names first.",
              "Versiones, extensiones de archivo o espacios de más en el nombre empeoran el orden y la búsqueda. “Renombrar” enseña antes los nombres limpios.")),
        "mod.unused" => (T("Mods not enabled anywhere", "Mods sin activar en ninguna colección"),
            T("Not enabled in any collection. Keep them in an archive folder or delete them.",
              "No están activados en ninguna colección. Guárdalos en una carpeta de archivo o bórralos.")),
        "mod.race" => (T("Mods for races you don't play", "Mods de razas que no juegas"),
            T("Hair, face and body files only apply to one race and gender.",
              "Los archivos de pelo, cara y cuerpo solo se aplican a una raza y género.")),
        "mod.legacyhair" => (T("Pre-Dawntrail hair", "Pelo anterior a Dawntrail"),
            T("Hair masks checked inside: Endwalker masks don't take your hair colour, look dark or plastic. Masks that are already Dawntrail are not reported, whatever their names.",
              "Máscaras de pelo comprobadas por dentro: las de Endwalker no toman tu color de pelo, se ven oscuras o como plástico. Las que ya son de Dawntrail no se avisan, tengan el nombre que tengan.")),
        "mod.legacygear" => (T("Gear that may be pre-Dawntrail", "Equipo que puede ser anterior a Dawntrail"),
            T("Equipment textures with Endwalker names and no _id texture.",
              "Texturas de equipo con nombres de Endwalker y sin textura _id.")),
        "mod.rsp" => (T("Hidden race scaling", "Escalado de raza escondido"),
            T("The mod changes race scaling (RSP: height, bust...) although it is not a body mod.",
              "El mod cambia el escalado de raza (RSP: altura, pecho...) aunque no es un mod de cuerpo.")),
        "mod.empty" => (T("Empty or broken mods", "Mods vacíos o rotos"),
            T("Mods with no files or changes, or whose meta.json can't be read.",
              "Mods sin archivos ni cambios, o con un meta.json que no se puede leer.")),
        "mod.tie" => (T("Conflicts with equal priority", "Conflictos con la misma prioridad"),
            T("Two enabled mods replace the same files with the same priority, so which one wins is not up to you.",
              "Dos mods activados cambian los mismos archivos con la misma prioridad: no decides tú cuál gana.")),
        "mod.overridden" => (T("Mods that do nothing", "Mods que no hacen nada"),
            T("Every file of the mod is replaced by mods with higher priority in that collection. Disabling it changes nothing in game.",
              "Todos sus archivos los pisan mods con más prioridad en esa colección. Desactivarlo no cambia nada en el juego.")),
        "folder.deep" => (T("Folders nested too deep", "Carpetas demasiado anidadas"),
            T("More than 4 levels make the list slow to browse.", "Más de 4 niveles hacen la lista lenta de recorrer.")),
        "folder.single" => (T("Folders with a single mod", "Carpetas con un solo mod"),
            T("Many one-mod folders fragment the list.", "Muchas carpetas de un solo mod fragmentan la lista.")),
        "folder.big" => (T("Very large folders", "Carpetas muy grandes"),
            T("Folders with many mods are easier to use split into subfolders (by gear slot, type or race).",
              "Las carpetas con muchos mods se usan mejor divididas en subcarpetas (por pieza de equipo, tipo o raza).")),
        "folder.case" => (T("Same folder with different capitals", "La misma carpeta con mayúsculas distintas"),
            T("Two folders that only differ in capital letters or spaces.", "Dos carpetas que solo se diferencian en mayúsculas o espacios.")),
        "coll.name" => (T("Collections with a generic name", "Colecciones con nombre genérico"),
            T("Name each collection after who or what uses it.", "Nombra cada colección por quién o para qué se usa.")),
        "coll.unused" => (T("Collections that nothing uses", "Colecciones que no usa nada"),
            T("Not assigned to anybody and not inherited by another collection.", "No están asignadas a nadie ni las hereda otra colección.")),
        "coll.base" => (T("Appearance mods in the Base collection", "Mods de apariencia en la colección Base"),
            T("Base applies to every character without its own collection.", "Base se aplica a todos los personajes sin colección propia.")),
        "coll.deep" => (T("Long inheritance chains", "Cadenas de herencia largas"),
            T("Hard to know where a setting comes from.", "Cuesta saber de dónde viene cada ajuste.")),
        "design.root" => (T("Designs outside any folder", "Diseños fuera de carpetas"),
            T("Group designs by character, then by use (outfits, RP, gpose...).", "Agrupa los diseños por personaje y luego por uso (outfits, RP, gpose...).")),
        "design.name" => (T("Designs with a default name", "Diseños con nombre por defecto"),
            T("A default name says nothing about the design.", "Un nombre por defecto no dice nada del diseño.")),
        "design.duplicate" => (T("Designs with the same name", "Diseños con el mismo nombre"),
            T("Several designs with the same name in the same folder.", "Varios diseños con el mismo nombre en la misma carpeta.")),
        "design.brokenmod" => (T("Mod associations to missing mods", "Asociaciones a mods que ya no existen"),
            T("The design enables a mod that is no longer installed (or was reinstalled with another folder name).",
              "El diseño activa un mod que ya no está instalado (o se reinstaló con otro nombre de carpeta).")),
        "design.staleoption" => (T("Mod associations with outdated options", "Asociaciones con opciones desactualizadas"),
            T("The design sets option groups or options that the mod no longer has (renamed in an update).",
              "El diseño elige grupos u opciones que el mod ya no tiene (renombrados en una actualización).")),
        "design.hair" => (T("Designs with advanced hair colour", "Diseños con color de pelo avanzado"),
            T("Advanced Customization colours override the normal hair colour and highlights.",
              "Los colores de Advanced Customization mandan sobre el color de pelo y las mechas normales.")),
        "auto.missing" => (T("Automation using deleted designs", "Automatización con diseños borrados"),
            T("An automation set points to designs that no longer exist.", "Un set de automatización apunta a diseños que ya no existen.")),
        "auto.disabled" => (T("Disabled automation sets", "Sets de automatización desactivados"),
            T("Fine if on purpose; otherwise delete them to keep the list short.", "Bien si es a propósito; si no, bórralos para que la lista sea corta.")),
        "dfolder.case" => (T("Design folders with different capitals", "Carpetas de diseños con mayúsculas distintas"),
            T("Two folders that only differ in capital letters or spaces.", "Dos carpetas que solo se diferencian en mayúsculas o espacios.")),
        _ => (rule, string.Empty),
    };
}
