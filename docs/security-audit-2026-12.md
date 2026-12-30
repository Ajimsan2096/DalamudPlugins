# Auditoría de seguridad de los tres plugins (diciembre de 2026)

**Alcance:** todo el código de LinguaBridge 1.18.0, Mod Curator 0.15.0 y Body Studio 0.25.1, lo que comparten
(`src/Shared`), la herramienta `tools/SkinStudio`, los scripts y la publicación automática.

**Método:** lectura del código siguiendo cada dato que viene de fuera (chat, respuestas de traductores, mods, proyectos,
pinceles, comprimidos, archivos de ajustes) hasta donde se usa; pruebas automáticas con archivos y textos maliciosos;
revisión de los paquetes de terceros y búsqueda de claves en el código y en el historial disponible.

**Versiones con las correcciones:** LinguaBridge 1.19.0, Mod Curator 0.15.1, Body Studio 0.25.2.

> **Sin probar dentro del juego.** Todo lo de aquí compila y pasa las pruebas automáticas, pero esas pruebas no abren
> FFXIV. La última sección dice qué conviene mirar a mano.

Gravedad: **Alta** = puede exponer datos o tocar archivos sin que el usuario haga nada raro · **Media** = hace falta un
mod, archivo o servicio malicioso, o el daño es limitado · **Baja** = endurecimiento.

---

## 1. Lo que se encontró y se corrigió

### LinguaBridge

| Grav. | Problema | Arreglo |
|---|---|---|
| **Alta** | **Los canales desactivados se volvían a activar en cada inicio**, susurros incluidos: la lista guardada se añadía a la de fábrica en vez de sustituirla. Con un solo canal guardado se cargaban 22. Mensajes privados podían ir al traductor aunque el usuario lo hubiera desactivado. | La lista guardada sustituye a la de fábrica (`Configuration.Channels`). Los archivos ya guardados contienen todos los canales y no se puede saber cuáles se quitaron: las novedades piden revisar la lista. |
| **Alta** | **Claves de DeepL y de IA en texto plano** en `LinguaBridge.json`. | Cifradas con la cuenta de Windows (DPAPI, `SecretConverter`). Las antiguas se cifran al arrancar. |
| **Alta** | **Inyección de comandos en el chat**: una traducción (o la respuesta de una IA) podía empezar por `/`, o una parte de un mensaje largo al dividirse, y el juego la ejecutaría. También macros como `<pos>`. | `ChatText`: ningún envío empieza por `/`, solo se aceptan prefijos de canales conocidos, y las macros solo funcionan si las escribió el usuario. Se comprueba antes y después del filtro del juego. |
| Media | **Inyección de instrucciones a la IA** desde mensajes de otros jugadores. | El mensaje y la conversación van separados y marcados como datos, y `AnswerCheck` descarta respuestas desmedidas, con enlaces que no estaban o que repiten las notas del usuario. |
| Media | Una dirección de IA `http://` enviaba la clave y el chat sin cifrar; una redirección podía llevarlos a otro sitio. | Solo `https`, salvo en el propio equipo o la red de casa (`Endpoint`). Sin redirecciones ni cookies, y respuestas de 4 MB como máximo. |
| Media | Se traducía el chat antes de que el usuario viera el asistente inicial. | Nada se envía hasta terminarlo o cerrarlo, y el asistente dice qué se envía y a quién. |
| Baja | *Borrar historial* dejaba en memoria las conversaciones y la caché; las claves seguían a la vista al reabrir los ajustes; textos con caracteres de control. | Corregido. |

### Mod Curator

| Grav. | Problema | Arreglo |
|---|---|---|
| **Alta** | **Fuga de credenciales de Windows**: el json de un mod puede decir que un archivo está en `\\servidor\recurso`. El análisis automático preguntaba si existía, y con eso Windows ya envía el hash de la contraseña a ese servidor. También se leían archivos de fuera del mod. | Toda ruta de un mod pasa por `SafePath`, que decide por el texto, sin tocar el disco. |
| Media | Restaurar o borrar copias (pelo, diseños) usaba carpetas escritas en un archivo de ajustes sin comprobarlas. | Solo dentro de las carpetas de copias de Mod Curator. |
| Media | Un `.dds` con un tamaño falso podía pedir toda la memoria. | Se comprueba el tamaño antes de reservarla. |
| Baja | Ajustes, diseños y automatizaciones se podían quedar a medias en un cierre. | Escritura en un paso (`AtomicFile`). |

### Body Studio

| Grav. | Problema | Arreglo |
|---|---|---|
| **Alta** | **La misma fuga de credenciales**, por dos vías: la imagen de una capa en el proyecto de un mod descargado, y la "textura" de un material al leer el cuerpo. | Las imágenes solo se buscan dentro del proyecto, y las rutas de materiales solo pueden ser del juego. Las rutas de red solo se admiten si la carpeta de mods del usuario está ahí. |
| **Alta** | **Escritura fuera de la carpeta del mod al guardar**: el nombre de la textura sale de un material ajeno y podía contener `..`. | `ModFolder.FileFor` solo admite `.tex`, `.mtrl` y `.mdl` dentro del mod. |
| Media | Si una imagen no se podía copiar, el mod que se comparte incluía su ruta completa (con el nombre de usuario). | Solo se guarda el nombre del archivo. |
| Media | **Archivos trucados que cuelgan o llenan la memoria**: modelos, texturas, pinceles `.abr` y `.sut`, ajustes de Procreate y comprimidos que se expanden sin fin. Un `.abr` con un tamaño negativo no terminaba nunca. | Tamaños comprobados antes de reservar memoria y un límite total al descomprimir (`UnpackBudget`). |
| Media | **El último trazo podía no llegar al disco** si se seguía pintando mientras se guardaba el anterior (no es de seguridad; salió al repetir las pruebas). | `LayerSaver` espera también a ese trazo. |
| Baja | Valores imposibles en un proyecto (infinito, no-número) llegaban al pintado. | `LayerCheck` los repara al abrirlo. |

