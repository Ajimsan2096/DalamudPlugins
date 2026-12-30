# Skin Studio: estructura del código y plan por fases

Skin Studio pinta imágenes (tatuajes, pecas, maquillaje…) y normal maps (cicatrices, músculos, costuras…) sobre las
texturas de la piel del cuerpo que lleva tu personaje, y guarda el resultado como un mod normal de Penumbra.

## Cómo funciona

1. **Leer el cuerpo** (`Body/BodyLoader.cs`). Penumbra dice qué archivos usa tu personaje ahora
   (`GetGameObjectResourcePaths`). El cuerpo entero sale de los modelos base de torso, manos, piernas y pies (ropa
   interior `e0000` o el cuerpo de `chara/human`), tal como los resuelve tu colección (un mod de cuerpo los reemplaza),
   aunque lleves equipo: el equipo solo trae la piel que deja ver (unos pantalones: cintura y tobillos). La piel del
   equipo solo se usa si no se puede leer ningún modelo base, y la ventana lo avisa, o si es una prenda modificada cuya
   piel es un cuerpo entero (cubre el 95 % del modelo base y tiene al menos sus triángulos, `WornBody`): entonces se
   lee en su lugar. Las piezas del juego que tu personaje no ha cargado no se añaden sobre un mod de cuerpo. En cada modelo se quedan las mallas
   cuyo material usa `skin.shpk`, y de cada material las texturas de color (`g_SamplerDiffuse`), normal
   (`g_SamplerNormal`) y máscara (`g_SamplerMask`, para las capas de brillo). Las piezas que comparten texturas forman
   una **piel** (`SkinGroup`): una capa puesta en una piel se pinta en todas sus piezas.
   - **La cara** (`BodySlot.Face`, su propia piel): el modelo `chara/human/cXXXX/obj/face/fYYYY/model/..._fac.mdl` que
     cargó tu personaje, tal como lo resuelve tu colección (un mod de sculpt lo reemplaza), con sus materiales de piel
     (`fac_a`…; los de la cara no tienen carpeta `v0001`). Se ve en 3D y como textura plana igual que el cuerpo.
   - **Customize+**: `Services/Body/PoseCapture.cs` lee en el hilo del juego el esqueleto de tu personaje
     (`CharacterBase.Skeleton` → cada `PartialSkeleton` → `hkaPose`: huesos, padres, pose de reposo, pose local de la
     animación y pose en el espacio del personaje, que es donde escribe Customize+). `MdlReader` lee los nombres de
     huesos, las tablas de huesos (v5: 64 ranuras y un contador; v6: desplazamiento y tamaño) y los pesos de cada
     vértice (4, o 8 en modelos de ocho pesos). `Core/FacePose.cs` deforma la cara por pesos (linear blend) con todo
     relativo a la cabeza (`j_kao`), para que ni dónde está la cabeza ni la postura la separen del cuerpo; la escala
     de todo el personaje (altura) se quita, la de la cabeza se queda. Primero intenta aislar los cambios hechos sobre
     la animación (pose del personaje frente a la pose local compuesta: lo que escribe Customize+, sin la expresión);
     si no se ven y Customize+ está cargado, usa la pose entera de ese momento (con la expresión); si no, la cara
     tal cual está hecha. Cada hueso se comprueba (`FacePose.Plausible`: como mucho 5 cm, ×2 de escala y 60° de giro): uno
     que no lo cumple se deja como está hecho y el informe lo dice; si fallan la mayoría, no se usa la pose. El ajuste *Cara con Customize+* (`FaceWithCustomizePlus`) y el botón de volver a leer
     vuelven a leer el cuerpo. La piel mojada en la cara usa el material con repetición 20 (como el mod); los patrones
     y las gotas se repiten en 3D. Los labios están en el alfa del normal map de la cara (no en la máscara), así que
     mojar la cara no los toca.
   - **El aspecto del personaje en 3D** (`Core/CharacterLook.cs`, `Body.LookPart`): para trabajar sobre la cara como se
     ve en el juego, la vista 3D dibuja también lo que no es piel. Del modelo de la cara, sus otras mallas (ojos `iris`,
     pestañas y cejas `hair`, dientes, piercings de un sculpt; la sombra `characterocclusion` no) con la misma pose; y el
     pelo, la cola y las orejas cargados (`obj/hair|tail|zear`), con su propia pose. Al leer el cuerpo
     (`PoseCapture.CaptureLook`) se leen los colores que el juego pasa a sus shaders (`Human.CustomizeParameter`: piel,
     labios con su opacidad si hay pintalabios, pelo y mechas, ojos, color de rasgo; `DecalColor` y `Human.Decal`, la
     pintura facial). El color de cada material se calcula como su shader: iris = difusa × color de ojo según el azul de
     la máscara; pelo = color de pelo, o mechas / color de rasgo (en la cara) según el azul del normal, alfa del normal
     como recorte; ropa y piercings = fila de la tabla de colores (`MtrlReader.RowColors`: Dawntrail 32 filas con la
     textura índice, legado 16 filas con el alfa del normal). La piel se tiñe al mostrarla: difusa × color de piel según
     el azul del normal, labios según el alfa del normal en la cara, y la pintura facial sobre las segundas coordenadas
     UV de la cara (`MdlReader` lee `Uvs2`, u × escala + desplazamiento para la pintura invertida). Esas mallas tapan pero
     no se pueden elegir ni pintar (`RenderMesh.Pickable`); los chips *Pelo* y *Colores* las controlan. Labios y pintura
     facial solo van en la piel de la cara (`BodyScan.MainFaceKey`, no en dientes y lengua). La pintura facial sin alfa
     (formatos de un canal) tiene la forma en el rojo (`FacePaintShape`); si el alfa del normal cubre más del 20 % de la
     cara no es una máscara de labios y no se pintan (`LipCoverage`). El informe dice ambas cosas.
     Es una aproximación: sin la iluminación del juego (especular, SSS), y los tintes de la ropa no se aplican.
2. **Capas** (`Core/Layer.cs`). Cada capa es una imagen con su tipo (color, relieve o brillo), opacidad, modo de fusión, tinte,
   intensidad, espejo y colocación. El lienzo tiñe las zonas de la textura que están sobre el cuerpo, y una capa que no
   cae sobre ninguna se marca en naranja con un aviso. Dos colocaciones, con la misma matemática de fondo (`Core/Projection.cs`):
   - **UV** (fase 1): plana sobre la textura (centro, tamaño y giro en espacio de textura).
   - **Sobre el cuerpo** (fase 2): proyectada en 3D como una calcomanía (origen, dirección, arriba, tamaño en metros,
     profundidad y ángulo de envoltura con borde suave), así pasa de una pieza a otra sin cortes. Se coloca con un clic
     en la vista 3D y se arrastra por la piel; `Core/Placement.cs` pasa una capa de plana a proyectada y al revés
     manteniendo el sitio y el tamaño. *Pinta en* (`Layer.Reach`): el cuerpo, la cara o ambos; en *Auto* la piel más
     cercana a su centro (`TextureJob.CentreOnFace`), así una calcomanía grande en el pecho no llega a la barbilla.
     La vista 3D puede mostrar el personaje entero, el cuerpo sin la cabeza o la cabeza sola (`Show3DPart`). Con *Ambos lados* (`Core/Symmetry.cs`) se pinta también su reflejo exacto
     x → −x, con la misma imagen, ajustes y máscara (el borrador y el pincel también funcionan sobre ese reflejo).
   - **El otro lado** (`Core/MirrorMap.cs`): para un punto del cuerpo o de la textura, el mismo punto al otro lado
     (x → −x, devuelto a la piel: el punto más cercano de sus triángulos, con una rejilla 3D y otra de UV; a más de
     4 cm de la piel no hay otro lado). *Al otro lado* / *Copiar al otro lado* (botones bajo *Espejo* y menú del
     clic derecho en la capa) mueven o copian una capa al mismo sitio del otro lado: una calcomanía con
     `Symmetry.Mirrored`; una capa plana con `MirrorMap.MirrorFlat`, que mide alrededor de su centro cómo cambia la
     textura al otro lado (girada, volteada o con otra escala, porque cada lado puede estar en su propia pieza del
     mapa UV) y saca de ahí centro, tamaño, giro y volteo. `MirrorMap.SidesShareTexture` reconoce una piel cuyos dos
     lados usan la misma parte de la textura (las caras del juego: la textura tiene media cara y el modelo la dibuja
     en las dos mitades); el panel del pincel avisa de que ahí todo lo que se pinta sale en los dos lados.
   - **Cara sin el sculpt** (`Body/PlainFace.cs`, ajuste `FaceWithSculpt`, activado por defecto): si un mod cambia el
     modelo de la cara, se puede leer el del juego en su lugar. Solo cambia lo que se ve y sobre lo que se pinta en 3D:
     el reparto de lados (`FaceSplit`) se hace siempre con el modelo del mod, así la vista previa en el juego y lo
     guardado conservan el sculpt. Si la cara del juego no usa los mismos materiales de piel, se dice el motivo y se
     muestra la del mod.
   - **Piezas opcionales de la cara** (`Core/FaceExtras.cs`): un modelo de cara trae todas las marcas, cicatrices y barbas
     de la creación de personaje (atributos `atr_fv_a`…`g`), y un sculpt puede traer sus interruptores (`atrx_…`).
     `MdlReader` lee las piezas de cada malla (`MdlMesh.Pieces`) y se quitan las que el juego no dibuja: manda
     `EnabledAttributeIndexMask` del modelo del personaje (`PoseCapture.CaptureExtras`) y, si ese modelo no tiene el
     atributo, los rasgos faciales de `Customize`. Los demás atributos no se miran: los apagan los sombreros. El informe
     lista las piezas («Face pieces», «optional pieces»).
   - **Cada lado de la cara por separado** (`Body/FaceSplit.cs`, ajuste `SplitFaceSides`, por defecto): al leer el cuerpo,
     si los dos lados de la cara comparten la textura, se hace de ella una piel normal. `Formats/MdlSideSplitter.cs`
     reescribe el modelo: u → u/2 en el lado izquierdo del personaje (+x) y u/2 + ½ en el derecho; un vértice que usan
     los dos lados (la línea del centro) se copia, también los de las formas (*shapes*, las opciones de cara del juego) y
     los de cada LOD; todo lo demás queda byte a byte (u corre igual, así que tangentes y normal maps no cambian). Las
     texturas (color, normal y máscara) pasan a ser el doble de anchas, con la media cara repetida, en rutas propias
     (`chara/bodystudio/face/…`), y los materiales leen esas (`MtrlEditor.WithTextures`, con `g_TileScale` u ×2 para que
     el detalle no se estire). `FaceSplit.Over` pone esos archivos delante de los del personaje y `BodyLoader` los lee
     como cualquier otro: pincel, máscaras, calcomanías, espejo y vista 3D no saben nada de esto.
     - Modelo, materiales y texturas solo sirven juntos: `FaceSplit.Complete` los añade a la vista previa y al mod
       guardado cuando algo pinta la cara, y a nada más (un tatuaje en el cuerpo no toca la cara).
     - Un modelo que no se puede dividir con seguridad se rechaza con un motivo (aviso en la ventana e informe) y la cara
       queda como antes. Tras dividirlo se comprueba triángulo a triángulo contra el original (`Verify`).
     - Una cara con textura propia por lado se deja como está; una ya guardada por Body Studio se reconoce por sus rutas
       y vuelve a guardarse entera.
     - `Body/FaceSides.cs` pasa las capas planas de un reparto al otro (proyectos antiguos, deshacer, cambiar el
       ajuste): lo pintado se repite en las dos mitades y cada imagen colocada pasa a ser dos capas, una por lado.
     - Pruebas: `FaceSplitTests` lee los modelos escritos con Lumina, como segunda opinión.
   - **Un solo lado de la cara** (`Body/FacePaintSkin.cs`), cuando los lados comparten textura: la pintura facial se dibuja con las segundas coordenadas
     UV de la cara, donde cada lado tiene su sitio. `BodyScan.FacePaintSkin` es una piel más (fuera de `Groups`: no se
     dibuja ni se elige en 3D; `BodyScan.Skins` la incluye para planificar, guardar y la lista de pieles) con las
     superficies de la cara en esas coordenadas (con la inversión del juego) y la textura de la pintura facial que se
     lleva (`SkinTexture.Overlay`: las capas de color pintan también el alfa, `BakeOptions.PaintAlpha`). Su ruta de
     juego sale del archivo cargado o del número elegido (`CharacterColors.FacePaintId`), y se lee siempre como la
     resuelve la colección (no la de la vista previa). Una calcomanía con `Layer.OneSide` pinta solo ahí. Solo color;
     el juego la tiñe con el color de pintura facial (blanco para verla tal cual), y la vista 3D la pone sobre la cara.
     Al juego (vista previa y mod guardado) va con el color multiplicado por el alfa (`FacePaintSkin.ForGame`): donde no
     hay pintura, el blanco del lienzo teñía toda la cara.
 de las asas planas (esquinas y bordes, escala anclada, libre o desde el
     centro, y el ajuste del borde que se mueve), sin ImGui y con pruebas.
