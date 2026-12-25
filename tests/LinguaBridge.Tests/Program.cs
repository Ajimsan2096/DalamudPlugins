using System;
using LinguaBridge.Tests;

Run("What may be sent to the chat", ChatTextTests.Run);
Run("Settings file and API keys", ConfigTests.Run);
Run("Translation engines (fake server)", EngineTests.Run);
Run("Conversations kept in memory", ConversationTests.Run);
Run("Personal data in logs", RedactorTests.Run);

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
