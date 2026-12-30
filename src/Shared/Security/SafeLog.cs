using System;
using Dalamud.Plugin.Services;

namespace DalamudPlugins.Shared.Security;

/// <summary>
/// The plugin's log. People paste dalamud.log in public when they ask for help, so every line goes through
/// <see cref="Redactor"/> first. The text is passed as a value, never as a template: braces in a file name or in a
/// server's answer are only text.
/// </summary>
public sealed class SafeLog
{
    private const string Template = "{Text:l}";
    private readonly Func<IPluginLog?> log;

    /// <param name="log">Read on every call: Dalamud injects the service after the statics are created.</param>
    public SafeLog(Func<IPluginLog?> log) => this.log = log;

    private static Exception? Safe(Exception? ex) => ex == null ? null : new RedactedException(ex);

    public void Debug(string text) => log()?.Debug(Template, Redactor.Clean(text));
    public void Debug(Exception? ex, string text) => log()?.Debug(Safe(ex), Template, Redactor.Clean(text));

    public void Information(string text) => log()?.Information(Template, Redactor.Clean(text));
    public void Information(Exception? ex, string text) => log()?.Information(Safe(ex), Template, Redactor.Clean(text));

    public void Warning(string text) => log()?.Warning(Template, Redactor.Clean(text));
    public void Warning(Exception? ex, string text) => log()?.Warning(Safe(ex), Template, Redactor.Clean(text));

    public void Error(string text) => log()?.Error(Template, Redactor.Clean(text));
    public void Error(Exception? ex, string text) => log()?.Error(Safe(ex), Template, Redactor.Clean(text));
}
