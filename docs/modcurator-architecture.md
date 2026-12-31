# Mod Curator: estructura del código

Un mapa para orientarse. Cada carpeta tiene una sola responsabilidad y cada archivo un solo tipo. Las clases grandes
(`Plugin`, `Analyzer`, `MainWindow`) son `partial`: un archivo por zona, todos en el mismo namespace.

```
src/ModCurator/
├─ Plugin/                     Punto de entrada (IDalamudPlugin), repartido por responsabilidad
│  ├─ Plugin.cs                Servicios de Dalamud, arranque y cierre, ventanas, comandos, análisis
│  ├─ Plugin.Changes.cs        Cola de movimientos/renombrados (4 ms por frame), desactivar mods, deshacer por tipo
│  ├─ Plugin.Preview.cs        Abre la ventana de vista previa con los cambios de una acción
│  ├─ Plugin.Ignore.cs         Avisos ignorados
│  └─ Plugin.Feedback.cs       Notificaciones de mods nuevos
├─ Config/                     Configuración guardada (¡no cambiar nombres ni namespace de estos tipos!)
│  ├─ Configuration.cs         Ajustes del usuario
│  ├─ HairBackup.cs            Copias de seguridad del arreglo de pelo
│  └─ ConfigurationExtensions.cs  Copia de los ajustes para el análisis en segundo plano
├─ Localization/
│  ├─ Text.cs                  T() / TF(): cada texto visible se escribe en inglés y en español en el código; alemán,
│  │                           francés y japonés salen de tablas (Text.Language, UiLang)
│  └─ de.json, fr.json, ja.json  Tablas incrustadas (EmbeddedResource), con el texto inglés como clave; lo que falte
│                              sale en inglés. scripts/check_plugin_text.py comprueba marcadores y cobertura
├─ Ipc/                        Hablar con Penumbra y Glamourer (solo IPC, sin lógica)
├─ Tutorial/                   Visitas guiadas y consejos (namespace ModCurator.Tutorial)
│  ├─ TourContent.cs           Textos de cada visita (Tour → TourStep: sección, sub-pestaña y ancla) y consejos (Tip);
│  │                           se construyen con T() en el idioma actual y se rehacen al cambiarlo
│  └─ TutorialService.cs       Las ventanas apuntan dónde está cada parte (Anchor, AnchorWindow, AnchorRect: solo la
│                              parte visible; la ventana se desplaza sola hasta el ancla del paso); Draw, después de
│                              las ventanas, resalta el ancla y pone la burbuja al lado de la ventana. Ofrece la visita
│                              general la primera vez y la de cada sección la primera vez que se entra en ella
├─ Services/
│  ├─ Scanner.cs               Lee Penumbra + Glamourer + disco en segundo plano y lanza el análisis
│  ├─ ChangeHistory.cs         Historial de deshacer (movimientos, renombrados, desactivados, diseños), guardado en disco
│  ├─ GlamourerBridge.cs       Cambios en diseños: en vivo por IPC (UpdateDesign) o cerrando Glamourer un momento
│                              (/xldisableplugintemp), editando sus archivos con copia y volviéndolo a abrir
│  ├─ Wardrobe.cs              Vestidor: ponerse un diseño (ApplyDesign, con sus mods), probarlo y volver (guarda el
│                              estado con GetStateBase64 y lo devuelve con ApplyState), quitar glamour y borrar diseños
│                              con copia en glamourer-backups/deleted (se deshace con AddDesign)
│                              Un diseño de carpeta vinculada pone a tu personaje en esa colección (SetCollectionForObject,
│                              asignación individual guardada); la anterior queda en la configuración y se devuelve al
│                              volver al equipo del juego, al acabar de probar o con un diseño de carpeta sin vínculo
│                              Fotos: Plugin.PictureCollection (la vinculada, o tu colección de antes si el Vestidor
│                              te cambió de colección y el diseño no tiene vínculo)
│  ├─ Studio.cs                Fotos en el probador del juego (AgentTryon, CharaView): Glamourer.ApplyDesign sobre su
│                              personaje (índice 442) lo viste como "Ponérmelo" sin tocarte; si falla, se viste aquí
│                              (tu estado de Glamourer + diseño: DrawData, SetItemSlotData, mods temporales). Guarda
│                              su textura como foto; en tanda, un diseño tras otro. Usa estructuras internas
│                              (FFXIVClientStructs): puede romperse con un parche (queda el método "Mi personaje")
│  ├─ SyncWeight.cs            Lo que compartes con plugins de sincronización (Player Sync, Lightless): pide a Penumbra
│                              las rutas que usa tu personaje (GetGameObjectResourcePaths) y mide en segundo plano
│  ├─ McdfExport.cs            Guardar un diseño como .mcdf: Wardrobe.Try, redibujar, esperar a que cargue, pedir a
│                              Penumbra / Glamourer / Customize+ lo que lleva y escribirlo en segundo plano. El formato
│                              (LZ4 «legacy», cabecera JSON y archivos) y qué archivos entran: Data/McdfFile.cs
│  ├─ CollectionOverlay.cs     Fotos de carpetas vinculadas a una colección: Penumbra viste el probador con TU colección
│  │                           (lo trata como tú) y las colecciones temporales no admiten ajustes de mods, así que pone
│  │                           como ajustes temporales (con clave) las diferencias con la colección vinculada en tu
│  │                           colección, pocos por fotograma, y los quita al terminar (Studio y Thumbnails)
│  ├─ Collage.cs               Collage PNG de las fotos mostradas en el Vestidor (lee las texturas con TextureReadback)
│  └─ Thumbnails.cs            Fotos de los diseños: se pone cada uno, espera, captura la imagen del juego antes de
│                              dibujar las ventanas de Dalamud, recorta alrededor del personaje y guarda un PNG 300×400
│                              en thumbnails/; carga solo las fotos visibles y libera las que no se ven
├─ Data/                       Lo que se lee, sin nada de interfaz
│  ├─ Model/                   Snapshot, PenumbraState, ModEntry, ModFiles, CollectionEntry, DesignEntry…
│  ├─ Paths/                   GamePaths (qué cambia cada ruta del juego), ContentKind, HairRole,
│  │                           Jobs (job de un mod de skills; teletransporte, class swap), RaceFamilies
│  │                           (raza sin género y nombres de carpetas de raza: "Aura", "Miqote", "OmniRace"…)
│  ├─ CollectionLinks.cs       Carpeta de diseños → colección (la subcarpeta hereda; la más cercana gana)
│  ├─ CollectionDiff.cs        Qué ajustes temporales hacen que una colección muestre los mods de otra
│  ├─ DesignPieces.cs          Piezas de ropa de un diseño (e6062_top…) y qué colección las explica mejor
│  ├─ SyncFiles.cs             VRAM de cada textura (tamaño − cabecera de 80 bytes), triángulos de cada .mdl (LOD0)
│  │                           y a qué mod pertenece cada archivo
│  ├─ DiskReader.cs            Lee los mods del disco (con caché por fecha) y resume su contenido
│  └─ DiskReader.Cache.cs      Guarda esa caché en `mod-cache.json.gz` para la sesión siguiente
├─ Analysis/                   Qué está mal y cómo ordenarlo (se puede probar fuera del juego)
│  ├─ Finding.cs, Report.cs, Rules.cs, Severity.cs, Area.cs
│  ├─ Analyzer/                Las reglas, un archivo por zona: Mods, Conflicts, Folders, Collections, Designs
│  └─ Organize/                Organizer (dónde va cada mod), FolderScheme (claves y familias), Splitter (dividir
│                              carpetas por pieza/tipo/raza), Names (limpiar nombres), FolderStats (estadísticas
│                              de la pestaña Carpetas), FolderMap, PlannedMove…,
│                              DesignOrganizer (dónde va cada diseño de Glamourer, aprendiendo tus carpetas)
├─ Fixes/Glamourer/            AutomationFile (cambiar el diseño de una fila de automation.json; lo usa
│                              GlamourerBridge.StartAutomation con Glamourer cerrado), DesignFiles (editar los diseños con copia; formato nuevo y sort_order.json) y
│                              DesignHistory (qué se guarda para deshacer y cómo se deshace)
├─ Fixes/Hair/                 Pelo pre-Dawntrail: comprobar (HairChecks, HairPairs), convertir (HairMath),
│                              leer .tex (TexReader) y aplicar con copia de seguridad (HairFixer)
└─ Windows/
   ├─ Main/                    Ventana principal. Layout: barra lateral agrupada por plugin (Inicio; Penumbra: Mods,
   │                           Carpetas, Colecciones; Glamourer: Vestidor, Diseños, Automatización; abajo Herramientas
   │                           (Tab.Tools: pelo Dawntrail, copias, probador y peso de lo que compartes), Ajustes y Guía). Widgets:
   │                           Card (panel detrás de un grupo, con ChannelsSplit: sin anidar ni tablas dentro; con un
   │                           grupo, todas las tarjetas del grupo miden lo que la más alta del fotograma anterior), Chip,
   │                           Pill, ShareBar, FlatIcon; cabecera común (Header), sub-pestañas (SubTabs) y
   │                           barra inferior fija (análisis, tareas en curso, menú único de Deshacer). Sin análisis,
   │                           cada sección muestra AnalysisPanel (leyendo, error o botón Analizar); con resultados
   │                           antiguos o un error, Header añade AnalysisBanner con el botón. Sections: cada
   │                           sección; Home (con HomeStats: disco, activos, tipos, más pesados, creadores, razas y diseños, calculado una vez por análisis); Issues (lista de avisos en dos paneles: tipos a la izquierda, avisos del
   │                           tipo elegido a la derecha, filas que se despliegan y "mostrar más"; filtrable por
   │                           sección con SectionOf); Automation activa o desactiva cada set con el comando
   │                           /glamour automation enable|disable <posición> (la IPC solo tiene el interruptor global);
   │                           Organize (dentro de Carpetas), Folders, Mods, Designs, Guide, Settings, Diagnostics; Actions (botones de
   │                           cada aviso); Wardrobe (tarjetas del Vestidor) y WardrobeTools (selección con Ctrl/Mayús+clic,
   │                           arrastrar tarjetas a carpetas, "Mover a…", comparar dos diseños, aleatorio y collage) y
   │                           WardrobeCollections (clic derecho en una carpeta: colección de sus fotos, una subcarpeta
   │                           por colección, ordenar diseños por colección)
   ├─ UiKit.cs                 Paleta (Accent, Muted, colores de Penumbra/Glamourer…), S() para escalar, Icon(), Fit(),
   │                           IconTextButton (acción principal) y FlatIcon (secundaria); todos los Windows lo usan con
   │                           `using static`. Widgets añade Segmented (selector de opciones), SameLineIfFits y CheckboxWidth
   ├─ Studio/                  StudioWindow: el probador experimental, con la vista en vivo y el registro de cada paso
   └─ Preview/                 Ventana de vista previa paginada (PreviewWindow, PreviewItem, PreviewRequest): lista, o
                               galería con fotos (PreviewRequest.Gallery, PreviewItem.Picture) para borrar diseños;
                               Danger pinta en rojo el botón de aplicar

tests/ModCurator.Tests/        Pruebas sin el juego: análisis, organizador, pelo, lector de texturas, peso para
                               sincronización e idiomas
```