3. **Horneado** (`Core/Baker.cs`). Cada triángulo se rasteriza en el espacio de la textura. Para cada texel cubierto
   (más un borde de 1,5 texels alrededor de las islas, para que no se vean costuras ni huecos con los mipmaps) se sabe su
   punto en el cuerpo (posición, normal, tangentes) y se mira en cada capa. Cada texel se pinta **una sola vez** (los
   bordes compartidos no se mezclan dos veces). Trabaja en franjas horizontales en paralelo.
   - Color: normal, multiplicar, trama o superponer, con alfa premultiplicado (los bordes transparentes no dejan halo).
   - Normal maps: se convierten al espacio tangente de la piel en ese texel y se combinan con **RNM** (Reoriented Normal
     Mapping), así el relieve propio de la piel se conserva. Solo se tocan rojo y verde; azul y alfa (datos del juego) se
     quedan como estaban, salvo el alfa cuando la piel emite luz (abajo). Una imagen en blanco y negro marcada como mapa de alturas se convierte antes en normal map
     (Sobel, `NormalMath.FromHeight`, una vez por imagen).
     Una capa de color con *Relieve a partir de esta imagen* (`Layer.InkRelief`, `ReliefFrom`: bordes o toda la
     imagen; `ReliefSinks`: hundido, «Profundidad de sombra») se planifica además como capa de relieve virtual
     (`TextureJob.WithInkRelief`: misma id, colocación, máscara y simetría; nunca se guarda): `NormalMath.FromInk`
     hace la altura con la tinta (bordes: opacidad, algo más donde es oscura; toda la imagen: su oscuridad, apenas
     suavizada; sin el color de fondo quitado; negativa si se hunde), la suaviza y deja
     solo las pendientes (el alfa sigue la inclinación), porque una normal plana proyectada sobre un cuerpo curvo lo
     inclinaría.
     Un normal map sobre el cuerpo se pone sobre la piel como una pegatina (`Projection.ToSkinTangent`): la derecha y
     abajo de la imagen se tumban sobre el plano tangente de la piel y su "fuera" es la normal de la piel, no la
     dirección de proyección. Así un píxel plano (el fondo azul de un normal map) se queda plano donde el cuerpo se
     curva; antes inclinaba la piel y dejaba un rectángulo de colores en el normal map y una mancha oscura en el juego.
   - Brillo (máscara): un canal elegido (R, G, B o A) de la textura de máscara se lleva hacia la luminosidad de la
     imagen (o su inversa) según su cobertura; los demás canales no se tocan. Lo que hace cada canal depende del shader:
     la interfaz dice "normalmente" y no promete más.
   - Piel mojada (`Core/WetSkin.cs`, `Layer.Paint = MaskPaint.Wet`): una capa de brillo que lleva rojo (brillo), verde
     (rugosidad) hacia los valores de la piel mojada (rojo 255, verde 38 como *[SB] Wet Skin*; el azul se deja como está) según lo clara que es la imagen y su
     cobertura; el alfa no se toca. Es la misma cuenta que hace el mod *Drenched* de Silentbunny (TBSE 7.0 y Bibo+,
     usado con permiso y crédito), así que sus patrones salen idénticos (comprobado contra las texturas del mod:
     diferencia media de 1/255, la de la compresión BC7). Los patrones (V1–V6, chorretones, uniforme y dos normal maps
     de gotas) están a tamaño completo en `assets/SkinStudio/wet`, hechos con `scripts/make_wet_assets.py` desde los
     kits del autor y, para Bibo+, desde su mod publicado (la cobertura de cada máscara: lo que se alejó cada texel de
     la base, (165, 119, 153) en el cuerpo y la del texel más seco de alrededor en manos, pies e ingle);
     el plugin los descarga la primera vez (`Services/Storage/WetLibrary.cs`) y comprueba su SHA-256
     (`WetSkin.Hashes`). Un mod guardado con ellos nombra al autor en su descripción.
   - Repetidas en 3D (`Layer.Tiled`, `Core/WetSkin.cs: Triplanar`): la imagen se repite por el cuerpo proyectada desde
     los lados, el frente y arriba, mezcladas según hacia dónde mira la piel (manteniendo el contraste donde se
     juntan). Su "abajo" es siempre −Y, así las gotas caen hacia los pies en cualquier cuerpo y mapa UV, sin costuras.
     En los normal maps la pendiente de cada lado se pone a lo largo de la piel, así una imagen plana no inclina el
     cuerpo. La capa sigue plana sobre su piel cubriendo toda la textura (`Layer.Fixed`: no se mueve a mano), así el
     borrador y el pincel trabajan sobre la textura. Los patrones se ofrecen "tal cual" para TBSE (masculino; se
     reconoce por las rutas `_b_d/_b_n/_b_s`) y Bibo+ (femenino, también YAB y Rue+; rutas `bibo_<raza>_base/norm/mask`,
     con las máscaras por pelaje de Hrothgar `bibo_hroth_mask_v01…v05`; vale cualquiera de las texturas de la piel,
     `WetSkin.LayoutOfAny`), y repetidos en 3D para cualquier otro cuerpo (`WetSkin.Choose` elige el archivo de cada capa).
   - Material mojado o aceitoso (`LayerKind.Material`, `Core/SkinFinish.cs`): una capa sin imagen que cambia el
     material (.mtrl) de su piel, no sus texturas. El shader de piel pone por encima un normal de detalle del juego
     ("tile") elegido y escalado por constantes: mojado pone `g_TileIndex` = 63 (gotas de agua), `g_TileScale` (200 en
     el cuerpo) y `g_TileAlpha` 0,5; aceitoso quita `g_TileIndex` y usa `g_TileAlpha` 1. Son los valores de
     *[SB] Wet Skin for Bibo+* de skateboards (con permiso y crédito): aplicados al "Wet" de ese mod dan su "Oily" byte a
     byte. `Formats/MtrlEditor.cs` cambia solo esas constantes y deja todo lo demás del material igual (texturas,
     tabla de color, claves, samplers), así sirve para cualquier mod de cuerpo. *Intensidad* (`Layer.FinishStrength`)
     es cuánto del acabado sustituye al material: 0 no escribe el material (queda como estaba) y entre 0 y 1
     `g_TileAlpha` va del valor propio del material al del acabado. *Detalle* (`Layer.Opacity`) es el `g_TileAlpha`
     del acabado: el detalle es lo que quita a la piel el aspecto pulido, así que 0 es lo que más brilla (antes ese
     era el único deslizador, «Intensidad», y a 0 dejaba la piel más brillante, no como estaba). El lector del cuerpo guarda los
     materiales de cada piel (`SkinGroup.Materials`); `Services/Painting/MaterialJob.cs` aplica la capa de material
     visible más alta de cada piel, y la vista previa y el mod guardado escriben esos `.mtrl`. No se ve en las vistas
     de la ventana, solo en el personaje.
   - Piel mojada: Drenched también sube el azul de la máscara (a 246). El azul es cuánto toma la piel el color de piel
     del personaje, así que oscurece lo mojado; en TBSE (material de tipo Hrothgar) es casi todo lo que hace que la
     piel se vea mojada: solo con rojo y verde apenas cambia. Por todo el cuerpo puede quedar demasiado oscuro, así que
     es una cantidad, `Layer.WetDarken` (0 = el azul como estaba, 1 = el de Drenched); las capas nuevas de los patrones
     de Drenched empiezan en 1 con su brillo (`WetGloss` 1, verde 0), la de "uniforme" en 0, y las capas anteriores
     (sin el ajuste) quedan en 0. *[SB] Wet Skin* moja todo el cuerpo con rojo 254 y verde 38 sin tocar el azul.
     `Layer.WetGloss` (0,5 = la rugosidad de SB, 38; 1 = ninguna) regula el brillo. La vista 3D oscurece un poco la
     piel con el azul alto (`SoftRenderer.Darkening`).
     En TBSE el detalle del material (tile 63, gotas) va enmascarado por el alfa de la máscara, que en TBSE es 0: por
     eso una capa de material apenas se nota ahí.
     Volver a añadir piel mojada a una piel sustituye lo que se añadió antes (apilado, el brillo se acumula).
     Si la máscara de la piel ya viene de un mod de piel mojada (su ruta dice *drench* o *wet*,
     `WetSkin.FromWetMod`), la capa lo avisa: esa piel ya está mojada donde está el patrón de ese mod.
   - **Piel que emite luz** (`Layer.Glow`, `Body/SkinGlow.cs`, `Windows/Studio/MainWindow.Glow.cs`). El shader de piel del
     juego tiene un tipo de piel para esto. Hacen falta dos archivos que se pongan de acuerdo:
     - el **material** pasa a tipo *Emissive* (clave `0x380CAED0` = `0x72E697CD`, `MtrlEditor.WithKey`, que la añade si
       falta: las caras no la llevan) y `g_EmissiveColor` (`0x38A64362`) lleva el color. Se guarda en luz lineal: el color
       elegido al cuadrado por la luminosidad (`Layer.LightOf`).
     - el **alfa del normal map** dice dónde y cuánto. En la piel normal ese alfa es otra cosa (en la cara, dónde va el
       pintalabios; en los Hrothgar, el pelaje; en muchos cuerpos está a 255 sin usarse), así que empieza en 0 y solo se
       enciende lo pintado (`BakeOptions.Dark`). **Un material Emissive con el alfa original encendería la piel entera**:
       por eso quien pinta dice si dejó luz (`LiveBake.Lit`, `TextureJob.Lit`) y solo entonces `MaterialJob` cambia los
       materiales de las pieles que usan ese normal map. Si una capa no deja luz (vacía, o una calcomanía que no toca esa
       piel), el normal map conserva su alfa y el material no se escribe.
     Como el relieve de la tinta, la luz es una capa virtual que se planifica además de la de color (`TextureJob.WithGlow`:
     `Lights`, misma id, colocación, máscara y simetría; nunca se guarda). Su fuerza es la opacidad de la capa por la
     *Cantidad de luz*, y con *Partes claras* también por lo clara que es la imagen; donde se juntan varias gana la más
     fuerte. *Solo la luz* no planifica la capa de color.
     - **Borde suave** (`Core/LightFade`): a 20, una décima parte de la luz ya se ve blanca, y todo el difuminado del pincel
       quedaría blanco con un borde dentado. Cuanto más pasa la luz de 1, antes cae (`Fade`); hasta 1 no cambia. Solo afecta
       a la forma: la cantidad de luz y la opacidad de la capa siguen siendo lineales. Los mipmaps promedian la luz como se
       ve (`TexWriter.Downsample`); si no, las líneas engordan de lejos. Al exportar un diseño no se aplica.
     - **Una luz por piel**: el juego solo tiene un color por material. Manda la capa con luz visible más alta, y la
       interfaz cambia a la vez el color de todas las que iluminan esa piel (`TextureJob.SameLight`).
     - Una piel que ya emite luz (un mod de cuerpo con resplandor, `SkinGlow.Own`) conserva la suya y se le suma lo
       pintado; el color pasa a ser el de la capa, que empieza con el que tenía.
     - No se puede en pieles sin normal map o sin material legible, ni en la piel de un Hrothgar. Eso último se decide por
       el tipo *Hrothgar* **y** la raza de la ruta (c1501, c1601): TBSE usa ese tipo en cuerpos de otras razas sin pelaje.
       Si dos pieles comparten normal map y una no puede, no se enciende ninguna.
     - En la cara se pierde el pintalabios del editor de personaje: la capa lo avisa y la vista 3D deja de pintarlo.
     - La vista 3D suma la luz en lineal (`RenderMaps.Lights`, `SoftRenderer.Lit`); el juego le añade lo suyo (exposición,
       halo), así que la intensidad es aproximada.
     Fuentes: la guía *How to make a Tattoo Glow (Base Game Edition)* enlazada desde *Althea's Mod Compendium*; los nombres
     de las constantes, de Meddle; qué es el alfa en cada tipo de piel, de TexTools; el color lineal, de Penumbra.
   - La malla UV de la vista de textura se oculta (G o «Malla»), se atenúa (clic derecho) o se oculta por partes.
   - **Tamaño de las texturas** (`Cfg.TextureSize`, en *Ajustes → Calidad* y al guardar; `Core/WorkSize.cs`): muchas
     texturas de piel son pequeñas para un tatuaje (la cara suele tener color 1024×2048, normal 512×1024 y máscara
     256×512; muchos normal maps del cuerpo son 2048²), y lo que se pinta en ellas se ve borroso en el juego. Con
     *Nítido* (por defecto) cada textura se pinta al doble de tamaño hasta que su lado mayor llega a 4096 (nunca más
     pequeña); con *Equilibrado* se dobla como mucho una vez; con *Original* se queda como está. La piel de debajo
     se amplía una vez (bilineal, guardada mientras exista la textura) y las capas se pintan al nuevo tamaño. La vista
     previa y el mod guardado usan ese tamaño; el juego acepta texturas de cualquier tamaño. Las capas de pintura nuevas
     se crean a ese tamaño (hasta 4096, `PaintCanvas.MaxSide`), y el deshacer guarda como mucho 640 MB de copias de
     pintura (`UndoStack.MaxPaintedBytes`).
   - Como mucho `Baker.MaxLayers` (64) capas por textura; las que sobran se cuentan y la barra de estado lo avisa.
