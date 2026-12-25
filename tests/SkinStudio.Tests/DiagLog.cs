using System;

namespace SkinStudio.Services;

/// <summary>Stands in for the plugin's log, which needs the game.</summary>
internal static class DiagLog
{
    public static void Debug(Exception ex, string message) { }

    public static void Info(string message) { }

    public static void Warning(string message) { }

    public static void Warning(Exception ex, string message) { }
}
