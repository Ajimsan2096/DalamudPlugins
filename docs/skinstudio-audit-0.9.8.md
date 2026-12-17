# Skin Studio 0.9.8: auditoría

Revisión completa de Skin Studio 0.9.7 (fallos, funciones, interfaz y experiencia de uso), contrastada con el código
fuente oficial de las APIs que usa el plugin y con la documentación de la comunidad de modding de FFXIV.

## Fuentes consultadas

- **Penumbra.Api** (`Ottermandias/Penumbra.Api`, rama `main`, octubre de 2026): `IpcSubscribers/*.cs` (etiquetas y
  tipos de cada llamada), `Enums/TextureType.cs`, `Enums/ModSettingChange.cs` y la documentación de las funciones de
  mods temporales, conversión de texturas, rutas de recursos y redibujado.
- **Penumbra** (`xivdev/Penumbra`): registro de los proveedores IPC (`Penumbra/Api/IpcProviders.cs`) y el probador de
  IPC.
- **Glamourer.Api** (`Ottermandias/Glamourer.Api`, noviembre de 2026): `IpcSubscribers/State.cs`,
  `Enums/StateChangeType.cs`.
- **Dalamud** (`goatcorp/Dalamud`): `Window`, `WindowHost` (los tamaños de ventana ya se escalan con
  `ImGuiHelpers.GlobalScale`), `ImGuiHelpers`, `ImGuiComponents`, `UiBuilder` (`OpenMainUi`, `OpenConfigUi`) e
  `ImGuiColors`; y dalamud.dev (no tiene normas de interfaz más allá de las de publicación).
- **XIV Modding** (xivmodding.com, *FF14 Asset Reference Document*, tabla de shaders de Dawntrail, adaptada de la
  referencia de TexTools): canales de `skin.shpk`. El código de TexTools (`xivModdingFramework`) y de Meddle no se pudo
  leer desde aquí.

## Fallos corregidos

1. **La lectura del cuerpo no encontraba tu mod de cuerpo bajo el equipo** (grave). Skin Studio pedía a Penumbra
   `Penumbra.ResolveGameObjectPath.V5` y `Penumbra.ResolvePlayerPath.V5`, pero esas dos funciones de Penumbra.Api no
   llevan el sufijo `.V5` (las demás sí). Las dos llamadas fallaban siempre y `GameFiles.Resolve` se quedaba con la ruta
   del juego: los modelos y texturas que tu personaje no tenía cargados (el cuerpo base bajo la ropa, las piezas que el
   equipo tapa) se leían del juego en vez de tu colección. Eso daba el aviso «Quizá no es tu cuerpo» sin motivo y podía
   pintar sobre el cuerpo del juego en lugar de Bibo+, TBSE, YAB… Ahora usa las etiquetas correctas
   (`Ipc/PenumbraIpc.cs`). Se compararon todas las etiquetas IPC de Skin Studio y Mod Curator con Penumbra.Api: eran las
   dos únicas que no existían.
2. **Vista previa perdida al recargar Penumbra**. Al recargarse Penumbra (actualización, `/xlplugins`) sus mods
   temporales desaparecen, pero Skin Studio seguía creyendo que la vista previa estaba puesta y no la volvía a poner
   hasta el siguiente cambio. Ahora escucha `Penumbra.Initialized` / `Penumbra.Disposed`, la olvida y la vuelve a
   poner sola.
3. **Mod Curator: tipos de cambio de ajustes mal numerados**. Mod Curator ignoraba los cambios `7` y `9` creyendo que
   eran los temporales, pero en `ModSettingChange` son `6 TemporaryMod`, `7 Edited` y `8 TemporarySetting`: se
   ignoraban las ediciones reales de mods y se volvía a analizar con cada cambio temporal de los plugins de
   sincronización. Corregido (`src/ModCurator/Ipc/PenumbraIpc.cs`).
4. **Enter en la ventana de guardar**: con el cursor en *Nombre* o *Autor* hacía falta pulsar Enter dos veces (la
   primera solo soltaba el campo). Ahora la primera guarda. El botón *Guardar* se desactiva mientras se guarda.
5. **El botón de ajustes de Dalamud** (el engranaje de la lista de plugins) abría y cerraba la ventana principal; el de
   abrir también la cerraba si ya estaba abierta. Ahora el de ajustes abre la ventana con los ajustes desplegados y el
   de abrir la trae al frente.
6. **`/skinstudio preview on`** no existía (abría la ventana). Ahora `preview`, `preview on`, `preview off` y
   `settings` funcionan, y la ayuda del comando los nombra.

## Mejoras de interfaz y experiencia

- **Aviso de lectura desactualizada**: si después de leer el cuerpo cambia un mod en tu colección (activar, prioridad,
  opciones, archivos editados; no los cambios temporales), Glamourer cambia tu raza, cuerpo, cara, colores o aplica un
  diseño, o Penumbra se recarga, la barra de estado muestra «¿Volver a leer?» con el motivo y el botón *Volver a leer*
  pasa a ser el principal. Antes había que acordarse de releer.
- **Panel izquierdo redimensionable**: una barra entre el panel y el lienzo (300–640 px, se guarda; doble clic vuelve a
  360). El panel es un poco más ancho por defecto (360 en vez de 340).