4. **Pintar en dos pasos y vista previa en vivo** (`Services/Painting/Painter.cs`, `Core/LiveBake.cs`,
   `Services/Preview/LivePreview.cs`). Cada cambio (`MarkDirty`, desde cualquier hilo) se pinta enseguida en un
   **borrador** de hasta 2048 px para la ventana, y solo donde algo cambió. Cuando nada cambia durante 400 ms y no hay
   un botón del ratón pulsado (`Hold`), se hornea **a tamaño completo**, se escriben las texturas que cambiaron sin
   comprimir (`Formats/TexWriter.cs`, con un nombre nuevo cada vez para que el juego no use la vieja), se ponen en tu
   colección como **mod temporal** de Penumbra con un redibujado, y el resultado sustituye al borrador en la ventana
   (`Settle`). Si no cambió ningún archivo, no se redibuja. Un cambio nuevo cancela el horneado completo, nunca el borrador.
   - **Qué cambió** (`Core/TileLog.cs`): cada imagen lleva un registro de qué cuadros de 64×64 se tocaron y cuándo;
     una copia (deshacer, trazo nuevo) sigue el registro de su origen. `Seen` recuerda lo último visto y devuelve los
     cuadros distintos, o null si no se sabe. Regla: quien escribe píxeles en una imagen ya usada llama a `Touch` y
     después a `Commit`; quien lee toma `Seen.Now` **antes** de leer. Quien escriba sin anotarlo no se verá.
   - `LiveBake` da byte a byte lo mismo que `Baker.Bake` (lo comprueba `LiveTests`); si se cancela, lo que faltaba se
     hace en la siguiente pasada. Guardar el mod usa siempre `Baker.Bake` entero.
   - **Nada pesado en el hilo del juego**: los trazos van en orden por `StrokeQueue` (que además tiene lista la copia
     del lienzo para el trazo siguiente), las capas se guardan con `LayerSaver` (solo el último estado), los ajustes se
     escriben juntos 700 ms después (`Plugin.SaveConfig`) y las imágenes se suben a la gráfica en segundo plano
     (`Windows/LazyPicture.cs`; el lienzo, por trozos de 256 px, `Windows/TiledPicture.cs`). Antes de copiar o cambiar
     las capas, `IProjectHost.Settle` espera a lo que se esté pintando.
5. **Vista 3D** (`Core/SoftRenderer.cs`, `Core/OrbitCamera.cs`, `Windows/Studio/MainWindow.Body3D.cs`). El cuerpo se dibuja
   en la CPU, en segundo plano: perspectiva, búfer de profundidad, la textura de color pintada
   y su normal map iluminados por una luz cerca de la cámara. Por cada píxel guarda el punto y la normal del cuerpo, así
   un clic sabe dónde cae sin lanzar rayos. La textura de máscara da un reflejo blanco (`SoftRenderer.Highlight`: el
   rojo es cuánto brilla y el verde cuánta rugosidad), así se ve la piel mojada o aceitada; las capas de material
   no se ven, solo en el personaje. Dibujar son dos pasos: `Look` (qué se ve en cada píxel) y
   `Paint` (su color); con la cámara quieta, `Core/LiveView.cs` solo colorea los píxeles de los cuadros que cambiaron.
   Mientras la cámara se mueve, la resolución se adapta para tardar unos 14 ms por imagen. No toca el
   renderizador del juego: el resultado se sube como una imagen. Donde se unen dos piezas de piel (mano y brazo, dos islas
   de la textura) la luz de ambos lados se iguala y el cambio se desvanece en 3 cm (`Core/SeamShading.cs`; solo la luz de
   la vista, no lo pintado). En los miembros, el pincel y mover lo pintado miden a lo largo
   de la piel (`SurfaceDab.Unrolled`), no desde arriba; y «Envolver» busca el miembro cortando los triángulos de todo el
   cuerpo en anillos (`LimbFit`, `BakeOptions.Body`), no por sus vértices, que están repartidos de forma desigual. La calcomanía seleccionada tiene asas de tamaño en
   las esquinas y un círculo para girarla; el sentido del giro se mide al empezar a arrastrar (girándola un poco y
   viendo hacia dónde va su borde de arriba), así sigue al ratón se mire desde donde se mire.