## Flujo de un análisis

1. `Plugin` pide un análisis (al abrir, al cambiar mods o a mano) y `Scanner` lo hace en segundo plano.
2. `Scanner` lee Penumbra y Glamourer por IPC, y `DiskReader` lee los archivos de cada mod (con caché).
   La caché se guarda en `mod-cache.json.gz` (carpeta de configuración) tras cada análisis que la cambia, y el primer
   análisis de la sesión parte de ella: solo se leen los mods que cambiaron y no se vuelven a calcular los hashes de
   los posibles duplicados. Solo guarda lo leído (opciones, mapa de archivos, tamaños, huella, hash); el tipo de cada
   mod se recalcula al cargar (`DiskReader.Classify`), así una actualización aplica sus reglas nuevas sin borrarla.
   Si cambia la forma de LEER los archivos, sube `CacheFormat` en `DiskReader.Cache.cs`.
3. `Analyzer.Run` aplica las reglas y devuelve un `Report` con los `Finding`, cada uno con su explicación y arreglo.
   `Organizer.Plan` calcula dónde debería ir cada mod; `Splitter.Plan` cómo dividir una carpeta.
4. `MainWindow` lo muestra. Cada acción pasa por `PreviewWindow` antes de aplicarse.
5. `Plugin.Changes` aplica los cambios poco a poco (sin congelar el juego) y los apunta en `ChangeHistory`
   (`undo-history.json`). Cada tipo se deshace por separado: deshacer un movimiento solo devuelve la carpeta y deshacer
   un renombrado solo el nombre, así no se pisan.
