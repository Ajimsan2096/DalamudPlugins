# Skin Studio: auditoría completa (0.5.0 → 0.6.0)

Alcance: todo `src/SkinStudio` (ventana, lienzo, vista 3D, pincel, servicios, exportador, IPC de Penumbra, visita
guiada) y sus pruebas. Se comparó la interfaz con la de **Mod Curator** (`UiKit`, tarjetas, chips) y **LinguaBridge**
(`Ui.cs`, auditoría UI 1.13), para que los tres plugins se vean como una misma familia.

Criterios: que no se pierda trabajo, que nada quede colgado en el juego (mods temporales, archivos), rendimiento por
frame, claridad de la interfaz, accesibilidad (escala de fuente, nunca solo el color, tooltips en iconos) e idioma.

Leyenda de gravedad: **Alta** (pierde trabajo o deja el juego en mal estado), **Media** (comportamiento incorrecto o
confuso), **Baja** (pulido).

## 1. Fallos encontrados y corregidos

| # | Gravedad | Dónde | Problema | Arreglo |
|---|----------|-------|----------|---------|
| 1 | Alta | `UndoStack` | Cada clic en una capa (para poder arrastrarla) guardaba un paso de deshacer aunque no cambiara nada: Ctrl+Z "no hacía nada" varias veces seguidas, y un simple clic tras deshacer **borraba todo lo que se podía rehacer**. | El paso se guarda "pendiente" y solo se confirma si las capas cambiaron de verdad (comparación por valor + máscaras). Los clics ya no gastan pasos ni tiran el rehacer. Pruebas nuevas. |
| 2 | Alta | Cambiar imagen + deshacer/rehacer | Al rehacer un "Cambiar la imagen", la capa volvía sin imagen y se quedaba en "(cargando…)" para siempre. | Tras deshacer/rehacer se cargan las imágenes que falten (`EnsureImages`), desde una caché por archivo: es instantáneo. |
| 3 | Alta | `Workspace.Dispose` | Si el plugin se descargaba mientras se horneaba, el horneado terminaba después y **volvía a poner el mod temporal** en el personaje, que se quedaba ahí hasta cerrar el juego. | Bandera `disposed` y comprobación de cancelación justo antes de aplicar la vista previa. |
| 4 | Media | `SwitchPlacement` | Si no se podía pasar una capa de plana a 3D (o al revés), se llamaba a `Undo()`: se perdía un paso real y se llenaba el rehacer con basura. | La conversión se calcula sobre una copia; solo si sale bien se guarda el paso y se aplica. |
| 5 | Media | `ModExporter.Status` | El mensaje "Guardado como…" (o un error de guardado) se quedaba **para siempre** en la cabecera y tapaba los errores posteriores de pintado o de vista previa. | El estado caduca (12 s, 1 min si es un error) y los avisos de pintado/vista previa vuelven a verse. |
| 6 | Media | Guardar otra vez | Cada guardado subía la prioridad del mod en 1 (se comparaba consigo mismo). | `HighestPriority` excluye el propio mod. |
| 7 | Media | Guardar otra vez | Las texturas de un guardado anterior que ya no usaba ninguna capa se quedaban en la carpeta del mod (y en el `.pmp`), igual que las copias de imágenes de capas borradas. | Al reescribir un mod de Skin Studio se borra su carpeta `chara` y los archivos del proyecto de capas que ya no existen. |
| 8 | Media | Cambiar la imagen | Lo borrado con el borrador se aplicaba a la imagen nueva (zonas ocultas sin sentido). | Al cambiar la imagen se quita la máscara (se puede deshacer). |
| 9 | Media | Carga de imágenes | Cambiar la imagen dos veces rápido: la carga lenta de la primera podía llegar la última y ganar. `ImageError` se escribía desde un hilo de fondo. | Solo se aplica si la ruta sigue siendo la de la capa; todo se escribe en el hilo del framework. |
| 10 | Media | Inicio del plugin | Con varias imágenes movidas o borradas salía **una notificación por imagen** al cargar el juego. | Un solo aviso con la lista y qué hacer. |
| 11 | Media | Imágenes enormes | Una imagen de 8K ocupaba ~256 MB en memoria por capa. | Se reducen a 4096 px de lado al abrirlas (la máscara va en coordenadas de imagen, no cambia nada). |
| 12 | Media | Releer el cuerpo | Si cambiaban las texturas, las capas planas de una piel que ya no existía iban siempre a la primera piel (un tatuaje de la pierna podía acabar en el torso). | Se buscan por las partes del cuerpo (la piel nueva con las mismas partes) y se guarda el cambio. |
| 13 | Media | Vista previa sin colección | Si Penumbra no daba colección, la vista previa se mandaba a la colección vacía y salía "error N" sin explicación. | Mensaje claro: vuelve a leer tu cuerpo. |
| 14 | Media | Rueda en 3D | Ctrl/Alt+rueda **escribía la configuración en disco en cada paso** de la rueda y Ctrl+rueda reiniciaba la profundidad ajustada a mano. | Se repinta al momento y se guarda al parar; la profundidad escala en proporción. |
| 15 | Media | `LayerMask.IsFull` | Se recorría la máscara entera (hasta 4 millones de valores) **en cada frame** con una capa seleccionada. | Se calcula una vez por revisión de la máscara. |
| 16 | Baja | Lienzo | Las texturas de GPU de capas borradas no se liberaban hasta cerrar el plugin. | Se liberan en cuanto la capa ya no existe. |
| 17 | Baja | `PenumbraIpc.Available` | Una llamada IPC por frame. | Se pregunta como mucho una vez por segundo. |
| 18 | Baja | Duplicar | Una capa 3D duplicada caía exactamente encima de la original (parecía que no pasaba nada). | Se desplaza un cuarto de su ancho; la copia se llama "… copia". |
| 19 | Baja | Doble clic en el lienzo | Con una capa seleccionada, el doble clic para encajar la vista no funcionaba en ningún sitio. | Funciona en cualquier sitio vacío (no sobre una capa). |
| 20 | Baja | `[` y `]` | El tamaño del pincel cambiado con el teclado no se guardaba. | Se guarda. |
| 21 | Baja | Textos | "Start the guided tour" y el tooltip del birrete estaban solo en inglés; la visita entera solo en inglés. | Todo en inglés y español (ver §3). |
| 22 | Baja | Añadir varias imágenes | Varias imágenes a la vez quedaban todas apiladas en el mismo punto. | Se escalonan. |

