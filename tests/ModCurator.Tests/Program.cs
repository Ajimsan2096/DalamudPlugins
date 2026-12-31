using DalamudPlugins.Shared.Textures;
using System;
using ModCurator.Tests;

Run("Organizer and analysis", OrganizeTests.Run);
Run("Texture reader", TexReaderTests.Run);
Run("Undo history", ChangeHistoryTests.Run);
Run("VFX roles and race folders", VfxAndRaceTests.Run);
Run("Glamourer designs", GlamourerTests.Run);
Run("Male / female and refit packs", GenderTests.Run);
Run("Conflicts", ConflictTests.Run);
Run("What you share (sync plugins)", SyncTests.Run);
Run("Interface languages", LanguageTests.Run);
Run("Folders linked to collections", CollectionTests.Run);
Run("Glamourer automation", AutomationTests.Run);
Run("Files from strangers", SecurityTests.Run);
Run("Designs saved as .mcdf", McdfTests.Run);

Console.WriteLine();
Console.WriteLine(Assert.Failures == 0 ? "ALL PASS" : $"{Assert.Failures} FAILED");
return Assert.Failures == 0 ? 0 : 1;

static void Run(string name, Action suite)
{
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