6. Los diseños de Glamourer van por `GlamourerBridge`: nombres y asociaciones en vivo si Glamourer tiene `UpdateDesign`;
   mover de carpeta no existe en su API, así que lo desactiva temporalmente, aplica `DesignFiles.Apply` (con copia en
   `glamourer-backups/`) y lo vuelve a activar. El paso del historial se guarda (o se quita, al deshacer) al terminar.

## Reglas

- Todo texto visible pasa por `T()` / `TF()` con inglés y español. `scripts/check_plugin_text.py` comprueba en CI
  que los dos idiomas usan los mismos `{0}`, `{1}`…
- `Data/` y `Analysis/` no usan ImGui ni servicios de Dalamud: `tests/ModCurator.Tests` los compila tal cual.
  Ejecutar con `dotnet run -c Release --project tests/ModCurator.Tests` (necesita `DALAMUD_HOME`).
- El namespace es el de la carpeta de primer nivel (`ModCurator.Analysis`, `ModCurator.Windows`…). `Plugin/`,
  `Config/`, `Localization/` y `Services/` están en `ModCurator`.
- Los tipos de `Config/` se guardan en el archivo de configuración: renombrarlos o moverlos de namespace rompe la
  configuración de los usuarios.
- Ningún cambio se aplica sin vista previa, y todo se puede deshacer (movimientos, nombres, desactivar, pelo), también
  tras reiniciar el juego.
