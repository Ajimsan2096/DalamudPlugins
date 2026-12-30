using System;

namespace LinguaBridge;

/// <summary>Stands in for the Dalamud-only plugin class: only the log is used by the code under test.</summary>
public static class Plugin
{
    public static readonly TestLog Log = new();
}

public sealed class TestLog
{
    public void Warning(string message) { }
    public void Warning(Exception ex, string message) { }
}
