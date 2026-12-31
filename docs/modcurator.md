# <img src="../src/ModCurator/images/icon.png" alt="" width="40" align="top"> Mod Curator: full guide

[← Back to the README](../README.md)

Reads the state of **Penumbra** and **Glamourer** and helps you keep them tidy, with an explanation and a fix for everything it
finds. Interface in English, Spanish, German, French and Japanese (*Settings → Language*).

**Contents:** [Commands](#commands) · [Changes and undo](#it-only-changes-what-you-approve) · [What it checks](#what-it-checks) ·
[Pre-Dawntrail hair](#pre-dawntrail-hair) · [Organizing mods](#organizing-mods-automatically) ·
[Organizing designs](#organizing-glamourer-designs) · [Wardrobe](#wardrobe) · [What you share](#what-you-share) ·
[Analysis](#analysis) · [Guided tours](#guided-tours)

## Commands

| Command | What it does |
|---|---|
| `/curator` | Opens the window |
| `/curator scan` | Analyses everything again |
| `/curator settings` | Settings |
| `/curator studio` | Fitting room for the design pictures |
| `/curator guide` | Short guide: folders, names, collections, priorities, designs and upkeep |
| `/curator tour` · `/curator tour wardrobe` | Tour of the whole window · of one section (`mods`, `folders`, `designs`…) |
| `/curator tips on` · `off` | One-time tips |
| `/curator changelog` | What's new |

## It only changes what you approve

It uses the official APIs (IPC) of both plugins and reads their files without modifying them, except for Glamourer designs when
[organizing them](#organizing-glamourer-designs).

- **Preview**: you see every change first in a full list, with pages and a filter. You can tick or untick changes one by one, by
  page or all at once, and edit the destination. It covers moving or renaming mods in Penumbra's list, splitting large folders,
  disabling mods hidden by others and converting pre-Dawntrail hair.
- **Undo**: from the *Undo* menu (bottom right), each type on its own (moves, renames, disabled mods). The history is still there
  after restarting the game.

## What it checks

**Mods**

- Loose mods at the root, with a suggested folder based on what they change (Hair, Face, Body, Gear/Head…, Accessories,
  Animations, VFX, UI…), and mods in a folder of another type.
- Duplicates: files that are identical byte for byte. Recolours of the same item don't count.
- Names with versions, extensions or "copy", with a *Rename* button and the clean name.
- Mods that aren't enabled in any collection, and hair, face or body mods for races you don't play.
- Hair from before Dawntrail ([see below](#pre-dawntrail-hair)).
- Racial scaling (RSP) hidden in mods that aren't body mods.
- Empty or broken mods, and conflicts with the same priority.
- Mods hidden by others (all their files are overridden by mods with a higher priority), with a *Disable* button.

**Folders and collections**

- Folders that are nested too deep, hold a single mod or are huge, with the *Split into subfolders* button: by gear piece (Head,
  Body, Hands, Legs, Feet, Accessories, Outfits) or by type, and by race if everything is the same type. An accessories folder is
  split into Earrings, Necklaces, Bracelets and Rings.
- A mod's piece comes from which pieces it touches, not from how many files each one has. A mod with two or more pieces (coat +
  trousers + boots, top + briefs, top + choker) goes to *Outfits*, and if it is already in another piece's subfolder, moving it
  to the right one is suggested.
- Small folders are checked too: a loose mod next to the subfolder for its type is suggested to go inside it, and a medium folder
  that mixes types (8 mods or more, adjustable) is flagged with a suggested split.
- In *Settings* you choose from how many mods a folder is "very large" and what percentage counts as "almost all the same type".
- The same folder with different capitals, collections with a generic name or that nothing uses, appearance mods in Base when
  your character uses Base, and long inheritance chains.

**Glamourer**

- Designs without a folder, or with a default or repeated name.
- Associations with mods that no longer exist or with renamed options.
- Advanced hair colours that override the normal colour.
- Automations with deleted designs.

## Pre-Dawntrail hair

It doesn't trust file names: it looks inside every hair mask (`_s`) with its own texture reader (BC1–BC5, BC7 and uncompressed).

- If the alpha is already almost all white, it is from Dawntrail and there is no warning.
- If it is from Endwalker, *Fix hair* applies the conversion from the guide (part A3/A4) with the shine you choose (Soft, Matte or
  Natural), backs up the originals first and reloads the mod. You can restore it from *Tools → Hair backups*.
- If a texture couldn't be read, the warning says why and *Check again* retries it. The first BC7 texture of each session is
  compared with Penumbra's own reading, to be safe.

## Organizing mods automatically

In the *Organize* tab. It learns what you use each of your folders for (from what is inside) and puts the mods in them; it only
creates the folders that are missing.

- **Before changing anything** it shows the folder tree as it would end up (new folders, how many mods go in and out, folders that
  would be left empty) and the list of moves. You can accept or reject each one or a whole folder, change its destination or
  exclude a mod for good.
- **It respects your subfolders**: it only moves a mod "from a folder of another type" if it changes family (character, gear or
  animations/emotes/VFX/sound). An emote VFX in *Animations/Emotes* stays there.
- **It recognises** emotes (*Animations/Emotes* or *VFX/Emotes*) and sorts VFX into *Skills* (a job's skills, by name: AST, BLM,
  Paladin, 占星…), *Teleport*, *Class swaps* and general effects (wings, snow, footsteps…).
- **By race**: it puts hair, faces and bodies in the subfolder for their race according to the files they change. It understands
  names like *Aura*, *Miqote*, *Viera F* or, for several races, *OmniRace*.
- It doesn't touch `_Archive`, and leaves unticked any move that would clash with another mod of the same name.
- Moves are applied little by little so the game doesn't freeze, and they can be undone.

## Mods and Folders tabs

- **Mods**: a table with columns you can sort and hide (folder, changes, size, author, suggested folder and whether it is on in
  your collection, with a checkbox to turn it on or off right there). Click an author to see only their mods.
- **Folders**: each folder with its mods (direct and including subfolders), the types it contains, the disk space it takes and its
  issues. Sort it by tree, mods, size or issues, and open any folder's mods in the Mods tab.

## Organizing Glamourer designs

At the top of the *Designs* tab, always visible, and in the buttons of each issue. The same as with Penumbra, for designs.

- It tells the type of each design from what it applies (only gear, only appearance, only hair, a full look or only mods), and its
  race.
- **It learns your folders** (the one for outfits, the one for each character or race…) and suggests where to put each loose
  design, or each design of one race that sits in another race's folder. If you have no folder for a type it uses *Outfits*,
  *Appearance*, *Full looks*, *Hair* or *Mod sets* (you can edit the names in *Settings → Glamourer design folders*).
- The panel shows which folder each type goes to (yours or the default), the race folders it has learned and the type of each
  design in the list.
- It also renames designs with a default or repeated name and removes associations with mods that no longer exist.
- Everything goes through the preview and is undone separately from the *Undo* menu (design moves, renames and associations).

**How the changes are applied**

- Names and associations are changed **live** through Glamourer's API when your version has it (`UpdateDesign`).
- Glamourer doesn't allow moving designs between folders through its API. To move them, Mod Curator **closes Glamourer for a
  moment** (`/xldisableplugintemp`), copies the affected files to `glamourer-backups` in Mod Curator's configuration folder, edits
  the designs (the new format with the folder inside the design, and the old `sort_order.json` format) and opens it again. If it
  can't close or open it by itself, it tells you, and continues as soon as you do it in `/xlplugins`.

## Wardrobe

Select with Ctrl/Shift+click, drag cards to a folder (or *Move to…*), compare two designs side by side, pick a random design, and
make a PNG collage of the pictures shown (saved in *Pictures › Mod Curator*).

### Folders linked to a Penumbra collection

For anyone with one collection per character or concept. Link them by right-clicking a folder.

- **Pictures with their mods**: the pictures of the designs in that folder (and its subfolders) are taken with that collection's
  mods, without permanently changing yours. Mod Curator applies its settings as temporary ones in your collection while the
  pictures are taken, and removes them when it finishes. Pictures taken with another collection are marked to be retaken. Those of
  designs without a link use the character's own collection, even if another one is active at that moment.
- **Automatic sorting**: it creates an already linked subfolder for each collection you choose, and suggests sorting the designs
  into the folder of the collection whose mods change the most pieces of their outfit (with preview and undo). *Organize designs*
  doesn't touch linked folders.
- **When you wear or try on a design** from a linked folder, your character also moves to that collection in Penumbra, so its mods
  show. A design from a folder without a link, *Back to game gear* and *Back to my look* give back the one it had. You can turn
  this off in *Settings › Wardrobe*.

### Share a design as .mcdf

The button with a file and an arrow on each card (also in its right-click menu) asks where to save it, puts the design on your
character, waits until it has loaded and saves an `.mcdf` that Lightless, Player Sync and Brio can open: the look, its mods, the
Customize+ profile you have on and Penumbra's meta changes. *Back to my look* puts back what you wore.

To save a **whole folder**, use the `.mcdf` button next to the folder's name above its cards (or right-click the folder on the left,
which includes its subfolders). You choose where, and the designs are saved one by one, each in its own file and each starting from
the look you had; at the end your look is put back. Files already there are never overwritten.

- The file has your **whole look** as it is at that moment: what the design doesn't change (hair, other gear) goes in as you wear it.
- Only files inside your mod folder (or kept by other plugins) go in; if any is left out, it tells you. As in Mare, animations,
  sounds and effects that aren't from a weapon or gear are not included.
- It doesn't work in group pose.

### Wear it automatically

Right-click a card to turn on the Glamourer automation set that already has that design (with one set per look) or, if none has
it, to put it in the active set (Glamourer closes for a moment and a copy is saved), so you wear it when you log in, with its
folder's collection.

## What you share

In *Tools*. Player Sync and Lightless (successors to Mare) send other people the modded files your character is wearing. Mod
Curator measures how heavy your current look is (texture memory, triangles and download size) against adjustable limits, and which
mods weigh the most, so you can review them.

## Analysis

- **In real time**: it analyses again by itself when you install, move or change mods and when you edit designs or collections.
  When you install a new mod, it tells you where it would go and whether it is a duplicate.
- **It remembers what it read** from each mod: when you restart the game or update the plugin, the first analysis only reads the
  mods that changed (and doesn't go over the duplicates again), and the results are ready in a few seconds. That first analysis
  always runs, even with automatic analysis turned off.

## Guided tours

In all five languages: bubbles that highlight each part of the window and explain every button, step by step.

- A tour of the whole window, offered the first time you open `/curator`.
- One per section (Issues, Mods, Folders, Collections, Wardrobe, Designs, Tools, Settings), offered the first time you open it, or
  started with the graduation cap next to the title.
- Short tips the first time you see a preview or apply a change.

You can skip everything at any time (*Skip tour*, *Not now*, *Turn off tips*) and start again from
*Settings → Guided tours and tips*, the *Guide* tab or the chat.

## Code

[Architecture](modcurator-architecture.md) (folder map and rules, in Spanish). Tests that run without the game are in
`tests/ModCurator.Tests`.
