# <img src="../src/ModCurator/images/icon.png" alt="" width="40" align="top"> Mod Curator: guía completa

[← Volver al README](../README.md)

Lee el estado de **Penumbra** y **Glamourer** y te ayuda a mantenerlos ordenados, con una explicación y un arreglo para
cada cosa que encuentra. Interfaz en español, inglés, alemán, francés y japonés (*Ajustes → Idioma*).

**Contenido:** [Comandos](#comandos) · [Cambios y deshacer](#solo-cambia-lo-que-apruebas) · [Qué revisa](#qué-revisa) ·
[Pelo pre-Dawntrail](#pelo-pre-dawntrail) · [Ordenar mods](#ordenar-mods-automáticamente) ·
[Ordenar diseños](#ordenar-diseños-de-glamourer) · [Vestidor](#vestidor) · [Lo que compartes](#lo-que-compartes) ·
[Análisis](#análisis) · [Visitas guiadas](#visitas-guiadas)

## Comandos

| Comando | Qué hace |
|---|---|
| `/curator` | Abre la ventana |
| `/curator scan` | Vuelve a analizarlo todo |
| `/curator settings` | Ajustes |
| `/curator studio` | Probador para las fotos de los diseños |
| `/curator guide` | Guía corta: carpetas, nombres, colecciones, prioridades, diseños y mantenimiento |
| `/curator tour` · `/curator tour wardrobe` | Visita de toda la ventana · de una sección (`mods`, `folders`, `designs`…) |
| `/curator tips on` · `off` | Consejos breves |
| `/curator changelog` | Novedades |

## Solo cambia lo que apruebas

Usa las APIs oficiales (IPC) de los dos plugins y lee sus archivos sin modificarlos, salvo los diseños de Glamourer al
[ordenarlos](#ordenar-diseños-de-glamourer).

- **Vista previa**: cada cambio se ve antes en una lista completa, paginada y con filtro. Puedes marcar o desmarcar uno a
  uno, por página o todos, y editar el destino. Sirve para mover o renombrar mods en la lista de Penumbra, dividir carpetas
  grandes, desactivar mods tapados por otros y convertir pelo pre-Dawntrail.
- **Deshacer**: desde el menú *Deshacer* (abajo a la derecha), cada tipo por separado (movimientos, renombrados, mods
  desactivados). El historial sigue ahí después de reiniciar el juego.

## Qué revisa

**Mods**

- Mods sueltos en la raíz, con una carpeta sugerida según lo que cambian (Hair, Face, Body, Gear/Head…, Accessories,
  Animations, VFX, UI…), y mods en una carpeta de otro tipo.
- Duplicados: archivos idénticos byte a byte. Los recolores del mismo objeto no cuentan.
- Nombres con versiones, extensiones o "copy", con el botón *Renombrar* y el nombre limpio.
- Mods que no están activados en ninguna colección, y mods de pelo, cara o cuerpo para razas que no juegas.
- Pelo de antes de Dawntrail ([ver abajo](#pelo-pre-dawntrail)).
- Escalado de raza (RSP) escondido en mods que no son de cuerpo.
- Mods vacíos o rotos, y conflictos con la misma prioridad.
- Mods tapados por otros (todos sus archivos los pisan mods con más prioridad), con el botón *Desactivar*.

**Carpetas y colecciones**

- Carpetas demasiado anidadas, de un solo mod o enormes, con el botón *Dividir en subcarpetas*: por pieza de equipo (Head,
  Body, Hands, Legs, Feet, Accessories, Outfits) o por tipo, y por raza si todo es del mismo tipo. Una carpeta de accesorios
  se divide en Earrings, Necklaces, Bracelets y Rings.
- La pieza de cada mod sale de qué piezas toca, no de cuántos archivos tiene cada una. Un mod con dos piezas o más (abrigo +
  pantalón + botas, top + braguita, top + collar) va a *Outfits*, y si ya está en la subcarpeta de otra pieza se propone
  moverlo a la correcta.
- Las carpetas pequeñas también se revisan: un mod suelto al lado de la subcarpeta de su tipo se propone meterlo dentro, y
  una carpeta mediana que mezcla tipos (8 mods o más, ajustable) se marca con su propuesta de división.
- En *Ajustes* se eligen desde cuántos mods una carpeta es "muy grande" y qué porcentaje cuenta como "casi todo del mismo
  tipo".
- La misma carpeta con mayúsculas distintas, colecciones con nombre genérico o que nada usa, mods de apariencia en Base
  cuando tu personaje usa Base, y herencias largas.

**Glamourer**

- Diseños sin carpeta, con nombre por defecto o repetido.
- Asociaciones a mods que ya no existen o a opciones renombradas.
- Colores de pelo avanzados que pisan el color normal.
- Automatizaciones con diseños borrados.

## Pelo pre-Dawntrail

No se fía del nombre de los archivos: mira dentro de cada máscara de pelo (`_s`) con su propio lector de texturas (BC1–BC5,
BC7 y sin comprimir).

- Si el alfa ya es casi todo blanco, es de Dawntrail y no avisa.
- Si es de Endwalker, *Arreglar pelo* aplica la conversión de la guía (parte A3/A4) con el brillo que elijas (Soft, Matte o
  Natural), guarda antes los originales y recarga el mod. Se puede restaurar desde *Herramientas → Copias del pelo*.
- Si alguna textura no se pudo leer, el aviso dice por qué y *Volver a comprobar* la reintenta. La primera textura BC7 de
  cada sesión se compara con la lectura de Penumbra por seguridad.

## Ordenar mods automáticamente

En la pestaña *Ordenar*. Aprende para qué usas cada una de tus carpetas (por lo que hay dentro) y coloca los mods en ellas;
solo crea las carpetas que faltan.

- **Antes de cambiar nada** muestra el árbol de carpetas tal como quedaría (carpetas nuevas, cuántos mods entran y salen,
  carpetas que quedarían vacías) y la lista de movimientos. Puedes aceptar o rechazar cada uno o una carpeta entera, cambiar
  su destino o excluir un mod para siempre.
- **Respeta tus subcarpetas**: solo mueve un mod "de una carpeta de otro tipo" si cambia de familia (personaje, equipo o
  animaciones/emotes/VFX/sonido). Un VFX de emote en *Animations/Emotes* se queda.
- **Reconoce** los emotes (*Animations/Emotes* o *VFX/Emotes*) y separa los VFX en *Skills* (skills de un job, por el
  nombre: AST, BLM, Paladin, 占星…), *Teleport*, *Class swaps* y efectos generales (alas, nieve, pasos…).
- **Por raza**: coloca el pelo, la cara y el cuerpo en la subcarpeta de su raza según los archivos que cambia. Entiende
  nombres como *Aura*, *Miqote*, *Viera F* u *OmniRace* para los de varias razas.
- No toca `_Archive` y deja sin marcar los movimientos que chocarían con otro mod del mismo nombre.
- Los movimientos se aplican poco a poco para no congelar el juego y se pueden deshacer.

## Pestañas Mods y Carpetas

- **Mods**: tabla con columnas ordenables y ocultables (carpeta, cambios, tamaño, autor, carpeta sugerida y si está activo en
  tu colección, con casilla para activarlo o desactivarlo ahí mismo). Un clic en un autor muestra solo sus mods.
- **Carpetas**: cada carpeta con sus mods (directos y con subcarpetas), los tipos que contiene, lo que ocupa en disco y sus
  avisos. Se ordena por árbol, mods, tamaño o avisos, y *Ver mods* la abre en la pestaña Mods.

## Ordenar diseños de Glamourer

Arriba en la pestaña *Diseños*, siempre visible, y en los botones de cada aviso. Lo mismo que con Penumbra, para los diseños.

- Distingue el tipo de cada diseño por lo que aplica (solo ropa, solo apariencia, solo pelo, look completo o solo mods) y su
  raza.
- **Aprende tus carpetas** (la de ropa, la de cada personaje o raza…) y propone dónde va cada diseño suelto o cada diseño de
  una raza metido en la carpeta de otra. Si no tienes carpeta para un tipo usa *Outfits*, *Appearance*, *Full looks*, *Hair*
  o *Mod sets* (nombres editables en *Ajustes → Carpetas de diseños de Glamourer*).
- El panel muestra a qué carpeta va cada tipo (tuya o por defecto), las carpetas de raza que ha aprendido y el tipo de cada
  diseño en la lista.
- También renombra diseños con nombre por defecto o repetido y quita asociaciones a mods que ya no existen.
- Todo pasa por la vista previa y se deshace por separado desde el menú *Deshacer* (movimientos, renombrados y asociaciones
  de diseños).

**Cómo se aplican los cambios**

- Nombres y asociaciones se cambian **en vivo** por la API de Glamourer cuando tu versión la tiene (`UpdateDesign`).
- Glamourer no permite mover diseños de carpeta por su API. Para moverlos, Mod Curator **cierra Glamourer un momento**
  (`/xldisableplugintemp`), copia los archivos afectados a `glamourer-backups` en la carpeta de configuración de Mod
  Curator, edita los diseños (formato nuevo con la carpeta dentro del diseño y formato antiguo `sort_order.json`) y lo vuelve
  a abrir. Si no pudiera cerrarlo o abrirlo solo, te lo dice y continúa en cuanto lo hagas tú en `/xlplugins`.

## Vestidor

Selección con Ctrl/Mayús+clic, arrastrar tarjetas a una carpeta (o *Mover a…*), comparar dos diseños lado a lado, diseño
aleatorio y collage PNG de las fotos mostradas (se guarda en *Imágenes › Mod Curator*).

### Carpetas vinculadas a una colección de Penumbra

Para quien tiene una colección por personaje o concepto. Se vinculan con clic derecho en una carpeta.

- **Fotos con sus mods**: las fotos de los diseños de esa carpeta (y sus subcarpetas) se hacen con los mods de esa colección,
  sin cambiar la tuya de forma permanente. Mod Curator pone sus ajustes como temporales en tu colección mientras se hacen las
  fotos y los quita al terminar. Las fotos hechas con otra colección se marcan para repetirlas. Las de diseños sin vínculo se
  hacen con la colección propia del personaje, aunque en ese momento lleve puesta otra.
- **Reparto automático**: crea una subcarpeta ya vinculada por cada colección que elijas y propone repartir los diseños en la
  carpeta de la colección cuyos mods cambian más piezas de su ropa (vista previa y deshacer). *Ordenar diseños* no toca las
  carpetas vinculadas.
- **Al ponerte o probarte un diseño** de una carpeta vinculada, tu personaje pasa también a esa colección en Penumbra, para
  que se vean sus mods. Un diseño de una carpeta sin vínculo, *Volver al equipo del juego* y *Volver a mi aspecto* le
  devuelven la que tenía. Se puede desactivar en *Ajustes › Vestidor*.

### Ponérmelo automáticamente

Con clic derecho en una tarjeta, activa el set de automatización de Glamourer que ya tiene ese diseño (con un set por look)
o, si ninguno lo tiene, lo pone en el set activado (Glamourer se cierra un momento y se guarda una copia), para que te lo
pongas al entrar, con la colección de su carpeta.

## Lo que compartes

En *Herramientas*. Player Sync y Lightless (sucesores de Mare) envían a los demás los archivos con mods que lleva tu
personaje. Mod Curator mide cuánto pesa lo que llevas ahora (memoria de texturas, triángulos y tamaño de descarga) frente a
límites ajustables, y qué mods pesan más para revisarlos.

## Análisis

- **En tiempo real**: se vuelve a analizar solo al instalar, mover o cambiar mods y al editar diseños o colecciones. Al
  instalar un mod nuevo te avisa de dónde iría y si es un duplicado.
- **Recuerda lo que leyó** de cada mod: al reiniciar el juego o actualizar el plugin, el primer análisis solo vuelve a leer
  los mods que cambiaron (y no repasa los duplicados), y los resultados están en unos segundos. Ese primer análisis se hace
  siempre, aunque el análisis automático esté desactivado.

## Visitas guiadas

En los cinco idiomas: burbujas que resaltan cada parte de la ventana y explican cada botón, paso a paso.

- Una visita de toda la ventana, que se ofrece la primera vez que abres `/curator`.
- Una por sección (Pendientes, Mods, Carpetas, Colecciones, Vestidor, Diseños, Herramientas, Ajustes), que se ofrece la
  primera vez que entras en ella o se empieza con el birrete junto al título.
- Consejos breves la primera vez que ves una vista previa o aplicas un cambio.

Todo se puede saltar en cualquier momento (*Saltar visita*, *Ahora no*, *Desactivar consejos*) y se vuelve a empezar desde
*Ajustes → Visitas guiadas y consejos*, la pestaña *Guía* o el chat.

## Código

[Arquitectura](modcurator-architecture.md) (mapa de carpetas y reglas). Pruebas sin el juego en `tests/ModCurator.Tests`.