### Registros e informes (los tres)

`/xllog` y los informes se suelen pegar en Discord o en GitHub. Antes podían llevar claves, el nombre de usuario de
Windows dentro de rutas, y nombres de colecciones, diseños o automatizaciones, que muchas veces son el del personaje.

- Todo lo que se registra pasa por `SafeLog` y `Redactor`: quita claves (las del usuario, exactas, y las que tienen forma
  de clave), usuario de Windows, servidores y correos, también en los errores y sus detalles.
- Los informes de Mod Curator y Body Studio pasan por el mismo filtro, línea a línea, y muestran las colecciones por su
  identificador. El de Body Studio sí incluye el nombre del proyecto y de las capas, y los rasgos del personaje.
- El texto del chat no se registra.

### Publicación (GitHub Actions)

| Grav. | Problema | Arreglo |
|---|---|---|
| Media | El trabajo que ejecuta código de terceros (NuGet, Dalamud) tenía permiso para escribir en el repositorio. | Dos trabajos: uno compila y prueba sin permisos, y otro solo sube el resultado. |
| Media | Acciones fijadas por etiqueta, que se puede mover a otro código. | Fijadas por commit. |
| Baja | Los paquetes no se restauraban en modo bloqueado. | `--locked-mode`, con los hashes de `packages.lock.json`. |
| Baja | No quedaba constancia de qué Dalamud se usó ni de qué se publicó. | Los SHA-256 quedan en el resumen de cada ejecución. |

Además, las comprobaciones se ejecutan ahora también en los pull requests, sin publicar nada.

---

## 2. Revisado y correcto

- Sin ejecución de código externo: ningún plugin inicia procesos, carga ensamblados ni deserializa tipos elegidos por el
  archivo (`TypeNameHandling` no se usa).
- Comandos de chat de Mod Curator: fijos, solo con números o nombres internos.
- Los textos ajenos se dibujan como texto, nunca como formato.
- Los patrones de piel mojada se descargan por HTTPS y se comprueban con su SHA-256.
- Sin claves en el código ni en los 54 commits disponibles, y sin paquetes con vulnerabilidades conocidas.
- Los `.zip` publicados no llevan símbolos ni rutas del equipo donde se compilan.

## 3. Riesgos que se aceptan

| Qué | Por qué |
|---|---|
| El chat que se traduce sale del equipo hacia Google, DeepL o la IA elegida. | Es la función del plugin. Se avisa en el asistente. |
| Google recibe los textos cortos en la dirección (`GET`), por HTTPS. | No se pudo comprobar que su servicio gratuito acepte otra forma. |
| Las claves están sin cifrar en la memoria del juego, y otro programa del mismo usuario puede descifrarlas. | Es el límite de DPAPI. Protege archivos copiados o compartidos, no un equipo infectado. |
| Cualquier otro plugin de Dalamud puede leer lo mismo que estos. | Dalamud no aísla los plugins. |
| Un 7z puede pedir hasta 1 GB para descomprimirse. | Lo usan los ajustes máximos de 7-Zip en mods reales. |
| El Dalamud con el que se compila no está fijado. | Cambia en cada versión; su hash queda registrado. |

## 4. Pendiente

**Lo decide el dueño del repositorio:**

1. Activar los avisos privados de vulnerabilidades (*Settings → Security → Private vulnerability reporting*). Ahora
   están desactivados.
2. Añadir un archivo `LICENSE`: los proyectos dicen AGPL-3.0, pero el texto no está en el repositorio.
3. Proteger la cuenta de GitHub con verificación en dos pasos. Quien pueda escribir en `main` puede enviar código a
   todos los usuarios.
4. Buscar claves en el historial completo: aquí solo estaba disponible la parte reciente.

**Por probar en el juego:**

1. LinguaBridge: arrancar con una clave ya guardada, comprobar que sigue funcionando y que en `LinguaBridge.json`
   empieza por `dpapi:`. Quitar un canal, reiniciar y ver que sigue quitado. Enviar un mensaje normal, uno largo y un
   susurro. En Linux o Mac (Wine), repetir lo de la clave.
2. Mod Curator: un análisis completo, un arreglo de pelo y su restauración, y un diseño borrado y recuperado.
3. Body Studio: leer el cuerpo, abrir un proyecto guardado con una versión anterior y guardar un mod con `.pmp`.
4. La publicación automática: la primera ejecución en `main` con los dos trabajos nuevos.

## 5. Para no volver atrás

- Rutas que vienen de un archivo ajeno: siempre con `SafePath.Resolve`, nunca con `Path.Combine`.
- Registro: siempre con `Plugin.Log` (o `DiagLog`), que ya filtra.
- Archivos de ajustes: con `AtomicFile`.
- Tamaños leídos de un archivo: comprobarlos contra los datos que hay antes de reservar memoria.
- Listas con valores de fábrica en los ajustes: con `ObjectCreationHandling.Replace`.
- Pruebas: `tests/LinguaBridge.Tests` (nuevas) y `SecurityTests` en las de Mod Curator y Body Studio.
