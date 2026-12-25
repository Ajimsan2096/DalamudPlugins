# <img src="../src/SkinStudio/images/icon.png" alt="" width="40" align="top"> Body Studio: guía completa

[← Volver al README](../README.md)

Pon tatuajes, pecas, maquillaje o relieve (normal maps: cicatrices, músculos…) en la piel de tu personaje sin Photoshop ni un
programa 3D. Interfaz en inglés, español, alemán, francés y japonés. Antes se llamaba *Skin Studio*.

**Contenido:** [Comandos y atajos](#comandos-y-atajos) · [Cómo funciona](#cómo-funciona) · [Colocar capas](#colocar-capas) ·
[Pinceles](#pinceles-y-borrador) · [Cara y maquillaje](#cara-y-maquillaje) · [Sigilos](#sigilos-cybersigilism) ·
[Relieve y brillo](#relieve-y-brillo) · [Piel mojada](#piel-mojada-y-aceitada) · [Capas y grupos](#capas-y-grupos) ·
[Guardar](#guardar-y-compartir)

## Comandos y atajos

| Comando | Qué hace |
|---|---|
| `/bodystudio` | Abre la ventana (`/skinstudio` y `/skin` siguen funcionando) |
| `/bodystudio save` | Guarda como mod |
| `/bodystudio preview [on\|off]` | Vista previa en vivo |
| `/bodystudio settings` | Ajustes |
| `/bodystudio tour` | Visita guiada |
| `/bodystudio changelog` | Novedades |
| `/bodystudio report` | Copia un informe para avisar de un problema |

| Atajo | Qué hace |
|---|---|
| Ctrl+Z | Deshacer |
| Ctrl+S | Guardar |
| Ctrl+D | Duplicar la capa |
| Ctrl+C / Ctrl+V | Copiar y pegar capas o grupos |
| Flechas | Mover un poco |
| Tab | Cambiar entre textura y 3D |
| E · B · V | Borrador · pincel · mover |
| [ y ] | Tamaño del pincel |
| M | Trazos en espejo |

## Cómo funciona

- **Lee el cuerpo que llevas ahora** en Penumbra (el del juego o un mod de cuerpo) y muestra la textura de la piel con su mapa
  UV: torso, manos, piernas y pies a la vez.
- **Vista previa en vivo** en tu personaje, con un mod temporal de Penumbra: no se instala nada.
- **Texturas nítidas**: las texturas pequeñas (la cara, muchos normal maps) se pintan ampliadas hasta 4096 para que los
  tatuajes no se vean borrosos.
- Si cambias de mods en tu colección o de aspecto con Glamourer después de leer el cuerpo, la barra de estado te propone
  volver a leerlo.
- El panel de la izquierda se ensancha arrastrando la barra junto al lienzo.

## Colocar capas

Cada imagen se coloca con el ratón: mover, escalar, girar, opacidad, tinte, modo de fusión y espejo. Cada capa puede ir plana
sobre la textura o sobre el cuerpo, y se pasa de una a otra sin perder el sitio.

**Sobre la textura**

- Las capas se **ajustan solas** a los bordes, al centro y a otras capas (Alt para moverlas libremente).
- *Llenar la textura* encaja un overlay completo.
- Las esquinas escalan desde la esquina opuesta (Mayús libre, Ctrl desde el centro) y hay asas en los bordes.

**Sobre el cuerpo en 3D**

- Gíralo, acércalo y pon capas con un clic, como calcomanías que pasan de una parte a otra sin cortes. Arrástralas por la piel
  y cambia su tamaño o gíralas con las asas (o Ctrl/Alt+rueda).
- *Ambos lados* las pinta también en espejo en el otro lado del cuerpo.
- *Envolver* rodea el brazo, la pierna o la cintura como una banda y sigue por detrás. Su ancho da la vuelta; gírala 90° para
  que vaya a lo largo.
- *Al otro lado* / *Copiar al otro lado* llevan un tatuaje al mismo sitio del otro lado.

**Panel de transformar**, fuera de la ventana, pegado a su derecha

- Mover, voltear y enderezar con botones. Con deslizadores: girar, cambiar el tamaño, **encoger** (más fina o más gruesa sin
  cambiar su largo) y **doblar** en forma de arco, tanto imágenes como lo pintado. Con − y + o Mayús van en pasos finos.
- Con una capa pintada (cicatriz, resplandor, brillo, pintura) mueven, giran y escalan lo pintado sobre el cuerpo, sin cortes
  en las uniones de la textura y con el color, el relieve y el brillo de una cicatriz a la vez.

**Ajustes de imagen** de cada tatuaje, sin otro programa: tono, saturación, brillo y contraste, bordes suaves, desvanecido en
cualquier dirección, quitar un color de fondo (blanco, negro o el azul plano de un normal map) y tinta envejecida.

## Pinceles y borrador

Funcionan en la textura o directamente sobre el cuerpo en 3D, y ocultan o recuperan partes del tatuaje sin tocar la imagen
original. Lo borrado se guarda con la capa y dentro del mod.

- **En 3D** pintan la piel que hay bajo el pincel en todas las piezas de la textura que toca. Así, una cicatriz que cruza el
  centro del pecho o baja del torso a la cintura no se corta en la unión.
- **Ajustes**: tamaño desde 0.1 px, suavidad, fuerza y *Afinar puntas*. Los pinceles más finos que un píxel pintan una línea de
  un píxel más tenue, para cicatrices y costuras finas. *Afinar puntas* estrecha cada trazo hasta acabar en punta por los dos
  extremos, como un corte.
- **Capa preparada *Cicatriz***: viene con su pincel listo (*Cicatriz fina*: color, tamaño, suavidad y puntas ya elegidos). En
  el panel del pincel se cambia con un clic a *Cicatriz ancha* o *Corte reciente* (hundido y rojo oscuro).
- **Trazos en espejo** (M): el pincel y el borrador pintan a la vez el mismo sitio del otro lado del cuerpo.

## Cara y maquillaje

**La cara** de tu personaje es su modelo, también el de un mod de sculpt, en 3D y como textura plana, con la forma de tus
cambios de **Customize+** o sin ellos. En 3D se ve como en el juego: tus ojos, pestañas, piercings, pelo, tono de piel, labios
y pintura facial.

**Un solo lado de la cara**: la textura de la cara tiene media cara y el juego la dibuja en las dos mitades, así que lo que se
pinta en ella sale en los dos lados. La piel *Pintura facial · un lado* (y la casilla *Solo este lado de la cara* de las
calcomanías en la cara) pinta en cambio en tu pintura facial, donde cada lado tiene su sitio.

> [!NOTE]
> La pintura facial es solo color. Hace falta tener una pintura facial elegida y, para ver los colores tal cual, su color en
> blanco.

**Maquillaje**: saca el maquillaje de un mod y lo añade como capas separadas de ojos, labios y resto, para suavizarlo, cambiar
su color o borrar partes. Acepta `.pmp`, `.ttmp2`, zip, RAR o 7z sin extraer, texturas sueltas, pinturas faciales, tus mods de
Penumbra o el que llevas puesto. En la misma ventana se edita la cara (de cualquier origen) con los pinceles, el borrador y las
capas, en la textura o en 3D, viéndolo al momento.

## Sigilos (cybersigilism)

200 diseños ya hechos de líneas afiladas y espinosas (columnas, cruces góticas, alas, brazaletes, medias lunas, espirales) en
el botón *Sigilos*. Se añaden con un clic como tatuaje en tinta negra o como **cicatriz** rosa pálido levantada en el relieve,
y se mueven, giran y escalan como cualquier imagen.

## Relieve y brillo

- **Normal maps**: se mezclan con el relieve propio de la piel, no se pegan encima. Avisa si un normal map con fondo azul plano
  va sobre el cuerpo.
- **Mapa de alturas**: capas de relieve desde una imagen en blanco y negro.
- **Relieve a partir de la imagen**: la propia imagen se pinta también en el normal map y sigue a la capa. Puede usar los
  bordes de la tinta de un tatuaje, o toda la imagen según lo oscura que es, para trazos finos y costuras; en relieve o hundido
  con *Profundidad de sombra*.
- **Brillo**: capas que pintan la textura de máscara de la piel.
- **Color encima**: en las vistas *Normal map* y *Brillo* se ve encima lo que pintan las capas de color (un tatuaje, la foto de
  una herida, el color de la cicatriz) para calcarlo mientras pintas el relieve (clic derecho: intensidad).
- **Guía para calcar**: una imagen puede verse en todas las vistas de la ventana sin pintarse nunca en la piel ni en el mod.

## Piel mojada y aceitada

- **Piel mojada** con un clic: brillo y regueros de agua por todo el cuerpo con los patrones de *Drenched* de Silentbunny (con
  permiso y [crédito](../assets/SkinStudio/wet/CREDITS.md)). Van colocados tal cual en cuerpos TBSE (masculino) y Bibo+
  (femenino, también YAB), y repetidos en 3D sin costuras en cualquier otro cuerpo.
- **Material mojado o aceitoso**: gotitas por todo el cuerpo o piel aceitada, con los valores de *[SB] Wet Skin* de
  skateboards. Cambia solo esos ajustes del material de tu piel, en cualquier cuerpo.
- **Patrones**: cualquier imagen se puede repetir así por todo el cuerpo.

## Capas y grupos

- Las capas se reordenan arrastrándolas y se borran con la papelera de su fila o el clic derecho (también todas las ocultas de
  una vez). Cada una tiene iconos de estado.
- **Cada efecto es su propio grupo**: una fila plegada con su nombre numerado (*Cicatriz 1*, *Resplandor 1*, *Brillo · mojado
  1*, *Piel mojada 1*…, se puede cambiar) y la muestra de su color.
- **Panel del grupo**: enseña cada una de sus capas con su ojo y su deslizador (intensidad del color, profundidad del relieve,
  brillo) y un botón para abrirla sola. En una cicatriz, además, su color, y un trazo del pincel pinta todo el grupo.
- **Agrupar**: arrastra una capa a la fila del grupo o usa el clic derecho (*Meter en un grupo* → un grupo o *Grupo nuevo*). Se
  saca con *Sacar del grupo*; *Desagrupar* las separa todas.
- **Copiar y pegar** (Ctrl+C / Ctrl+V, el clic derecho o el botón de pegar sobre la lista): en otro proyecto, en otro personaje
  o tras leer otro cuerpo, en el mismo sitio si ese cuerpo tiene la misma piel (el mismo mod de cuerpo).

## Guardar y compartir

- **Guardar como mod**: un mod normal de Penumbra con texturas BC7, activado por encima de tus mods, y si quieres un `.pmp` para
  compartir.
- **Abrir un mod guardado** (*Proyecto*): cada mod guarda sus capas, imágenes y lo borrado, así se puede cambiar y volver a
  guardar. *Proyecto nuevo* empieza sin capas (todo se deshace con Ctrl+Z).
- **Guardar como PNG** una capa o un grupo, con el fondo transparente. El relieve pintado sale como un normal map solo con la
  cicatriz, sin el fondo, para usarlo en otro cuerpo o en otro programa.

## Ayuda dentro del juego

- **Visita guiada** paso a paso por toda la ventana, en inglés y español. Se ofrece la primera vez y se vuelve a empezar con el
  birrete, los ajustes o `/bodystudio tour`.
- **Novedades** después de cada actualización, también en *Ajustes › Ayuda › Novedades*.

## Código

[Arquitectura](skinstudio-architecture.md) · auditorías [0.6](skinstudio-audit-0.6.md) y [0.9.8](skinstudio-audit-0.9.8.md) ·
[pruebas con Bibo+, Rue+, YAB+ y TBSE-X](skinstudio-real-mods-0.9.9.md)
