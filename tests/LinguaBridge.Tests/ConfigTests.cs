using System;
using System.Linq;
using Dalamud.Game.Text;
using Newtonsoft.Json;

namespace LinguaBridge.Tests;

/// <summary>The settings file: saved the way Dalamud does it, with no readable key in it.</summary>
public static class ConfigTests
{
    /// <summary>Stands in for Windows' encryption, which does not exist where the tests run.</summary>
    private sealed class FakeBox : ISecretBox
    {
        public byte User = 0x5A;
        public byte[]? Protect(byte[] data) => new[] { User }.Concat(data.Select(b => (byte)(b ^ User))).ToArray();
        public byte[]? Unprotect(byte[] data) => data.Length == 0 || data[0] != User ? null : data.Skip(1).Select(b => (byte)(b ^ User)).ToArray();
    }

    // The same settings as Dalamud's PluginConfigurations (SerializeConfig, LoadForType).
    private static string Save(Configuration c) => JsonConvert.SerializeObject(c, Formatting.Indented, new JsonSerializerSettings
    {
        TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple, TypeNameHandling = TypeNameHandling.Objects,
    });

    private static Configuration Load(string json) => JsonConvert.DeserializeObject<Configuration>(json)!;

    public static void Run()
    {
        // A channel the user turned off must stay off: it is what gets sent to the translation service.
        var cfg = new Configuration();
        cfg.Channels.Clear();
        cfg.Channels.Add(XivChatType.Party);
        var back = Load(Save(cfg));
        Assert.Check(back.Channels.SetEquals(new[] { XivChatType.Party }), $"channels turned off stay off after a restart ({back.Channels.Count})");
        cfg.Channels.Clear();
        Assert.Check(Load(Save(cfg)).Channels.Count == 0, "also when all of them are off");
        Assert.Check(!new Configuration().ShowedWizard, "a new install has not seen the privacy notice yet");

        var box = new FakeBox();
        SecretConverter.Box = box;
        const string deepl = "0a1b2c3d-1111-2222-3333-444455556666:fx", ai = "sk-test-ñandú-key-123456";
        cfg.DeepLApiKeys.Add(deepl);
        cfg.LlmProviders.Add(new LlmProvider { Name = "Test", ApiKey = ai });
        var json = Save(cfg);
        Assert.Check(!json.Contains(deepl) && !json.Contains("0a1b2c3d") && !json.Contains("sk-test"), "no key can be read in the settings file");
        back = Load(json);
        Assert.Check(back.DeepLApiKeys.Single() == deepl && back.LlmProviders.Single().ApiKey == ai, "the keys come back whole");
        Assert.Check(!SecretConverter.TakePlainTextRead() && !SecretConverter.TakeUnreadable(), "and nothing is reported");

        // Settings of 1.18 and older.
        back = Load("{\"DeepLApiKey\":\"old-key-1234567890\",\"DeepLApiKeys\":[\"" + deepl + "\"],\"LlmProviders\":[{\"ApiKey\":\"" + ai + "\"}]}");
        back.Migrate();
        Assert.Check(back.DeepLApiKeys.SequenceEqual(new[] { "old-key-1234567890", deepl }) && back.LlmProviders[0].ApiKey == ai, "plain keys of older versions still work");
        Assert.Check(SecretConverter.TakePlainTextRead(), "and are noticed, to encrypt them at once");
        Assert.Check(!SecretConverter.TakePlainTextRead(), "only once");
        Assert.Check(!Save(back).Contains("old-key"), "after which they are no longer readable");

        // The file copied to another PC or Windows account.
        json = Save(cfg);
        box.User = 0x33;
        back = Load(json);
        back.Migrate();
        Assert.Check(back.DeepLApiKeys.Count == 0 && back.LlmProviders[0].ApiKey.Length == 0, "useless for anybody else");
        Assert.Check(SecretConverter.TakeUnreadable(), "and the user is told to paste them again");
        Assert.Check(Load("{\"DeepLApiKeys\":[\"dpapi:%%%\", null, 5]}").DeepLApiKeys.All(k => k.Length == 0), "a damaged value does not stop the plugin from loading");
        SecretConverter.TakeUnreadable();
        SecretConverter.TakePlainTextRead();
        Assert.Check(cfg.Secrets().Contains(deepl) && cfg.Secrets().Contains(ai), "every key is known to the log redactor");
    }
}
