<p align="center">
  <img src="docs/images/header.webp" alt="Dalamud Plugins: three plugins for FINAL FANTASY XIV" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Frepo.json&query=%24%5B0%5D.DalamudApiLevel&label=Dalamud%20API&color=3048BF&style=flat-square" alt="Dalamud API level">
  <a href="https://github.com/Ajimsan2096/DalamudPlugins/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/Ajimsan2096/DalamudPlugins/build.yml?branch=main&label=build&style=flat-square" alt="Build status"></a>
  <img src="https://img.shields.io/github/last-commit/Ajimsan2096/DalamudPlugins?label=updated&color=6F2B60&style=flat-square" alt="Last update">
</p>

<p align="center">
  <a href="#installation"><b>Installation</b></a> ·
  <a href="#linguabridge"><b>LinguaBridge</b></a> ·
  <a href="#mod-curator"><b>Mod Curator</b></a> ·
  <a href="#body-studio"><b>Body Studio</b></a>
</p>

<table>
  <tr>
    <td align="center" valign="top" width="33%">
      <a href="#linguabridge"><img src="src/LinguaBridge/images/icon.png" alt="" width="110"></a><br>
      <a href="#linguabridge"><b>LinguaBridge</b></a><br>
      Translates the game chat in real time<br><br>
      <code>/lb</code><br>
      <img src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Fsrc%2FLinguaBridge%2FLinguaBridge.csproj&query=%2F%2FVersion&label=&prefix=v&color=3048BF&style=flat-square" alt="LinguaBridge version">
    </td>
    <td align="center" valign="top" width="33%">
      <a href="#mod-curator"><img src="src/ModCurator/images/icon.png" alt="" width="110"></a><br>
      <a href="#mod-curator"><b>Mod Curator</b></a><br>
      Tidies your Penumbra mods and Glamourer designs<br><br>
      <code>/curator</code><br>
      <img src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Fsrc%2FModCurator%2FModCurator.csproj&query=%2F%2FVersion&label=&prefix=v&color=11756C&style=flat-square" alt="Mod Curator version">
    </td>
    <td align="center" valign="top" width="33%">
      <a href="#body-studio"><img src="src/SkinStudio/images/icon.png" alt="" width="110"></a><br>
      <a href="#body-studio"><b>Body Studio</b></a><br>
      Paints tattoos, scars and make-up on your character<br><br>
      <code>/bodystudio</code><br>
      <img src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FAjimsan2096%2FDalamudPlugins%2Fmain%2Fsrc%2FSkinStudio%2FSkinStudio.csproj&query=%2F%2FVersion&label=&prefix=v&color=6F2B60&style=flat-square" alt="Body Studio version">
    </td>
  </tr>
</table>

## Installation

1. In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Add this URL and save:

   ```
   https://raw.githubusercontent.com/Ajimsan2096/DalamudPlugins/main/repo.json
   ```
3. Open `/xlplugins`, look for the plugin and install it.

> [!TIP]
> All three plugins have an in-game guided tour, which you can skip: `/lb tour`, `/curator tour` and `/bodystudio tour`.

## LinguaBridge

<p><img src="docs/images/linguabridge.webp" alt="LinguaBridge: messages in French and Japanese with their translation below, in the same chat" width="100%"></p>

Every message in another language gets its translation in the same chat tab, and you reply in yours.

- **Nine languages**: English, French, Spanish, German, Italian, Portuguese, Dutch, Japanese and Russian.
- **Works without a key** using Google. It also supports DeepL and AI models, and switches engine if one fails.
- **Write translated**: `/tr /p Hello!` translates the message and sends it to your party.
- **Translate what you copy** with `/lb clip`, without sending anything: handy for Discord or websites.
- **You choose what gets translated**: everything except the languages you understand, or only the ones you pick.
- **Works with Linkpearl** from Aetherphone.

**Needs:** nothing else · **Interface:** English, Japanese, German and French · **[Full guide →](docs/linguabridge.md)**

## Mod Curator

