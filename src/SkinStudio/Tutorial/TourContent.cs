using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Tutorial;

/// <summary>Which view of the canvas a step needs (it is switched to when the step starts).</summary>
public enum TourView
{
    Keep,
    Texture,
    Body,
}

/// <summary>One bubble of the guided tour.</summary>
/// <param name="Title">Bubble title.</param>
/// <param name="Body">Explanation (wrapped).</param>
/// <param name="Anchor">Part of the window to highlight, or null for a bubble beside the window.</param>
/// <param name="View">View the step needs.</param>
/// <param name="TryIt">Optional small task: shown with a check mark once <see cref="Done"/> is true.</param>
/// <param name="Done">Condition for <see cref="TryIt"/>.</param>
/// <param name="Missing">Shown when the highlighted part is not on screen (it needs something done first).</param>
public sealed record TourStep(
    string Title,
    string Body,
    string? Anchor = null,
    TourView View = TourView.Keep,
    string? TryIt = null,
    Func<bool>? Done = null,
    string? Missing = null);

/// <summary>The texts of the guided tour (English only for now).</summary>
internal static class TourContent
{
    public static IReadOnlyList<TourStep> Build(Plugin plugin, Windows.MainWindow win)
    {
        var ws = plugin.Workspace;
        var cfg = plugin.Configuration;
        const string needsLayer = "This part appears once you have added a layer and selected it.";
        const string needsBody = "This part appears once your body has been read.";
        return new List<TourStep>
        {
            new("Welcome to Skin Studio",
                "Skin Studio paints tattoos, freckles, make-up and relief (scars, muscles, stitches…) onto your character's skin, without Substance Painter or Blender.\n\n" +
                "It reads the body you wear in game, lets you place pictures and normal maps on it, flat on the texture or like stickers on a 3D view of your body, shows the result live on your character and saves it as a Penumbra mod.\n\n" +
                "This tour shows every part, step by step. You can go back, or skip it any time."),

            new("1. Read your body",
                "Everything starts here. Skin Studio reads the body your character shows right now, as your Penumbra collection draws it: your body mod, its textures and your skin.\n\n" +
                "Take off your gear (or wear your body mod's smallclothes) before reading, so the whole body is there. Read it again whenever you change body mod or textures.",
                "header.read", TryIt: "press “Read my body”.", Done: () => ws.Scan != null && !ws.Scanning),

            new("What was read",
                "This line shows the Penumbra collection used and how many skins were found. If a file could not be read, an orange warning says which (hover it).\n\n" +
                "“Copy details” copies a step-by-step account of what was read and why each part was kept or left out: paste it when you report a problem.",
                "header.status", Missing: needsBody),

            new("Skins",
                "A skin is one set of textures and the body parts painted with it. Most body mods use one skin for everything; others have one for the torso and hands and another for the legs and feet.\n\n" +
                "Select the skin you want to paint on. Hover a skin to see its textures and the files each part came from. An orange line warns when a part could only be read from your gear (then only the skin it leaves visible is there).",
                "left.skins", Missing: needsBody),

            new("Colour or normal map",
                "Each skin has a colour texture and a normal map (the relief and how light falls on the skin). Choose which one the flat texture view shows.\n\n" +
                "Pictures paint the colour texture; normal map layers paint the relief. You can see either while you work.",
                "left.kind", Missing: needsBody),

            new("2. Add a picture",
                "“Picture” adds a colour layer from an image file: a tattoo, freckles, make-up, a full skin overlay…\n\n" +
                "PNG with transparency works best. A picture on a white background? Use “Remove a background colour” in its Adjust section, or set its blend to “Multiply”.",
                "left.addPicture", TryIt: "add a picture.", Done: () => cfg.Layers.Any(l => l.Kind == LayerKind.Color),
                Missing: needsBody),

            new("Add a normal map",
                "“Normal map” adds a relief layer: scars, stitches, muscles, abs, veins… It is blended with the skin's own relief, so your body keeps its shape and gains the new details.\n\n" +
                "If bumps look like dents, it is an OpenGL normal map (Blender and many sites make them): tick “OpenGL normal map” in its settings.",
                "left.addNormal", Missing: needsBody),

            new("Layers",
                "Every picture and normal map is a layer. The top of the list is painted last, over the others, as in painting programs.\n\n" +
                "• The box on the left of a layer shows or hides it. A hidden layer is kept, but not painted or saved.\n" +
                "• The eye button hides every layer at once, to compare with your skin as it was, and shows them again.\n" +
                "• Undo and redo (Ctrl+Z, Ctrl+Y) cover every change.",
                "left.layers"),

            new("The selected layer",
                "Click a layer to change it here:\n" +
                "• Arrows: move it up or down. Then duplicate, change its picture, delete it (Del).\n" +
                "• Type: colour picture or relief (normal map).\n" +
                "• Opacity, and for pictures the blend (Normal paints it as it is; Multiply darkens like ink and keeps the skin's shading; Screen lightens; Overlay adds contrast) and a tint.\n" +
                "• For normal maps, the strength of the relief.\n" +
                "• Mirror flips the picture.",
                "left.properties", Missing: needsLayer),

            new("Adjust",
                "Change a tattoo without another program; the picture file is never touched:\n" +
                "• Hue, saturation, brightness and contrast (colour layers).\n" +
                "• Soft edges, and a fade across the picture in any direction, for tattoos that dissolve into the skin.\n" +
                "• Remove a background colour: the white or black around a tattoo goes transparent.\n" +
                "• Aged ink: softer, greyer and a little blurred, like a tattoo of many years.\n\n" +
                "A dot next to “Adjust” means something is changed; “Reset adjustments” undoes them all.",
                "left.adjust", Missing: needsLayer),

            new("Eraser and brush",
                "Hide part of a tattoo without touching the picture: pick the eraser (E) and paint over the layer, on the texture or on the body in 3D. The brush (B) brings back what you erased, and V goes back to moving.\n\n" +
                "• Brush size ([ and ]), softness (hard or soft edge) and strength (lower it to fade parts little by little).\n" +
                "• Each stroke can be undone with Ctrl+Z; “Show all again” brings back the whole picture.\n" +
                "• What you erase is kept with the layer and saved in the mod.",
                "left.tools", TryIt: "erase part of a layer.", Done: () => cfg.Layers.Any(l => l.Mask is { IsFull: false }),
                Missing: needsLayer),

            new("Placement: flat or on the body",
                "A layer is placed in one of two ways:\n" +
                "• On the texture (flat): it sits on the texture and follows its UV layout. Best for overlays made for your body's texture and for anything inside one part.\n" +
                "• On the body (3D): it is projected like a sticker from the 3D view, so it wraps around curves and crosses from one part to another (torso to arm, leg to foot) without cuts.\n\n" +
                "Switching keeps the layer near the same spot.",
                "left.placement", Missing: needsLayer),

            new("3. The flat texture view",
                "The skin's texture, with its UV layout on top: each body part is tinted with its colour from the legend (Torso, Hands, Legs, Feet). Paint only lands on the tinted parts.\n\n" +
                "• Drag a layer to move it, drag a corner to resize it, drag the circle to turn it (Shift: steps of 15°).\n" +
                "• Wheel: zoom. Right or middle drag: move the view. Double-click: fit.\n" +
                "• An orange outline means the layer is not on the body.",
                "view.canvas", TourView.Texture, Missing: needsBody),

            new("Snapping",
                "While you drag on the texture, a layer snaps to the texture's edges and centre and to the edges and centres of your other layers; a pink line shows where. It also snaps straight when you turn it.\n\n" +
                "Hold Alt to drag freely, or turn snapping off in the settings.\n\n" +
                "For a full overlay made for your body's texture layout, “Fill the texture” (in the layer's settings) covers the texture exactly.",
                "view.canvas", TourView.Texture, Missing: needsBody),

            new("4. Your body in 3D",
                "Switch between the flat texture and your body in 3D here. The 3D view shows the painted result from every side.\n\n" +
                "Front, Back, Left and Right turn the view; “Reset view” fits the whole body.",
                "view.tabs", TryIt: "open “Body (3D)”.", Done: () => win.BodyViewShown),

            new("Moving around the body",
                "• Drag: turn around the body.\n" +
                "• Right or middle drag: move the view.\n" +
                "• Wheel: zoom.\n" +
                "• Double-click: reset the view.",
                "view.body", TourView.Body, Missing: needsBody),

            new("Stickers on the body",
                "Add a layer while the 3D view is open and it is placed on the body, where you are looking. A layer “On the body” is a sticker: drag it over the skin to move it; it follows the surface.\n\n" +
                "• Ctrl+wheel: size. Alt+wheel: turn.\n" +
                "• “Wrap around” rolls it round the arm, leg or waist under it like a band, so it carries on round the back instead of fading at the sides.\n" +
                "• Size (cm), Depth and Wrap angle in its settings: lower the depth if it also paints an arm or the other side; the wrap angle says how far around curves it goes before fading.",
                "view.body", TourView.Body, TryIt: "put a layer on the body and drag it.",
                Done: () => cfg.Layers.Any(l => l.Mode == PlacementMode.Projected), Missing: needsBody),

            new("5. Live preview",
                "With this on, the result is shown on your character in game while you work, through a temporary Penumbra mod. Nothing is installed: it goes away when you turn it off or close the game.\n\n" +
                "The size next to it is the size of the preview textures: smaller ones update faster. The saved mod is always full size.",
                "header.live"),

            new("6. Save as a mod",
                "When you are happy, save it as a Penumbra mod: give it a name (and your name as author). It can enable itself in your collection above your other mods, and also make a .pmp file to share.\n\n" +
                "Your layers and pictures are kept in the mod, and saving again with the same name updates it.",
                "header.save"),

            new("Settings",
                "The cog holds the language, whether to show the UV layout on the texture, snapping, and the direction of the game's normal maps (leave it as it is unless projected relief looks upside down in game).\n\n" +
                "The guided tour can be started again from here too.",
                "header.settings"),

            new("You're ready!",
                "A quick recap: Read my body → pick a skin → add a picture or a normal map → place it flat on the texture or on the body in 3D → check it live → Save as mod.\n\n" +
                "Start this tour again any time with the graduation cap at the top, the settings, or /skinstudio tour."),
        };
    }
}
