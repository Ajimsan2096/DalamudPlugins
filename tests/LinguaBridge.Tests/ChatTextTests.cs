using System;
using System.Linq;
using System.Text;
using LinguaBridge.Chat;

namespace LinguaBridge.Tests;

/// <summary>A translation is somebody else's text: it must never run a command or carry control codes into the chat.</summary>
public static class ChatTextTests
{
    public static void Run()
    {
        foreach (var attack in new[]
                 {
                     "/logout", "  /logout", "//logout", "/ /logout", "\uFF0Flogout", "\uFEFF/logout", "\u200B/logout", "\u202E/logout",
                     "\u0002/logout", "\r\n/logout", "\u00A0/logout", "\u3000/logout", "/\u200D/logout", "\U000E0001/logout",
                 })
        {
            var clean = ChatText.Clean(attack, "hola");
            Assert.Check(clean == "logout", $"command removed from {Escape(attack)}: {Escape(clean)}");
            Assert.Check(!ChatText.IsPlainChat(attack, ""), $"refused before sending: {Escape(attack)}");
        }
        Assert.Check(ChatText.Clean("and/or, 50/50 /shrug", "x") == "and/or, 50/50 /shrug", "a slash inside the text stays");

        // A long text is cut into several lines, and each one is typed on its own.
        var filler = string.Concat(Enumerable.Repeat("palabra ", 58));
        foreach (var prefix in new[] { "", "/p ", "/t Aya Yevon@Odin " })
        foreach (var body in new[] { filler + "fin. /logout ahora mismo " + filler, filler + "fin.   /// /shutdown " + filler, new string('a', 495) + ". /logout " + filler })
        foreach (var markers in new[] { false, true })
        {
            var lines = ChatText.Split(prefix, ChatText.Clean(body, body), markers);
            Assert.Check(lines.Count > 1 && lines.All(l => ChatText.IsPlainChat(l, prefix)), $"no part starts with a command (prefix \"{prefix}\", markers {markers})");
            Assert.Check(lines.All(l => Encoding.UTF8.GetByteCount(l) <= ChatText.MaxBytes), "every part fits in a chat line");
        }
        Assert.Check(ChatText.Split("", "/logout", false).All(l => ChatText.IsPlainChat(l, "")), "a short text neither");
        Assert.Check(Throws(() => ChatText.Split("/t " + new string('x', 450) + " y ", filler + filler, true)), "a name too long to send is refused, not looped over");

        // Only the channel the user chose may start the line.
        foreach (var ok in new[] { "/p ", "/fc ", "/em ", "/cwl8 ", "/r ", "/t Aya Yevon@Odin ", "/tell J'mika O'neil-Tia ", "/t <t> ", "/t Éloïse Dû@Phantom " })
            Assert.Check(OutgoingCommand.IsChannelPrefix(ok) && ChatText.IsPlainChat(ok + "hola", ok), $"channel allowed: {ok}");
        foreach (var bad in new[] { "/logout ", "/macro ", "/p", "/p  ", "/p /logout ", "/t Aya ", "/t Aya Yevon@Odin\n ", "/xlplugins ", "p ", "/t a b c d@e ", "/t <t> <t> ", "/ " })
            Assert.Check(!OutgoingCommand.IsChannelPrefix(bad) && !ChatText.IsPlainChat(bad + "hola", bad), $"not a channel: {Escape(bad)}");
        Assert.Check(!ChatText.IsPlainChat("/fc hola", "/p "), "the line must start with the chosen channel");
        Assert.Check(!ChatText.IsPlainChat("/p /logout", "/p "), "nor may a command follow the channel");
        Assert.Check(!ChatText.IsPlainChat("/p ", "/p "), "an empty message is not sent");

        // Game macros: <pos> would tell everybody where you are.
        Assert.Check(ChatText.Clean("Estoy aquí <pos>", "I am here") == "Estoy aquí pos", "a macro the user did not write is taken apart");
        Assert.Check(ChatText.Clean("Estoy aquí <pos>", "I am here <pos>") == "Estoy aquí <pos>", "the user's own macro stays");
        Assert.Check(!ChatText.Clean("<<pos>pos> <<se.<1>6>", "hi").Contains("<pos>"), "nor put together from pieces");
        Assert.Check(ChatText.Clean("te quiero <3 y 2 < 3 > 1", "x") == "te quiero <3 y 2 < 3 > 1", "a heart is not a macro");

        // Control characters are the chat's own codes (0x02 starts a payload).
        var dirty = "a\u0002\u0010\u0001b\u0003c\u0000d\u001be\u0085f\u2028g\u202Eh\uD800i";
        Assert.Check(ChatText.FoldForGame(dirty) == "abcde f ghi", $"control characters removed: {Escape(ChatText.FoldForGame(dirty))}");
        Assert.Check(ChatText.FoldForGame("été, œuvre, 日本語, 😀") == "été, oeuvre, 日本語, 😀", "normal text untouched");
        Assert.Check(ChatText.StripControls("uno\r\ndos\ttres", keepLines: true) == "uno\ndos tres", "line breaks stay for the clipboard");
        Assert.Check(ChatText.StripControls("uno\ndos") == "uno dos", "and become spaces for the chat");
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static string Escape(string s) => string.Concat(s.Select(c => c is < ' ' or > '~' ? $"\\u{(int)c:X4}" : c.ToString()));
}
