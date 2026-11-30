# Visor 2D en Godot

Visor de la simulación de [`../sim`](../sim). El visor no tiene lógica propia: dibuja lo que calcula
`UtopiaSim.Core`, así que con la misma configuración y semilla ves exactamente la misma corrida que
produce la consola (`UtopiaSim.Headless`).

## Abrirlo

La forma más simple es con doble clic:

- **`abrir_visor.bat`**: compila y abre el visor directamente.
- **`abrir_juego.bat`**: compila y abre el prototipo del juego (ver [Juego](#juego-prototipo)).
- **`abrir_juego3d.bat`**: compila y abre el prototipo del juego en 3D (ver [Juego en 3D](#juego-en-3d-prototipo)).
- **`abrir_editor.bat`**: abre el editor de Godot en este proyecto. En el editor no se ve nada porque la pantalla se arma por código; presiona **F5** (o ▶) para ejecutarlo.

Ambos buscan Godot en `Documentos\Godot_v4.6.3-stable_mono_win64\...`. Si lo mueves, define la variable de entorno `GODOT` con la ruta al `.exe`.

Desde el administrador de proyectos de Godot: *Importar* → `godot/project.godot` → *Editar* → **F5**.

### Depurar desde VS Code (F5)

Abre la carpeta del repo en VS Code y presiona **F5**: compila y abre Godot (el juego en 3D o el visor, según lo que esté elegido en la lista) con el depurador de C# conectado. Los breakpoints funcionan en `godot/src` y en la simulación (`sim/UtopiaSim.Core`). Requiere la extensión **C#** (`ms-dotnettools.csharp`); VS Code la sugiere al abrir el repo.

En la vista *Ejecutar y depurar* (Ctrl+Shift+D) hay cuatro opciones; F5 abre la que esté elegida (VS Code recuerda la última):

| Opción | Qué hace |
|---|---|
| **Juego 3D** | Abre el [juego en 3D](#juego-en-3d-prototipo) (`Juego3D.tscn`, con `juego.json`). |
| **Visor Godot (debug)** | Abre el visor como siempre. |
| **Visor Godot: elegir configuración y semilla (debug)** | Pregunta la configuración (por defecto `ecosistema.json`) y la semilla antes de abrir. |
| **Consola: simulación (debug)** | Corre la simulación sin gráficos, 5 días de `ecosistema.json`, y guarda los resultados en `sim/runs/debug`. |

Las configuraciones están en `.vscode/launch.json`. Si Godot está en otra carpeta, cambia `"program"` en las tres opciones que abren Godot. Ctrl+Shift+B solo compila.

Las configuraciones se leen de `sim/configs/*.json` y de `sim/configs/guardadas/*.json` (las que se guardan desde **Ajustes**). Si editas un JSON, basta con apretar **Reiniciar**: no hay que recompilar.

### Si Godot se ve todo gris

En algunos PCs las ventanas que usan OpenGL se ven grises: Godot dibuja, pero la imagen no llega a la pantalla. Por eso el proyecto usa **Forward+ con Vulkan**, no "Compatibility".

El administrador de proyectos de Godot 4.6 usa OpenGL, así que puede verse gris. En ese caso ábrelo con Vulkan:

```
Godot_v4.6.3-stable_mono_win64.exe --rendering-method forward_plus --rendering-driver vulkan
```

O usa los `.bat` de arriba, que no pasan por el administrador.

## Pantalla

- **Mundo** (izquierda): terreno visto desde arriba. El agua es azul y el relieve está sombreado, con colores apagados a propósito para que resalten los seres.
  - Plantas: círculos. El tamaño indica cuánto han crecido.
  - Animales: flechas que apuntan hacia donde miran. El relleno es el color de su gen y el borde el de su especie. Más gordo = más lleno. Con codominancia (genética diploide), dos manchas del color de su otro alelo en el lomo.
  - El mundo es un toro: alrededor del mapa se dibujan copias atenuadas de lo que hay al otro lado.
  - Con dispersión de semillas, las plantas muestran sus frutos (punto rojo-anaranjado) y abrojos (punto pajizo), más grandes mientras más tengan.
  - Con madrigueras: círculos con borde de tierra clara. Vacías son negras y se van llenando con el color de su especie según el cupo reclamado (los que están dentro y los que van corriendo hacia ella). Si son de un solo color (`maxColorDistance`), se pintan con el color que dejan entrar (el que les fijó el primero que entró), visible desde el primero; vacías vuelven a ser hoyos negros (entra cualquiera). En el panel de genes, la opción **madrigueras (rueda)** (después de los genes) muestra cada una con color como un círculo blanco con los colores que deja entrar (radio `maxColorDistance`), con su color en el centro (más grande mientras más ocupada) y, en amarillo, la del ser seleccionado; abajo, cuántas tienen color y cuántas están abiertas. Con `colorLockDays`, el color dura esos días aunque se vacíe entretanto (y se acaba aunque siga ocupada); en el mapa, una madriguera con color se pinta de ese color aunque esté vacía.
  - Con derrumbes (`collapse`): una ruina es una mancha de tierra sin borde donde hubo una madriguera (mientras se ve, no se puede cavar cerca); la tierra revuelta oscurece la casilla, más mientras más plantas extra quepan.
  - Con malla de suelo (`world.fertility`): las casillas fértiles se ven más verdes y oscuras, las estériles pálidas como roca y las cultivables como siempre. Bajo el estado, una leyenda con cuántas plantas da cada suelo. La tecla S lo oculta o lo muestra. La ficha de una planta dice el suelo de su casilla y cuántas caben ahora (con la estación, las madrigueras y la tierra revuelta).
  - Un animal escondido (en una madriguera o en una planta) se dibuja semitransparente.
  - De noche todo se oscurece un poco (tecla N para quitarlo).
- **Panel** (derecha):
  - Configuración, semilla y **Reiniciar**. Reiniciar vuelve a leer el archivo; si cambiaste valores en **Ajustes**, parte con ellos.
  - **Ajustes (E)**: abre el panel de ajustes (ver abajo). Si la simulación corre con valores distintos a los del archivo elegido, un aviso amarillo lo dice.
  - Velocidad: 1× equivale a 30 ticks/s, como el original. **Máx** simula todo lo que puede sin trabar la ventana.
  - Debajo, el día y la hora y, con estaciones, cuál es y qué día de ella (por ejemplo "otoño 3/12").
  - **Gráfico** (se elige arriba, o con la tecla C):
    - *Población*: cada especie desde el inicio, en escala log (para ver 3.000 plantas y 5 carnívoros juntos) o lineal. Marca el día en que se extinguió cada especie.
    - *Comida a la vista*: para cada especie que come, cuántas presas ve cada individuo, cuántas tienen el tamaño justo y cuántas son comestibles. Si "tamaño justo" es alto pero "comestibles" es bajo, el problema es el color.
    - *Nacimientos y muertes*: por día y por causa (hambre, sed, comidos, sin espacio, como brote, ahogadas, marchitas por la estación). Solo aparecen las causas que ocurrieron.
    - *Etapa preferida por especie* (con gen de etapa): 0 = prefiere presas tempranas, 1 = tardías. La línea gris marca desde qué etapa un herbívoro alcanza a las plantas que ya soltaron semilla: si la curva de herbívoros la cruza, se están comiendo a las adultas.
    - *Madrigueras en el mapa* (si la especie cava): cuántas hay; suben cuando cavan y bajan cuando se derrumban (abandonadas o por el tiempo). Con ruinas, también cuántas ruinas impiden cavar cerca.
    - *Presas en su refugio (%)* (con refugio, madrigueras o cobertura): qué parte de cada especie está a salvo (en su zona de refugio o en una madriguera). Con madrigueras, además, qué parte está dentro de una y qué parte del cupo está reclamada; con cobertura, qué parte está escondida en una planta (ahí solo se la ve de cerca, pero se la puede cazar).
    - *Dieta por especie* (con gen de dieta): 0 = folívoro, 1 = frugívoro.
    - *Gen dispersion: planta* (y cualquier gen de 3 o más esquinas): el peso promedio de cada esquina en el tiempo.
    - *Plantas por suelo* y *Suelo ocupado (%)* (con malla de suelo): cuántas plantas hay en las casillas fértiles, cultivables y estériles, y qué parte de su lugar para plantas está ocupada. En las estériles solo hay plantas donde la tierra revuelta abrió lugar.
    - *Plantas por modo (%): planta* (con dispersión): qué parte de las plantas está sin especialización (con zona básica, suelta semilla básica) y qué parte se especializó en fruto, viento o abrojo. Son las mismas zonas que marca el panel de genes.
    - *Semillas por modo: planta* (con dispersión): cuántas semillas por día cayeron de la madre, volaron con el viento, salieron de un estómago o cayeron de un abrojo, y cuántas se destruyeron en estómagos. También cuántos frutos se perdieron porque se comieron la planta entera.
    - *Tono de color por especie*: el tono promedio en el tiempo. Ahí se ve la carrera circular: las plantas escapan por la rueda y los herbívoros las persiguen.
    - *Distancia de color a la comida*: qué tan lejos en la rueda está, en promedio, la comida que ve cada especie.
    - *Variación de color: expresada y oculta* (con genética diploide): qué tan lejos del color promedio de la especie están lo que se expresa y los alelos ocultos. Si "oculta" crece más que "expresada", la especie está guardando colores que la selección no ve.
  - **Genes**: la forma de cada gen con un símbolo por ser (X planta, □ herbívoro, ○ carnívoro):
    - Rueda: la rueda de color del original.
    - Polígono: sus esquinas, con nombre si el gen tiene `vertexNames` (por ejemplo fruto, viento, abrojo).
    - Gen de dispersión: marca dónde las plantas no se especializan y dónde sí, y en qué.
      - Cada esquina se tiñe con el color de su modo (fruto anaranjado, viento celeste, abrojo pajizo) hasta las líneas que separan las especializaciones (donde dos esquinas pesan igual).
      - Al centro, más oscura, la zona sin especialización. Con zona básica (`specializeAt`) es la zona real donde la planta suelta semillas básicas (un triángulo con 0,5). Sin ella, cada semilla sortea su modo con los pesos, y la zona es un círculo donde ningún modo pasa del 50%.
      - Arriba, qué parte de las plantas está sin especialización y cuál en cada especialización.
    - Línea: un histograma por especie con su media.
    - Con genética diploide, los alelos ocultos aparecen como puntos tenues (en la línea, como un contorno). Del ser seleccionado, una línea punteada une lo que expresa con su alelo oculto.
- **Ficha** (abajo a la izquierda, al hacer clic en un ser): qué está haciendo, padres, genes y la urgencia de cada necesidad. La necesidad que atiende va enmarcada. En el mundo se dibuja la línea hacia su objetivo y su rango de visión.
  - Con brotes frágiles, un brote muestra su riesgo de morir por día.
  - Con saciedad, un animal que acaba de comer muestra cuántas horas le quedan sin cazar.
  - Con refugio, madrigueras, cobertura y territorio: si está en su refugio, si huye hacia él, hacia su madriguera o hacia una planta, si está escondido, si está cavando una madriguera (y cuánto lleva; también la de emergencia, al huir), si está en veda para su cazador (con `oldPrey`: joven, solo se lo caza con la ventana normal), cuánto nació corrido su color hacia lo que comió su madre (con `epigenetics`), si tiene demasiados rivales cerca para criar o si espera tras una caza fallida.
  - Con genética diploide, cada gen muestra también su alelo oculto ("oculto: …"), el de sus manchas con codominancia ("manchas: …") o los dos que se promedian con dominancia incompleta ("promedio de … y …").
  - Con dispersión, una planta muestra cómo llegó (de su madre, con el viento, en un estómago o en un abrojo) y cuántos frutos y abrojos tiene (con zona básica, también si suelta semilla básica o en qué modo se especializó y con cuánta intensidad; con `specializedDefense`, su especialización y cuánto se angosta la ventana para comerla entera); un animal, su dieta y cuántas semillas y abrojos lleva.

## Ajustes

El botón **Ajustes** (o la tecla E) abre, al lado del panel derecho, todos los valores de la configuración elegida, para cambiarlos sin editar el JSON. Las configuraciones de `sim/configs` son las preselecciones: se elige una arriba y los ajustes parten de ella.

- Secciones plegables: especies (cada una con sus bloques: planta, dispersión, madrigueras...), estaciones, mundo, depredación, necesidades, movimiento y genes. Cada campo lleva su nombre del JSON; al pasar el mouse se ve su ruta (por ejemplo `species[planta].plant.dispersal.fruit.calories`) y qué hace (los comentarios `///` de `SimConfig.cs`).
- Arriba, **Buscar** filtra por nombre de campo o de sección (por ejemplo `fruit`, `invierno` o `maxPlants`).
- Números con punto o coma decimal; un valor que no se entiende queda en rojo y no se aplica.
- Una casilla antes de un campo o un bloque lo activa o lo deja en `null` (apagado). Un bloque que se activa parte con los valores de la configuración elegida si los tenía, o con los de por defecto.
- Estaciones y genes se pueden agregar (**+ agregar**) y quitar (✕); las especies no.
- Lo que cambia respecto a la configuración elegida queda en amarillo; ↺ lo vuelve a su valor. **ver cambios** los lista todos.
- Si algún valor no sirve (los mismos chequeos que al leer un JSON), el problema aparece en rojo y no se puede aplicar ni guardar.
- **Aplicar y reiniciar** parte una simulación nueva con estos valores, sin guardarlos. **Descartar cambios** vuelve a los del archivo.
- **Guardar** escribe `sim/configs/guardadas/<nombre>.json` como una capa: `"extends"` de la configuración elegida y solo lo que cambió, con la lista de cambios (y la nota, si escribes una) en comentarios al comienzo. Queda en la lista de configuraciones y la consola la puede correr (`--config configs/guardadas/<nombre>.json`).
  - Guardar sobre la misma guardada la reemplaza (sigue extendiendo lo que extendía); sobre otra que ya existe, pide confirmar.
  - Si los cambios no se pueden escribir como capa (por ejemplo, se quitó una estación), guarda la configuración completa.
- **Borrar** (solo en las guardadas) pide confirmar y no borra una que otra guardada extiende. Los ajustes siguen como estaban, ahora comparados con la configuración de la que partía.

## Controles

| Tecla / ratón | Acción |
|---|---|
| Arrastrar | Mover la cámara |
| Rueda | Zoom |
| Clic | Ver la ficha de un ser |
| F | Seguir al ser seleccionado |
| Esc | Soltar la selección |
| Espacio | Pausa / continuar |
| Flechas arriba / abajo | Más / menos velocidad |
| R | Encuadrar el mapa completo |
| N | Activar / quitar la noche |
| S | Mostrar / ocultar la malla de suelo |
| C | Mostrar el siguiente gráfico |
| G | Mostrar el siguiente gen |
| E | Abrir / cerrar los ajustes |

## Línea de comandos

Para abrir directo en un estado o guardar capturas sin tocar nada (las opciones van después de `--`):

```bash
Godot_v4.6.3-stable_mono_win64_console.exe --path godot -- \
  --config etapa.json --seed 9 --advance-days 3 --select herbivoro --zoom 0.5 --gene etapa \
  --screenshot captura.png
```

| Opción | Qué hace |
|---|---|
| `--config <archivo>` | Configuración (nombre en `sim/configs` o ruta; sirve el `config.json` de una variante de `--compare`) |
| `--seed <n>` | Semilla |
| `--advance-days <d>` | Simula d días antes de mostrar |
| `--select <especie>` | Selecciona al primer ser de esa especie |
| `--zoom <z>` | Zoom inicial (y sigue al seleccionado) |
| `--gene <nombre>` | Gen que se muestra en el panel (`madrigueras`: la vista de madrigueras de un solo color) |
| `--speed <0-5>` | Pausa, 1×, 10×, 30×, 100×, Máx |
| `--chart <n>` | Gráfico inicial (0 = población, en el orden del selector) |
| `--settings` | Abre los ajustes |
| `--settings-filter <texto>` | Abre los ajustes con ese texto en Buscar |
| `--set <campo>=<valor>` | Cambia un campo en los ajustes, por su ruta (por ejemplo `world.maxPlantsPerTile=3` o `species[planta].plant.seedAtSize=1.2`); se puede repetir. Abre los ajustes |
| `--save-as <nombre>` | Guarda los ajustes en `sim/configs/guardadas/<nombre>.json` |
| `--screenshot <ruta.png>` | Guarda una captura a los ~1,5 s y cierra |
| `--crash-after <s>` | Hace caer a Godot a propósito a los s segundos (`OS.Crash`), para probar el rastro de cierres. Sirve también en los juegos |

### Rastro de cierres

Godot se puede caer adentro del motor sin dejar nada en su registro. Por eso el visor y los juegos van anotando lo último que pasó (`CrashTrail`, un autoload): la escena, las opciones y la tarjeta de video al empezar; las teclas y los clics; cuándo la ventana gana o pierde el foco, se minimiza o cambia de tamaño; los cuadros de más de 0,5 s; las simulaciones que empiezan; y cada 10 s un pulso con los cuadros por segundo, la memoria, los handles y los hilos, y el estado de la escena (día, seres y velocidad en el visor; día, seres, dónde está el jugador y qué lleva en el juego). Cada línea llega al archivo apenas se escribe, así que queda aunque el proceso muera.

Al cerrar bien, el rastro se borra. Si una sesión se cae, al abrir la siguiente se arma un reporte en `%APPDATA%\Godot\app_userdata\UtopiaColor Visor\rastro\cierres\cierre-<fecha>.txt` y se avisa arriba de la pantalla durante 15 s. Se guardan los últimos 20 reportes. Cada uno lleva:

- la marca de la sesión: cuándo empezó, la escena, las opciones, la versión de Godot, la tarjeta de video y su driver, y cuándo se compiló el código;
- el error que anotó Windows para ese proceso (código y dirección), si anotó uno;
- lo que anotó .NET, si la falla pasó por código C# (cuando el motor se cae mientras un script lo está llamando, .NET la atrapa y Godot no escribe nada);
- un pulso cada 10 minutos y las últimas 400 líneas del rastro.

Si Windows no anotó nada, el proceso se cerró a la fuerza (Administrador de tareas, cerrar la consola) o se apagó el equipo.

## Juego (prototipo)

La escena `Juego.tscn` es el comienzo del juego: un personaje recorre el mundo visto desde arriba y atrapa conejos (herbívoros) para llevarlos consigo. Se abre con `abrir_juego.bat`, o en el editor abriendo `Juego.tscn` y presionando **F6**. La simulación es la misma del visor, por defecto `juego.json` (`ecosistema10.json`: un mapa de 72 × 72 casillas con manchas grandes de suelo fértil y estéril, bosques, carnívoros que hibernan en invierno si tienen poca hambre y animales que en verano se van de donde hay muchos de los suyos, con conejos que le temen al jugador y llevan dos colores, cuya preferencia de tamaño de planta es el promedio de sus dos alelos y que van a la comida que más les rinde por el camino), a 1×: 30 ticks por segundo, así que un día dura 2,5 minutos. Parte el día 3 a las 7 de la mañana, en tierra cerca del centro del mapa.

| Tecla | Hace |
|---|---|
| WASD o flechas | Caminar (no entra al agua: se desliza por la orilla) |
| E | Atrapar el conejo más cercano, a menos de ~media casilla (el anillo blanco lo marca; gris si está dentro de su madriguera y no se puede) |
| Q | Soltar el último que atrapó, un poco adelante (si está en el corral, adentro) |
| X | Cosechar la planta más cercana, si tiene la cosecha madura (el anillo verde la marca; dorado si está madura) |
| T | Sacar la planta más cercana, para plantarla en otro lado (lleva hasta 10) |
| V | Plantar la última que sacó, un poco adelante |
| C | Construir el corral alrededor del jugador |
| F | Llenar el comedero hasta arriba, en el corral o junto a él |
| R | Elegir una pareja en el corral: R junto a un conejo lo elige y R junto a otro los empareja |
| P | Pausa (se puede seguir caminando y eligiendo parejas) |
| Rueda | Zoom |
| M | Abrir o cerrar el mapa |
| Esc | Abrir o cerrar el menú (o cerrar el mapa) |
| G | Con los gráficos abiertos (menú), el gráfico siguiente |
| H | Con los gráficos abiertos (menú), el gen siguiente |

Los conejos le temen al jugador como a un carnívoro (`fearsPlayer`). Lo notan cuando les toca revisar su entorno (una vez cada 20 ticks, ~0,7 s), y el miedo empieza a pesarles a menos de ~4,5 casillas: cuando pesa más que su hambre o su sed (en general a 2 o 3 casillas) se meten en su madriguera, donde no se los puede atrapar, cavan una, se esconden en una planta grande o huyen saltando. Acercarse rápido y atraparlos antes de que reaccionen, o cortarles el paso a su madriguera, es parte del juego.

Lleva hasta 5 conejos: se ven a su espalda y abajo a la izquierda, cada uno de su color. Un conejo atrapado sale del mundo: nadie lo ve ni se lo puede comer, no se mueve y no gasta sus necesidades. Al soltarlo vuelve donde se suelta y decide de nuevo qué hacer.

**Granja.** Las plantas tienen una última etapa, cosechable (`plant.harvest` en `juego.json`): un día después de soltar su primera semilla, su cosecha empieza a crecer y madura en 2 días (5 minutos de juego). Qué dan depende de cómo dispersan sus semillas: las de fruto dan **frutillas** (verdes que se ponen rojas; después de cosecharlas vuelven a madurar), las de abrojo **trigo** (sus espigas se doran) y las sin especializar una **hortaliza** (dos hojas que crecen al pie del tallo); el trigo y la hortaliza se llevan la planta. Las de viento son dientes de león y no se cosechan. Abajo a la izquierda se ve lo cosechado (por ahora solo se guarda) y las plantas que llevas; el aviso del centro dice qué es la planta al alcance y cuánto le falta. En el 2D, un punto bajo cada planta cosechable crece y toma el color de su cosecha. Cualquier planta se puede sacar (T) y plantar en otro lado (V), tal como estaba: no en el agua, ni donde ya no caben más plantas. La cosecha solo lleva la cuenta: sin el jugador, la simulación es la misma. Ojo: al comienzo casi todas las plantas están sin especializar (al día 4, 1.343 de 1.347), así que casi todo lo que hay son hortalizas.

**El corral.** Con C se construye un corral de 3 × 3 casillas centrado en el jugador. Tiene que ser en tierra, sin agua, y hay uno solo. Las madrigueras que quedan adentro se tapan, y los animales que estaban adentro quedan afuera, junto a la cerca. Ningún animal cruza la cerca; el jugador sí. Adentro hay un comedero (la caja amarilla, que se vacía a medida que comen) y un bebedero (azul, siempre con agua). Los de adentro y los de afuera no se ven: ni para comer, ni para criar, ni para huir, así que ningún carnívoro alcanza a los de adentro.

Un conejo que sueltas en el corral queda **domesticado** (anillo dorado): ya no te teme y lo puedes volver a tomar cuando quieras. En el corral los conejos beben del bebedero y comen del comedero; si se vacía, comen las plantas que crezcan adentro. No cavan, y no crían si no tienen pareja. Abajo a la izquierda se ve cuántos hay, cuántas parejas y cuánta comida queda. El comedero parte con 50 porciones de 100; con el corral lleno (16 conejos) se comen ~100 al día, así que hay que llenarlo al menos una vez por día de juego (2,5 minutos). Si se vacía, los primeros en morir de hambre suelen ser los padres, porque cada cría les quita un tercio de su comida.

**Parejas.** En el corral solo crían las parejas que eliges, para buscar los colores que quieras. R junto a un conejo del corral lo elige (un anillo cortado que gira) y R junto a otro los empareja: desde ahí los dos llevan un anillo y una línea del mismo color. Si alguno ya tenía pareja, esa pareja se deshace. R junto al elegido lo deja de elegir o, si tiene pareja, la separa. Una pareja cría cuando los dos están bien comidos (`pen.breedMinFood`, 0,8) y el corral no está lleno (16); una pareja bien alimentada tiene unas 4 crías por día de juego. Las crías son domesticadas, heredan los colores de sus padres y nacen sin pareja. Para sacar una cría del corral, atrápala (E) y suéltala afuera (Q). La pareja se deshace si uno muere o lo sueltas fuera del corral; si lo llevas contigo y lo vuelves a dejar adentro, sigue.

**Zonas y cuevas.** El suelo fértil y el estéril vienen en manchas grandes, así que hay zonas con muchos conejos y zonas casi vacías: al empezar, en la mitad de los lugares hay 2 conejos o menos a 5 casillas. En invierno los depredadores (carnívoros) van a dormir a una de las 4 cuevas del mapa (rocas grises con la entrada oscura, en los cerros; en el mapa, triángulos grises), hasta 20 por cueva: mientras duermen no cazan. Solo entran con poca hambre (la comida en 0,7 o más): los que tienen hambre siguen cazando hasta comer, así que el primer día del invierno todavía hay depredadores afuera (en el visor, su ficha dice "con hambre para hibernar"). Los que no caben siguen afuera. Salen todos juntos el 4.º día de la primavera, junto a su cueva. Sobre una cueva ocupada se ve cuántos duermen ("zZ 12").

**Bosques y arbustos.** Una quinta parte de la tierra es bosque (suelo verde oscuro con árboles; en el mapa, manchas verde oscuro). En el bosque se ve poco: un conejo que está en el bosque ve solo a 3 casillas y un depredador a 4,5, y desde afuera tampoco ven lo que está adentro más allá de esa distancia. Hay arbustos (verde amarillento), casi todos en el bosque. De noche, los conejos van a dormir al arbusto o madriguera con lugar más cercano o, si no hay, al bosque; en un arbusto caben 10. Dormidos en un arbusto o una madriguera no les da hambre ni sed, pero en el arbusto no están protegidos (ni de los depredadores ni de ti). En el juego, los que están metidos en un arbusto no se ven (`Simulation.InBush`); si te acercas al arbusto, el anillo del conejo al alcance delata que hay uno. En el visor se ven semitransparentes, como los que están en su madriguera. Los que no alcanzan a llegar antes de las ~21:20 duermen donde estén. Los depredadores prefieren dormir en una cueva, si les queda cerca. Las madrigueras quedan más separadas: a 9 casillas afuera del bosque y a 5 en el bosque. En el visor, la ficha de un animal dice dónde duerme o adónde va a dormir.

**Colores ocultos y manchas.** Cada conejo lleva dos colores, uno de cada padre: cada padre pasa uno de sus dos al azar. Se ve el más dominante (cada color lleva un número de 0 a 1 que se hereda con él y cambia un poco en cada cría, y se ve el mayor); lo mismo con la dieta. Desde el inicio la mitad lleva oculto un color que no muestra, así que dos conejos del mismo color pueden tener una cría de otro: cruzando dos al azar, 1 de cada 9 crías sale distinta a los dos padres. Unos pocos (~15% al empezar; en 2 de cada 3 se notan bien, porque en los demás los dos colores se parecen) son **manchados**: muestran los dos, de fondo el más cercano al blanco y el otro como manchas en el lomo (1 de cada 100, al revés), y en la bolsa como un cuadrado chico en la esquina. Lo de ser liso o manchado también se hereda y también puede estar oculto: dos lisos pueden tener una cría manchada. Para comer y ser comido cuenta el color de fondo. Ver `sim/README.md` (*Genética diploide*).

La cámara sigue al jugador y solo se dibuja lo que se ve. El mundo es un toro: al cruzar un borde se sigue caminando sin costura, porque cada ser se dibuja en la copia del mapa más cercana a la cámara (`WorldView.GameMode`).

**Mapa.** Abajo a la derecha hay un minimapa, y M abre el mapa grande. Los dos muestran el mundo entero visto desde arriba, con el norte arriba: el terreno, el corral (un cuadrado amarillo) y tú (una flecha hacia donde miras). Como el mundo da la vuelta, tú quedas siempre al centro y todo lo demás aparece por el camino más corto: si el corral se ve abajo a la izquierda, está hacia el suroeste (`MapView`).

**Menú.** Esc abre el menú (no detiene el juego; para eso, P). Tiene el mapa y las opciones de desarrollador:

- **Ver todo el mapa:** el mapa grande muestra todos los seres, en vivo: las plantas como puntos chicos y los animales del color de su gen, con el borde de su especie (azul los conejos, rojo los depredadores). El minimapa muestra solo los animales, porque con las plantas no se distinguiría nada.
- **Gráficos:** a la derecha, los mismos gráficos del visor (población, comida a la vista, nacimientos y muertes, tono de color, variación de color expresada y oculta, etc.), con todo lo que pasó desde el día 1 de la simulación; G pasa al siguiente. El juego los anota siempre (medir cuesta ~2 ms cada 15 s de juego). A la izquierda, los genes, como en el visor: cómo se reparte cada gen en cada especie (la rueda de color, la dieta, la dispersión de semillas, la etapa, las manchas), con los alelos ocultos en tenue; H pasa al siguiente. El conejo al alcance (o el elegido para una pareja) se marca con un anillo, unido a su color oculto por una línea.

Opciones de línea de comandos (después de `--`): `--config <archivo.json>`, `--seed <n>` (1), `--advance-days <d>` (2,3), `--at <x>,<y>` (casilla donde parte), `--auto-catch <n>` (atrapa los n conejos más cercanos, para pruebas), `--auto-farm <n>` (cosecha las n plantas maduras más cercanas y trasplanta una), `--auto-pen` (construye el corral donde parte y suelta ahí los que atrapó), `--auto-pair` (con `--auto-pen`: empareja a dos y elige a un tercero), `--move <dx>,<dy>` (después de lo demás, mueve al jugador dx, dy casillas: para probar el mapa lejos del corral), `--map` (abre el mapa), `--menu` (abre el menú), `--dev-map` y `--dev-charts` (activan las opciones de desarrollador), `--chart <n>` (el gráfico número n, desde 0), `--gene <nombre>` (el gen que se muestra) y `--screenshot <ruta.png>` (guarda una captura a los ~2,5 s, escribe cuántos conejos ven al jugador y cierra).

## Juego en 3D (prototipo)

La escena `Juego3D.tscn` es el mismo juego en 3D, con la cámara detrás del jugador. Se abre con `abrir_juego3d.bat`, desde VS Code con **F5** eligiendo **Juego 3D** (ver [Depurar desde VS Code](#depurar-desde-vs-code-f5)), o en el editor abriendo `Juego3D.tscn` y presionando **F6**. La lógica del juego es la misma del 2D (`GameSession`: atrapar, soltar, el corral, el comedero y las parejas), y también la pantalla (`GameHud`); solo cambian el dibujo y cómo se camina.

| Tecla | Hace |
|---|---|
| WASD o flechas | Caminar, relativo a hacia dónde mira la cámara (no entra al agua) |
| Shift | Correr (2,5 veces más rápido) |
| Espacio | Saltar (solo se ve: la simulación no se entera) |
| E, Q, X, T, V, C, F, R | Atrapar, soltar, cosechar, sacar y plantar plantas, construir el corral, llenar el comedero y elegir parejas, como en el 2D |
| Arrastrar con el mouse | Girar la cámara alrededor del jugador y subirla o bajarla |
| Rueda | Acercar o alejar la cámara (de 1,5 a 25 unidades) |
| P | Pausa |
| M, Esc, G, H | Mapa, menú, gráfico siguiente y gen siguiente, como en el 2D (el norte del mapa es hacia donde mira la cámara al empezar) |

- **Terreno:** una malla con la altura de la simulación (6 vértices por casilla) y una textura con los colores del original y la malla de suelo. El relieve se dibuja a 0,4 de su altura (`World3D.VerticalScale`): con la altura real, que llega a 8 casillas, los cerros quedan como murallas al lado del jugador. Lo que está sobre el suelo (un salto, una semilla que vuela) mantiene su altura real.
- **Agua:** un plano transparente al nivel del agua, con las olas del original en la luz (un shader).
- **Cielo:** el sol sale a las 6 por el este y se pone a las 18, como la luz del día de la simulación. De noche alumbra una luna azulada; al amanecer y al atardecer el horizonte se pone rojizo. La niebla esconde el horizonte.
- **Seres:** formas simples hechas de esferas, cajas y conos, como en el original. Las plantas crecen con su tamaño y se ven según cómo dispersan sus semillas: sin especializar, un tallo con tres hojas y una flor del color de su gen; las de fruto, una mata de frutilla (hojas de tres hojuelas) con su flor y sus frutos como frutillas rojas; las de abrojo, una mata de pasto con espigas del color de su gen (una más por abrojo); las de viento, un diente de león (roseta de hojas dentadas y una bola de semillas). Su cosecha crece mientras madura: cuatro frutillas que pasan de verde a rojo, espigas que crecen y se doran, y dos hojas de hortaliza que crecen y se avivan. Los que comen plantas son conejos y los que comen animales, depredadores de cuatro patas, del color de su gen y más gordos mientras más comidos; con codominancia, con manchas del color de su otro alelo (un shader, `Meshes3D.Spotted`). Los que están en su madriguera o metidos en un arbusto no se ven, y las madrigueras son montículos con un hoyo. Cada especie se dibuja en una sola llamada (MultiMesh), y entre un tick y otro los seres avanzan con su velocidad para que se vean fluidos a 60 cuadros por segundo.
- **Juego:** el conejo al alcance tiene un anillo blanco en el suelo (gris si está en su madriguera); los domesticados, uno dorado o del color de su pareja, y cada pareja está unida por una línea. El elegido para formar una pareja tiene marcas que giran a su alrededor. Los anillos se inclinan como el terreno. Los conejos que llevas asoman en el canasto de tu espalda. El corral tiene una cerca de postes y travesaños que sigue el terreno, un comedero que se ve lleno según las porciones que quedan y un bebedero.
- **Cuevas:** una roca grande con la entrada oscura y, si hay depredadores durmiendo, "zZ" con cuántos son (`Caves3D`).
- **Bosques:** pinos de tronco y copa de tres pisos (uno o dos por casilla de bosque, siempre en los mismos lugares: `ForestDecor`) y arbustos de tres matas, con el suelo del bosque más oscuro. Los árboles que quedan entre la cámara y el jugador no se dibujan, para que el bosque no lo tape (`World3D.SeeThrough`).
- **Toro:** el terreno se repite en 3 × 3 copias y cada ser se pone en la copia más cercana al jugador, así que se camina por el borde sin costura. La niebla termina antes de que algo se vea dos veces.
- **Solo lo que se ve:** no se dibujan los seres, árboles, arbustos ni madrigueras que la niebla tapa del todo (más lejos de la cámara que donde termina) ni los que quedan fuera de lo que ve la cámara, salvo que su sombra caiga adentro (con el sol bajo, la de un árbol a un lado de la pantalla). Con la cámara cerca (5 unidades) baja de ~2,8 a ~2,1 ms por cuadro, y lejos (25), de ~6,5 a ~2,9 ms: antes se dibujaban todos los seres del mapa. Con `--screenshot` se escribe cuántos seres se dibujaron (`World3D.Drawn`) y cuántos conejos están en un arbusto.

Opciones de línea de comandos (después de `--`): las mismas del juego 2D (`GameOptions`), más `--yaw <grados>` (hacia dónde mira la cámara: 0 = este, 90 = sur), `--pitch <grados>` (cuánto mira hacia abajo), y `--distance <d>`.

## Estructura

```
godot/
  project.godot, Main.tscn   escena mínima: un nodo con Main.cs; el resto se arma por código
  Juego.tscn                 el prototipo del juego: un nodo con Game.cs
  src/GameSession.cs         lógica del juego, sin dibujo (2D y 3D): jugador, bolsa, corral, parejas, avisos, opciones
  src/GameHud.cs             pantalla del juego (2D y 3D): hora, ayuda, corral, bolsa, aviso, minimapa, mapa (M), menú (Esc)
                             con las opciones de desarrollador; captura de --screenshot
  src/MapView.cs             mapa del juego: el mundo entero con el jugador al centro, el corral y (desarrollador) los seres
  src/Game.cs                juego 2D: camina con el teclado y dibuja el mundo, el corral y el jugador
  src/PlayerView.cs          el jugador, los conejos que lleva y el anillo del que puede atrapar
  src/PenView.cs             el corral (cerca, comedero, bebedero) y el anillo de los domesticados
  src/CaveView.cs            cuevas de hibernación en 2D (visor y juego): roca, entrada y cuántos duermen
  src/ForestDecor.cs         dónde van los árboles de los bosques (solo dibujo; los usan el 2D y el 3D)
  Juego3D.tscn               el prototipo del juego en 3D: un nodo con Game3D.cs
  src/Game3D.cs              juego 3D: camina relativo a la cámara, salta; cámara detrás del jugador
  src/World3D.cs             mundo en 3D: terreno, agua, cielo y luz según la hora, seres (MultiMesh)
  src/Meshes3D.cs            formas en 3D (conejo, depredador, tallo, flor, madriguera, cueva, árbol, arbusto, jugador,
                             anillo) hechas de primitivas
  src/InstanceLayer3D.cs     muchas copias de una malla en una llamada (MultiMesh), llenadas en cada cuadro
  src/GameMarks3D.cs         marcas del juego en 3D: anillos, líneas de las parejas, el elegido, el canasto
  src/Pen3D.cs               el corral en 3D: cerca, comedero que se llena y bebedero
  src/Caves3D.cs             cuevas de hibernación en 3D: roca con la entrada y "zZ n" encima
  src/Main.cs                interfaz, velocidad, configuración, línea de comandos
  src/CrashTrail.cs          rastro de cierres (autoload, en todas las escenas): lo último que pasó y el reporte si se cayó
  src/WorldView.cs           terreno, seres (MultiMesh: miles de seres en pocas llamadas), cámara, clic; modo juego
  src/SelectionOverlay.cs    anillo, línea al objetivo y rango de visión del seleccionado
  src/ChartPanel.cs          los gráficos (selector, escala log y gráfico) según las especies y genes; visor y juego
  src/GenePanel.cs           los genes (selector, qué es cada uno y GeneView); visor y juego
  src/TimeSeriesChart.cs     gráfico de curvas en el tiempo (población, comida, muertes, color)
  src/PopulationHistory.cs   poblaciones en el tiempo (cada 30 ticks)
  src/MetricsHistory.cs      mediciones de SimMetrics en el tiempo (cada 450 ticks)
  src/GeneView.cs            forma de un gen con los seres encima
  src/InspectorView.cs       ficha del ser seleccionado
  src/ConfigEditor.cs        panel de ajustes: los campos de SimConfig por reflexión, guardar como capa
  src/ConfigDocs.cs          ayuda de cada campo (los comentarios /// del núcleo, en UtopiaSim.Core.xml)
```