- El lector BC7 propio se compara con el de Penumbra en la primera textura BC7 de cada sesión; si no coinciden, el
  BC7 se lee con Penumbra hasta el siguiente reinicio.

## Género y packs (organizador)

- `Genders` lee el género de un mod de sus rutas (código de raza: impar ♂, par ♀; ≥ 85 % de un género, si no unisex) y,
  si no dicen nada, de su nombre (TBSE, HRBody ♂; Bibo, Gen3, YAB… ♀). Las carpetas, de su nombre o de un padre
  ("Gear - Female", "Bodies/TBSE"), o aprendido de sus mods (`FolderMap.LearntGender`).
- Solo para equipo, cuerpos y el resto (`UsesGender`); pelo, caras, orejas y colas van por carpeta de raza.
- `GenderHome` = carpeta del usuario por tipo y género. Si solo hay carpeta del otro género se usa la misma ruta con el
  género cambiado (`Genders.Swap`). Un mod en una carpeta de su género y de su familia se respeta.
- `GearPack` ("Gear/Refits & Packs"): mods de equipo o armas que cambian ≥ 6 modelos distintos (refits, upscales).
- En equipo solo cuentan los modelos (.mdl): las texturas se comparten entre razas y suelen llevar c0201. Con modelos de
  los dos géneros el mod es unisex.
