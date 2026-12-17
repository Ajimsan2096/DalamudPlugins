using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Tutorial;

/// <summary>Which view of the canvas a step needs (it is switched to when the step starts).</summary>
public enum TourView
{
    Keep,
    Texture,
    Body,
}

/// <summary>One bubble of the guided tour.</summary>
/// <param name="Title">Bubble title.</param>
/// <param name="Body">Explanation (wrapped).</param>
/// <param name="Anchor">Part of the window to highlight, or null for a bubble beside the window.</param>
/// <param name="View">View the step needs.</param>
/// <param name="TryIt">Optional small task: shown with a check mark once <see cref="Done"/> is true.</param>
/// <param name="Done">Condition for <see cref="TryIt"/>.</param>
/// <param name="Missing">Shown when the highlighted part is not on screen (it needs something done first).</param>
public sealed record TourStep(
    string Title,
    string Body,
    string? Anchor = null,
    TourView View = TourView.Keep,
    string? TryIt = null,
    Func<bool>? Done = null,
    string? Missing = null);

/// <summary>The texts of the guided tour, in English and Spanish (built when the tour starts, in the current language).</summary>
internal static class TourContent
{
    public static IReadOnlyList<TourStep> Build(Plugin plugin, Windows.MainWindow win)
    {
        var ws = plugin.Workspace;
        var cfg = plugin.Configuration;
        var needsLayer = T("This part appears once you have added a layer and selected it.", "Esta parte aparece cuando hayas añadido una capa y la hayas seleccionado.");
        var needsBody = T("This part appears once your body has been read.", "Esta parte aparece cuando se haya leído tu cuerpo.");
        return new List<TourStep>
        {
            new(T("Welcome to Skin Studio", "Bienvenido a Skin Studio"),
                T("Skin Studio paints tattoos, freckles, make-up and relief (scars, muscles, stitches…) onto your character's skin, without Substance Painter or Blender.\n\n" +
                  "It reads the body you wear in game, lets you place pictures and normal maps on it, flat on the texture or like stickers on a 3D view of your body, shows the result live on your character and saves it as a Penumbra mod.\n\n" +
                  "This tour shows every part, step by step. You can go back, or skip it any time.",
                  "Skin Studio pinta tatuajes, pecas, maquillaje y relieve (cicatrices, músculos, costuras…) en la piel de tu personaje, sin Substance Painter ni Blender.\n\n" +
                  "Lee el cuerpo que llevas en el juego, te deja colocar imágenes y normal maps sobre él, planos sobre la textura o como calcomanías en una vista 3D de tu cuerpo, muestra el resultado en vivo en tu personaje y lo guarda como mod de Penumbra.\n\n" +
                  "Esta visita enseña cada parte, paso a paso. Puedes volver atrás o saltarla cuando quieras.")),

            new(T("1. Read your body", "1. Lee tu cuerpo"),
                T("Everything starts here. Skin Studio reads the body your character shows right now, as your Penumbra collection draws it: your body mod, its textures and your skin.\n\n" +
                  "Take off your gear (or wear your body mod's smallclothes) before reading, so the whole body is there. Read it again whenever you change body mod or textures.",
                  "Todo empieza aquí. Skin Studio lee el cuerpo que tu personaje muestra ahora mismo, tal como lo dibuja tu colección de Penumbra: tu mod de cuerpo, sus texturas y tu piel.\n\n" +
                  "Quítate el equipo (o ponte la ropa interior de tu mod de cuerpo) antes de leerlo, para que esté el cuerpo entero. Vuelve a leerlo cada vez que cambies de mod de cuerpo o de texturas."),
                "header.read", TryIt: T("press “Read my body”.", "pulsa “Leer mi cuerpo”."), Done: () => ws.Scan != null && !ws.Scanning),

            new(T("What was read", "Lo que se leyó"),
                T("This line shows the Penumbra collection used and how many skins were found. If a file could not be read, an orange chip says how many (hover it to see which).\n\n" +
                  "The clipboard button copies a step-by-step account of what was read and why each part was kept or left out: paste it when you report a problem.",
                  "Esta línea muestra la colección de Penumbra usada y cuántas pieles se encontraron. Si algún archivo no se pudo leer, una etiqueta naranja dice cuántos (pasa el ratón para ver cuáles).\n\n" +
                  "El botón del portapapeles copia un informe paso a paso de lo que se leyó y por qué se usó o se dejó fuera cada parte: pégalo al informar de un problema."),
                "header.status", Missing: needsBody),

            new(T("Your project", "Tu proyecto"),
                T("“Project” starts again with no layers, or opens a mod you saved with Skin Studio: every saved mod keeps its layers, pictures and erased parts, so you can change it and save it again, even on another computer.\n\n" +
                  "Both can be undone with Ctrl+Z.",
                  "“Proyecto” empieza de nuevo sin capas, o abre un mod que guardaste con Skin Studio: cada mod guardado conserva sus capas, imágenes y partes borradas, así puedes cambiarlo y volver a guardarlo, incluso en otro ordenador.\n\n" +
                  "Las dos cosas se deshacen con Ctrl+Z."),
                "header.project"),

            new(T("Skins", "Pieles"),
                T("A skin is one set of textures and the body parts painted with it (the coloured chips: Torso, Hands, Legs, Feet). Most body mods use one skin for everything; others have one for the torso and hands and another for the legs and feet.\n\n" +
                  "Select the skin you want to paint on. Hover a skin to see its textures and the files each part came from. A warning box appears when a part could only be read from your gear (then only the skin it leaves visible is there).",
                  "Una piel es un juego de texturas y las partes del cuerpo pintadas con él (las etiquetas de colores: Torso, Manos, Piernas, Pies). La mayoría de los mods de cuerpo usan una piel para todo; otros tienen una para el torso y las manos y otra para las piernas y los pies.\n\n" +
                  "Selecciona la piel en la que quieres pintar. Pasa el ratón por una piel para ver sus texturas y de qué archivo salió cada parte. Aparece un aviso cuando una parte solo se pudo leer de tu equipo (entonces solo está la piel que deja ver)."),
                "left.skins", Missing: needsBody),

            new(T("2. Add a picture", "2. Añade una imagen"),
                T("“Picture” adds a colour layer from an image file: a tattoo, freckles, make-up, a full skin overlay… Choose several files at once to add several layers.\n\n" +
                  "PNG with transparency works best. A picture on a white background? Use “Remove a background colour” in its Adjust section, or set its blend to “Multiply”.",
                  "“Imagen” añade una capa de color desde un archivo: un tatuaje, pecas, maquillaje, un overlay de piel completo… Elige varios archivos a la vez para añadir varias capas.\n\n" +
                  "Lo mejor es un PNG con transparencia. ¿Una imagen con fondo blanco? Usa “Quitar un color de fondo” en sus Ajustes, o pon su fusión en “Multiplicar”."),
                "left.addPicture", TryIt: T("add a picture.", "añade una imagen."), Done: () => cfg.Layers.Any(l => l.Kind == LayerKind.Color),
                Missing: needsBody),

            new(T("Add a normal map", "Añade un normal map"),
                T("“Normal map” adds a relief layer: scars, stitches, muscles, abs, veins… It is blended with the skin's own relief, so your body keeps its shape and gains the new details.\n\n" +
                  "If bumps look like dents, it is an OpenGL normal map (Blender and many sites make them): tick “OpenGL normal map” in its settings.",
                  "“Normal map” añade una capa de relieve: cicatrices, costuras, músculos, abdominales, venas… Se mezcla con el relieve propio de la piel, así tu cuerpo conserva su forma y gana los detalles nuevos.\n\n" +
                  "Si los bultos parecen hundidos, es un normal map OpenGL (Blender y muchas webs los hacen así): marca “Normal map OpenGL” en sus ajustes."),
                "left.addNormal", Missing: needsBody),

            new(T("Layers", "Capas"),
                T("Every picture and normal map is a layer. The top of the list is painted last, over the others, as in painting programs: drag a layer onto another to change the order.\n\n" +
                  "• The eye on the left of a layer shows or hides it. A hidden layer is kept, but not painted or saved.\n" +
                  "• On the right: a cube for layers on the body, a grid for flat ones, and a warning when something is wrong (hover it).\n" +
                  "• The eye at the top hides every layer at once, to compare with your skin as it was.\n" +
                  "• Undo and redo (Ctrl+Z, Ctrl+Y) cover every change.",
                  "Cada imagen y cada normal map es una capa. La de arriba de la lista se pinta la última, encima de las demás, como en los programas de dibujo: arrastra una capa sobre otra para cambiar el orden.\n\n" +
                  "• El ojo a la izquierda de una capa la muestra u oculta. Una capa oculta se conserva, pero no se pinta ni se guarda.\n" +
                  "• A la derecha: un cubo para las capas sobre el cuerpo, una cuadrícula para las planas, y un aviso si algo va mal (pasa el ratón).\n" +
                  "• El ojo de arriba oculta todas las capas a la vez, para comparar con tu piel como estaba.\n" +
                  "• Deshacer y rehacer (Ctrl+Z, Ctrl+Y) cubren todos los cambios."),
                "left.layers"),

            new(T("The selected layer", "La capa seleccionada"),
                T("Click a layer to change it here:\n" +
                  "• The buttons at the top: move it up or down, duplicate it (Ctrl+D), change its picture, open the picture again after editing it elsewhere, delete it (Del).\n" +
                  "• Colour or Relief: what the layer paints.\n" +
                  "• Opacity, and for pictures the blend (Normal paints it as it is; Multiply darkens like ink and keeps the skin's shading; Screen lightens; Overlay adds contrast) and a tint.\n" +
                  "• For normal maps, the strength of the relief.\n" +
                  "• Mirror flips the picture.",
                  "Haz clic en una capa para cambiarla aquí:\n" +
                  "• Los botones de arriba: subirla o bajarla, duplicarla (Ctrl+D), cambiar su imagen, volver a abrir la imagen tras editarla en otro programa, borrarla (Supr).\n" +
                  "• Color o Relieve: lo que pinta la capa.\n" +
                  "• Opacidad y, en las imágenes, la fusión (Normal la pinta tal cual; Multiplicar oscurece como la tinta y conserva el sombreado de la piel; Trama aclara; Superponer da contraste) y un tinte.\n" +
                  "• En los normal maps, la intensidad del relieve.\n" +
                  "• Espejo voltea la imagen."),
                "left.properties", Missing: needsLayer),

            new(T("Adjust", "Ajustes"),
                T("Change a tattoo without another program; the picture file is never touched:\n" +
                  "• Hue, saturation, brightness and contrast (colour layers).\n" +
                  "• Soft edges, and a fade across the picture in any direction, for tattoos that dissolve into the skin.\n" +
                  "• Remove a background colour: the white or black around a tattoo goes transparent.\n" +
                  "• Aged ink: softer, greyer and a little blurred, like a tattoo of many years.\n\n" +
                  "A dot in the title means something is changed; “Reset adjustments” undoes them all.",
                  "Cambia un tatuaje sin otro programa; el archivo de la imagen nunca se toca:\n" +
                  "• Tono, saturación, brillo y contraste (capas de color).\n" +
                  "• Bordes suaves y un desvanecido a lo largo de la imagen en cualquier dirección, para tatuajes que se disuelven en la piel.\n" +
                  "• Quitar un color de fondo: el blanco o el negro alrededor de un tatuaje se vuelve transparente.\n" +
                  "• Tinta envejecida: más suave, gris y algo borrosa, como un tatuaje de muchos años.\n\n" +
                  "Un punto en el título indica que hay algo cambiado; “Restablecer ajustes” lo deshace todo."),
                "left.adjust", Missing: needsLayer),

            new(T("Eraser and brush", "Borrador y pincel"),
                T("Hide part of a tattoo without touching the picture: pick the eraser (E) and paint over the layer, on the texture or on the body in 3D. The brush (B) brings back what you erased, and V goes back to moving.\n\n" +
                  "• Brush size ([ and ]), tip (round, airbrush, pencil, spray, chalk), softness and strength (lower it to fade parts little by little).\n" +
                  "• To paint freely (make-up, freckles, scars, shine), add a paint layer with the brush button above the layers: there the brush paints and the eraser takes paint away.\n" +
                  "• Each stroke can be undone with Ctrl+Z; “Show all again” brings back the whole picture.\n" +
                  "• What you erase is kept with the layer and saved in the mod.",
                  "Oculta parte de un tatuaje sin tocar la imagen: coge el borrador (E) y pinta sobre la capa, en la textura o sobre el cuerpo en 3D. El pincel (B) recupera lo borrado, y V vuelve a mover.\n\n" +
                  "• Tamaño del pincel ([ y ]), punta (redondo, aerógrafo, lápiz, spray, tiza), suavidad y fuerza (bájala para ir desvaneciendo partes poco a poco).\n" +
                  "• Para pintar libremente (maquillaje, pecas, cicatrices, brillo), añade una capa de pintura con el botón del pincel encima de las capas: ahí el pincel pinta y el borrador quita pintura.\n" +
                  "• Cada trazo se deshace con Ctrl+Z; “Mostrar todo” recupera la imagen entera.\n" +
                  "• Lo que borras se guarda con la capa y dentro del mod."),
                "left.tools", TryIt: T("erase part of a layer.", "borra parte de una capa."), Done: () => cfg.Layers.Any(l => l.Mask is { IsFull: false }),
                Missing: needsLayer),

            new(T("Placement: flat or on the body", "Colocación: plana o sobre el cuerpo"),
                T("A layer is placed in one of two ways:\n" +
                  "• On the texture (flat): it sits on the texture and follows its UV layout. Best for overlays made for your body's texture and for anything inside one part.\n" +
                  "• On the body (3D): it is projected like a sticker from the 3D view, so it wraps around curves and crosses from one part to another (torso to arm, leg to foot) without cuts.\n\n" +
                  "Switching keeps the layer near the same spot.",
                  "Una capa se coloca de una de estas dos formas:\n" +
                  "• En la textura (plana): va sobre la textura y sigue su mapa UV. Lo mejor para overlays hechos para la textura de tu cuerpo y para lo que cabe en una sola parte.\n" +
                  "• En el cuerpo (3D): se proyecta como una calcomanía desde la vista 3D, así rodea las curvas y pasa de una parte a otra (del torso al brazo, de la pierna al pie) sin cortes.\n\n" +
                  "Al cambiar, la capa se queda cerca del mismo sitio."),
                "left.placement", Missing: needsLayer),

            new(T("3. The flat texture view", "3. La vista de la textura"),
                T("The skin's texture, with its UV layout on top: each body part is tinted with its colour from the legend (Torso, Hands, Legs, Feet). Paint only lands on the tinted parts.\n\n" +
                  "• Drag a layer to move it, drag a corner to resize it, drag the circle to turn it (Shift: steps of 15°). The arrow keys nudge it.\n" +
                  "• Wheel or the buttons at the top right: zoom; click the percentage to fit. Right or middle drag: move the view.\n" +
                  "• An orange outline means the layer is not on the body.",
                  "La textura de la piel, con su mapa UV encima: cada parte del cuerpo se tiñe con su color de la leyenda (Torso, Manos, Piernas, Pies). La pintura solo cae en las partes teñidas.\n\n" +
                  "• Arrastra una capa para moverla, una esquina para cambiar su tamaño y el círculo para girarla (Mayús: pasos de 15°). Las flechas la mueven un poco.\n" +
                  "• Rueda o los botones de arriba a la derecha: zoom; clic en el porcentaje para encajar. Arrastrar con el botón derecho o central: mover la vista.\n" +
                  "• Un contorno naranja indica que la capa no está sobre el cuerpo."),
                "view.canvas", TourView.Texture, Missing: needsBody),

            new(T("Colour or normal map", "Color o normal map"),
                T("Each skin has a colour texture and a normal map (the relief and how light falls on the skin). Choose here which one the texture view shows.\n\n" +
                  "Pictures paint the colour texture; normal map layers paint the relief. You can look at either while you work.",
                  "Cada piel tiene una textura de color y un normal map (el relieve y cómo cae la luz sobre la piel). Elige aquí cuál muestra la vista de textura.\n\n" +
                  "Las imágenes pintan la textura de color; las capas de normal map pintan el relieve. Puedes mirar cualquiera de las dos mientras trabajas."),
                "view.kind", TourView.Texture, Missing: needsBody),

            new(T("Snapping", "Ajuste automático"),
                T("While you drag on the texture, a layer snaps to the texture's edges and centre and to the edges and centres of your other layers; a pink line shows where. It also snaps straight when you turn it.\n\n" +
                  "Hold Alt to drag freely, or turn snapping off in the settings.\n\n" +
                  "For a full overlay made for your body's texture layout, “Fill” (in the layer's placement) covers the texture exactly.",
                  "Al arrastrar sobre la textura, la capa se ajusta a los bordes y al centro de la textura y a los bordes y centros de tus otras capas; una línea rosa muestra dónde. También se endereza sola al girarla.\n\n" +
                  "Mantén Alt para moverla libremente, o desactiva el ajuste en los ajustes.\n\n" +
                  "Para un overlay completo hecho para el mapa de textura de tu cuerpo, “Llenar” (en la colocación de la capa) cubre la textura exactamente."),
                "view.canvas", TourView.Texture, Missing: needsBody),

            new(T("4. Your body in 3D", "4. Tu cuerpo en 3D"),
                T("Switch between the flat texture and your body in 3D here (or with Tab). The 3D view shows the painted result from every side.\n\n" +
                  "The buttons next to it turn the view to the front, back, left and right; the last one fits the whole body.",
                  "Cambia aquí entre la textura plana y tu cuerpo en 3D (o con Tab). La vista 3D muestra el resultado pintado desde todos los lados.\n\n" +
                  "Los botones de al lado giran la vista de frente, de espaldas, a la izquierda y a la derecha; el último encaja el cuerpo entero."),
                "view.tabs", TryIt: T("open “Body (3D)”.", "abre “Cuerpo (3D)”."), Done: () => win.BodyViewShown),

            new(T("Moving around the body", "Moverse alrededor del cuerpo"),
                T("• Drag: turn around the body.\n" +
                  "• Right or middle drag: move the view.\n" +
                  "• Wheel: zoom.\n" +
                  "• Double-click: reset the view.",
                  "• Arrastrar: girar alrededor del cuerpo.\n" +
                  "• Arrastrar con el botón derecho o central: mover la vista.\n" +
                  "• Rueda: zoom.\n" +
                  "• Doble clic: restablecer la vista."),
                "view.body", TourView.Body, Missing: needsBody),

            new(T("Stickers on the body", "Calcomanías sobre el cuerpo"),
                T("Add a layer while the 3D view is open and it is placed on the body, where you are looking. A layer “On the body” is a sticker: drag it over the skin to move it; it follows the surface.\n\n" +
                  "• Ctrl+wheel: size. Alt+wheel: turn.\n" +
                  "• “Wrap around” rolls it round the arm, leg or waist under it like a band, so it carries on round the back instead of fading at the sides.\n" +
                  "• Size (cm), Depth and Wrap angle in its settings: lower the depth if it also paints an arm or the other side; the wrap angle says how far around curves it goes before fading.",
                  "Añade una capa con la vista 3D abierta y se coloca sobre el cuerpo, donde estás mirando. Una capa “En el cuerpo” es una calcomanía: arrástrala por la piel para moverla; sigue la superficie.\n\n" +
                  "• Ctrl+rueda: tamaño. Alt+rueda: giro.\n" +
                  "• “Envolver” la enrolla alrededor del brazo, la pierna o la cintura que tiene debajo, como una banda, para que siga por detrás en vez de desvanecerse por los lados.\n" +
                  "• Tamaño (cm), Profundidad y Ángulo de envoltura en sus ajustes: baja la profundidad si también pinta un brazo o el otro lado; el ángulo dice cuánto rodea las curvas antes de desvanecerse."),
                "view.body", TourView.Body, TryIt: T("put a layer on the body and drag it.", "pon una capa sobre el cuerpo y arrástrala."),
                Done: () => cfg.Layers.Any(l => l.Mode == PlacementMode.Projected), Missing: needsBody),

            new(T("5. Live preview", "5. Vista previa en vivo"),
                T("With this on, the result is shown on your character in game while you work, through a temporary Penumbra mod. Nothing is installed: it goes away when you turn it off or close the game. A green “on” chip says it is on your character now.\n\n" +
                  "The size next to it is the size of the preview textures: smaller ones update faster. The saved mod is always full size.",
                  "Con esto activado, el resultado se ve en tu personaje dentro del juego mientras trabajas, con un mod temporal de Penumbra. No se instala nada: se quita al desactivarlo o al cerrar el juego. Una etiqueta verde “activa” indica que ya está en tu personaje.\n\n" +
                  "El tamaño de al lado es el de las texturas de la vista previa: las pequeñas se actualizan antes. El mod guardado siempre va a tamaño completo."),
                "header.live"),

            new(T("6. Save as a mod", "6. Guarda como mod"),
                T("When you are happy, save it as a Penumbra mod (Ctrl+S): give it a name (and your name as author). It can enable itself in your collection above your other mods, and also make a .pmp file to share.\n\n" +
                  "Your layers and pictures are kept in the mod, and saving again with the same name updates it.",
                  "Cuando te guste, guárdalo como mod de Penumbra (Ctrl+S): ponle un nombre (y tu nombre como autor). Puede activarse en tu colección por encima de tus otros mods, y crear también un archivo .pmp para compartir.\n\n" +
                  "Tus capas e imágenes se guardan dentro del mod, y guardar otra vez con el mismo nombre lo actualiza."),
                "header.save"),

            new(T("Settings", "Ajustes"),
                T("The cog holds the language, whether to show the UV layout on the texture, snapping, and the direction of the game's normal maps (leave it as it is unless projected relief looks upside down in game).\n\n" +
                  "The guided tour and the list of keyboard shortcuts are there too.",
                  "El engranaje tiene el idioma, si se muestra el mapa UV sobre la textura, el ajuste automático y la dirección de los normal maps del juego (déjala como está salvo que el relieve proyectado se vea al revés en el juego).\n\n" +
                  "Ahí están también la visita guiada y la lista de atajos de teclado."),
                "header.settings"),

            new(T("You're ready!", "¡Listo!"),
                T("A quick recap: Read my body → pick a skin → add a picture or a normal map → place it flat on the texture or on the body in 3D → check it live → Save as mod.\n\n" +
                  "Start this tour again any time with the graduation cap at the top, the settings, or /skinstudio tour.",
                  "Resumen: Leer mi cuerpo → elige una piel → añade una imagen o un normal map → colócala plana sobre la textura o sobre el cuerpo en 3D → compruébalo en vivo → Guardar como mod.\n\n" +
                  "Vuelve a empezar esta visita cuando quieras con el birrete de arriba, los ajustes o /skinstudio tour.")),
        };
    }
}
