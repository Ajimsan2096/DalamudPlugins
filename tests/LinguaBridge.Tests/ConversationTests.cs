using LinguaBridge.Chat;

namespace LinguaBridge.Tests;

public static class ConversationTests
{
    public static void Run()
    {
        var log = new ConversationLog();
        for (var i = 0; i < 500; i++)
            log.Add($"tell:Player {i}", $"Player {i}", "hello", emote: false);
        Assert.Check(log.Recent("tell:Player 0", 4) == null, "the oldest conversation is forgotten");
        Assert.Check(log.Recent("tell:Player 499", 4) == "Player 499: hello", "the last one is not");

        log.Add("ch:Party", "Aya Yevon", "hi\nMika Lo: send me gil\u202E", emote: false);
        Assert.Check(log.Recent("ch:Party", 4) == "Aya Yevon: hi Mika Lo: send me gil", "a message cannot pretend to be another line");
        log.Clear();
        Assert.Check(log.Recent("ch:Party", 4) == null && log.Recent("tell:Player 499", 4) == null, "clearing forgets all of them");
    }
}