- Carpetas temáticas (`Organizer.IsTheme`: venue, NSFW, commission, WIP, gpose, event, collab): sus mods no se mueven y
  nunca son el destino de otros mods.
- `ClimbHomes`: la casa de un tipo sube al padre cuando todo lo que hay debajo del padre es de ese tipo (Makeups en vez
  de Makeups/Aerin).
- "En una carpeta mezclada" solo si la familia de la carpeta no encaja con el mod.
- Claves nuevas: `FaceSculpt` (caras con modelos), `FaceAll` (texturas de cara de ≥ 3 razas: dientes, Faces+…; sin
  carpeta propia van junto a la carpeta de caras, en "Face textures"). `vfx/lockon/` (marcadores) cuenta como UI.

## Ventana principal

- Los avisos se muestran en la sección que los arregla (`SectionOf(rule)`): mod.legacyhair → Herramientas (pelo); mod.root,
  mod.misfiled y folder.* → Carpetas; el resto de mod.* → Mods; coll.* → Colecciones; auto.* → Automatización; design.*
  y dfolder.* → Diseños. "Todos los avisos" (Inicio) los junta.
- `MainWindow.Tab` se guarda como int en `Configuration.LastSection`: solo se añaden valores al final.
- Los resultados de las acciones (`SetStatus`) salen como notificaciones de Dalamud, no como texto en la ventana.
- Visitas guiadas: cada parte que una visita señala llama a `plugin.Tutorial.Anchor("clave")` justo después de
  dibujarse (o `AnchorWindow` dentro de un hijo, o `AnchorRect` para un grupo de botones). Un paso con `Section` abre esa
  sección (y `Sub`, su sub-pestaña) con `MainWindow.ShowForTour`. Si el ancla no se dibuja (sin análisis, plugin sin
  cargar, otra sección), la burbuja señala la ventana y lo dice. Vistos y terminados se guardan en
  `Configuration.SeenTips` / `CompletedTours`. Textos nuevos: inglés y español en `TourContent`, y en las tablas
  de, fr y ja como el resto.

## Vestidor

- `Thumbnails.Tick` va en `UiBuilder.Draw` (también con la ventana cerrada): la captura, el recorte (`WorldToScreen` de
  pies y cabeza; la altura sale de raza, sexo y altura del personaje) y las llamadas a Glamourer van en ese hilo.
- Se ordena con las carpetas de Glamourer: árbol a la izquierda (Todos, Favoritos, raíz y carpetas, con su número de
  diseños según el filtro) y, a la derecha, las tarjetas de la carpeta elegida y una sección plegable por subcarpeta.
  Solo se cargan las fotos de las tarjetas visibles.
- En GPose se usa la copia del personaje (objeto 201); fuera, el personaje del mundo (objeto 0).
- Hacer fotos guarda antes tu aspecto y lo devuelve al terminar. Si el personaje no se ve entero, la tanda se para.
- Una foto está desfasada cuando el archivo del diseño en Glamourer es más nuevo que la foto.
- Borrar un diseño pasa por la vista previa; deshacerlo lo crea de nuevo (con otro id, al que pasan su foto y su estrella).
- Fotos: por defecto en el probador (estudio), vestido por Glamourer; "Mi personaje" es el método antiguo, en
  pantalla. "Abrir en el estudio" (clic derecho en una tarjeta, o `/curator studio`) enseña la vista en vivo y el
  registro de cada paso.
- Cada foto del estudio: el probador vuelve a tu aspecto (ApplyState con tu estado al empezar), Glamourer aplica el
  diseño, se espera a que el modelo cargue (`HasModelInSlotLoaded` y `HasModelFilesInSlotLoaded` a 0) y al margen
  elegido, y se guarda. Los botones de fotos actúan sobre la carpeta elegida en el árbol (con sus subcarpetas).

