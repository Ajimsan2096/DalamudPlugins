<p align="center">
  <img src="docs/images/header.webp" alt="Dalamud Plugins: tres plugins para FINAL FANTASY XIV" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Frepo.json&query=%24%5B0%5D.DalamudApiLevel&label=Dalamud%20API&color=3048BF&style=flat-square" alt="Nivel de API de Dalamud">
  <a href="https://github.com/Ajimsan2096/DalamudPlugins/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/Ajimsan2096/DalamudPlugins/build.yml?branch=main&label=build&style=flat-square" alt="Estado de la compilación"></a>
  <img src="https://img.shields.io/github/last-commit/Ajimsan2096/DalamudPlugins?label=actualizado&color=6F2B60&style=flat-square" alt="Última actualización">
</p>

<p align="center">
  <a href="#instalación"><b>Instalación</b></a> ·
  <a href="#linguabridge"><b>LinguaBridge</b></a> ·
  <a href="#mod-curator"><b>Mod Curator</b></a> ·
  <a href="#body-studio"><b>Body Studio</b></a>
</p>

<table>
  <tr>
    <td align="center" valign="top" width="33%">
      <a href="#linguabridge"><img src="src/LinguaBridge/images/icon.png" alt="" width="110"></a><br>
      <a href="#linguabridge"><b>LinguaBridge</b></a><br>
      Traduce el chat del juego en tiempo real<br><br>
      <code>/lb</code><br>
      <img src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Fsrc%2FLinguaBridge%2FLinguaBridge.csproj&query=%2F%2FVersion&label=&prefix=v&color=3048BF&style=flat-square" alt="Versión de LinguaBridge">
    </td>
    <td align="center" valign="top" width="33%">
      <a href="#mod-curator"><img src="src/ModCurator/images/icon.png" alt="" width="110"></a><br>
      <a href="#mod-curator"><b>Mod Curator</b></a><br>
      Ordena tus mods de Penumbra y tus diseños de Glamourer<br><br>
      <code>/curator</code><br>
      <img src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Fsrc%2FModCurator%2FModCurator.csproj&query=%2F%2FVersion&label=&prefix=v&color=11756C&style=flat-square" alt="Versión de Mod Curator">
    </td>
    <td align="center" valign="top" width="33%">
      <a href="#body-studio"><img src="src/SkinStudio/images/icon.png" alt="" width="110"></a><br>
      <a href="#body-studio"><b>Body Studio</b></a><br>
      Pinta tatuajes, cicatrices y maquillaje en tu personaje<br><br>
      <code>/bodystudio</code><br>
      <img src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Fsrc%2FSkinStudio%2FSkinStudio.csproj&query=%2F%2FVersion&label=&prefix=v&color=6F2B60&style=flat-square" alt="Versión de Body Studio">
    </td>
  </tr>
</table>

## Instalación

1. En el juego, abre `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Añade esta URL y guarda:

   ```
   https://raw.githubusercontent.com/Ajimsan2096/DalamudPlugins/main/repo.json
   ```
3. Abre `/xlplugins`, busca el plugin e instálalo.

> [!TIP]
> Los tres plugins traen una visita guiada dentro del juego, que se puede saltar: `/lb tour`, `/curator tour` y `/bodystudio tour`.

## LinguaBridge

<p><img src="docs/images/linguabridge.webp" alt="LinguaBridge: mensajes en francés y japonés con su traducción debajo, en el mismo chat" width="100%"></p>

Cada mensaje en otro idioma aparece traducido en la misma pestaña del chat, y tú respondes en el tuyo.

- **Nueve idiomas**: español, inglés, francés, alemán, italiano, portugués, neerlandés, japonés y ruso.
- **Funciona sin clave** con Google. También admite DeepL y modelos de IA, y cambia de motor si uno falla.
- **Escribe traducido**: `/tr /p ¡Hola!` traduce el mensaje y lo envía al grupo.
- **Traduce lo que copies** con `/lb clip`, sin enviar nada: útil para Discord o webs.
- **Tú eliges qué se traduce**: todo menos los idiomas que entiendes, o solo los que marques.
- **Compatible con Linkpearl** de Aetherphone.

**Necesita:** nada más · **Interfaz:** inglés, japonés, alemán y francés · **[Guía completa →](docs/linguabridge.md)**

## Mod Curator

<p><img src="docs/images/modcurator.webp" alt="Mod Curator: una lista de mods sueltos pasa a estar ordenada en carpetas" width="100%"></p>

Encuentra lo que está desordenado o roto en Penumbra y Glamourer, te lo explica y te ofrece el arreglo.

- **Nada cambia sin tu permiso**: todo pasa por una vista previa y se puede deshacer, también después de reiniciar el juego.
- **Ordena solo**: aprende para qué usas cada carpeta y propone dónde va cada mod y cada diseño.
- **Detecta problemas**: duplicados, conflictos, mods rotos o tapados por otros, nombres sucios y asociaciones perdidas.
- **Arregla el pelo anterior a Dawntrail**, con copia de los archivos originales.
- **Vestidor**: tus diseños con foto, para probarlos, compararlos y ponértelos.
- **Mide lo que compartes** con Player Sync y Lightless, y qué mods pesan más.

**Necesita:** Penumbra, Glamourer o los dos · **Interfaz:** español, inglés, alemán, francés y japonés · **[Guía completa →](docs/modcurator.md)**

## Body Studio

<p><img src="docs/images/bodystudio.webp" alt="Body Studio: tres de los diseños de tatuaje incluidos, sobre distintos tonos de piel" width="100%"></p>

Coloca imágenes o pinta directamente sobre el cuerpo y la cara de tu personaje, en la textura o en 3D.

- **Lo ves al momento** en tu personaje, sin instalar nada hasta que te guste.
- **Se guarda como un mod de Penumbra**, que puedes volver a abrir y editar o compartir como `.pmp`.
- **200 sigilos incluidos** (los de la imagen son tres de ellos), como tatuaje o como cicatriz en relieve.
- **Relieve**: cicatrices, músculos y costuras se mezclan con el normal map de la piel.
- **Maquillaje**: sácalo de otro mod y ajusta su color, su intensidad o sus partes.
- **Piel mojada o aceitada** con un clic.

**Necesita:** Penumbra · **Interfaz:** español, inglés, alemán, francés y japonés · **[Guía completa →](docs/bodystudio.md)**

## Más información

- **Novedades**: cada plugin muestra sus cambios después de actualizarse. Para volver a verlos: `/lb changelog`, `/curator changelog` o `/bodystudio changelog`.
- **Colores**: los tres se leen con estilos claros y oscuros de Dalamud, y puedes elegir los colores de sus ventanas en los ajustes.
- **Código**: arquitectura de [LinguaBridge](docs/linguabridge-architecture.md), [Mod Curator](docs/modcurator-architecture.md) y [Body Studio](docs/skinstudio-architecture.md).

## Créditos

- Los patrones de piel mojada de Body Studio son de *Drenched*, de [Silentbunny](https://ko-fi.com/silentbunny), usados con permiso ([condiciones](assets/SkinStudio/wet/CREDITS.md)).
- Los valores del material mojado y aceitoso son de *[SB] Wet Skin*, de skateboards.