6. **Guardar** (`Services/Storage/ModExporter.cs`). Hornea a tamaño completo, comprime a BC7 con Penumbra
   (`ConvertTextureData`), escribe `meta.json` y `default_mod.json`, lo carga en Penumbra (`AddMod`, o `ReloadMod` si
   ya era un mod de Skin Studio con ese nombre), lo activa por encima de tus otros mods y, si quieres, crea un `.pmp`.
   Las capas y copias de sus imágenes se guardan dentro del mod (`skinstudio/project.json`) para poder reabrirlo
   (*Proyecto → Abrir un mod guardado*). Guardar otra vez no sube su prioridad.
   - **Un guardado que falla no toca el mod anterior** (`Storage/ModWriter`): los archivos nuevos se preparan en
     `skinstudio/new/`, se mueven a su sitio cuando están todos y solo entonces se borran las texturas que listaba el
     `default_mod.json` anterior y ya no se pintan (solo archivos del juego dentro del mod, `ModFolder.FileFor`). Todo archivo de texto se escribe con
     `AtomicFile` (temporal y mover).
   - **La luz, bien comprimida** (`Formats/Bc7Light`): el compresor cuida el alfa igual que los colores, pero en la piel
     que emite luz el alfa se multiplica por la luminosidad (hasta 20). Un error de 1 a 4 de 255 son motas en los pliegues
     y bultos en los bordes de lo pintado, distintos en cada mipmap. Tras comprimir, en cada mipmap: los bloques sin luz se
     dejan a 0 sin recomprimirlos (el relieve cambia como mucho 4 de 255) y los que tienen luz se vuelven a comprimir
     (modos 4, 5 y 6) si así se acercan más, midiendo la luz como se ve (`LightFade.Seen`). La vista previa no se comprime.
   - **Solo lo pintado**: una calcomanía en 3D se planea en todas las pieles a las que podría llegar;
     `Painter.PaintForSave` descarta las texturas que quedan idénticas, que solo pesarían y taparían otros mods.
   - **Cuánto ocupará** (`Painting/ModWeight`, `Core/TextureWeight`): BC7 con sus mipmaps es un byte por píxel y un
     tercio más. Cuenta las texturas que el borrador cambió, las que `FaceSplit.Complete` añade (a su propio tamaño), el
     modelo y los materiales, para los tres tamaños a la vez (`Painter.Weigh`, en segundo plano al abrir el diálogo o los
     ajustes y cuando cambia la pintura). Una cara (1024×2048, 512×1024 y 256×512) ocupa 3,5, 14 o 32 MiB; con los lados
     separados, el doble. Avisa por encima de 75 MiB, la quinta parte del límite de Mod Curator, como allí. Si Penumbra no
     puede comprimir, ocupa cuatro veces más: al terminar se dice el tamaño real.
   - **Exportar solo el diseño** (`Painting/Design`, `Storage/DesignFiles`, *Proyecto → Exportar solo el diseño*): los
     mismos `TextureJob` sobre una base vacía en vez de la piel, un PNG por textura en una carpeta nueva. El color, sobre
     transparente (`BakeOptions.PaintAlpha` e `Isolated`: donde no hay nada debajo, multiplicar o aclarar no tiene con qué
     mezclarse y queda el color de la capa). El relieve, sobre plano; lo que se inclina poco sale más transparente en vez de
     más plano, así en otro programa no tapa el relieve de la piel, y siempre con el verde abajo, como leen las capas. El
     brillo, un PNG por canal: se hornea sobre negro y sobre blanco, y de la diferencia salen la opacidad y el valor. La luz,
     otro PNG, en su color y tan opaco como fuerte es (para una capa de color con *Emite luz* y *Solo la luz*).
     Puestos otra vez en una capa que llena la textura dan lo mismo (`DesignTests`: 2 de 255 como mucho). No salen los
     materiales (no son imágenes) ni los patrones de Drenched, que solo se pueden compartir dentro de un mod.
   - **El proyecto** (`ProjectWriter`, `ProjectFile`, versión 2) lleva `Body` (`SavedBody`: qué parte del cuerpo es cada
     piel y de qué raza) y, de cada imagen, solo el nombre de su copia (`{id}.png`): nunca una ruta del ordenador. Al
     abrir, solo se leen imágenes de la carpeta del proyecto, diga lo que diga el archivo.
   - **El `.pmp`** (`PmpFile`) lleva solo el mod terminado. Con `Cfg.PmpWithLayers`, también un proyecto con las capas
     visibles que no son guías. La carpeta del mod en Penumbra las conserva todas. Se empaqueta **antes** de `AddMod`:
     Penumbra compacta los archivos de un mod nuevo en cuanto lo añade (`UseFileSystemCompression`, activado de serie) y
     entonces no se pueden leer. Si el `.pmp` falla, el mod se carga igual y el mensaje solo habla del `.pmp`.
   - **Capas sin guardar** (`UnsavedStore`): antes de que otro proyecto las reemplace se copian en `unsaved/` de la
     carpeta de configuración, con el mismo formato (*Proyecto → Recuperar capas sin guardar*). `Cfg.LayersKept` dice si
     ya están guardadas; al arrancar se conservan las últimas `UnsavedStore.Copies`.
