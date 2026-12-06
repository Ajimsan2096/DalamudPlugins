# DalamudPlugins

Plugins de Dalamud para FFXIV.

## Instalación

1. `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Añade esta URL y guarda:

   ```
   https://raw.githubusercontent.com/Ajimsan2096/DalamudPlugins/main/repo.json
   ```
3. Instala desde `/xlplugins`.

## Plugins

- **LinguaBridge** — traducción de chat en tiempo real entre inglés, francés, español, alemán, italiano, portugués, neerlandés, japonés y ruso. Interfaz en inglés, japonés, alemán y francés (los idiomas del cliente global de FFXIV).
  - **Idiomas a traducir**: todos excepto los que ya entiendes (por defecto), o solo los que elijas (*Settings > Languages*). Los mensajes en tus idiomas no gastan ninguna petición.
  - **Google sin clave y sin bloqueos**: el plugin limita sus peticiones y, si Google responde "demasiadas peticiones", pausa la traducción y la reanuda solo cuando Google vuelve a responder (con DeepL o IA configurados, estos traducen mientras tanto).
  - `/lb clip` (o el modo *Translate only* de la ventana `/lb`): traduce lo que hayas copiado y copia la traducción, sin enviar nada. Útil para ChocoChat y Velvet de Aetherphone, Discord, webs...
  - **Tutorial guiado** dentro del juego: burbujas que resaltan cada parte de la ventana `/lb` y de los ajustes (`/lb tour`, `/lb tour settings`), y consejos breves la primera vez que usas una función. Se puede saltar en cualquier momento o desactivar por completo (*Settings > Help* o `/lb tips off`).
  - Compatible con **Linkpearl** de Aetherphone: las traducciones aparecen allí también, y `/tr /p ...` o `/tr /t Nombre@Mundo ...` funcionan desde su compositor. Si ocultas canales del chat del juego en Linkpearl, activa *Chat > Translate messages other plugins hid from the chat log*.

- **Mod Curator** (`/curator`): lee el estado de **Penumbra** y **Glamourer** y te ayuda a mantenerlos ordenados, con una explicación y un arreglo para cada cosa que encuentra. Interfaz en español e inglés.
  - **Solo lectura**: usa las APIs oficiales (IPC) de los dos plugins y lee sus archivos sin modificarlos. Lo único que puede cambiar es **mover un mod a otra carpeta de Penumbra** cuando pulsas *Mover*, y se puede deshacer.
  - **Mods**: mods sueltos en la raíz (con una carpeta sugerida según lo que cambia: Hair, Face, Body, Gear/Head…, Accessories, Animations, VFX, UI…), mods en una carpeta de otro tipo, duplicados (mismos archivos y mismos tamaños), nombres con versiones/extensiones/"copy", mods que no están activados en ninguna colección, mods de pelo/cara/cuerpo para razas que no juegas, pelo de antes de Dawntrail (texturas `_n/_s`), escalado de raza (RSP) escondido en mods que no son de cuerpo, mods vacíos o rotos, conflictos con la misma prioridad y mods que no hacen nada porque otros los pisan.
  - **Carpetas y colecciones**: carpetas demasiado anidadas, de un solo mod o enormes, la misma carpeta con mayúsculas distintas, colecciones con nombre genérico o que nada usa, mods de apariencia en Base cuando tu personaje usa Base, herencias largas.
  - **Glamourer**: diseños sin carpeta, con nombre por defecto o repetido, asociaciones a mods que ya no existen o a opciones renombradas, colores de pelo avanzados que pisan el color normal, automatizaciones con diseños borrados.
  - **Ordenar automáticamente** (pestaña *Ordenar*): aprende para qué usas cada una de tus carpetas (por lo que hay dentro) y coloca los mods en ellas; solo crea las carpetas que faltan. Antes de cambiar nada muestra el árbol de carpetas tal como quedaría (carpetas nuevas, cuántos mods entran y salen, carpetas que quedarían vacías) y la lista de movimientos: puedes aceptar o rechazar cada uno o una carpeta entera, cambiar su destino o excluir un mod para siempre. Respeta tus subcarpetas, no toca `_Archive` y deja sin marcar los movimientos que chocarían con otro mod del mismo nombre. Los movimientos se aplican poco a poco para no congelar el juego y se pueden deshacer.
  - **En tiempo real**: se vuelve a analizar solo al instalar, mover o cambiar mods y al editar diseños o colecciones; al instalar un mod nuevo te avisa de dónde iría y si es un duplicado. Nota de orden en la barra del servidor.
  - Pestaña **Buenas prácticas** con una guía corta (carpetas, nombres, colecciones, prioridades, diseños, mantenimiento).
