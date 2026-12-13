using System;

namespace SkinStudio.Tests;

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

    public static bool Near(float a, float b, float eps = 1e-3f) => MathF.Abs(a - b) <= eps;
}