7. **Pincel y capas de pintura** (`Core/Brush.cs`, `Windows/Studio/MainWindow.Brush.cs`). Puntas (`BrushTip`):
   redondo, aerógrafo (se acumula según el flujo), lápiz (borde duro), spray (motas) y tiza (grano). En una imagen
   añadida, el borrador oculta y el pincel recupera (máscara, `MaskStroke`). Una **capa de pintura**
   (`Layer.Painted`, *Añadir › Pintar a mano*) es un lienzo en blanco sobre toda la textura de una piel (color y brillo:
   transparente; relieve: mapa de alturas gris opaco, `FromHeight`): el pincel pinta color, levanta o hunde, o pinta
   brillo (`PaintStroke`) y el borrador quita pintura. Cada trazo trabaja sobre una copia nueva de la imagen, así
   deshacer la recupera (`UndoStack.Same` compara la copia); `Services/Storage/PaintStore.cs` la guarda como
   `paint/{id}.tex` y el mod la copia como cualquier imagen. Alt+clic con el pincel toma un color de la capa.
   Con el botón pulsado y el ratón quieto (`HoldStroke`, `Cfg.BrushHold`), `PaintStroke.Hold` y `MaskStroke.Hold` siguen
   pintando en el último punto sin pasar de la fuerza del trazo: el aerógrafo con su flujo, el spray y los sellos con
   variación con impresiones nuevas, y las demás puntas rellenando poco a poco sus bordes tras 250 ms quietas.
   El brillo pintado nuevo pinta piel mojada (`MaskPaint.Wet`, con el brillo y el oscurecido de Drenched): solo el rojo
   apenas se nota en el juego. El pincel más fino es de 0,5 px de pantalla (con zoom, más fino aún) y nunca menos de
   `PaintStroke.MinRadius` (0,75 píxeles del lienzo), así una línea fina no deja huecos.
   **Cicatriz** (menú *Añadir*): tres capas pintadas a la vez (`Layer.LinkId`): relieve levantado, color propio
   (`Layer.PaintValue`, rosa pálido al 45 %) y un brillo leve (mojado al 50 %, sin oscurecer). Un trazo sobre una
   pinta todas las visibles de la misma piel con el mismo id, cada una con su pintura (`PaintedWith`); el relieve se
   pinta siempre redondeado (dureza ≤ 0,3), porque un borde duro levanta un escalón que se ve como un contorno. Una
   copia (`Layer.Clone`) no hereda el enlace.
   **Mover y transformar** (`Windows/Studio/MainWindow.Transform.cs`, `TransformControls`): en la pestaña *Colocación* del
   inspector, para la capa seleccionada, en la textura y en 3D. Botones para mover (plana: `Center`, 8 téxeles; en el
   cuerpo: `Nudge3D` 1 cm), voltear (`Mirror`; de arriba abajo = espejo + 180°), girar 90° y enderezar; y un deslizador
   con − y + (`KnobRow`) por cada valor (`Knob`): rotación, tamaño (el largo), encoger (el grosor frente a las
   proporciones propias) y doblar. Arrastrar un deslizador es un solo deshacer; los botones seguidos también
   (`Ed.Burst`). Mayús da pasos finos.
   **Doblar** (`Core/Bender.cs`, `Layer.Bend`): la línea del medio de la imagen pasa a ser un arco del mismo largo, con su
   centro quieto. `Projection.Map` deshace el arco antes de leer la imagen, así que vale igual para capas planas, en el
   cuerpo y envueltas, en la vista y al guardar; `ToSkinTangent` gira el relieve con él. Se dobla el ancho o el alto
   (`Layer.Tall`; sin elegir, el lado más largo). Al voltear una alta el arco cambia de lado (`FlippedBend`).
   Con una **capa pintada** (`PaintedMovable`) el panel mueve lo pintado sobre el cuerpo (`Core/PaintedTransform.cs`):
   `Start` busca los puntos del cuerpo de lo pintado (`SurfaceFootprint.Points`), su centro y su normal, y aplana la
   piel de alrededor en ese plano (`Flatten` → `PlaneMap`: para cada punto del plano, la posición de la textura);
   `Apply` recorre con `Each` cada píxel que lo pintado cubre antes o después, deshace el desplazamiento, giro, escala y
   volteo en el plano y lee la pintura del principio allí (bilineal; color con alfa premultiplicado, relieve plano donde
   no hay nada). Cada paso se calcula desde las imágenes del principio (`paintedShown` detecta si se pintó o deshizo
   entre medias y empieza de nuevo), y mueve juntas las capas enlazadas (`PaintedTogether`). Se niega, con aviso, si lo
   pintado pasa de 40 cm o da la vuelta a una parte (`Problem.Spread`). Encoger y doblar siguen la dirección en que lo
   pintado es más largo (`Axis`), aunque esté inclinado; al hacerlo mucho más fino cada píxel promedia lo que cubre.
   **Sigilos** (`Core/Sigils.cs`, `MainWindow.Sigils.cs`): 200 diseños de cybersigilism dibujados desde su número
   (no hay archivos de imagen en el plugin). Ocho tipos (`Sigils.Kind`: columna, cruz gótica, alas, brazalete, media
   luna, estrella, flujo, enredadera) con su proporción (`Aspect`) se componen de motivos (curvas que se afinan hasta
   una punta, espinas, hojas, destellos de cuatro puntas, espirales, cadenas, orbes), casi siempre simétricos; un
   generador aleatorio con el número como semilla hace que el mismo número dé siempre el mismo dibujo. Se dibujan
   con supermuestreo 2× en tinta negra (alfa = cobertura) y un 30 % se vacían por dentro (`Hollow`). La ventana enseña
   miniaturas (unas pocas por fotograma, liberadas en `DisposeSigils`); al elegir uno se escribe como PNG en
   `sigils/cybersigil_NNN.png` de la carpeta del plugin y se añade como una capa de imagen normal. Como *cicatriz* la
   capa reemplaza su color por el de cicatriz (`TintMode.Replace`, 60 %) y levanta las líneas en el relieve
   (`InkRelief` 1,2 desde `Detail`).
   **Maquillaje** (`MainWindow.Makeup.cs`, su propia ventana; `Services/Body/MakeupImport.cs`, abrir y preparar en
   segundo plano): los mods de maquillaje cambian la textura entera y opaca de la cara, así que el maquillaje se saca
   comparándola con la misma cara sin él (la del juego sin mods, `GameFace`; la que llevas; o un archivo).
   `Core/MakeupExtract.Colour` da a cada píxel la opacidad mínima con la que el maquillaje sobre la cara limpia vuelve a
   dar la cara maquillada; `MatchTone` iguala antes el tono de piel (mediana por canal) y el umbral se mide sobre la
   media de los vecinos, para no tomar el ruido de la compresión por maquillaje. `Split` lo reparte en ojos, labios y
   resto con los mapas de `Body/FaceMap` (los ojos desde la malla del iris, los labios desde el alfa del normal map) sin
   cambiar el conjunto. `Body/MakeupWork` lo pone en la disposición de la cara que se lleva (repetido si los lados están
   separados) y da las capas: si la cara ya lleva maquillaje, una «cara limpia» opaca va debajo de todas
   (`ProjectEditor.AddBelow`) para que bajar la opacidad lo quite de verdad. Son capas pintadas normales (`Layer.Makeup`
   dice qué parte son); el relieve es una capa de imagen guardada en `makeup/` de la carpeta del plugin, que se limpia
   al arrancar. Una imagen suelta con transparencia puede ser solo maquillaje o una cara recortada: `IsOverlay` mira si
   casi todo lo que pinta es piel. Una diferencia de piel mayor que `MaxApart` avisa de que es de otra disposición (las
   caras de antes de Dawntrail).
   `MakeupChoices` lleva la intensidad de cada parte (la vista previa compone las mismas partes que luego se añaden) y
   `Whole`, que trae la cara del mod entera como una sola capa (`MakeupPart.Face`).
   **Editor de cara** (`MainWindow.FaceEditor.cs`): la pestaña «Editar la cara» de esa ventana. No es otro editor: usa la
   misma vista (`DrawView`), herramientas y capas, limitadas a la cara. Como el estado de la vista y del trazo es único,
   solo una ventana la dibuja en cada fotograma: con `FaceEditing` la principal enseña un aviso en su lugar, y
   `viewDrawn` evita dibujarla dos veces al cambiar. `inFaceEditor` calla las anclas de la visita guiada. Se dibuja en
   `PostDraw`, también con la ventana principal plegada (`PrepareFrame` hace entonces lo de cada fotograma).
   `Formats/ModPack` lee los mods sin instalarlos: Penumbra (`default_mod.json`, o todo en `meta.json` desde
   `FileVersion` 4, y los grupos), TexTools y archivos o carpetas con imágenes sueltas y packs dentro.
   `Formats/PackedFiles` lee 7z y RAR de una pasada (abrir los archivos de uno en uno empieza de cero cada vez) y sube el
   límite de diccionario de SharpCompress, que deja fuera los 7z normales de 64 MB. `Body/MakeupFinder` encuentra en ellos
   las texturas de cara (también con una ruta propia que solo nombra el material) y las pinturas faciales, junta las
   caras de una misma opción y deja al final las fotos (su tamaño no es potencia de dos).
   **Pintar en 3D sin cortes** (`Core/SurfacePaint.cs`): en la vista 3D, el pincel y el borrador sobre una capa
   plana (`SurfacePaints`: ni repetida, ni la pintura facial, ni una cara con los dos lados en la misma textura)
   pintan en el cuerpo, no en el punto de la textura bajo el ratón. Cada pincelada es un `SurfaceDab` (punto, normal,
   derecha y abajo de la pantalla sobre la piel, radio en unidades del cuerpo) y `SurfaceFootprint` (los triángulos
   de la piel en una rejilla 3D) da cada píxel del lienzo cuyo punto del cuerpo cae bajo ella, en cualquier pieza de
   la textura, con su sitio en la pincelada; deja fuera los triángulos que miran al otro lado y los puntos lejos del
   plano de la pincelada, y pinta un borde de 1,5 píxeles alrededor de cada pieza (como el horneado). Las mismas
   puntas (`SurfaceDabs.Dab`: redondo, aerógrafo, tiza, spray y pinceles de imagen con `BrushStamp.Poses`/`At`), el
   mismo espaciado y las mismas puntas afinadas (`PaintStroke.Finish` repite los `SurfaceDab`). El trazo se sigue
   en la pantalla (`SurfaceStrokeAlong`, pasos de un tercio del pincel) y se levanta donde sale de la piel o salta a
   otra parte; el espejo es la pincelada reflejada (`SurfaceDab.Reflected`) en el punto de `MirrorMap.Other`.
   **Grupos** (`Core/LayerGroups.cs`, `Windows/Studio/MainWindow.Groups.cs`): cada efecto es una fila de la lista
   (`LayerGroups.Rows`: el grupo ocupa el sitio de su primera capa), plegada por defecto. Dos cosas distintas: la
   **carpeta** (`Layer.GroupId`), que solo agrupa, y el **enlace** (`LinkId`), que hace que un trazo pinte todas las
   capas (las de una cicatriz). La clave del grupo es la carpeta o, si no hay, el enlace (`KeyOf`); una carpeta es un
   grupo aunque tenga una sola capa. Los efectos preparados (resplandor, brillos, mate, piel mojada) crean su carpeta
   numerada (`NewGroup`, `NextName`); el nombre (`Layer.LinkName`) es igual en todas sus capas (las antiguas lo sacan
   de lo que comparten sus nombres antes de « · »). Una capa entra en un grupo arrastrándola a su fila o desde el clic
   derecho (`Join`: con un `MoveOnto` que la pone junto a las del grupo, en un solo paso de deshacer; no se enlaza para
   pintar) y sale con `Leave`. Elegir la fila selecciona el relieve de una cicatriz (así el pincel pinta todo el grupo)
   o la capa de arriba, y muestra el panel del grupo: nombre, el color de una cicatriz (*Un color* en la capa de color,
   y su `PaintValue` para lo que se pinte después) y cada capa con su ojo, su deslizador principal (opacidad,
   `Strength` del relieve, `FinishStrength` de un material) y un botón para abrirla sola, más el pincel.
   **Copiar y pegar** (Ctrl+C / Ctrl+V): el portapapeles guarda copias congeladas de las capas (`Snapshot`) y vive
   mientras el plugin está cargado, así se pega en otro proyecto o tras leer otro cuerpo; `LayerGroups.Copy` da ids
   nuevos y un enlace nuevo por grupo (la copia de una cicatriz se pinta aparte). Una capa plana vuelve a la piel de
   la que se copió si el cuerpo leído la tiene (mismas rutas de textura: mismo mod de cuerpo) o va a la piel en uso,
   y entonces se avisa: otro mapa UV la deja en otro sitio. **PNG** (`Core/LayerExport.cs`, `Formats/PngWriter.cs`,
   zlib de .NET con el filtro «up»): la imagen de la capa como se pinta, con sus ajustes (color, difuminados, solidez…), el tinte y lo borrado quitado; un relieve hecho desde un
   mapa de alturas (el pintado) se guarda como normal map con lo plano transparente (inclinación menor que
   `ReliefThreshold`, con un píxel de margen), un archivo por capa en un grupo (« - relieve (normal map).png »…).
   **Color encima** (`Core/ColourOverlay.cs`, `Cfg.ColourOnTop`): en las vistas de relieve y brillo, el lienzo dibuja
   encima lo que cambió en la textura de color pintada frente a la original (alfa = diferencia × 4), calculado en
   segundo plano cada vez que cambia la pintura. **Guías** (`Layer.Guide`, `IsGuide`: capas de color planas, no
   repetidas ni patrones): `TextureJob.Plan` las deja fuera (también su relieve de tinta) y el lienzo las dibuja en
   todas las vistas con su opacidad; no salen en la vista 3D.
   **Pinceles de imagen** (`BrushTip.Image`, `Core/BrushStamp.cs`): una imagen (lo que pinta cada píxel, 0–255,
   hasta 1024 px de lado) estampada a lo largo del trazo como en Photoshop o Procreate, con espaciado (fracción del
   tamaño), ángulo, seguir el trazo, volteo, variación de ángulo, tamaño y opacidad, dispersión y cantidad por paso
   (`BrushStamp.Step`); su lado más largo mide el diámetro del pincel. `Dabs.Along` les pasa la dirección del trazo y
   solo estampa cuando el trazo ha cubierto el espaciado. Pintura y máscara comparten la lógica del píxel (`Cover`).
   **Importar** (`Core/BrushImport.cs`, sin Dalamud, con pruebas): imágenes (transparente: el alfa; opaca: lo oscuro
   sobre claro o lo claro sobre oscuro, según el borde), Photoshop `.abr` v1/2 y v6–10 (las puntas muestreadas de
   `8BIMsamp`, en bruto o PackBits; los pinceles calculados no llevan imagen), Procreate `.brushset`/`.brush` (zip:
   `Shape.png` y los ajustes de `Brush.archive`, un NSKeyedArchiver leído por `Formats/BinaryPlist.cs`; las formas
   propias de Procreate no van en el archivo), Clip Studio `.sut` (una base SQLite: cada punta es un tar en un blob
   con su `thumbnail/thumbnail.png`, ~300 px; se sigue por las páginas de desbordamiento sin librería SQLite) y zips
   de todo eso: zip, RAR y 7z (SharpCompress, en memoria; también anidados y sin extensión). Cada archivo importado es un
   **paquete** (`BrushStamp.Pack`); *Importar una carpeta* hace un paquete de cada subcarpeta. Una huella de la imagen
   (`BrushStamp.Hash`) evita importar dos veces la misma punta en el mismo paquete. Lo que se deja fuera vuelve como `BrushProblem` y la ventana lo
   redacta. `Services/Storage/BrushLibrary.cs` guarda lo importado en `brushes/` (ajustes en `index.json`, cada
   imagen en `{id}.tip` comprimida y su miniatura en `{id}.thumb`, `Core/BrushFiles.cs`). Al empezar solo se lee el
   índice: la imagen completa se lee al usar el pincel (`FindLoaded`) y las miniaturas, en segundo plano y solo las que se
   ven (la última pedida, primero). `Cfg.BrushStampId` es la punta en uso. Los paquetes de pinceles
   de terceros **no** van en el repositorio (son obra de sus autores): cada usuario importa los suyos.
   `MainWindow.Brushes.cs`: selector con los paquetes a la izquierda (renombrar, borrar) y sus miniaturas a la derecha
   (las tenues, realzadas solo en la miniatura); marcar varios y borrarlos, borrar un paquete o todo (con doble pulsación), ajustes de la punta y
   una vista previa (un trazo en S pintado con `PaintStroke` tal como está el pincel, para todas las puntas). El
   cursor muestra la imagen de la punta y, si el pincel es tan pequeño que no se ve, una cruz cuyo hueco es el pincel.
   El círculo y la cruz usan `Cfg.BrushCursorColor` (verde neón de serie); la punta y el punto central, el color que se pinta.
   **Difuminar y desenfocar** (`Core/BlendStroke.cs`): trazos sobre capas pintadas que no añaden pintura; con `PaintStroke`
   comparten `ICanvasStroke` y las puntas (`Dabs.Flat`, `SurfaceDabs.Dab`). Cada impresión reúne la pintura de alrededor en una
   rejilla plana centrada en el pincel (`PaintGrid`, color multiplicado por el alfa); en 3D la rejilla está sobre la piel, así
   que cruza las costuras del UV. Desenfocar parte siempre de la capa como estaba al empezar el trazo (no se acumula ni pierde
   por redondeo) y su fuerza es la anchura del gaussiano. Difuminar lleva la rejilla con el pincel y en cada impresión conserva
   una parte (la fuerza) y toma el resto de lo que hay debajo. En una capa de imagen (`Painted` falso) no hacen nada.
   `tools/SkinStudio/SortBrushes.bat` (+ `.ps1`, PowerShell 5.1): arrastrando comprimidos o carpetas, los abre (7-Zip o
   el `tar.exe` de Windows para RAR/7z), se queda con los pinceles y los deja en `Brushes/<paquete>/` (un .abr o .brushset
   suelto es su propio paquete; un zip de Procreate se guarda como .brushset; repetido, salta lo que ya está).
   **Tinte de una capa de color** (`Layer.TintMode`): *Sus colores × tinte* (multiplica, como siempre: sobre tinta
   oscura apenas cambia) o *Un color* (el tinte sustituye el color y solo queda la forma: negro o rojo puros).
   **Solidez** (`Layer.Solidity`, 1–8): la cobertura pasa a 1 − (1 − a)^solidez, así un trazo tenue se vuelve pleno y
   lo transparente sigue transparente.
   **Preparadas** (menú *Añadir*): brillo mojado (Drenched), lustroso (brillo sin oscurecer), satinado (0,5), mate
   (sube el verde, la rugosidad), resplandor (color claro en trama con el aerógrafo que además emite luz; solo el color
   donde el juego no la permite) y cicatriz.
   **Trazos en espejo** (`Cfg.BrushMirror`, botón ↔ o M): cada trazo tiene una segunda línea en el mismo sitio del
   otro lado del cuerpo (`MirrorMap` en una capa plana; el reflejo exacto en una calcomanía, siempre activo en una
   calcomanía en ambos lados). Las dos líneas comparten el trazo (`MaskStroke`/`PaintStroke` con `path` 0 y 1), así
   donde se cruzan un píxel cambia una sola vez; la del espejo se levanta (`Lift`) donde sale de la piel o salta de
   pieza en la textura, para no dibujar una línea a través de ella. Un círculo tenue muestra dónde pinta.
   Mientras el borrador o el pincel están en la mano, el lienzo ya no dibuja encima la imagen entera de la capa
   seleccionada (eso, mientras se pintaba de nuevo, volvía a mostrar todo lo borrado); al moverla se dibuja con su
   máscara aplicada.