- **Campos que siguen al panel**: los deslizadores y campos del panel ocupaban siempre 200 px y las etiquetas largas
  (alemán, francés) se cortaban. Ahora ocupan el 58 % del ancho disponible, crecen con el panel y dejan sitio a la
  etiqueta.
- **Desplegables a su medida**: el tamaño de la vista previa y el idioma se miden por su texto más largo (en alemán y
  francés «Tamaño completo» no cabía en 110 px).
- **Destino del mod al guardar**: la ventana de guardar dice qué va a pasar con ese nombre: actualizar el mod de Skin
  Studio que ya existe, crear uno nuevo, o —si otro mod que no es de Skin Studio ya tiene esa carpeta— que se guardará
  como «Nombre (2)». Antes solo decía «guardar con el mismo nombre lo actualiza», también cuando no era verdad.

## Comprobado y correcto

- Firmas de todas las llamadas IPC (tipos de parámetros y retorno) frente a Penumbra.Api: coinciden.
- `ConvertTextureData` con `TextureType.Bc7Tex = 7` y mipmaps: correcto para color, normal y máscara.
- Tamaños de ventana (`Size`, `SizeConstraints`): Dalamud ya los multiplica por la escala global, así que no se escalan
  dos veces; los demás tamaños pasan por `Ui.S`.
- Los normal maps se combinan solo en rojo y verde: el azul (influencia del color de piel) y el alfa (en el cuerpo, la
  máscara de mojado/tile; en la cara, los labios) se quedan como estaban, que es lo que la tabla de shaders de Dawntrail
  pide.
- Interfaz: un botón principal por zona, iconos con descripción, colores siempre acompañados de icono o palabra,
  movimiento reducible: se mantiene.

## A comprobar en el juego

- **Convención del verde de los normal maps**: la tabla de XIV Modding dice que el juego usa normales «OpenGL» (verde
  arriba), y Skin Studio supone por defecto DirectX (`GameNormalGreenDown`, ajustable). Solo afecta a capas de relieve
  proyectadas en 3D. Antes de cambiar el valor por defecto hay que verlo en el juego con un relieve asimétrico.
- **Cuerpos masculinos TBSE**: según la misma tabla usan la clave de piel *Hrothgar*, donde el azul y el alfa del normal
  map trabajan juntos (despigmentación / color de pelo). Skin Studio no los toca, pero conviene confirmar que un relieve
  sobre TBSE no cambia el tono.
- El aviso de Glamourer usa la etiqueta `Penumbra.StateChangedWithType` tal como la define Glamourer.Api; si Glamourer
  la corrige a `Glamourer.…`, el aviso dejará de salir (sin otro efecto).

## Ideas para más adelante (no hechas)

- Vista previa en una **colección temporal** asignada solo a tu personaje (`CreateTemporaryCollection` +
  `AssignTemporaryCollection`) en vez de un mod temporal en tu colección: no la verían otros personajes que usen la
  misma colección. Requiere heredar tu colección, que la API no ofrece directamente.
- Guardar los normal maps como BC5 o los de máscara como BC4 para reducir tamaño: Penumbra lo permite
  (`Bc5Tex = 14`), pero el shader de piel usa también el azul y el alfa del normal, así que habría que comprobar qué se
  pierde.

## Informe de diagnóstico

El botón del portapapeles de la barra de estado (y `/skinstudio report`) copia ahora un informe completo, no solo los
pasos de la lectura (`Services/Diagnostics/DiagnosticReport.cs`). El botón también sale cuando la lectura falla, y se
pone naranja si hay avisos o errores registrados. El informe se guarda además como `skinstudio-report.txt` en la carpeta
de ajustes del plugin. Contiene:

- Versiones de Skin Studio, Dalamud y el juego, el idioma del cliente y de la interfaz, el sistema (Wine incluido) y la
  escala de la interfaz.
- Penumbra (versión de la API, carpeta de mods, colección del personaje ahora) y las versiones de los plugins que
  influyen: Glamourer, Customize+, Brio, Ktisis, Simple Heels y los de sincronización.
- El personaje: raza, sexo, tipo de cuerpo, clan, cara, color de piel, pecho, pintura facial y los bytes de
  personalización. El nombre nunca se incluye.
- La lectura: cuándo se hizo, cuánto tardó, la colección, la forma de la cara, los colores leídos y si está
  desactualizada.
- Cada piel: su forma de cuerpo (TBSE, Bibo+ u otra) y cada pieza: modelo y archivo, mallas, triángulos, vértices, pesos,
  rango UV, caja y si viene del equipo. Cada textura: tamaño y media de cada canal, más qué parte tiene alfa. Cada
  material: tipo de piel (Body, Face, Hrothgar…), claves del shader y constantes.
- Las notas y la lectura paso a paso.
- Cada capa, con todos sus ajustes y su estado (oculta, sin imagen, fuera del cuerpo, su piel ya no existe).
- El pintado, la vista previa y el guardado.
- Los ajustes.
- Los últimos 300 mensajes del plugin (`DiagLog`), con las excepciones.

La carpeta de usuario se sustituye por `%USERPROFILE%`.
