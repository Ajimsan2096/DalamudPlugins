# <img src="../src/LinguaBridge/images/icon.png" alt="" width="40" align="top"> LinguaBridge: guía completa

[← Volver al README](../README.md)

Traducción del chat en tiempo real entre inglés, francés, español, alemán, italiano, portugués, neerlandés, japonés y
ruso. La interfaz está en inglés, japonés, alemán y francés (los idiomas del cliente global de FFXIV).

## Comandos

| Comando | Qué hace |
|---|---|
| `/lb` | Abre la ventana principal |
| `/tr /p ...` · `/tr /t Nombre@Mundo ...` | Traduce y envía el mensaje a ese canal; sin canal, al chat actual |
| `/lb clip` | Traduce lo que hayas copiado y copia la traducción |
| `/lb on` · `/lb off` · `/lb toggle` | Activa o desactiva la traducción de mensajes entrantes |
| `/lb rp` | Activa o desactiva el modo de rol |
| `/lb config` · `/lb wizard` | Ajustes · asistente inicial |
| `/lb tour` · `/lb tour settings` | Visita guiada de la ventana · de los ajustes |
| `/lb tips on` · `off` · `reset` | Consejos breves |
| `/lb changelog` | Novedades |

## Idiomas a traducir

Todos excepto los que ya entiendes (por defecto), o solo los que elijas, en *Settings > Languages*. Los mensajes en tus
idiomas no gastan ninguna petición.

## Google sin clave y sin bloqueos

El plugin limita sus peticiones. Si Google responde "demasiadas peticiones", pausa la traducción y la reanuda solo cuando
Google vuelve a responder. Con DeepL o IA configurados, estos traducen mientras tanto.

## Traducir sin enviar

`/lb clip`, o el modo *Translate only* de la ventana `/lb`, traduce lo que hayas copiado y copia la traducción, sin enviar
nada. Útil para ChocoChat y Velvet de Aetherphone, Discord, webs...

## Linkpearl

Compatible con **Linkpearl** de Aetherphone: las traducciones aparecen allí también, y `/tr /p ...` o
`/tr /t Nombre@Mundo ...` funcionan desde su compositor. Si ocultas canales del chat del juego en Linkpearl, activa
*Chat > Translate messages other plugins hid from the chat log*.

## Tutorial guiado

Burbujas que resaltan cada parte de la ventana `/lb` y de los ajustes, y consejos breves la primera vez que usas una
función. Se puede saltar en cualquier momento o desactivar por completo (*Settings > Help* o `/lb tips off`).

## Código

[Arquitectura](linguabridge-architecture.md)
