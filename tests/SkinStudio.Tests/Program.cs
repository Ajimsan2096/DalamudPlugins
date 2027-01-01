using System;
using SkinStudio.Tests;

// "2/4" runs the second of four parts, to run them at the same time; without it, everything.
int part = 0, parts = 1, suites = 0;
if (args.Length > 0 && args[0].Split('/') is [var a, var b])
    (part, parts) = (int.Parse(a) - 1, int.Parse(b));

Run("File formats", FormatTests.Run);
Run("Projection", ProjectionTests.Run);
Run("Wrapping round a limb", WrapTests.Run);
Run("Eraser and brush", MaskTests.Run);
Run("Adjustments", AdjustTests.Run);
Run("Painting colour", BakeTests.RunColor);
Run("Painting normal maps", BakeTests.RunNormal);
Run("Reading the body", BodyTests.Run);
Run("Game body under gear", BodyTests.RunGameBodyUnderGear);
Run("A whole body worn as gear", BodyTests.RunWornBody);
Run("3D view and placement", ViewTests.Run);
Run("Even light where pieces of skin meet", SeamTests.Run);
Run("Round parts of the body: wrap, brush and move", LimbPaintTests.Run);
Run("Bending and shrinking", BendTests.Run);
Run("Undo and redo", UndoAndProjectTests.RunUndo);
Run("Project editor", EditorTests.Run);
Run("Resize handles", FeatureTests07.RunResize);
Run("Symmetry", FeatureTests07.RunSymmetry);
Run("Height maps, shine and the layer limit", FeatureTests07.RunHeightAndShine);
Run("Normal maps with a flat background", FeatureTests07.RunFlatBackground);
Run("Raised ink", FeatureTests07.RunInkRelief);
Run("Opening a saved project", UndoAndProjectTests.RunProject);
Run("Reading the skin under the project's own mod", OwnModTests.Run);
Run("Projects made on another body", OtherBodyTests.Run);
Run("Saving, sharing and keeping projects", StorageTests.Run);
Run("Wet skin and patterns repeated over the body", WetTests.Run);
Run("Wet or oily skin material", MaterialTests.Run);
Run("Skin that gives off light", GlowTests.Run);
Run("The face, its sculpt and Customize+", FaceTests.Run);
Run("Your character's look in 3D", LookTests.Run);
Run("Relief stickers on curves", FeatureTests097.RunFlatOnCurves);
Run("Stickers on the body or the face", FeatureTests097.RunReach);
Run("The paint brush and its tips", FeatureTests097.RunPaint);
Run("Left and right: mirror strokes, the other side, deleting layers", MirrorTests.Run);
Run("Sharp textures", QualityTests.Run);
Run("What the mod weighs", WeightTests.Run);
Run("The design without the skin", DesignTests.Run);
Run("Brushes: picture tips and imported brushes", BrushTests.Run);
Run("Painting in 3D over the texture's seams", SurfacePaintTests.Run);
Run("Smudge and blur", BlendTests.Run);
Run("Cybersigilism designs", SigilTests.Run);
Run("One side of the face: the face paint", FacePaintTests.Run);
Run("Each side of the face on its own", FaceSplitTests.Run);
Run("Make-up: taking it out of a face", MakeupTests.RunExtract);
Run("Make-up: layers for the face that is worn", MakeupTests.RunWork);
Run("Make-up: reading mods", MakeupTests.RunMods);
Run("Groups, copy and paste, PNG, colour over relief, guides", GroupTests.Run);
Run("Saved settings", SavedLookTests.Run);
Run("Erasing a tattoo from the skin", CleanSkinTests.Run);
Run("Repainting only what changes", LiveTests.Run);
Run("The brush held down", PainterTests.Run);
Run("Colours that read on light and dark looks", ThemeTests.Run);
Run("Choosing a colour: wheel, sliders and code", ColourTests.Run);
Run("What's new after an update", ChangelogTests.Run);
Run("Bringing a design to another body", BodyMoveTests.Run);
Run("Text: letters, lines and directions", TextTests.RunLayout);
Run("Text: drawing it", TextTests.RunDrawing);
Run("Text: styles, symbols and old projects", TextTests.RunStyles);
Run("Fonts: files, imported and online", TextTests.RunFonts);
Run("Fonts: .woff2", TextTests.RunCompressed);
Run("Fonts: the samples of the library", TextTests.RunSamples);
Run("Text layers: their picture, undo and saving", TextTests.RunLayers);
Run("Projects and names from strangers", SecurityTests.RunProjects);
Run("Damaged and hostile files", SecurityTests.RunReaders);
Run("Archives that unpack to too much", SecurityTests.RunArchives);
Run("Memory that is let go", MemoryTests.Run);

Console.WriteLine();
Console.WriteLine(Assert.Failures == 0 ? "ALL PASS" : $"{Assert.Failures} FAILED");
return Assert.Failures == 0 ? 0 : 1;

void Run(string name, Action suite)
{
    if (suites++ % parts != part)
        return;
    Console.WriteLine($"== {name}");
    try
    {
        suite();
    }
    catch (Exception e)
    {
        Assert.Check(false, $"{name} crashed: {e}");
    }
}