<p><img src="docs/images/modcurator.webp" alt="Mod Curator: a list of loose mods ends up sorted into folders" width="100%"></p>

Finds what is messy or broken in Penumbra and Glamourer, explains it and offers the fix.

- **Nothing changes without your approval**: everything goes through a preview and can be undone, even after restarting the game.
- **Organizes for you**: learns what you use each folder for and suggests where every mod and design goes.
- **Spots problems**: duplicates, conflicts, broken mods or mods hidden by others, messy names and lost associations.
- **Fixes pre-Dawntrail hair**, keeping a copy of the original files.
- **Wardrobe**: your designs with pictures, to try on, compare, wear and share as `.mcdf`.
- **Measures what you share** with Player Sync and Lightless, and which mods weigh the most.

**Needs:** Penumbra, Glamourer or both · **Interface:** English, Spanish, German, French and Japanese · **[Full guide →](docs/modcurator.md)**

## Body Studio

<p><img src="docs/images/bodystudio.webp" alt="Body Studio: three of the included tattoo designs, on different skin tones" width="100%"></p>

Place pictures or paint directly on your character's body and face, on the texture or in 3D.

- **See it right away** on your character, with nothing installed until you like it.
- **Saved as a Penumbra mod**, which you can open and edit again or share as a `.pmp`.
- **200 sigils included** (the picture shows three of them), as a tattoo or as a raised scar.
- **Text in any language**: 3,000 free fonts or your own, with gradients, outlines, glows, metal and worn ink.
- **Relief**: scars, muscles and stitches blend with the skin's own normal map.
- **Make-up**: take it from another mod and adjust its colour, its strength or its parts.
- **Erase tattoos** that come in your skin, or parts of them, by bringing out the same skin without them.
- **Glowing skin**: tattoos and sigils that give off light in game.
- **From one body to another**: a design made on Bibo+, Gen3, TBSE or the game's own body goes to the same place on yours.
- **Wet or oiled skin** in one click.

**Needs:** Penumbra · **Interface:** English, Spanish, German, French and Japanese · **[Full guide →](docs/bodystudio.md)**

## Privacy and security

- **LinguaBridge** sends the text it translates to the service you choose: Google by default, DeepL or an AI. You pick which channels are translated, tells included, and nothing is sent until you finish or close the first-time setup. Your keys are stored encrypted with your Windows account.
- **Mod Curator** never connects to the internet.
- **Body Studio** only downloads the wet skin patterns and the drawn names of the fonts from this repository and, for text layers, the list of fonts and the fonts themselves from [Fontsource](https://fontsource.org) (served by jsDelivr), when you use them. What you write is never sent, and downloading fonts can be turned off.
- **No statistics**: none of them collects data about you.
- **Logs and reports** leave out keys, your Windows user name and e-mail addresses. Still, have a look before you paste one in public.

Found a security problem? See [SECURITY.md](SECURITY.md). Latest review: [security audit](docs/security-audit-2026-12.md) (in Spanish).

## More information

- **What's new**: each plugin shows its changes after an update. To see them again: `/lb changelog`, `/curator changelog` or `/bodystudio changelog`.
- **Colours**: all three are readable with light and dark Dalamud styles, and you can choose the colours of their windows in the settings.
- **Code**: architecture of [LinguaBridge](docs/linguabridge-architecture.md), [Mod Curator](docs/modcurator-architecture.md) and [Body Studio](docs/skinstudio-architecture.md) (in Spanish).

## Credits

- Body Studio lays out text with [HarfBuzz](https://github.com/harfbuzz/harfbuzz) ([licence](src/SkinStudio/Assets/licenses/HarfBuzz.txt)). Its online fonts come from [Fontsource](https://fontsource.org), each under its own open licence.
- Body Studio's wet skin patterns come from *Drenched*, by [Silentbunny](https://ko-fi.com/silentbunny), used with permission ([terms](assets/SkinStudio/wet/CREDITS.md)).
- The wet and oily material values come from *[SB] Wet Skin*, by skateboards.
