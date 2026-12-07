using System;
using ModCurator.Tests;

Run("Organizer and analysis", OrganizeTests.Run);
Run("Texture reader", TexReaderTests.Run);
Run("Undo history", ChangeHistoryTests.Run);
Run("VFX roles and race folders", VfxAndRaceTests.Run);
Run("Glamourer designs", GlamourerTests.Run);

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
