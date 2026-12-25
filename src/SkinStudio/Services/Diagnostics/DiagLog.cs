using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SkinStudio.Services;

internal static class DiagLog
{
    public const int Capacity = 300;

    public enum Level { Debug, Info, Warning }

    private static readonly Queue<Entry> entries = new();
    private static readonly object gate = new();

    public sealed record Entry(DateTime Utc, Level Level, string Message, string? Exception);

    public static void Debug(string message) => Add(Level.Debug, message, null);
    public static void Debug(Exception ex, string message) => Add(Level.Debug, message, ex);
    public static void Info(string message) => Add(Level.Info, message, null);
    public static void Warning(string message) => Add(Level.Warning, message, null);
    public static void Warning(Exception ex, string message) => Add(Level.Warning, message, ex);

    private static void Add(Level level, string message, Exception? ex)
    {
        try
        {
            var log = Plugin.Log;
            if (log != null)
            {
                switch (level)
                {
                    case Level.Debug:
                        if (ex != null) log.Debug(ex, message); else log.Debug(message);
                        break;
                    case Level.Info:
                        log.Information(message);
                        break;
                    default:
                        if (ex != null) log.Warning(ex, message); else log.Warning(message);
                        break;
                }
            }
        }
        catch
        {
        }
        // These lines are copied into the report people paste in public.
        var entry = new Entry(DateTime.UtcNow, level, Redactor.Clean(message), ex == null ? null : Redactor.Clean(Describe(ex)));
        lock (gate)
        {
            entries.Enqueue(entry);
            while (entries.Count > Capacity)
                entries.Dequeue();
        }
    }

    private static string Describe(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e != null && parts.Count < 4; e = e.InnerException)
        {
            if (e is AggregateException { InnerExceptions.Count: > 1 } agg)
                parts.Add($"{e.GetType().Name}: {agg.InnerExceptions.Count} errors");
            var stack = (e.StackTrace ?? string.Empty).Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).Take(6);
            parts.Add($"{e.GetType().FullName}: {e.Message}\n      " + string.Join("\n      ", stack));
        }
        return string.Join("\n    inner ", parts);
    }

    public static IReadOnlyList<Entry> Snapshot()
    {
        lock (gate)
            return entries.ToList();
    }

    public static int Count(Level atLeast)
    {
        lock (gate)
            return entries.Count(e => e.Level >= atLeast);
    }
}
