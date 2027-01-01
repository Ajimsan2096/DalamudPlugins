# <img src="../src/SkinStudio/images/icon.png" alt="" width="40" align="top"> Body Studio: full guide

[← Back to the README](../README.md)

Put tattoos, freckles, make-up or relief (normal maps: scars, muscles…) on your character's skin without Photoshop or a 3D
program. Interface in English, Spanish, German, French and Japanese. It used to be called *Skin Studio*.

**Contents:** [Commands and shortcuts](#commands-and-shortcuts) · [The window](#the-window) · [How it works](#how-it-works) ·
[Placing layers](#placing-layers) · [Brushes](#brushes-and-eraser) · [Erasing from your skin](#erasing-a-tattoo-from-your-skin) · [Face and make-up](#face-and-make-up) ·
[Sigils](#sigils-cybersigilism) · [Text](#text) · [Relief and shine](#relief-and-shine) · [Wet skin](#wet-and-oiled-skin) ·
[Layers and groups](#layers-and-groups) · [Saving](#saving-and-sharing)

## Commands and shortcuts

| Command | What it does |
|---|---|
| `/bodystudio` | Opens the window (`/skinstudio` and `/skin` still work) |
| `/bodystudio save` | Saves as a mod |
| `/bodystudio preview [on\|off]` | Live preview |
| `/bodystudio settings` | Settings |
| `/bodystudio tour` | Guided tour |
| `/bodystudio changelog` | What's new |
| `/bodystudio report` | Copies a report to send when something goes wrong |

| Shortcut | What it does |
|---|---|
| Ctrl+Z · Ctrl+Y | Undo · redo |
| Ctrl+S | Save |
| Ctrl+D | Duplicate the layer |
| Ctrl+C / Ctrl+V | Copy and paste layers or groups |
| Del | Delete the layer or group |
| Arrow keys | Nudge (Shift: bigger steps). In 3D, Ctrl tilts, and Alt turns and resizes |
| Page Up / Page Down | In 3D: out of and into the skin |
| Tab | Switch between texture and 3D |
| E · B · V | Eraser · brush · move |
| S · R | Smudge · blur |
| + and −, or ] and [ | Brush size |
| I | Eyedropper: pick the colour to paint with |
| T | Write: a new text, or the selected one |
| M | Mirrored strokes |
| G | Show or hide the UV layout on the texture |
| Esc | Leave the brush, or close the menu or window |

Shortcuts work while Body Studio is the window in use and the mouse is over it. With the mouse outside, the keys are the
game's, so you can keep walking.

## The window

- **Top**: read your body, *Project* (new, open, recover, save, export), undo and redo, live preview, help (the question mark),
  settings and *Save as mod*.
- **Left**: the skins, the *Add* button and the layers, with their buttons under the list. Right-click a layer for everything you
  can do with it.
- **Middle**: the texture or your body in 3D. Over it, the tools (*Move*, *Brush*, *Eraser*, *Smudge*, *Blur*), *Before* (hold it to see your skin
  without your layers) and *Show* (grid, hair, colours, snapping).
- **Right**: everything about the selected layer, in tabs: *Look*, *Adjust*, *Placement* and *Brush*, and *Text* if it is one.
- **Bottom**: the collection in use, warnings, and what the mouse does in the view.

## How it works

- **It reads the body you are wearing now** in Penumbra (the game's or a body mod) and shows the skin texture with its UV map:
  torso, hands, legs and feet at once.
- **Live preview** on your character, with a temporary Penumbra mod: nothing gets installed.
- **Size of the textures** (when saving, or in *Settings › Textures*): *Sharp* paints small textures (the face, many normal maps)
  enlarged up to 4096 so tattoos don't look blurry; *Balanced* doubles them once and weighs much less; *Original* leaves them as
  they are. Each one shows what the mod would weigh.
- If you change mods in your collection or your look with Glamourer after reading the body, the status bar offers to read it again.
- Drag the lines between the panels to make them wider or narrower.

## Placing layers

Place each picture with the mouse: move, scale, rotate, opacity, tint, blend mode and mirror. Each layer can lie flat on the
texture or on the body, and switches from one to the other without losing its place.

**On the texture**

- Layers **snap** to the edges, the centre and other layers (Alt to move them freely).
- *Fill* fits a whole overlay to the texture. *Made for another body…* does it with an overlay for a body whose texture is laid out
  in another way (see [Taking a design to another body](#taking-a-design-to-another-body)).
- Corners scale from the opposite corner (Shift free, Ctrl from the centre), and there are handles on the edges.

**On the body in 3D**

- Turn it, zoom in and place layers with a click, like decals that go from one part to another without cuts. Drag them over the
  skin and resize or rotate them with the handles (or Ctrl/Alt+wheel).
- *Both sides* also paints them mirrored on the other side of the body.
- *Wrap around* goes around the arm, leg or waist like a band and continues behind it. Its width goes around; rotate it 90° to run
  it lengthwise.
- *Move there* / *Copy there*, under *Other side of the body*, take a tattoo to the same spot on the other side.

**Move, turn and resize**, in the *Placement* tab

- Move, flip and straighten with buttons. With sliders: rotate, resize, **thickness** (thinner or thicker without changing the length)
  and **bend** into an arc, for pictures and painted layers alike. Use − and + or Shift for fine steps.
- With a painted layer (scar, glow, shine, paint) they move, rotate and scale what you painted on the body, without cuts at the
  texture seams and with a scar's colour, relief and shine together.

**Picture adjustments** (the *Adjust* tab) for each tattoo, without another program: hue, saturation, brightness and contrast, soft edges, fading in
any direction, removing a background colour (white, black or the flat blue of a normal map) and aged ink.

## Brushes and eraser

They work on the texture or directly on the body in 3D, and hide or bring back parts of the tattoo without touching the original
picture. What you erase is saved with the layer and inside the mod.

- **In 3D** they paint the skin under the brush on every piece of the texture it touches. That way, a scar that crosses the middle
  of the chest or goes from the torso down to the waist isn't cut at the seam.
- **Settings**: size from 0.1 px, softness, strength and *Taper*. Brushes thinner than a pixel paint a fainter one-pixel line, for
  scars and fine stitches. *Taper* narrows each stroke to a point at both ends, like a cut.
- **Colour**: click it for the colour wheel, with RGB or HSV sliders and opacity, or type or paste its hexadecimal code beside it. It is
  the same wherever you choose a colour: tints, scars, texts, light and the cursor.
- **Eyedropper** (I, or the button beside any colour): click anywhere to take the exact colour of that pixel; a loupe helps you aim. On
  the texture and the 3D body it reads the skin as it is painted, without lights or lines. It also works on the game and its windows.
- **Cursor**: the circle and the cross are neon green so they stand out on skin. Another colour: *Settings › Views › Brush*.
- **Ready-made *Scar* layer**: it comes with its brush set up (*Fine scar*: colour, size, softness and taper already chosen). In the
  *Brush* tab, one click changes it to *Wide scar* or *Fresh cut* (sunken and dark red).
- **Smudge** (S) drags and mixes the colours already on the layer, like a finger on wet paint. *Strength* is how far it drags them:
  low for a gentle blend, high for long smears.
- **Blur** (R) softens edges and colours without moving them. More strength or a larger brush softens more, and so does another stroke.
- Smudge and blur use every tip, and the tip changes the texture they leave. They work on layers painted by hand and on make-up
  taken from a mod, not on pictures. In 3D they also blend across the texture's seams.
- **Mirrored strokes** (M): the brush and the eraser paint the same spot on the other side of the body at the same time.

## Erasing a tattoo from your skin

A tattoo that comes in your skin's texture is part of it: the game can't tell one from the other. To erase it, or only parts of it,
Body Studio needs the skin that was under it. *Add › Erase from my skin…* looks for it:

1. It lists the skins for the same texture in the mods you have on, with all their options and, if the body is the game's, the game's own
   skin. The second picture marks in pink what each one can erase from yours: the tattoo has to be there. If your skin comes from a mod
   saved with Body Studio, the skin it was painted on goes last: it still has the tattoo.
2. Choose the one without the tattoo. It goes under all your layers, hidden: nothing changes yet.
3. Paint over the tattoo with the brush, on the texture or in 3D. The clean skin comes out there, and the eraser brings the tattoo back.
   *Erase everything* does it on the whole body at once.

- It works on **any body**, because it looks for the same texture, not for a body in particular.
- If the tattoo doesn't go away, the skin you chose has it too: *Another skin…* changes it and keeps what you painted.
- *Mirror* is off to begin with here, whatever the other brushes have.
- If you don't have that skin on or installed, *Open a mod or a picture…* takes the body mod or its colour texture, without installing it.
- The **relief and shine** come back too when they are of the same mod as the tattoo. Those of other mods are left as they are.
- If the edges show because the tone is not quite the same, change it in the *Look* tab, or use a softer brush.
- Without the skin that was under it there is nothing to bring back: then cover the tattoo with a layer painted by hand.
- It is not for the face (use *Make-up*), nor for tattoos that are not in the skin's texture.

## Face and make-up

Your character's **face** is its own model, including one from a sculpt mod, in 3D and as a flat texture, with the shape of your
**Customize+** changes or without them. In 3D it looks like it does in game: your eyes, eyelashes, piercings, hair, skin tone, lips
and face paint.

**Only one side of the face**: the face texture holds half a face and the game draws it on both halves, so whatever you paint on it
shows on both sides. The *Face paint · one side* skin (and the *Only this side of the face* checkbox of decals on the face) paints
on your face paint instead, where each side has its own place.

> [!NOTE]
> Face paint is colour only. You need to have a face paint selected and, to see the colours as they are, its colour set to white.

**Make-up**: takes the make-up from a mod and adds it as separate layers for eyes, lips and the rest, so you can soften it, change
its colour or erase parts. It accepts `.pmp`, `.ttmp2`, zip, RAR or 7z without extracting, loose textures, face paints, your
Penumbra mods or the one you are wearing. In the same window you edit the face (from any source) with the brushes, the eraser and
the layers, on the texture or in 3D, seeing it right away.

## Sigils (cybersigilism)

200 ready-made designs of sharp, thorny lines (spines, gothic crosses, wings, bracelets, crescents, spirals) under *Add ›
Sigils*. One click adds them as a black ink tattoo or as a pale pink **scar** raised in the relief, and they move, rotate and scale
like any picture.

## Text

*Add › Text*, or the T key, puts a text layer where you are looking. It moves, bends and mirrors like any picture, but it is still
text: change what it says, its font or its colours at any time, and its letters keep their size and place while you write.

**Fonts**

- The **font library** has more than 3,000 free fonts from [Fontsource](https://fontsource.org), by type, by writing system or by name, with a
  sample of each one. Their names come already drawn in one file of about 4 MB, downloaded once; the fonts themselves are downloaded one
  by one, when you use them or write another sample, and stay on your computer.
- *Import fonts…* takes what you have downloaded from pages like DaFont: .ttf, .otf, .ttc, .woff, .woff2 or the .zip as it comes. The fonts
  installed on your computer are there too. A star keeps your favourites at hand.
- **Any language works with any font**: what it lacks (Arabic, Hindi, Japanese, emojis, runes, hieroglyphs…) is taken from one that has
  it. Letters are joined and ordered as each writing needs, from right to left or in columns if you like.
- *Symbols and characters* has the ones that are hard to type, and any other by its Unicode number. ImGui, the game's interface for plugins,
  can't show every writing in the box where you type: the picture above it shows the text as it will be.
- Check the licence of a font, shown in the library, before you share a mod that uses it. The mod has the picture of the text, never the font.

**Look**

- **Colour**: solid, a gradient of two or three colours in any direction or from the centre, or no fill at all.
- **Effects**: two outlines, shadow, inner shadow, outer and inner glow, bevel (raised or engraved) and worn ink.
- **Styles**: 30 ready-made ones (inks, scar, gold, holographic, neon…), and the ones you save. They never change the text or its font.
- **Letters and lines**: size, weight (real if the font has it, *Fatter* if not), slant, width, spacing, kerning, ligatures, swashes, style sets,
  small capitals, alignment, justified text and automatic line breaks.
- **Shape**: 16 warps (arcs, arch, wave, flag, fish, twist, circle…), with the letters bent or only turned.
- **Quality**: up to 4096 pixels, with smooth, crisp, strong or hard edges.

A text can also be **relief** or **shine**. *Turn into a picture* fixes it as it is. If someone opens your project without one of its imported
fonts, the text stays as it was last drawn, and can be edited after importing the font.

What you write is never sent anywhere. To download no fonts at all, turn it off in *Settings*: yours and those of your computer still work.

## Relief and shine

- **Normal maps**: they blend with the skin's own relief instead of being pasted on top. You get a warning if a normal map with a
  flat blue background goes on the body.
- **Height map**: relief layers from a black and white picture.
- **Relief from the picture**: the picture itself is also painted on the normal map and follows the layer. It can use the edges of
  a tattoo's ink, or the whole picture depending on how dark it is, for fine lines and stitches; raised, or sunken with
  *Shadow depth*.
- **Shine**: layers that paint the skin's mask texture.
- **Gives off light**: any colour layer (a tattoo, a sigil, what you paint) can make the skin glow in game, also in the dark.
  Choose the colour and how bright it is, whether all of the picture glows or only its light parts, and whether its ink is painted
  too. *Glow*, in the *Add* menu, starts one to paint with the airbrush. Some limits come from the game:
  - each skin has a single colour of light (body and face can have different ones);
  - a Hrothgar's skin can't glow, because the game uses that place for the fur;
  - a face that glows loses the lipstick from the character editor, so paint the lips here.
- **Colour on top**: the *Relief* and *Shine* views show what the colour layers paint (a tattoo, a photo of a wound, the
  colour of the scar) so you can trace it while painting the relief (its strength is in *Show*).
- **Guide to trace over**: a picture can show in every view of the window without ever being painted on the skin or the mod.

## Wet and oiled skin

- **Wet skin** in one click: shine and trickles of water all over the body with the patterns from *Drenched* by Silentbunny (with
  permission and [credit](../assets/SkinStudio/wet/CREDITS.md)). They are placed as they are on TBSE (male) and Bibo+ (female, also
  YAB) bodies, and repeated in 3D without seams on any other body.
- **Wet or oily material**: droplets all over the body or oiled skin, with the values from *[SB] Wet Skin* by skateboards. It only
  changes those settings of your skin's material, on any body.
- **Patterns**: any picture can be repeated all over the body in the same way.

## Layers and groups

- Drag layers to reorder them, and delete them with the bin on their row or the right-click menu (also all hidden ones at once).
  Each one has status icons.
- **Each effect is its own group**: a folded row with its numbered name (*Scar 1*, *Glow 1*, *Shine · wet 1*, *Wet skin 1*…, which
  you can change) and a sample of its colour.
- **Group panel**: shows each of its layers with its eye and its slider (colour strength, relief depth, shine) and a button to open
  it on its own. For a scar it also shows its colour, and one brush stroke paints the whole group.
- **Saved settings** (over the tabs): keep all the settings of a layer or group under a name: its look, its adjustments, the font and style of
  a text, how it goes on the body and, if it is painted by hand, the brush. Only its place, size and shape are left out. One click gives
  them to another, also in other projects. With the star, every new one of its kind starts with them: scars, glows, shine, painted layers,
  pictures, texts, sigils, wet skin and make-up. Right-click to delete them.
- **Grouping**: drag a layer onto the group's row or use the right-click menu (*Put in a group* → a group or *New group*). *Take out
  of the group* removes it; *Ungroup* separates them all.
- **Copy and paste** (Ctrl+C / Ctrl+V, right-click or “…” under the list): into another project, on another character
  or after reading another body. If that one is laid out in another way, bring them to it as below.

## Taking a design to another body

Bodies like Bibo+, Gen3, TBSE and the game's own lay out their skin on the texture in different ways, so a flat layer made on one
ends up somewhere else on another. Body Studio puts it back in its place:

1. Read your body with the one the design was made on. Body Studio has to have read a body once to know it.
2. Put on the other body and read it.
3. Press **Bring them to this body**, over the list of layers (or *Bring it to this body*, in one layer). Ctrl+Z takes it all back.

- It works between female and male bodies and between races too: it uses the game's own way of fitting clothes to each race.
  Stickers placed on the body only need it then.
- A picture stays a picture when it only has to be moved, turned or resized. Any other, and what you painted, is painted again on
  the new texture, with its relief, what you erased, its fades and its colours. When its ink has relief, that becomes one more layer.
- Where both sides of the new body share the texture, what was on one side shows on both.
- What has no place on the new body is left out, and Body Studio tells you. Faces, materials and seamless patterns have nothing to
  bring.
- **An overlay made for another body**: add the picture, lay it on the texture, press *Made for another body…* and choose which.
- The last 16 bodies are kept in the plugin's folder on your computer. Their models never go into your mods or your projects.

## Saving and sharing

- **Save as mod**: a normal Penumbra mod with BC7 textures, enabled above your other mods and, if you want, a `.pmp` to share.
  The `.pmp` only has the finished mod; tick *With my layers* to let others open and change it (guides and hidden layers never go in).
- **Open a saved mod** (*Project*): each mod keeps its layers, pictures and what you erased, so you can change it and save it again.
  *New project* starts without layers (Ctrl+Z undoes everything). Layers you had not saved can be brought back later with
  *Recover layers that were not saved*.
- **What it weighs**: the save window says how much the mod will take, texture by texture, and warns when it is heavy for people who
  see you through a sync plugin. Only the textures you painted go in.
- **Export only the design** (*Project*): what your visible layers paint, as transparent pictures the size of the skin's textures,
  everything in its place and without the skin of the body's author. There is one for colour, one for relief and one for each
  channel of the shine. To use one, add it to a layer of its kind on the same body and press *Fill*; for
  shine, choose the channel in the file's name too. The light of a glowing skin is one more picture: use it on a colour layer with
  *Gives off light* and *Only the light*. Materials and the wet patterns from *Drenched* are left out: its author only
  allows sharing them inside a mod.
- **Save as PNG** a layer or a group, with a transparent background. Painted relief comes out as a normal map with only the scar,
  without the background, to use on another body or in another program.

## In-game help

- **Guided tour**, step by step through the whole window, in English and Spanish. It is offered the first time, and you can start
  it again from the help menu (the question mark) or with `/bodystudio tour`.
- **What's new** after each update, also in the help menu.

## Code

In Spanish: [architecture](skinstudio-architecture.md) · audits [0.6](skinstudio-audit-0.6.md) and
[0.9.8](skinstudio-audit-0.9.8.md) · [tests with Bibo+, Rue+, YAB+ and TBSE-X](skinstudio-real-mods-0.9.9.md)
