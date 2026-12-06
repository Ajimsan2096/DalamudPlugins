using System;

namespace ModCurator;

/// <summary>Stands in for the Dalamud plugin class: the code under test only uses its log.</summary>
internal static class Plugin
{
    public static readonly TestLog Log = new();
}

internal sealed class TestLog
{
    public void Debug(Exception e, string message) => Console.WriteLine($"   log: {message}: {e.Message}");
    public void Warning(Exception e, string message) => Console.WriteLine($"   warn: {message}: {e.Message}");
}
