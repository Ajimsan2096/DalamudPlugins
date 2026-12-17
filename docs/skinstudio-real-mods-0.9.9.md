# Skin Studio 0.9.9: pruebas con mods de cuerpo reales

Simulación del entorno del juego con los archivos reales de cuatro mods de cuerpo, para revisar de punta a punta la
lógica de Skin Studio: leer el cuerpo, saber su distribución UV, pintar (plano, en 3D, en espejo, envolviendo un
miembro, repetido), el relieve, la máscara, el material mojado o aceitoso y la vista 3D. Los mods no están en el
repositorio; solo se usaron en local.

| Mod | Versión | Formato | Notas |
| --- | --- | --- | --- |
| [HS] Bibo+ | 3.1.5 | Penumbra v3 (`default_mod.json` + `group_*.json`) | 27 grupos (Single/Multi) |
| Rue+ | 2.2.7 | v3 | 32 grupos, con grupos *Combining* e *Imc* |
| Yet Another Body+ | 4.2.0 | v3 | usa las texturas de Bibo+ (`chara/bibo_*`) |
| TBSE-X IVCS2 | 1.1.1 | v4 (grupos dentro de `meta.json`) | modelos; necesita *The Body SE* |
| TBSE-X Dawntrail Muscular Textures | 1.0.1 | v3 | normal maps `_b_n` y `_n` |

## Cómo se simuló

Un programa de consola que compila el código del plugin (como `tests/SkinStudio.Tests`) y:

1. **Resuelve cada mod como Penumbra**: opciones por defecto de cada grupo (Single = índice, Multi = máscara de bits
   ordenada por prioridad, Combining = contenedor según la máscara, Imc ignorado), prioridad de grupos y de opciones
   (la mayor gana; con la misma, el grupo posterior; el grupo por defecto al final), igual que `Mod.GetData` de
   Penumbra; y rutas de archivo sin distinguir mayúsculas, como en Windows.
2. **Viste un personaje** de cada raza como lo carga el juego: los modelos de *smallclothes* (`e0000`) o del equipo
   del emperador (`e0279`), el modelo humano `b0001`/`b0101`, los materiales de piel con la raza y el cuerpo del
   personaje (`/mt_c0201b0001_bibo.mtrl` → `mt_c1801b0001_bibo.mtrl` en una viera, `v0001`…`v0005` según el pelaje de un
   Hrothgar) y sus texturas. Eso es lo que Skin Studio recibe de Penumbra (`GetGameObjectResourcePaths`).
3. Pasa ese personaje por `BodyLoader.Load`, `TextureJob`/`Baker`, `MaterialJob` y el `SoftRenderer` de la vista 3D.

Los archivos del juego sin modificar no están disponibles aquí (el modelo humano `b0001` de las uniones y los
materiales de *The Body SE*): para TBSE se creó un material `skin.shpk` con las texturas `_b_` de TBSE.

## Resultados

- **Lectura de archivos**: 751 modelos, materiales y texturas de los cinco mods se leen sin un error (153 materiales
  `skin.shpk`, entre ellos los de Hrothgar con tipo de piel *Hrothgar*).
- **Lectura del cuerpo**: Bibo+ en las 8 razas femeninas (también Xaela `b0101`), Rue+ y YAB+ (con Bibo+) incluido
  Hrothgar con sus 5 pelajes, y TBSE-X: una sola piel con torso, manos, piernas y pies, el material correcto y su tipo
  de piel. Con el equipo del emperador puesto el cuerpo se sigue leyendo del mod.
- **Pintar**: calcomanías en vientre, espalda, costado, cintura (la unión torso/piernas) y muslos en espejo: la pintura
  cae solo donde se pone (ningún triángulo lejano comparte esos texels), sin huecos en las costuras, y en el normal map
  los canales azul (influencia del tono de piel) y alfa no cambian. Cada textura de 2048×2048 se pinta en 40–160 ms.
- **Patrones de piel mojada «tal cual»**: el relieve de gotas de Bibo+ cae en un 90 % sobre la piel de Bibo+ y en un
  98 % sobre la de Rue+/YAB+ (el de TBSE, en un 67 %, como al azar): tratar Rue+ y YAB+ como Bibo+ es correcto.
- **Material mojado/aceitoso** en los 153 materiales de piel: cambia solo sus constantes; claves, texturas y shader
  quedan igual, y aplicarlo dos veces da los mismos bytes.
- **Patrón repetido en 3D**: cubre toda la piel sin dejar triángulos sin pintar.
- **Vista 3D**: el cuerpo de Rue+ (44 000 triángulos) se dibuja en 50–150 ms a 900×1200.

## Fallos encontrados y corregidos

1. **Piel mojada en Hrothgar con Rue+/YAB+**: su máscara es `chara/bibo_hroth_mask_v01.tex` … `_v05.tex` (una por
   pelaje), que no se reconocía como Bibo+. La ventana de piel mojada la tomaba por un cuerpo desconocido y repetía los
   patrones en 3D en lugar de ponerlos tal cual. Ahora se reconocen esas máscaras (y las pieles antiguas de NPC de
   Bibo+, `bibo_old_raen_multi`), y la distribución de una piel sale de cualquiera de sus texturas que la diga, no solo
   de la máscara (`WetSkin.LayoutOfAny`).
2. **«Envolver» en los brazos**: en la postura del cuerpo los brazos bajan inclinados (45° en Bibo+, 34° en TBSE). La
   imagen envuelta tomaba su horizontal de la vista, así que una banda quedaba como una tira inclinada por delante del
   brazo (solo un 40 % de la vuelta en Bibo+ y Rue+) en vez de un anillo. Ahora el ancho de la imagen siempre da la
   vuelta al miembro y el alto va a lo largo, sin espejar la imagen; el giro de la capa la gira desde ahí (90° para
   que vaya a lo largo del brazo). Con eso la banda rodea el brazo entero en los tres cuerpos. La vista 3D dibuja además
   el contorno de la banda alrededor del miembro (la caja plana conserva las asas), para ver dónde pinta.

## Comprobado y correcto

- TBSE solo es `_b_d`/`_b_n`/`_b_s`: el normal map `_n` de Muscular Textures (1024×2048) es otra distribución, la del
  material `a`.
- Las texturas de Bibo+ (`chara/bibo_mid_base.tex`, …) las comparten varias razas (Midlander, Elezen y Miqo'te usan
  `mid`): un mod guardado las cambia para todos los personajes de la colección que usen ese cuerpo, como cualquier mod
  de piel.
- En Hrothgar el grupo de piel es el mismo con cualquier pelaje (misma textura de color y normal map); solo cambia la
  máscara, así que las capas siguen en su sitio si cambias de pelaje.

## Lo que sigue sin poder probarse aquí

Lo que depende de archivos del juego o de *The Body SE*: las uniones del modelo humano `b0001` (cuello, muñecas,
cintura), la cara y los materiales de TBSE. Para eso basta un informe desde el juego: `/skinstudio report` copia todo
lo leído (modelos, materiales, texturas, tipos de piel, capas) y lo deja también en `skinstudio-report.txt`.
