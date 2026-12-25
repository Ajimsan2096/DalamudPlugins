using System;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace LinguaBridge.Chat;

/// <summary>Sends a line to the game's chat box exactly as if the user had typed it.</summary>
public static class ChatSender
{
    /// <summary>
    /// Must be called on the framework thread. <paramref name="message"/> is the whole line, <paramref name="prefix"/>
    /// the channel it starts with ("/p ", "/t Name Surname@World ") or empty. Anything that would run another
    /// command is refused: the text comes from a translation engine.
    /// </summary>
    public static unsafe void Send(string message, string prefix)
    {
        var bytes = Encoding.UTF8.GetByteCount(message);
        if (bytes == 0)
            throw new ArgumentException("Message is empty.");
        if (bytes > ChatText.MaxBytes)
            throw new ArgumentException($"Message is too long ({bytes}/{ChatText.MaxBytes} bytes).");
        if (message.AsSpan().ContainsAnyInRange('\0', '\u001F'))
            throw new ArgumentException("Message must be a single line of plain text.");
        if (!ChatText.IsPlainChat(message, prefix))
            throw new ArgumentException("Message would run a command.");

        var str = Utf8String.FromString(message);
        try
        {
            // Strip anything the game would not let a user type by hand.
            str->SanitizeString((AllowedEntities)0x27F);
            if (str->Length == 0)
                throw new ArgumentException("Message is empty after sanitizing.");
            // Checked again: what the game removed could have been hiding a "/".
            if (!ChatText.IsPlainChat(str->ToString(), prefix))
                throw new ArgumentException("Message would run a command.");
            UIModule.Instance()->ProcessChatBoxEntry(str);
        }
        finally
        {
            str->Dtor(true);
        }
    }
}
