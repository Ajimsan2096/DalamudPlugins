# <img src="../src/LinguaBridge/images/icon.png" alt="" width="40" align="top"> LinguaBridge: full guide

[← Back to the README](../README.md)

Real-time chat translation between English, French, Spanish, German, Italian, Portuguese, Dutch, Japanese and Russian. The
interface is in English, Japanese, German and French (the languages of the global FFXIV client).

## Commands

| Command | What it does |
|---|---|
| `/lb` | Opens the main window |
| `/tr /p ...` · `/tr /t Name@World ...` | Translates the message and sends it to that channel; without a channel, to the current chat |
| `/lb clip` | Translates what you copied and copies the translation |
| `/lb on` · `/lb off` · `/lb toggle` | Turns the translation of incoming messages on or off |
| `/lb rp` | Turns roleplay mode on or off |
| `/lb config` · `/lb wizard` | Settings · setup wizard |
| `/lb tour` · `/lb tour settings` | Guided tour of the window · of the settings |
| `/lb tips on` · `off` · `reset` | One-time tips |
| `/lb changelog` | What's new |

## Languages to translate

Every language except the ones you already understand (the default), or only the ones you choose, in *Settings > Languages*.
Messages in your own languages don't use up any requests.

## Google without a key and without blocks

The plugin limits its own requests. If Google answers "too many requests", translation pauses and resumes by itself once
Google responds again. If DeepL or AI is set up, they translate in the meantime.

## Translating without sending

`/lb clip`, or the *Translate only* mode of the `/lb` window, translates what you copied and copies the translation, without
sending anything. Handy for Aetherphone's ChocoChat and Velvet, Discord, websites...

## Linkpearl

Works with **Linkpearl** from Aetherphone: translations show up there too, and `/tr /p ...` or `/tr /t Name@World ...` work
from its composer. If you hide game chat channels in Linkpearl, turn on
*Chat > Translate messages other plugins hid from the chat log*.

## Guided tutorial

Bubbles that highlight each part of the `/lb` window and the settings, and short tips the first time you use a feature. You can
skip it at any time or turn it off completely (*Settings > Help* or `/lb tips off`).

## Code

[Architecture](linguabridge-architecture.md) (in Spanish)