## 2. Interfaz: rediseño

Nuevo `Windows/Ui.cs`, del mismo sistema que `LinguaBridge/Windows/Components/Ui.cs` y `ModCurator/Windows/UiKit.cs`
(mismo `Accent`, `Muted`, `Success`/`Warning`/`Danger`, escala con `ImGuiHelpers.GlobalScale`):

- **Colores**: `Accent` (acciones), `Ink` (rosa, capas de color), `Relief` (turquesa, capas de relieve),
  `Success`/`Warning`/`Danger`, `Muted` para texto secundario (más legible que `TextDisabled`).
- **Componentes**: `Section` (icono + título + regla), `Button` (icono + texto; uno primario por zona), `IconButton` /
  `GhostButton` (siempre con tooltip), `Segmented`, `Chip`, `Callout`, `Status` (icono o spinner + texto), `OverlayText`.

| Zona | Antes | Ahora |
|------|-------|-------|
| Cabecera | Botones y casillas sueltos, "Guardar" sin jerarquía, estado en texto de colores. | Barra: *Leer mi cuerpo* (primario hasta leerlo), menú *Proyecto*, vista previa con etiqueta verde "activa"; a la derecha visita, ajustes y **Guardar como mod** (primario, con tooltip que explica por qué está desactivado). Debajo, una línea de estado con chips (colección, pieles, archivos ilegibles) e icono/spinner para leer, pintar, guardar (con barra de progreso) y errores. |
| Pieles | Lista de texto "Torso + Manos · archivo.tex". | Filas con chips de color de cada parte (los mismos colores que el mapa UV) y cuántas capas planas tiene cada piel. El aviso de equipo es un recuadro con qué hacer. |
| Capas | Casilla + icono gris + nombre; avisos solo en tooltip. | Ojo para mostrar/ocultar, icono de tipo en color (rosa/turquesa), nombre recortado con "…", icono de colocación (cubo = 3D, cuadrícula = plana) y un icono de estado (error, fuera del cuerpo, otra piel). **Arrastrar para reordenar.** Estado vacío que dice qué hacer. |
| Capa seleccionada | Botones con marco, combos para tipo y colocación. | Acciones como botones planos (borrar en rojo), nuevo **"Volver a abrir la imagen"**, tipo y colocación como controles segmentados con icono, botón para quitar el tinte, secciones con título (*Borrador y pincel*, *Colocación*). Si la imagen no abre: recuadro rojo con *Elegirla de nuevo* y *Reintentar*. |
| Vistas | Radio buttons "Textura / Cuerpo (3D)"; Color/Normal map en el panel izquierdo. | Control segmentado con iconos (Tab alterna); Color/Normal map junto a la vista que afecta; cámaras como iconos. |
| Lienzo | Ayuda en texto gris que se perdía sobre texturas claras; sin indicador de zoom. | Ayuda y leyenda sobre cajas translúcidas, botones de zoom − / % / + (clic en el % encaja), asas con contorno oscuro (se ven sobre cualquier piel), estado vacío centrado con icono. |
| Ventanas emergentes | Guardar y Ajustes sin estructura. | Secciones con icono; Guardar avisa de capas ocultas o sin imagen, enfoca el nombre, Intro guarda; tabla de **atajos de teclado**. |