8. **Editar y deshacer** (`Services/Editing/ProjectEditor.cs`, `UndoStack.cs`). Toda modificación de la lista de
   capas pasa por `ProjectEditor`, que tiene la lista, la selección y el historial. Una capa se borra con la papelera
   de su fila (al pasar el ratón o seleccionada), su menú del clic derecho, Supr o la papelera de *Capa seleccionada*;
   la papelera de arriba de la lista borra de una vez las capas ocultas (`DeleteAll`, un solo paso de deshacer). Tres formas de editar:
   `Edit(acción)` para un cambio suelto (un botón); `Begin` → `Live` → `End` para un arrastre o un deslizador (un paso
   de deshacer y se guarda al soltar); y `Burst(acción)` para toques rápidos (rueda, flechas), que se juntan en un
   paso y se escriben cuando paran. El editor no conoce Dalamud: avisa a un `IProjectHost` (repintar, guardar, las
   capas se cambiaron por otras) y por eso tiene pruebas. Antes de cada posible cambio se toma una copia de las capas;
   solo se convierte en un paso si cambiaron de verdad, así un clic no gasta pasos ni borra lo que se puede rehacer.
   Un paso que cambia de proyecto lleva también su nombre y su carpeta (`ProjectName`): deshacer «Abrir» vuelve a
   apuntar al mod de antes, para no guardar un proyecto encima de otro.

### El mod propio y los otros cuerpos

**Leer sin el mod propio.** Un mod guardado con el plugin tiene los tatuajes ya pintados: leerlo como piel los pintaría
dos veces. `Storage/OwnMods` busca, entre los mods activos de la colección, los del proyecto abierto (el último
guardado, el que se reemplazaría al guardar con ese nombre y los que comparten alguna capa), y `Body/ModsAside` los
apaga con un ajuste temporal de Penumbra mientras se resuelven las rutas y los vuelve a poner siempre, también si algo
falla o se descarga el plugin. Los tatuajes de *otros* proyectos sí cuentan como piel. Si no se puede apartar (Penumbra
antiguo, o un ajuste temporal de otro plugin, que no se toca) se usa el origen de la lectura anterior; si no lo hay, se
avisa y no se lee, antes que pintar encima. `BodyScan.Fits` dice si la lectura sirve para el proyecto abierto: al
abrir otro se propone releer, y al guardar se relee solo si hace falta.

**Otro cuerpo.** `Body/SkinRemap` lleva cada capa plana a la piel de la misma parte (`SavedBody`; en proyectos antiguos,
por la ruta de su textura) y la marca con `Layer.CheckPlace` (no se guarda), que la lista enseña hasta que la das
por buena o le eliges otra piel. Si esa parte no está, la capa conserva su piel, no se pinta y se avisa: nunca acaba en otra por ser
la primera.

Que dos pieles tengan la misma ruta no dice que estén repartidas igual, ni al revés. Lo dice `Core/UvLayout`: una huella de 64×64
celdas de qué parte de la textura se usa y de qué lado del cuerpo es. Va en `SavedBody` (es demasiado basta para rehacer un
modelo). Si alguna piel leída tiene la misma huella, la capa se queda en su sitio sin avisos; si no, se queda con
`Layer.From`, la huella de donde está colocada, hasta que se trae, se le elige piel o se da por buena. Así vuelve sola a su sitio
si se vuelve al cuerpo de antes.

**Llevar un diseño a otro cuerpo** (`Services/Body/OtherBody`, `Windows/Studio/MainWindow.OtherBody.cs`):

- **Los cuerpos conocidos.** Cada lectura guarda el modelo (`Body/BodyShape`) con `Storage/BodyStore`, en `bodies/`: los
  últimos 16, uno por mod y modelo; una lectura con menos cuerpo a la vista no sustituye a otra más completa. Son obra de otros: no salen
  del ordenador, ni en los mods ni en los proyectos.
- **El punto equivalente.** `Core/SurfaceIndex` busca el punto más cercano que mire más o menos hacia el mismo lado (así un
  dedo o un muslo no se confunde con el de al lado). Entre razas o géneros los dos cuerpos se llevan antes a la forma de c0101 con el
  deformador del juego (`chara/xls/boneDeformer/human.pbd`, `Formats/PbdReader`), invirtiendo la mezcla de huesos de cada vértice
  (`Core/RaceDeform`). Sin ese archivo, solo se comparan cuerpos del mismo modelo.
- **Imagen o repintado.** `Body/BodyMove` busca primero un centro, un tamaño, un giro, un volteo y una curva que dejen la imagen igual
  (error de hasta el 3 % de su tamaño). Si no los hay (cruza una costura, se deforma, cae en dos pieles), pinta en la textura nueva, píxel
  a píxel, lo que había en el punto equivalente, con la máscara, los fundidos y los ajustes ya aplicados. Lo pintado se repinta siempre.
- **El relieve.** Las alturas pintadas siguen siendo alturas, con la fuerza corregida por el cambio de escala. Un normal map se
  gira con los ejes de la textura en cada punto, porque su dirección depende de cómo está puesta la piel. El relieve de la tinta
  (`InkRelief`) de una imagen repintada pasa a ser otra capa.
- Se calcula en segundo plano con copias. Al terminar, una capa que haya cambiado mientras tanto se deja como está; las demás se
  cambian en un solo paso de deshacer (`ProjectEditor.Exchange`).

### Borrar un tatuaje de la piel

- **Qué hace falta.** Un tatuaje que viene en la textura no se distingue de la piel: se borra sacando la piel que había debajo.
  `Body/CleanSkin.cs` (`CleanSkinFinder`) la busca en los mods activados (con todas sus opciones) que cambian la misma ruta de juego; no hay que saber
  qué cuerpo es ni apagar ningún mod. La del juego solo se ofrece si el modelo también es el del juego.
- **Cuál es la buena.** `CleanSkin.Same`: cuántos triángulos del cuerpo tienen el mismo color en las dos. La piel sobre la que se hizo
  el tatuaje es casi igual; por debajo de la mitad se avisa, porque es otra piel u otra distribución. La que se lleva no se ofrece, tampoco
  recomprimida. Si la que se lleva es de un mod guardado con Body Studio, la más parecida es la que tenía debajo, con el tatuaje: `Order` la
  pone la última y lo dice. `CleanSkin.Changes` marca lo que cambiaría cada una.
- **Relieve y brillo.** Solo si los que se llevan son del mismo mod que el color y cambian: los de otro mod no son del tatuaje.
- **Capas.** Hasta tres (color, relieve, brillo) enlazadas, debajo de todo, con `Layer.Restores` y la máscara a cero. Un trazo pinta las
  tres máscaras (`RestoredTogether`). En `Baker` sustituyen todos los canales en vez de mezclarse: el relieve no se suma, y el alfa no es
  opacidad (`Sampler.Channels`), sino un dato de la piel.
