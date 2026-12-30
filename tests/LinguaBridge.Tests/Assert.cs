using System;

namespace LinguaBridge.Tests;

/// <summary>Minimal check helper: prints every result and counts the failures.</summary>
public static class Assert
{
    public static int Failures { get; private set; }

    public static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
        if (!ok)
            Failures++;
    }
}