Nuevos atajos: Ctrl+S (guardar), Ctrl+D (duplicar), Ctrl+Shift+Z (rehacer), flechas (mover la capa plana 1/1024,
Mayús ×10; un paso de deshacer por ráfaga), Tab (textura ↔ 3D). Comandos: `/skinstudio save`,
`/skinstudio preview` (alternar) y `/skinstudio preview off`.

## 3. Funciones nuevas

- **Abrir un mod guardado** (*Proyecto → Abrir un mod guardado…*): el exportador ya guardaba `skinstudio/project.json`,
  las imágenes y las máscaras dentro del mod, pero no había forma de volver a abrirlo (era la fase 3 pendiente). Lista
  los mods de Skin Studio de la carpeta de Penumbra (nombre, capas, fecha, autor, buscador), los abre con sus
  imágenes y lo borrado, y deja el nombre puesto para que guardar actualice ese mismo mod. Se puede deshacer.
- **Proyecto nuevo**: quitar todas las capas de una vez, con confirmación y deshacer.
- **Volver a abrir la imagen** de una capa (tras editarla en otro programa) y recuperar una imagen perdida.
- **Visita guiada en español** (y en inglés), actualizada a la interfaz nueva, con un paso nuevo para *Proyecto*.

## 4. Pruebas

`tests/SkinStudio.Tests`: 14 comprobaciones nuevas (deshacer que ignora clics sin cambios, que no tira el rehacer,
pasos de pincel, caché de `IsFull`, encontrar y abrir un proyecto guardado con su máscara). Todas pasan, igual que las
anteriores. La compilación del plugin no da avisos.

## 5. Pendiente / recomendaciones

No se pudo probar dentro del juego (este entorno no ejecuta FFXIV). Hay que comprobar en el cliente:

- Alineación de los chips sobre las filas de pieles y capas a escala 100 / 150 / 200 %, y con temas claros.
- Que los botones de zoom sobre el lienzo reciben el ratón (se dibujan antes que la zona de arrastre a propósito).
- Arrastrar capas en la lista para reordenarlas.

### Hecho en 0.7.0

Las siete ideas de esta lista se hicieron en 0.7.0, después de reorganizar la arquitectura (ver
`docs/skinstudio-architecture.md`, secciones *Editar y deshacer* y *Servicios*):

| # | Idea | Cómo quedó |
|---|---|---|
| 1 | Gizmo en 3D | Asas de tamaño en las esquinas y círculo de giro sobre la calcomanía; el sentido del giro se mide al empezar. |
| 2 | Escala con el ratón en la textura | Esquina opuesta fija y proporciones; Mayús libre; Ctrl desde el centro; asas de borde; ajuste del borde que se mueve si la capa está recta (`Core/UvBox.cs`). |
| 3 | Simetría | *Ambos lados (en espejo)* en capas sobre el cuerpo: reflejo exacto, misma imagen, ajustes y máscara; contorno tenue en 3D. Desactivado con explicación en capas planas. |
| 4 | Relieve desde imagen y máscaras | *Es un mapa de alturas* en capas de relieve (Sobel, en caché por imagen); nuevo tipo **Brillo** que pinta un canal de la textura de máscara, con su vista en gris en el lienzo. |
| 5 | Aviso de más de 64 capas | Chip naranja en la barra de estado con las capas que no se pintan por textura. |
| 6 | Más idiomas | Alemán, francés y japonés (351 textos), con tablas JSON como Mod Curator; `scripts/check_plugin_text.py` los revisa en CI. |
| 7 | Reducir movimiento | Ajuste en *Interfaz*: spinner quieto (tres puntos) y resaltado de la visita sin parpadeo. |

Pruebas nuevas: `EditorTests` (editor, ráfagas, reasignar pieles) y `FeatureTests07` (asas, simetría, alturas, brillo,
límite de capas). Siguen sin probarse en el juego; además de lo de arriba, comprobar: el sentido del giro en 3D desde
detrás, qué canal de la máscara de la piel cambia el brillo con cada shader, y los textos largos en japonés.

### Lista original (0.6.0)

Ideas para siguientes versiones, por orden de valor:

1. **Gizmo en 3D**: asas de tamaño y giro sobre la calcomanía (ahora solo con Ctrl/Alt+rueda o los deslizadores).
2. **Escala no uniforme con el ratón** en la textura (Mayús en una esquina) y escala desde una esquina fija.
3. **Simetría**: pintar o colocar a la vez en los dos lados del cuerpo.
4. **Relieve desde una imagen** (altura → normal map) y capas de máscara (brillo/suavidad), ya previstas en la fase 3.
5. Avisar en la interfaz cuando una textura tiene más de 64 capas (el horneado ignora las siguientes sin decirlo).
6. Más idiomas (japonés, alemán, francés), con el mismo sistema de JSON que LinguaBridge y Mod Curator.
7. Opción "reducir movimiento" para el spinner y el pulso de la visita, como en LinguaBridge.