- **Lo que no pueden hacer.** No se mueven, no pasan a otro cuerpo (`BodyMove.CanMove`, `SkinRemap`) y no salen en el diseño ni en PNG:
  esa piel es de su autor.
- `Services/Body/SkinEraser.cs` busca en segundo plano, de dos en dos para no llenar la memoria, y copia los archivos elegidos a la carpeta
  del plugin tal como vienen. Pruebas: `CleanSkinTests`.

### Memoria y procesador

Una imagen de 4096² ocupa 64 MB, así que lo que la apunta tiene que soltarla:

- `Seen` guarda la imagen, no solo su versión. Quien la anote por capa o por ruta (`PaintStore`, `MaskStore`, `LivePreview`) borra lo que ya no existe.
- `NormalMath.FromInk` guarda fuerte solo los tres últimos relieves de cada imagen; los demás, mientras alguien pinta con ellos.
- `TextPainter` suelta el dibujo de un texto borrado, y la ventana el cuerpo anterior si la vista 3D no se está viendo (`LetGoOfOldBody`).
- `Parallel.For` siempre con `Work.Quick` o `Work.Calm`: sin límite se quedan con los núcleos del juego. Las imágenes de un proyecto se abren de
  tres en tres (`PictureStore`).
- El historial guarda las pinturas en cuadros de 64×64 (`PackedPicture`): los que no cambian de un paso a otro son los mismos. Los dos pasos
  más cercanos están además enteros, para no esperar al deshacer.
- `Garbage.Tidy` pide a .NET que limpie, en segundo plano, tras unos 384 MB: con mucha RAM deja acumular varios GB de imágenes sueltas.
- Nada de `ArrayPool` para imágenes enteras: cada hilo se queda la suya. `TexWriter` escribe por trozos.
- Con la ventana cerrada un minuto, `Painter.LetGo` suelta lo pintado a tamaño completo.
- Una pintura se escribe entera (64 MB) aunque el trazo sea pequeño, así que `LayerSaver` espera a una pausa de 6 s (45 s como mucho). Al momento
  solo van las máscaras y las capas que aún no tienen archivo. `Flush` lo escribe ya: al cerrar la ventana, al guardar el mod y al salir. Los archivos de la vista previa van
  marcados como temporales: Windows los deja en memoria mientras haya sitio.
- **Medirlo.** `Perf.Time(Job.X)` apunta lo que tarda cada trabajo. `PerfMonitor` lo junta con lo que dice `SystemProbe` (CPU y RAM de Windows,
  uso de la gráfica por los contadores PDH, memoria de vídeo por DXGI) desde que se abre la ventana. Se ve en *Rendimiento* y va, minuto a
  minuto, en el informe. `PerfVerdict` dice qué está al límite.
- Al cerrar el plugin, `Closing.Each` da todos los pasos aunque uno falle. Pruebas: `MemoryTests`.

### Novedades (changelog)

Igual en los tres plugins. `src/<Plugin>/Changelog.json` es la única fuente: una entrada por versión (`Version`,
`Date`, `Changes` con una lista de frases por idioma: `en`, `es`, `de`, `fr`, `ja`; LinguaBridge sin `es`), escritas
para quien usa el plugin. Va dentro del plugin como recurso; `src/Shared/Changelog/Changelog.cs` (con pruebas) elige
qué mostrar y `ChangelogWindow.cs` (compartida, con sus pocos textos en los cinco idiomas) lo muestra. Al arrancar se
compara la versión del plugin con `Configuration.LastChangelogVersion`: si es más nueva, la ventana muestra todas
las versiones intermedias juntas (la más nueva arriba) y se guarda la versión actual, así sale una sola vez. Una
instalación nueva no ve nada (la recibe su bienvenida); quien ya lo usaba antes de que existiera (configuración
guardada sin versión) ve lo posterior a la última versión sin changelog (Body Studio 0.12.1, Mod Curator 0.13.5,
LinguaBridge 1.16.0). `scripts/update_repo.py` copia
los cambios en inglés de la versión publicada al campo `Changelog` de repo.json, que muestra el instalador.
**Al subir de versión** hay que añadir su entrada en los cinco idiomas: las pruebas (`ChangelogTests`, que revisan los tres
plugins) fallan si la versión del `.csproj` no está o le falta un idioma.

### Colores (temas)

Igual en los tres plugins, en `src/Shared/Theme/`. `Contrast` (sin Dalamud, con pruebas en `ThemeTests`) mide el
contraste (WCAG) y da el color más cercano del mismo tono que se lee sobre un fondo. `PluginTheme` lo aplica al estilo
de ImGui de ese momento:

- Las paletas (`Ui`, `UiKit`) son propiedades que pasan por `PluginTheme.On`: **no guardar un color de la paleta en un
  `static readonly`**, se quedaría con el fondo de otro momento. En el estilo oscuro de Dalamud no cambian.
- Un botón de color con el texto normal encima usa `Fill(color, fuerza)`; una etiqueta, `Behind`; una marca sobre un
  color, `MarkOn`.
- Lo que se dibuja sobre un fondo oscuro fijo (la textura, la vista 3D) va dentro de `OverDark()`.
- `Push()` pone el aspecto elegido (`ThemeSettings` en la configuración) alrededor de todas las ventanas del plugin;
  con «Mis colores», cinco colores dan todos los de ImGui. `DrawSettings` es la elección en los ajustes.

### Mantener la lectura al día

La lectura del cuerpo es una foto de ese momento. `Ipc/PenumbraIpc.cs` se suscribe a `Penumbra.ModSettingChanged.V5`
(menos los cambios temporales: 6 `TemporaryMod`, 8 `TemporarySetting`, que son la propia vista previa y los plugins de
sincronización), `Penumbra.Initialized` y `Penumbra.Disposed`; `Ipc/GlamourerIpc.cs` a `StateChangedWithType` de
Glamourer (su etiqueta es `Penumbra.StateChangedWithType`, así la escribe Glamourer.Api) para los tipos que cambian la
piel: modelo, apariencia, parámetros (colores), diseño y reinicio. `Workspace.OutOfDate` guarda el motivo y la barra de
estado muestra «¿Volver a leer?» con el botón de leer otra vez destacado. Si Penumbra se recarga, sus mods temporales
desaparecen: `LivePreview.Forget` olvida la vista previa y el siguiente pintado la vuelve a poner.

### Imágenes más grandes que su sitio en la piel

Un texel de la piel puede cubrir muchos píxeles de la imagen de una capa (unas letras pequeñas dibujadas a 2048). `Core/Footprint`
calcula cuánto cubre (`Projection.Step`: lo que se mueve la imagen de un texel al siguiente) y `Baker` promedia hasta 8×8 puntos
ahí; con uno solo, los bordes salen dentados. El borrador usa menos puntos para seguir al ratón. Si imagen y piel tienen el mismo
detalle se toma un punto, como siempre.

### Texto

Una capa de texto es una capa de imagen con `Layer.Text` (`TextStyle`, un registro inmutable: texto, fuente, forma y efectos). La
imagen es un derivado: `Painting/TextPainter` la dibuja en segundo plano (borrador de hasta 1024 px al momento, final 0,35 s después
del último cambio) y la guarda como PNG en la carpeta `texts`; `Layer.TextKey` es la huella de lo dibujado y `TextSize` el tamaño de la
letra, que mantiene su medida en la piel aunque la imagen crezca. Deshacer guarda el estilo, no la imagen. Guardar el mod espera a los
textos pendientes (`Settle`). Sin la fuente, o sin conexión, queda la última imagen y un aviso.

El motor vive en `Core/Text/`, sin nada del juego ni de GDI:

