# Body Studio 0.13.0 – 0.14.0: changelog by idea

Three ideas from a user (scars made with Body Studio), and what was done for each.

---

## Idea 1 – "Only the normal map, without the background, to copy and paste onto other bodies"

**0.13.0**
- **Copy and paste layers and groups**: `Ctrl+C` / `Ctrl+V`, the right-click menu of a layer or group, or the new
  paste button above the layer list.
  - Paste into another project, on another character, or after reading another body: the clipboard stays while the
    plugin is loaded.
  - On a body with the same skin (same body mod), the scar lands in exactly the same place.
  - On a body with another texture layout, it goes onto the skin in hand and a warning says it may land somewhere else.
  - A pasted scar is a new scar: painting on it does not paint the original.
- **Save as PNG** (right-click a layer or group, or the button in the group panel):
  - A painted relief is saved as a **normal map with only the scar**: the flat background is transparent.
  - Colour and shine layers are saved with their tint, and whatever the eraser hid is transparent.
  - A group saves one file per layer: `Scar 1 - relief (normal map).png`, `Scar 1 - colour.png`, `Scar 1 - shine.png`.

**0.14.0**
- Copying and pasting also keeps the new groups (glow, shine, wet skin, your own groups) as one group, with their name.

## Idea 2 – "Groups" (many scars in different colours, opacity and strength)

**0.13.0**
- A scar's three layers (relief, colour, shine) are **one row** in the list, folded, named *Scar 1*, *Scar 2*…
  (rename it in the group panel), with a swatch of its colour.
- The group panel sets the **colour**, **colour strength**, **relief depth** and **shine** of the whole scar at once.
  One brush stroke still paints the whole scar.
- Show/hide, copy, save as PNG, ungroup or delete the whole group from its row or right-click menu.
- Scars made before this version are grouped automatically.

**0.14.0** – every effect is its own group, with each layer controlled on its own
- **Ready-made effects are groups too**: *Glow 1*, *Shine · wet 1*, *Matte 1*, *Wet skin 1* (material, shine and drops
  together)… each one is its own row, like the scars.
- **Group panel with every layer**: each layer of the group has its own eye, its main slider (colour strength, relief
  depth, shine, or the strength of a wet/oily material) and a button to open it alone with all its settings.
- **Make your own groups**: drag any layer onto a group's row to put it in, or right-click a layer → *Put in a group* →
  an existing group or *New group*. *Take out of the group* takes it out again.
- Grouping no longer means "painted together": only a scar's own layers share brush strokes. A picture or a glow put
  into a scar's group is still painted on its own.
- Folder icon for your groups and effects; the layered icon for scars (painted together).

## Idea 3 – "If I upload something that is not a normal map, show it on top" (to trace wounds)

**0.13.0**
- **Colour on top** (chip over the canvas in the *Normal map* and *Shine* views, on by default): what the colour layers
  painted is shown over the relief, so a tattoo, a photo of a wound or a scar's colour can be traced while painting the
  relief. Right-click the chip to change how strong it shows.
- **Only a guide to trace over** (option of colour pictures flat on the texture): shown in every view of the window
  but **never painted** on the skin, in the live preview or in the saved mod. A pencil-ruler icon marks guides in the
  list.
- Both only show on the flat texture view, not in the 3D view.

---

# Body Studio 0.13.0 – 0.14.0: cambios por idea

## Idea 1 – Solo el normal map, sin fondo, para copiarlo y pegarlo en otros cuerpos

**0.13.0**
- **Copiar y pegar capas y grupos**: `Ctrl+C` / `Ctrl+V`, el menú del clic derecho o el botón de pegar encima de la
  lista. Se pega en otro proyecto, en otro personaje o tras leer otro cuerpo; con el mismo mod de cuerpo queda en el
  mismo sitio; con otra distribución de textura va a la piel en uso y se avisa. La copia de una cicatriz es una
  cicatriz nueva (no pinta la original).
- **Guardar como PNG**: el relieve pintado sale como normal map **solo con la cicatriz**, con el fondo transparente;
  color y brillo con su tinte y sin lo borrado; un grupo guarda un archivo por capa.

**0.14.0**
- Copiar y pegar mantiene también los grupos nuevos (resplandor, brillo, piel mojada, tus grupos) con su nombre.

## Idea 2 – Grupos

**0.13.0**
- Las tres capas de una cicatriz son **una fila** plegada (*Cicatriz 1*, *Cicatriz 2*…), con la muestra de su color.
- Panel del grupo: **color**, **intensidad del color**, **profundidad del relieve** y **brillo** de toda la cicatriz.
  Un trazo sigue pintando toda la cicatriz.
- Mostrar/ocultar, copiar, PNG, desagrupar o borrar el grupo entero. Las cicatrices antiguas se agrupan solas.

**0.14.0** – cada efecto, su grupo, con control de cada capa
- **Los efectos preparados son grupos**: *Resplandor 1*, *Brillo · mojado 1*, *Mate 1*, *Piel mojada 1* (material,
  brillo y gotas juntos)…
- **El panel del grupo muestra cada capa** con su ojo, su deslizador (intensidad del color, profundidad del relieve,
  brillo o intensidad del material) y un botón para abrirla sola con todos sus ajustes.
- **Tus propios grupos**: arrastra una capa a la fila de un grupo, o clic derecho → *Meter en un grupo* → un grupo o
  *Grupo nuevo*; *Sacar del grupo* la saca.
- Agrupar ya no es "pintar juntas": solo las capas de una cicatriz comparten el trazo; lo que metas en su grupo se
  pinta por separado.

## Idea 3 – Ver encima lo que no es normal map, para calcar heridas

**0.13.0**
- **Color encima** (en las vistas *Normal map* y *Brillo*, activado por defecto; clic derecho: intensidad).
- **Solo una guía para calcar**: se ve en todas las vistas de la ventana, nunca se pinta en la piel, la vista previa
  ni el mod.
- Solo en la vista plana de la textura, no en 3D.
