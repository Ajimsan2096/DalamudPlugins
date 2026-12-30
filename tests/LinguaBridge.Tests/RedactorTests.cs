using System;
using DalamudPlugins.Shared.Security;
using LinguaBridge.Translation;

namespace LinguaBridge.Tests;

public static class RedactorTests
{
    public static void Run()
    {
        Redactor.SetSecrets(new[] { "my-very-own-key", "abc", null, " " });
        void Hidden(string text, params string[] secrets)
        {
            var clean = Redactor.Clean(text);
            Assert.Check(Array.TrueForAll(secrets, s => !clean.Contains(s, StringComparison.OrdinalIgnoreCase)), $"hidden: {clean}");
        }

        Hidden(@"Could not open C:\Users\John Smith\AppData\Roaming\XIVLauncher\x.json", "John", "Smith");
        Hidden("{\"path\":\"C:\\\\Users\\\\jsmith\\\\Mods\"}", "jsmith");
        Hidden(@"Z:\home\jsmith\.xlcore\mods and /home/jsmith/mods and /Users/jsmith/mods", "jsmith");
        Hidden(@"cannot read \\NAS-SMITH\mods\a.json", "NAS-SMITH");
        Hidden("HTTP 401 for my-very-own-key", "my-very-own-key");
        Hidden("Authorization: Bearer eyJhbGciOi.x.y, Authorization: DeepL-Auth-Key 1234:fx", "eyJhbGciOi", "1234:fx");
        Hidden("key 0a1b2c3d-1111-2222-3333-444455556666:fx, sk-proj-abcdefghijklmnop, gsk_abcdefghijklmnop, AIzaSyA1234567890abcdefghijkl", "0a1b2c3d", "sk-proj", "gsk_", "AIza");
        Hidden("GET https://x.y/v1?key=topsecret&a=1", "topsecret");
        Hidden("mail someone@example.com now", "someone@");
        const string fine = @"Mod 'abc' files\skin\body_d.tex, chara/human/c0201/obj/body, design 0a1b2c3d-1111-2222-3333-444455556666, Aya Yevon@Odin";
        Assert.Check(Redactor.Clean(fine) == fine, "nothing else is touched");
        Assert.Check(Redactor.Clean(null) == null && Redactor.Clean("") == "", "empty text stays empty");

        try
        {
            throw new InvalidOperationException(@"C:\Users\jsmith\x.json", new Exception("my-very-own-key"));
        }
        catch (Exception ex)
        {
            var safe = new RedactedException(ex);
            Assert.Check(!safe.ToString().Contains("jsmith") && !safe.Message.Contains("jsmith") && !safe.ToString().Contains("my-very-own-key"), "exceptions too, with what caused them");
            Assert.Check(safe.ToString().Contains(nameof(InvalidOperationException)) && safe.StackTrace!.Contains(nameof(RedactorTests)), "but the type and the stack trace stay");
        }
        Redactor.SetSecrets(Array.Empty<string>());

        Assert.Check(!DeepLTranslator.Mask("0a1b2c3d-1111-2222-3333-444455556666:fx").Contains("0a1b"), "a key on screen shows its end only");
        Assert.Check(DeepLTranslator.Mask("short-key") == "****", "a short one, nothing");
    }
}