| Archivo | Qué hace |
|---|---|
| `FontFile` | Lee .ttf, .otf, .ttc y .woff: tablas, nombre, grosor, cursiva y caracteres. |
| `HarfBuzz`, `TextFace` | Llamadas a `libHarfBuzzSharp.dll` (el HarfBuzz de SkiaSharp, sin Skia): formas de cada escritura, contornos y variaciones. |
| `TextOrder` | Orden bidireccional (UAX #9), escrituras y cortes de línea. |
| `TextLayout` | Reparte el texto por fuentes, compone líneas o columnas y da contornos en tamaños de letra. |
| `FontFallbacks` | Qué familia tiene cada carácter (`Assets/FontFallbacks.txt`, generado por `scripts/make_font_fallbacks.py`). |
| `TextWarper`, `TextRaster`, `TextDrawing` | Deformaciones, cobertura y distancias, y los efectos. |
| `TextPresets`, `TextSymbols`, `TextBox` | Estilos hechos, símbolos, y los caracteres de más de 16 bits en los campos de ImGui. |

Las fuentes: `Storage/FontStore` las une (en línea, importadas y de Windows) y `Storage/OnlineFonts` habla con Fontsource
(`api.fontsource.org` para las listas, `cdn.jsdelivr.net` para los archivos, solo https y con tamaños máximos). Solo se envía el nombre
de la fuente. `FontChoice` guarda una fuente por origen e id, nunca una ruta: un proyecto puede venir de cualquiera. La interfaz está en
`MainWindow.Text.cs` (pestaña *Texto*) y `MainWindow.Fonts.cs` (biblioteca, estilos y símbolos); `Painting/TextThumbs` hace las muestras.

Los nombres de las fuentes en línea vienen ya dibujados en `assets/SkinStudio/fonts/samples.bin` (`Storage/FontSamples`), que se descarga
una vez de este repositorio y se comprueba con su SHA-256. Lo genera `scripts/FontSamples` (sus instrucciones están en `Program.cs`): al
rehacerlo hay que cambiar `FontSamples.Hash`. Una fuente más nueva que el archivo se dibuja como antes, desde la propia fuente.
Fontsource solo tiene algunas fuentes en .woff2: `Core/Text/Woff2` lo convierte en una fuente normal.

### Servicios

`Services/Workspace.cs` es solo un coordinador: crea los servicios, los une y los expone. Cada trabajo vive en su
clase, cada una con una sola responsabilidad:

| Servicio | Qué hace |
|---|---|
| `Editing/ProjectEditor` | Capas, selección, ediciones y deshacer (ver arriba). |
| `Storage/PictureStore` | Abre las imágenes de las capas; una sola carga por archivo aunque la pidan varias capas o pasos de deshacer; reduce las enormes. |
| `Storage/MaskStore` | Un archivo `{id}.mask` por capa con borrador o pincel; solo reescribe las que cambiaron. |
| `Storage/ModExporter`, `ModWriter`, `PmpFile` | Guardar como mod sin tocar el anterior hasta el final, y crear el `.pmp`. |
| `Painting/ModWeight` | Lo que ocuparía el mod con cada tamaño de textura. |
| `Painting/Design`, `Storage/DesignFiles` | El diseño sin la piel, en PNG transparentes. |
| `Storage/ProjectWriter`, `ProjectFile`, `ImageLoader` | Escribir y reabrir proyectos, decodificar imágenes. |
| `Storage/UnsavedStore` | Copias de las capas sin guardar que otro proyecto reemplazó. |
| `Storage/OwnMods`, `Body/ModsAside` | Encontrar los mods del proyecto abierto y apartarlos mientras se lee el cuerpo. |
| `Storage/BodyStore`, `Body/OtherBody` | Los modelos de los cuerpos ya leídos, y llevar al cuerpo actual las capas hechas en otro. |
| `Storage/ModFolder` | Nombres de mod: carpeta de un nombre, nombres libres y los de por defecto. |
| `Painting/Painter`, `TextureJob` | Borrador inmediato y horneado completo en segundo plano, imágenes para la ventana, capas fuera del cuerpo y capas que sobran. |
| `Painting/TextPainter`, `TextThumbs` | Las imágenes de las capas de texto y las muestras de la biblioteca (ver *Texto*). |
| `Storage/FontStore`, `OnlineFonts` | Las fuentes en línea, importadas y del ordenador. |
| `Painting/StrokeQueue`, `Storage/LayerSaver` | Trazos en orden y guardado de capas, fuera del hilo del juego. |
| `Preview/LivePreview` | Escribe las texturas pequeñas y las pone en tu personaje como mod temporal. |
| `Storage/WetLibrary` | Descarga los patrones de piel mojada la primera vez, a tamaño completo, y comprueba su hash. |
| `Storage/BrushLibrary` | Los pinceles de imagen importados por el usuario: ajustes, imágenes y miniaturas. |
| `Body/BodyReader`, `GameFiles` | Lee el cuerpo de tu personaje (lista en el hilo del juego, carga en segundo plano). `Body/SkinRemap` deja cada capa plana en la piel correcta tras releer o abrir un proyecto. |

La ventana principal es una clase parcial repartida por responsabilidad en `Windows/Studio/` (`MainWindow.cs` estado
y atajos, `Toolbar`, `Dialogs`, `Project`, `Layers`, `Adjust`, `Brush`, `Brushes`, `Canvas`, `Body3D`, `Transform`, `Groups`, `Mirror`, `OtherBody`, `Face`, `Material`, `Wet`,
`Sigils`, `Makeup`, `FaceEditor`, `AddMenu`, `ViewBar`, `Inspector`, `Placement`, `Panels`, `Text`, `Fonts`).

**Reparto de la ventana**: cabecera (proyecto entero, `DrawHeader`), izquierda (pieles, *Añadir* y capas, `DrawLeft`), centro
(barra de la vista y lienzo, `DrawViewBar`), derecha (la capa o el grupo seleccionado, en pestañas, `DrawInspector`) y línea de
estado (`DrawStatusBar`; cada vista deja su ayuda del ratón en `viewHelp`). La herramienta y la pestaña *Pincel* van juntas
(`SetTool`). Las ventanas pequeñas (guardar, ajustes, sigilos…) son un `Panel`: se abren con `Open`, las dibuja `DrawPanels`
y Esc las cierra. Piezas comunes en `Windows/Ui.Controls.cs`: `MenuButton`, `Menu`, `MenuRow`, `Tabs`, `Fold`, `Flow`. En los
paneles la etiqueta va a la izquierda y el control a la derecha (`Field`).

**Teclado**: Dalamud solo da las teclas a ImGui cuando un campo de texto las pide (`WantTextInput`) y suelta las demás en cada
fotograma. `Ui.TakeKeyboard` las pide mientras la ventana está en uso y el ratón encima; sin eso no llega ningún atajo, y M
abriría el mapa. Toda ventana o menú con atajos debe llamarlo. El tamaño del pincel se lee por el carácter escrito, porque
`[ ]` cambia de tecla según el teclado.

La lista de
capas se agrupa por piel (`LayerSections`: la piel en uso primero, las calcomanías 3D aparte; cada grupo se pliega). Las partes leen las
capas de `Ed.Layers` y las cambian solo con `Ed.*`; la geometría que se puede probar vive en `Core/`.

```
src/SkinStudio/
├─ Plugin/Plugin.cs           Servicios de Dalamud, comandos (/skinstudio, /skin), ventana
├─ Config/Configuration.cs    Ajustes y capas del proyecto actual
├─ Localization/              Text.cs: T(inglés, español); de/fr/ja.json: alemán, francés y japonés por texto inglés
├─ Ipc/PenumbraIpc.cs         Lo que se usa de Penumbra (recursos, resolver rutas, mod temporal, guardar)
├─ Formats/                   Archivos del juego, sin Lumina: MdlReader, MtrlReader, TexWriter, Bc7Light. El lector de .tex
│                             (BC1–BC7) está en src/Shared/Textures, compartido con Mod Curator
├─ Core/                      Independiente del juego (con pruebas): Layer, Projection, Baker, NormalMath, Sampler,
│                             Symmetry, UvBox, Placement, SoftRenderer, OrbitCamera, Wireframe, FacePose. Core/Text: el motor de texto
├─ Body/                      SkinModel (piel, pieza, textura), IGameFiles, BodyLoader, SkinGlow, SkinRemap, SavedBody, BodyShape, BodyMove, SavedMod
├─ Services/
│  ├─ Workspace.cs            Coordinador: crea y une los servicios
│  ├─ Editing/                ProjectEditor, UndoStack
│  ├─ Painting/               Painter, StrokeQueue, TextureJob, ModWeight, Design
│  ├─ Preview/                LivePreview
│  ├─ Storage/                PictureStore, MaskStore, PaintStore, LayerSaver, ImageLoader, ModExporter, ModWriter, PmpFile,
│  │                          DesignFiles, ModFolder, OwnMods, ProjectFile, ProjectWriter, UnsavedStore, BodyStore
│  └─ Body/                   BodyReader, GameFiles, ModsAside, PoseCapture, OtherBody
├─ Tutorial/                  Visita guiada (pasos y burbuja)
└─ Windows/                   Ui (colores y piezas comunes, como Mod Curator y LinguaBridge)
   └─ Studio/                 MainWindow en partes: estado y atajos, barra, diálogos, proyecto, capas, ajustes,
                              pincel, lienzo, 3D
src/Shared/Textures/          TexReader y RgbaImage, enlazados por Mod Curator y Skin Studio
tests/SkinStudio.Tests/       Pruebas de consola con archivos construidos a mano (modelo, material, textura) y mallas
scripts/check_plugin_text.py  Revisa los textos de Mod Curator y Skin Studio (marcadores y tablas de/fr/ja); en CI
```

## Plan por fases

- **Fase 1 (hecha)**: lienzo 2D con la textura de la piel y su mapa UV (por pieza y con colores), capas de imagen y de
  normal map colocadas en UV con el ratón, vista previa en vivo en tu personaje, guardar como mod y `.pmp`, deshacer.
- **Fase 2 (hecha)**: vista 3D del cuerpo (renderizador por software), capas sobre el cuerpo colocadas con un clic y
  arrastradas por la piel, tamaño con Ctrl+rueda y giro con Alt+rueda, profundidad y ángulo de envoltura, vistas de
  delante/detrás/lados, pasar capas entre plana y sobre el cuerpo.
- **Fase 3 (hecha)**: pincel y borrador, ajustes de color, abrir un proyecto guardado en un mod (menú *Proyecto*),
  visita guiada en español, asas de tamaño y giro en 3D, escala desde una esquina fija (Mayús libre, Ctrl desde el
  centro) y asas de borde, simetría, relieve desde un mapa de alturas, capas de brillo (máscara), aviso de capas que
  sobran, alemán, francés y japonés, opción de reducir el movimiento.

## A comprobar en el juego

Lo que las pruebas no pueden ver, porque depende de archivos reales:

- Que los cuerpos modificados (Bibo+, Gen3, TBSE, YAB…) se detectan bien llevando su ropa interior o sin equipo.
- Que el cuerpo en 3D no sale en espejo respecto al juego: un texto puesto en la vista 3D debe leerse bien en el
  juego (el visor supone, como los modelos, y hacia arriba, y la cara hacia +z).
- La convención del verde de los normal maps del juego (`GameNormalGreenDown`, ajustable en *Ajustes*): solo afecta a
  capas proyectadas en 3D; en UV la imagen y la textura se giran juntas.
- Que al releer con tu mod guardado activo se lee la piel de debajo y el mod queda como estaba en Penumbra (el ajuste
  temporal se quita), también con un plugin de sincronización activo.
- La piel que emite luz: que se enciende solo lo pintado y a oscuras se ve; que el color sale como el elegido (la luz se
  guarda en lineal); cuánto se nota la luminosidad por encima de 1; que en TBSE (material de tipo Hrothgar, que pasa a
  Emissive) la piel no cambia de aspecto donde no hay luz; y que en la cara, donde solo se pierde el pintalabios.
- Llevar un diseño a otro cuerpo: que el juego da `human.pbd` y los cuerpos femenino y masculino quedan bien superpuestos;
  y entre Bibo+, Gen3, TBSE y el del juego, cómo quedan las costuras, los dedos, el pecho y las ingles.
- Que el alfa del normal map a 0 no cambia cómo se moja la piel con la lluvia o en el agua (Penumbra lo llama máscara de
  mojado).
- Que el peso que se anuncia antes de guardar se parece al que se dice después, y que *Equilibrado* se ve bien en una cara.
- La cara con Customize+: que la pose del personaje (`ModelPose`) trae los cambios de Customize+ y la local
  (`LocalPose`) no, para quitar la expresión; si no, se usa la pose entera y el estado lo dice.
- *Borrar de mi piel*: que con Bibo+, Gen3 y TBSE la lista encuentra la piel sin tatuaje, cuánto tarda con muchos mods, y que los
  bordes no se notan.
- Si el color de piel del personaje tiñe la tinta: eso depende de los canales de la textura de máscara de la piel, que
  esta fase no toca.
