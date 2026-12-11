# Visor 2D en Godot

Visor de la simulación de [`../sim`](../sim). El visor no tiene lógica propia: dibuja lo que calcula
`UtopiaSim.Core`, así que con la misma configuración y semilla ves exactamente la misma corrida que
produce la consola (`UtopiaSim.Headless`).

## Abrirlo

La forma más simple es con doble clic:

- **`abrir_visor.bat`**: compila y abre el visor directamente.
- **`abrir_juego.bat`**: compila y abre el prototipo del juego en su [menú de inicio](#juego-prototipo), donde se elige la modalidad (libre o jornada), la vista (2D o 3D) y el modo avanzado. Con opciones, abre el juego 2D directo y se las pasa: `abrir_juego.bat --config juego_sin_horario.json`.
- **`abrir_juego3d.bat`**: lo mismo, con la vista 3D ya elegida en el menú (ver [Juego en 3D](#juego-en-3d-prototipo)). Con opciones, abre el juego 3D directo.
- **`abrir_editor.bat`**: abre el editor de Godot en este proyecto. En el editor no se ve nada porque la pantalla se arma por código; presiona **F5** (o ▶) para ejecutarlo.

Ambos buscan Godot en `Documentos\Godot_v4.6.3-stable_mono_win64\...`. Si lo mueves, define la variable de entorno `GODOT` con la ruta al `.exe`.

Desde el administrador de proyectos de Godot: *Importar* → `godot/project.godot` → *Editar* → **F5**.

### Depurar desde VS Code (F5)

Abre la carpeta del repo en VS Code y presiona **F5**: compila y abre Godot (el menú de inicio del juego, el juego en 3D o el visor, según lo que esté elegido en la lista) con el depurador de C# conectado. Los breakpoints funcionan en `godot/src` y en la simulación (`sim/UtopiaSim.Core`). Requiere la extensión **C#** (`ms-dotnettools.csharp`); VS Code la sugiere al abrir el repo.

En la vista *Ejecutar y depurar* (Ctrl+Shift+D) hay cinco opciones; F5 abre la que esté elegida (VS Code recuerda la última):

| Opción | Qué hace |
|---|---|
| **Juego: menú de inicio** | Abre el [menú de inicio](#juego-prototipo) del juego (`Inicio.tscn`). |
| **Juego 3D** | Abre el [juego en 3D](#juego-en-3d-prototipo) directo, sin el menú (`Juego3D.tscn`, con `juego.json`). |
| **Visor Godot (debug)** | Abre el visor como siempre. |
| **Visor Godot: elegir configuración y semilla (debug)** | Pregunta la configuración (por defecto `ecosistema.json`) y la semilla antes de abrir. |
| **Consola: simulación (debug)** | Corre la simulación sin gráficos, 5 días de `ecosistema.json`, y guarda los resultados en `sim/runs/debug`. |

Las configuraciones están en `.vscode/launch.json`. Si Godot está en otra carpeta, cambia `"program"` en las cuatro opciones que abren Godot. Ctrl+Shift+B solo compila.

Godot siempre carga la compilación *Debug*, pero el proyecto la compila optimizada (`Directory.Build.props`, en la raíz del repo): sin eso la simulación corre ~4 veces más lenta dentro del juego. Al depurar con F5, `launch.json` le pide al depurador que no optimice (`suppressJITOptimizations`), así que paso a paso todo se ve como antes; solo ese rato corre lento.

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

La escena `Juego.tscn` es el comienzo del juego: un personaje recorre el mundo visto desde arriba y atrapa conejos (herbívoros) para llevarlos consigo. Se abre con `abrir_juego.bat` (primero el menú de inicio), o en el editor abriendo `Juego.tscn` y presionando **F6** (directo). La simulación es la misma del visor, por defecto `juego.json` (`ecosistema10.json`: un mapa de 108 × 108 casillas, desde 2026-12-09, con manchas grandes de suelo fértil y estéril, bosques, carnívoros que hibernan en invierno si tienen poca hambre y animales que en verano se van de donde hay muchos de los suyos, con conejos que le temen al jugador y llevan dos colores, cuya preferencia de tamaño de planta es el promedio de sus dos alelos y que van a la comida que más les rinde por el camino; conejos y zorros descansan de día, ver [Horario](#juego-prototipo), y las plantas empiezan a caer a mitad del otoño, así que en invierno hay ~40% menos plantas y conejos; sin eso: `--config juego_sin_otono.json`, que tampoco tiene el frío de los zorros, ver [Zonas y cuevas](#juego-prototipo); con la mitad de densidad desde 2026-12-10, ver [Zonas y cuevas](#juego-prototipo); con la densidad de antes: `--config juego_denso.json`; en el mapa de antes, de 72 × 72 con la misma densidad: `--config juego_mapa_72.json`), a 1×: 30 ticks por segundo, así que un día dura 2,5 minutos. Parte el día 3 a las 17, al atardecer, cuando los conejos ya salieron de su descanso, frente a la puerta de su granero, en tierra pobre cerca del centro del mapa, con la hoz en la mano.

**Menú de inicio** (`Inicio.tscn`, `StartMenu`, desde 2026-12-09). `abrir_juego.bat` y `abrir_juego3d.bat` sin opciones abren primero este menú, con la vista 2D o 3D ya elegida según cuál; con opciones abren el juego directo, como antes. Ahí se elige:

- **Modalidad:** *libre* (el tiempo corre a 1× sin parar, como siempre) o *jornada* (vivir un día y dormir tres, ver **Jornada** más abajo). Debajo, qué significa cada una.
- **Vista:** 2D (desde arriba) o 3D (detrás del jugador).
- **Modo avanzado.** Apagado, el juego parte como siempre: `juego.json`, semilla 1, el día 3 a las 17 (en la jornada, a las 5:30). Prendido:
  - la configuración de la simulación (las de `sim/configs`, las del juego primero, y las guardadas) y sus **Ajustes** (E): el mismo panel del visor, a la derecha. Lo cambiado sin guardar se juega igual (**Jugar con estos valores**), y **Guardar** lo deja en `sim/configs/guardadas`, como en el visor;
  - la semilla (o una al azar), el día y la hora en que parte (cada día de más tarda unos segundos en prepararse), y las monedas y los tramos de cerca con que empieza;
  - de la jornada: cuánto dura una hora del día (1 minuto: el día, 17,5 minutos) y cuántos días pasan durmiendo, además de la noche (3);
  - las opciones de desarrollador (ver todo el mapa y gráficos), que también se prenden en el menú del juego.

  **Valores por defecto** los vuelve a todos (y descarta los ajustes sin guardar).

Recuerda lo elegido para la próxima vez (`inicio.cfg`, en la carpeta de datos de Godot: `%APPDATA%\Godot\app_userdata\UtopiaColor Visor`). **Jugar** (o Enter) muestra "Preparando el mundo…" mientras la simulación corre hasta el día en que se parte. En el juego, el menú (Esc) tiene **Menú de inicio** para volver; como la partida se pierde, pide un segundo clic. El menú arma las mismas opciones de línea de comandos del juego y las escribe en la salida de Godot (`inicio: 2D, jornada: --jornada --config ...`), así que, salvo los ajustes sin guardar, una partida se puede repetir abriendo el juego directo con esas opciones. Opciones del menú, para pruebas: `--view 2d|3d`, `--advanced` (prende el modo avanzado), `--settings` (abre los ajustes), `--set <campo>=<valor>` (como en el visor), `--play` (juega de inmediato con lo recordado) y `--menu-screenshot <ruta.png>` (guarda una captura del menú y cierra); las demás pasan al juego (con `--play`, por ejemplo `--screenshot <ruta.png>`).

Las teclas y para qué sirven también están en el juego: Esc abre el menú, y ahí **Controles**. Arriba se ven solo las principales.

| Tecla | Hace |
|---|---|
| WASD o flechas | Caminar (no entra al agua, se desliza por la orilla; tampoco al granero) |
| X | Usar la herramienta que tiene en la mano. Con la hoz: cosechar la planta más cercana (el anillo verde la marca; dorado si está madura). Con la azada: hacer un surco en la casilla de enfrente (marcada en blanco) o deshacerlo si no tiene plantas (en rojo); manteniéndola y caminando, sigue |
| 1, 2, 3 | Elegir la herramienta de la barra (abajo al centro; la hoz parte en el 1 y la azada, al comprarla, va al 2) |
| I | Abrir o cerrar el inventario |
| E | Atrapar el conejo más cercano, a menos de ~media casilla (el anillo blanco lo marca; gris si está dentro de su madriguera y no se puede) |
| Q | Soltar el último que atrapó, un poco adelante (si está en un corral, adentro) |
| T | Sacar lo más cercano: una planta, para plantarla en otro lado (lleva hasta 10), o un comedero o bebedero puesto |
| V | Plantar adelante la última planta que sacó o, si no lleva, una semilla (la elegida en el inventario) |
| G | Junto al granero, abrir o cerrar su tienda (adentro, 1-6 compran o venden) |
| C | Poner un tramo de cerca en el borde de casilla que tiene enfrente o, si ya hay uno, sacarlo. Manteniéndola y caminando, sigue poniendo (o sacando) |
| F | Junto a un comedero, echarle el alimento que lleva; si no, poner adelante el comedero que lleva (dentro de un corral) |
| B | Poner adelante el bebedero que lleva (dentro de un corral) |
| R | Elegir una pareja en un corral: R junto a un conejo lo elige y R junto a otro los empareja. Junto a un arbusto (a menos de 0,8 casillas de su centro), revisarlo: los conejos escondidos o dormidos ahí vuelven a verse y, como te ven, salen huyendo |
| Z | Con la jornada (menú): junto al granero, dormir; Z otra vez lo confirma. Pasan 3 días más y despiertas a las 5:30 |
| P | Pausa (se puede seguir caminando y eligiendo parejas) |
| Rueda | Zoom |
| M | Abrir o cerrar el mapa |
| Esc | Abrir o cerrar el menú (o cerrar lo que esté abierto: controles, inventario, tienda o mapa) |
| N | Con los gráficos abiertos (menú), el gráfico siguiente |
| H | Con los gráficos abiertos (menú), el gen siguiente |

Los conejos le temen al jugador como a un carnívoro (`fearsPlayer`). Lo notan cuando les toca revisar su entorno (una vez cada 20 ticks, ~0,7 s), y el miedo empieza a pesarles a menos de ~4,5 casillas: cuando pesa más que su hambre o su sed (en general a 2 o 3 casillas) se meten en su madriguera, donde no se los puede atrapar, cavan una, se esconden en una planta grande o huyen saltando. Acercarse rápido y atraparlos antes de que reaccionen, o cortarles el paso a su madriguera, es parte del juego.

Lleva hasta 5 conejos: se ven a su espalda y abajo a la izquierda, cada uno de su color. Un conejo atrapado sale del mundo: nadie lo ve ni se lo puede comer, no se mueve y no gasta sus necesidades. Al soltarlo vuelve donde se suelta y decide de nuevo qué hacer.

**Granja.** Las plantas tienen una última etapa, cosechable (`plant.harvest` en `juego.json`): un día después de soltar su primera semilla, su cosecha empieza a crecer y madura en 3 días (7,5 minutos de juego). Qué dan depende de cómo dispersan sus semillas: las de fruto dan **frutillas** (verdes que se ponen rojas; después de cosecharlas vuelven a madurar), las de abrojo **trigo** (sus espigas se doran) y las sin especializar una **hortaliza** (dos hojas que crecen al pie del tallo); el trigo y la hortaliza se llevan la planta. Las de viento son dientes de león y no se cosechan. Se cosecha con la hoz desde que la cosecha madura un 20% (`minRipeness`): vale según lo madura que esté (una hortaliza al 50%, la mitad de 5 monedas) y da una semilla solo un 10% de las veces (`earlySeedChance`); madura del todo vale entero y da una semilla segura, y un 20% de las veces una segunda (`extraSeedChance`). El aviso del centro dice qué es la planta al alcance, cuánto maduró, cuánto vale si la cosechas ya y cuánto le falta.

Por qué 3 días y no 2: así esperar a que madure del todo es una decisión (vale más y da semilla). Casi ninguna planta adulta se muere mientras madura (sobre `juego.json`, 4 semillas, 20 días: el 97% de las que pasan a cosechables llega a madurar del todo, contra 98% con 2 días), así que el cambio es que las primeras maduras cerca del inicio llegan el día 5 en vez del 4; después hay casi las mismas.

**Sacos y semillas.** Lo cosechado y las semillas van a los sacos: 3 sacos, para cosechas o semillas, y un espacio más solo para semillas. Cada saco lleva un solo montón de hasta 20 cosas iguales: del mismo tipo y **clones exactos** de la misma planta. La cosecha y las semillas recuerdan la planta de donde salieron (sus genes, `Genome`), y en la naturaleza no hay dos plantas iguales (cada semilla nace con un leve cambio: en `juego.json`, 0 clones entre 1.325 plantas al día 3, 1.619 al día 10 y 785 al día 30), así que cada cosecha silvestre ocupa un saco para ella sola. Con los sacos llenos no se puede cosechar: hay que vender en el granero o tirar algo (en el inventario). Una semilla plantada (V) da un **clon exacto** de su planta (`Simulation.Sow`), así que lo que se cosecha de plantas sembradas con semillas de una misma planta sí se junta, y sus semillas también. Ojo: los conejos se comen los brotes, también los sembrados (en verano, de 28 brotes silvestres quedaban 3 medio día después, y de 28 sembrados 1); dentro de un corral cercado sin animales (un **huerto**: los conejos de afuera no ven lo de adentro) crecen tranquilos. Un clon sembrado en un huerto da su primera cosecha en ~6 días. El granero se pone donde haya tierra cultivable delante de su puerta, para poder hacer el huerto al lado.

**Surcos.** Con la azada (se compra una vez en el granero, 25 monedas) en la mano, X hace un surco en la casilla de enfrente por 2 monedas (`shop.hoePrice` y `shop.furrowPrice`), o lo deshace, si no tiene plantas (no devuelve las monedas); manteniendo X y caminando, sigue haciendo (o deshaciendo). No se hacen en el agua ni en el granero. En un surco (`world.furrows`) caben las plantas que cabían, pero nunca menos de 2, en todas las estaciones (en otoño el resto de la tierra baja a 1, y desde la mitad del otoño, a 0 salvo en los cerros), y además una en su **lugar de cruza**: ahí no caen semillas ni se puede plantar; lo ocupa sola la hija de dos plantas adultas de la casilla. Cuando una de ellas suelta una semilla y el lugar está libre, la mitad de las veces esa semilla es la hija de las dos (un anillo rosado la marca): lleva una copia de cada gen de cada madre y se ve el promedio de las dos (roja × blanca, rosada; fruto × abrojo, una hortaliza). Es una planta **híbrida**: el aviso lo dice, y su cosecha y sus semillas salen como "(cruza)" en los sacos. Sus semillas cosechadas son clones exactos, con sus dos copias: sembradas, dan híbridas iguales en los lugares comunes. Dos hermanas híbridas de A × B dan hijas AA, AB y BB, 1 : 2 : 1. Las semillas que una híbrida suelta sola siguen siendo híbridas, así que se esparcen. Los conejos también se comen los brotes de cruza: en un huerto cercado se salvan. Además, al crear el mundo salen manchas naturales de surcos en la tierra fértil (de 1 a 3 casillas, ~20 manchas, ~45 casillas; en el mapa, café): en `experimentos/surcos.json` no cambian la coexistencia, son un refugio de invierno para las plantas y las híbridas llegan a ~5% de las plantas al día 30 y ~13% al día 100. Con la azada en la mano, el aviso dice cómo está la casilla de enfrente (cuántas plantas tiene y si su lugar de cruza está libre).

**Inventario (I).** Muestra la barra de herramientas, los sacos (cada montón con el color de su planta, cuántos hay, lo que valen y su **huella**: cuatro cifras de sus genes, iguales en los clones) y todo lo demás que llevas (conejos, plantas sacadas, cercas, comederos, bebederos, alimento). Ahí se elige qué semillas plantar con V y se tira lo que no sirve. Mientras está abierto, el tiempo no corre. Abajo a la izquierda se ve un resumen de los sacos. En el 2D, un punto bajo cada planta cosechable crece y toma el color de su cosecha. Cualquier planta se puede sacar (T) y plantar en otro lado (V), tal como estaba: no en el agua, ni donde ya no caben más plantas. La cosecha solo lleva la cuenta: sin el jugador, la simulación es la misma. Ojo: al comienzo casi todas las plantas están sin especializar (al día 4, 1.343 de 1.347), así que casi todo lo que hay son hortalizas.

**El granero.** El juego parte frente a un granero chico (2 × 2 casillas, la puerta al sur; ahí no crece nada y no entran ni el jugador ni los animales). Va en tierra pobre, para no partir rodeado de conejos, que se juntan donde hay plantas, pero cerca de tierra fértil, donde andan a sus horas y hay plantas silvestres que cosechar: a menos de 20 casillas de donde parte el jugador, el lugar con menos tierra rica a 6 casillas (una fértil cuenta 4 y una cultivable 1) que tenga al menos 12 casillas donde crecen plantas en las 8 × 5 delante de la puerta y al menos 10 casillas fértiles a 12 de la puerta (si no hay, sin pedirlas). Así queda frente a tierra cultivable, con la fértil a unas 7 casillas (a lo más ~10). Comparado con el granero junto a la tierra más cultivable (32 semillas, con el horario), al amanecer, al atardecer y de noche llegan a la pantalla 2D ~2-3 conejos en vez de ~4-5, a 10 casillas hay ~11-13 en vez de ~13-18, y a 8 casillas hay ~8 plantas para cosechar al empezar en vez de ~16. Junto a él, G abre su tienda, donde se vende todo lo cosechado y se compra lo de la granja, con los precios de `shop` en `juego.json`: frutillas 3 monedas, trigo 4 y hortalizas 5; un tramo de cerca 4 (10 tramos, 40), un comedero 30, un bebedero 30 y un saco de alimento de 25 porciones 8. Se parte con 20 monedas, que no alcanzan para un corral: primero hay que cosechar y vender (un corral de 3 × 3 con comedero y bebedero cuesta 108, unas 22 hortalizas). También se compra la azada (25), para hacer surcos (2 cada uno). Las semillas no se venden. Las monedas y lo que llevas se ven abajo a la izquierda. Mientras la tienda está abierta el tiempo no corre, y se cierra sola si te alejas. Más herramientas y mejoras vendrán después.

**Corrales.** Los hace el jugador, de la forma que quiera: cada tramo de cerca va en un borde de casilla (C pone el del borde que tienes enfrente: un tramo marcado, blanco, muestra cuál; rojo si C lo va a sacar). Lo que queda encerrado por todos lados, por cercas o por las paredes del granero, es un corral; puede haber varios. Un tramo cuesta lo mismo esté donde esté, así que un corral cuesta según el largo de su perímetro. No se ponen en el agua. Al cerrar un corral, las madrigueras que quedan adentro se tapan, los arbustos se sacan y los animales salvajes que estaban adentro salen a la casilla de afuera más cercana. Ningún animal cruza una cerca, aunque no encierre nada; el jugador sí. Los de adentro y los de afuera no se ven: ni para comer, ni para criar, ni para huir, así que ningún carnívoro alcanza a los de adentro. Al sacar un tramo, el corral se abre y vuelve al bolsillo.

Adentro hay que poner un comedero (F; la caja amarilla se vacía a medida que comen) y un bebedero (B; azul, siempre con agua). Sin bebedero, los de adentro solo pueden beber si el corral encierra agua; si no, se mueren de sed. Los comederos y bebederos se pueden sacar (T) y poner en otro lado; un comedero sacado devuelve lo que le quedaba.

Un conejo que sueltas en un corral queda **domesticado** (anillo dorado): ya no te teme y lo puedes volver a tomar cuando quieras. En el corral los conejos beben del bebedero y comen del comedero; si se vacía, comen las plantas que crezcan adentro. Comen una porción solo si les cabe entera (con 0,35 de comida por porción, cuando les queda 0,65 o menos): casi llenos esperan, y así cada conejo come unas 4 porciones por día. No cavan, y no crían si no tienen pareja. Parado en un corral, abajo a la izquierda se ve cuántos hay de cuántos caben, cuántas parejas, cuánta comida queda y si tiene bebedero. En un comedero caben 100 porciones (4 sacos). Si se vacía, los primeros en morir de hambre suelen ser los padres, porque cada cría les quita un tercio de su comida.

**Parejas.** En el corral solo crían las parejas que eliges, para buscar los colores que quieras. R junto a un conejo del corral lo elige (un anillo cortado que gira) y R junto a otro los empareja: desde ahí los dos llevan un anillo y una línea del mismo color. Si alguno ya tenía pareja, esa pareja se deshace. R junto al elegido lo deja de elegir o, si tiene pareja, la separa. Una pareja cría cuando los dos están bien comidos (`pen.breedMinFood`, 0,8) y su corral no está lleno (2 conejos por casilla, `pen.capacityPerTile`: 18 en un 3 × 3); dos de corrales distintos no se pueden emparejar; una pareja bien alimentada tiene unas 4 crías por día de juego. Las crías son domesticadas, heredan los colores de sus padres y nacen sin pareja. Para sacar una cría del corral, atrápala (E) y suéltala afuera (Q). La pareja se deshace si uno muere o lo sueltas fuera de un corral; si lo llevas contigo y lo vuelves a dejar adentro, sigue.

**Zonas y cuevas.** El suelo fértil y el estéril vienen en manchas grandes, así que hay zonas con muchos conejos y zonas casi vacías. Desde 2026-12-10 hay la mitad de plantas y animales que antes (77,5% de la tierra es estéril y en una casilla fértil cabe 1 planta en vez de 2): al empezar, en 2 de cada 3 lugares hay 2 conejos o menos a 5 casillas (antes, en la mitad), y cuesta la mitad simularlo (sin esto: `--config juego_denso.json`). En invierno los depredadores (carnívoros) van a dormir a una de las 9 cuevas del mapa (rocas grises con la entrada oscura, en los cerros; en el mapa, triángulos grises), hasta 3 por cueva (para dormir de día caben 20): mientras duermen no cazan. Solo entran con poca hambre (la comida en 0,7 o más): los que tienen hambre siguen cazando hasta comer, así que el primer día del invierno todavía hay depredadores afuera (en el visor, su ficha dice "con hambre para hibernar"). Los que no caben siguen afuera y pasan frío: el hambre les sube de a poco, hasta el doble a los 6 días, así que la mayoría se muere antes de la primavera (en el visor, su ficha dice "con frío"). En el segundo invierno quedan ~26% menos zorros que sin esto (`experimentos/frio_zorros.json`; sin esto: `--config juego_sin_frio.json`). Salen todos juntos el 2.º día de la primavera, junto a su cueva (desde 2026-12-10; antes el 4.º: así recortan la punta de conejos de cada primavera, que se triplican en dos días; sin esto: `--config juego_zorros_dia4.json`). Sobre una cueva ocupada se ve cuántos duermen ("zZ 12"). También hibernan 23 conejos: al empezar el invierno van a la madriguera o arbusto libre más cercano, 1 en cada uno, y salen el día 10 del invierno, 6 días antes que los depredadores; sobre esos lugares se ve "zZ", y en el visor su ficha dice "hiberna en una madriguera" o "en un arbusto" (sin esto: `--config juego_sin_hibernacion_conejos.json`). Los depredadores no están desde el comienzo: llegan el día 7 a las 00:00, unos 3 días después de que empieza el juego (`arrivalDay` 6: cuando han pasado 6 días), 27 juntos, saliendo de sus cuevas, 3 por cueva; encuentran ~590 conejos y en 5 días son ~80, hasta que los conejos bajan. Con tan pocos conejos, gastan el 80% de la comida que gastaban antes y, después de tener una cría, los dos padres no crían de nuevo en medio día: viven más sin multiplicarse de más, y así no se extinguen (`experimentos/zorros_densidad_juego.json`). Así casi nunca se extinguen en las primeras dos semanas (`experimentos/zorros_gasto_llegada.json`; sin esto, con los depredadores desde el comienzo repartidos al azar: `--config juego_sin_llegada.json`).

**Bosques y arbustos.** Una quinta parte de la tierra es bosque (suelo verde oscuro con árboles; en el mapa, manchas verde oscuro). En el bosque se ve poco: un conejo que está en el bosque ve solo a 3 casillas y un depredador a 4,5, y desde afuera tampoco ven lo que está adentro más allá de esa distancia. Hay arbustos (verde amarillento), casi todos en el bosque. A su hora de descanso (ver **Horario**), los conejos van a dormir al arbusto o madriguera con lugar más cercano o, si no hay, al bosque; en un arbusto caben 10. Dormidos en un arbusto o una madriguera no les da hambre ni sed, pero en el arbusto no están protegidos (ni de los depredadores ni de ti). En el juego, los que están metidos en un arbusto o en su madriguera no se ven (`Simulation.InBush`, `InBurrow`), ni en el 2D ni en el 3D; si te acercas, el anillo del conejo al alcance delata que hay uno. En el día vivido de la jornada, los que se esconden en un arbusto en su tiempo libre, o se duermen ahí, se desvanecen de a poco (`Simulation.BushClocksRun` y `BushVisibility`; ver **Jornada**). En el visor se ven semitransparentes. Sin horario (`juego_sin_horario.json`), duermen de noche y los que no alcanzan a llegar antes de las ~21:20 duermen donde estén. Los depredadores prefieren dormir en una cueva, si les queda cerca. Las madrigueras quedan más separadas: a 9 casillas afuera del bosque y a 5 en el bosque. En el visor, la ficha de un animal dice dónde duerme o adónde va a dormir.

**Horario.** Conejos y zorros descansan de día, como los de verdad, en vez de dormir de noche (`sleep.hours` en `juego.json`, desde 2026-12-07): los conejos de 10 a 16, escondidos en su madriguera o un arbusto (desde las 8:30 les da sueño y van a su lugar), y salen al atardecer, de noche y de madrugada; los zorros de 8 a 17, en su cueva o en el bosque. Así, a mediodía casi no se ven conejos: desde la puerta del granero, ~8 a 18 casillas contra ~71 sin horario. Al empezar, un aviso dice cuándo descansan, y la línea del reloj avisa cuando los conejos van a esconderse y hasta qué hora descansan. Los que duermen a la vista (al aire libre o en el bosque: de día, sobre todo zorros) se ven echados en el 3D y con dos burbujas en el 2D; un conejo dormido se atrapa igual ("E: atrapar (está durmiendo)"). En el corral duermen donde están. Para que sigan coexistiendo, los conejos comen plantas de un rango de tamaños más angosto y, durmiendo, a los zorros no les da hambre: aun así coexisten 51 de 64 semillas contra 60 sin horario (`experimentos/horario.json`). Para jugar sin horario, como antes: `--config juego_sin_horario.json` (por ejemplo `abrir_juego3d.bat --config juego_sin_horario.json`).

**Colores ocultos y manchas.** Cada conejo lleva dos colores, uno de cada padre: cada padre pasa uno de sus dos al azar. Se ve el más dominante (cada color lleva un número de 0 a 1 que se hereda con él y cambia un poco en cada cría, y se ve el mayor); lo mismo con la dieta. Desde el inicio la mitad lleva oculto un color que no muestra, así que dos conejos del mismo color pueden tener una cría de otro: cruzando dos al azar, 1 de cada 9 crías sale distinta a los dos padres. Unos pocos (~15% al empezar; en 2 de cada 3 se notan bien, porque en los demás los dos colores se parecen) son **manchados**: muestran los dos, de fondo el más cercano al blanco y el otro como manchas en el lomo (1 de cada 100, al revés), y en la bolsa como un cuadrado chico en la esquina. Lo de ser liso o manchado también se hereda y también puede estar oculto: dos lisos pueden tener una cría manchada. Para comer y ser comido cuenta el color de fondo. Ver `sim/README.md` (*Genética diploide*).

La cámara sigue al jugador y solo se dibuja lo que se ve. El mundo es un toro: al cruzar un borde se sigue caminando sin costura, porque cada ser se dibuja en la copia del mapa más cercana a la cámara (`WorldView.GameMode`).

**Mapa.** Abajo a la derecha hay un minimapa, y M abre el mapa grande. Los dos muestran el mundo entero visto desde arriba, con el norte arriba: el terreno, el granero (un cuadrado rojo), tus corrales (amarillo) con sus cercas y tú (una flecha hacia donde miras). Como el mundo da la vuelta, tú quedas siempre al centro y todo lo demás aparece por el camino más corto: si el granero se ve abajo a la izquierda, está hacia el suroeste (`MapView`).

**Jornada** (opción del menú, desde 2026-12-08; por defecto apagada: el tiempo corre a 1× sin parar, como siempre). El jugador vive un día y duerme tres. El día va de las 5:30 a las 23:00 a una hora por minuto: 17,5 minutos de juego. Es un día dilatado (desde 2026-12-11; `Simulation.TimeDilation`): los animales y el jugador se mueven como a 1× (30 pasos de la simulación por segundo), pero el reloj avanza ~10 veces más lento (~3 ticks por segundo: un tick cada 9,6 pasos), y con él el hambre y la sed, las plantas, las edades y todos los plazos. Como así los animales encuentran pareja y comida casi sin gastar tiempo del reloj, en esas horas solo 35% de los apareamientos de los animales sueltos dan cría (`GameSession.JornadaBreedChance`; en los corrales, todos): con todos, el día vivido era un día bueno para conejos y zorros, los auges de primavera crecían 1,4-1,8 veces y coexistían 57 de 64 semillas contra 63; con 35%, coexisten 63 de 64 y los conejos nacen lo mismo que con el día normal (ver `sim/configs/experimentos/dia_dilatado.json`). Por lo mismo, en esas horas solo 25% de las cazas resulta (`GameSession.JornadaHuntChance`; en las demás, la presa escapa y el zorro no busca comida por ~1 hora del reloj): con todas, los zorros cazaban el doble por animal que con el día normal, casi no morían de hambre y en primavera llegaban a 1,5-1,6 veces; con 25%, cazan y mueren de hambre como con el día normal, después de cada auge quedan más conejos (0,9 veces los del día normal en vez de 0,7) y los zorros llegan a 1,2-1,3 veces (siguen naciendo más en esas horas). Coexisten 61 de 64, una diferencia que no es significativa (ver `sim/configs/experimentos/caza_dilatada.json`). Desde 2026-12-11, en esas horas los conejos con tiempo libre (comida y agua en 0,7 o más) se esconden en el arbusto con lugar más cercano y se quedan quietos ahí: en ~10 s (300 pasos) se desvanecen hasta no verse, para los zorros y en la pantalla (en el 3D, con un tramado), y en ~20 s dejan de vigilar: ya no ven a los zorros ni a ti, así que uno tranquilo se deja atrapar, y uno que recién llegó todavía te ve y huye. Si te acercas, el anillo del conejo al alcance y el aviso «E: atrapar (está escondido)» lo delatan. Junto a un arbusto, R lo revisa de cerca, como un zorro (desde 2026-12-11; `Simulation.PlayerChecksBush`): los conejos escondidos o dormidos ahí vuelven a verse y te ven en el acto, así que salen huyendo; un aviso dice cuántos había. Los zorros satisfechos pasean en vez de ir a tomar agua y, con hambre y sin presa a la vista, revisan arbustos: los conejos de un arbusto revisado vuelven a verse y a vigilar (`GameSession.AddBushHiding`: `dilatedHide` y `dilatedPatrol` con sus valores por defecto, si la configuración no los trae). Así los conejos pasan escondidos casi todo su tiempo libre, la caza cambia poco, los zorros nacen casi como con el día normal y coexisten 63 de 64 semillas; en esas horas nacen 38% menos conejos, y después de cada auge bajan más (0,7-0,8 veces los del día normal; ver `sim/configs/experimentos/arbustos_dilatados.json`). Antes todo iba ~10 veces más lento, el jugador también (caminaba ~27 px por segundo y el salto del 3D duraba ~6 s). A las 22:30 la línea del reloj avisa que hay que ir a dormir, y a las 23:00 el jugador se desmaya y pierde lo que llevaba: los conejos que cargaba se le escapan donde cayó (si cayó en un corral, quedan en el corral), y pierde las plantas sacadas, lo de los sacos (cosechas y semillas) y las cercas, comederos, bebederos y alimento que llevaba. Conserva las herramientas (la hoz no se vende) y las monedas. Junto al granero, Z (y Z otra vez para confirmar) lo hace dormir cuando quiera. Durmiendo, o desmayado, la simulación corre de fondo lo más rápido que puede hasta las 5:30 del cuarto día: cada ronda son 4 días, 1 vivido y 3 dormidos. Una pantalla oscura muestra los días que pasan; con `juego.json`, cada noche tarda ~1,7 s (lo que cuesta simular esos días: ~7.700 a 9.300 ticks por segundo; con las plantas creciendo en cada tick, `juego_plantas_cada_tick.json`, ~2 s; hasta el 2026-12-10, ~2,5 s. Antes de esa fecha, con la densidad de antes, `juego_denso.json`, la primera tardaba ~5,5 s y las siguientes ~4-5 s, y en el mapa de 72 × 72, `juego_mapa_72.json`, ~2,6 s y ~2-2,5 s). La noche se simula en otro hilo, sin esperar a la pantalla, y con las búsquedas de los animales y parte de la física repartidas en otros (`Simulation.UseHelperThreads`, que da exactamente lo mismo); mientras tanto, el mundo y el HUD se esconden bajo esa pantalla y vuelven como estaban al despertar. Antes la primera noche tardaba ~6 s. Despiertas frente a la puerta del granero, y un aviso dice cuántos conejos quedan en tus corrales: el comedero tiene que alcanzar para 3 días y medio (~4 porciones por conejo y día). Prendida de noche, amanece: la simulación corre hasta las 5:30, sin los días extra. Para partir con ella: la modalidad **Jornada** del menú de inicio, o `--jornada` (parte el día 3 a las 5:30). En el modo avanzado del menú de inicio se cambia cuánto dura una hora del día (`--minutes-per-hour <m>`, 1: el día dura 17,5 × m minutos, y el reloj va más lento o más rápido en la misma proporción; los animales y el jugador, siempre a 1×) y cuántos días pasan durmiendo además de la noche (`--sleep-days <n>`, 3; con 0, solo pasa la noche).

**Menú.** Esc abre el menú (no detiene el juego; para eso, P). Tiene el mapa, la jornada, las opciones de desarrollador y, al final, la vuelta al menú de inicio:

- **Ver todo el mapa:** el mapa grande muestra todos los seres, en vivo: las plantas como puntos chicos y los animales del color de su gen, con el borde de su especie (azul los conejos, rojo los depredadores). El minimapa muestra solo los animales, porque con las plantas no se distinguiría nada.
- **Gráficos:** a la derecha, los mismos gráficos del visor (población, comida a la vista, nacimientos y muertes, tono de color, variación de color expresada y oculta, etc.), con todo lo que pasó desde el día 1 de la simulación; G pasa al siguiente. El juego los anota siempre (medir cuesta ~2 ms cada 15 s de juego). A la izquierda, los genes, como en el visor: cómo se reparte cada gen en cada especie (la rueda de color, la dieta, la dispersión de semillas, la etapa, las manchas), con los alelos ocultos en tenue; H pasa al siguiente. El conejo al alcance (o el elegido para una pareja) se marca con un anillo, unido a su color oculto por una línea.

Opciones de línea de comandos (después de `--`): `--config <archivo.json>`, `--seed <n>` (1), `--advance-days <d>` (2,708: el día 3 a las 17), `--at <x>,<y>` (casilla donde parte; el granero va en la tierra más pobre a 20 casillas de ahí), `--auto-catch <n>` (atrapa los n conejos más cercanos, para pruebas), `--auto-farm <n>` (cosecha las n plantas maduras más cercanas y trasplanta una), `--auto-pen` (construye gratis un corral de 3 × 3 con comedero y bebedero cerca de donde parte, y suelta ahí los que atrapó), `--auto-pair` (con `--auto-pen`: empareja a dos y elige a un tercero), `--money <n>` (monedas al empezar), `--fences <n>` (tramos de cerca al empezar), `--shop` (abre la tienda del granero), `--inventory` (abre el inventario), `--controls` (abre los controles), `--script "<pasos>"` (al empezar, pasos separados por `;`, escribiendo los avisos en la consola: una tecla de acción como `G`, `3` o `C`; `at dx,dy`, el jugador al centro de la casilla dx, dy desde la de la izquierda frente a la puerta del granero; `face <grados>`, hacia dónde mira, 0 = este y 90 = sur; `walk <casillas>`, camina hacia adelante; `cruza`, el jugador va junto a la hija de cruza más cercana; `escondido [casillas]`, el jugador va a esas casillas (1,5) al este del conejo escondido en un arbusto que más se ve de los que no lo verían ahí (o del más cercano), mirándolo; `steps <n>`, la simulación corre n pasos como en el juego (en el día vivido de la jornada, dilatado); o `days <d>`, la simulación corre d días y dice cómo va la última planta sembrada: por ejemplo `"at 0,0;G;3;4;5;6;G;at 0,2;face 270;C"` compra 10 tramos, comedero, bebedero y alimento, y pone un tramo), `--move <dx>,<dy>` (después de lo demás, mueve al jugador dx, dy casillas: para probar el mapa lejos del corral), `--map` (abre el mapa), `--menu` (abre el menú), `--dev-map` y `--dev-charts` (activan las opciones de desarrollador), `--jornada` (prende la jornada; sin `--advance-days`, parte el día 3 a las 5:30), `--minutes-per-hour <m>` y `--sleep-days <n>` (el ritmo de la jornada y los días que pasan durmiendo), `--chart <n>` (el gráfico número n, desde 0), `--gene <nombre>` (el gen que se muestra) y `--screenshot <ruta.png>` (guarda una captura a los ~2,5 s, escribe cuántos conejos ven al jugador y cierra).

## Juego en 3D (prototipo)

La escena `Juego3D.tscn` es el mismo juego en 3D, con la cámara detrás del jugador. Se abre con `abrir_juego3d.bat` (primero el menú de inicio, con la vista 3D elegida), eligiendo 3D en el menú de inicio, desde VS Code con **F5** eligiendo **Juego 3D** (ver [Depurar desde VS Code](#depurar-desde-vs-code-f5)), o en el editor abriendo `Juego3D.tscn` y presionando **F6**. La lógica del juego es la misma del 2D (`GameSession`: atrapar, soltar, el granero, las cercas, los comederos y las parejas), y también la pantalla (`GameHud`); solo cambian el dibujo y cómo se camina.

| Tecla | Hace |
|---|---|
| WASD o flechas | Caminar, relativo a hacia dónde mira la cámara (no entra al agua) |
| Shift | Correr (2,5 veces más rápido) |
| Espacio | Saltar (solo se ve: la simulación no se entera) |
| X, 1-3, I, E, Q, T, V, G, C, F, B, R | Usar la herramienta (la hoz cosecha, la azada hace surcos), elegirla, inventario, atrapar, soltar, sacar y plantar, el granero, poner o sacar cercas, comedero, bebedero y elegir parejas, como en el 2D |
| Arrastrar con el mouse | Girar la cámara alrededor del jugador y subirla o bajarla |
| Rueda | Acercar o alejar la cámara (de 1,5 a 25 unidades) |
| P | Pausa |
| M, Esc, N, H | Mapa, menú, gráfico siguiente y gen siguiente, como en el 2D (el norte del mapa es hacia donde mira la cámara al empezar) |

- **Terreno:** una malla con la altura de la simulación (6 vértices por casilla) y una textura con los colores del original y la malla de suelo. El relieve se dibuja a 0,4 de su altura (`World3D.VerticalScale`): con la altura real, que llega a 8 casillas, los cerros quedan como murallas al lado del jugador. Lo que está sobre el suelo (un salto, una semilla que vuela) mantiene su altura real.
- **Agua:** un plano transparente al nivel del agua, con las olas del original en la luz (un shader).
- **Cielo:** el sol sale a las 6 por el este y se pone a las 18, como la luz del día de la simulación. De noche alumbra una luna azulada; al amanecer y al atardecer el horizonte se pone rojizo. La niebla esconde el horizonte.
- **Seres:** formas simples hechas de esferas, cajas y conos, como en el original. Las plantas crecen con su tamaño y se ven según cómo dispersan sus semillas: sin especializar, un tallo con tres hojas y una flor del color de su gen; las de fruto, una mata de frutilla (hojas de tres hojuelas) con su flor y sus frutos como frutillas rojas; las de abrojo, una mata de pasto con espigas del color de su gen (una más por abrojo); las de viento, un diente de león (roseta de hojas dentadas y una bola de semillas). Su cosecha crece mientras madura: cuatro frutillas que pasan de verde a rojo, espigas que crecen y se doran, y dos hojas de hortaliza que crecen y se avivan. Los que comen plantas son conejos y los que comen animales, depredadores de cuatro patas, del color de su gen y más gordos mientras más comidos; con codominancia, con manchas del color de su otro alelo (un shader, `Meshes3D.Spotted`). Los que están en su madriguera o metidos en un arbusto no se ven, y las madrigueras son montículos con un hoyo. Cada especie se dibuja en una sola llamada (MultiMesh), y entre un tick y otro los seres avanzan con su velocidad para que se vean fluidos a 60 cuadros por segundo.
- **Juego:** el conejo al alcance tiene un anillo blanco en el suelo (gris si está en su madriguera); los domesticados, uno dorado o del color de su pareja, y cada pareja está unida por una línea. El elegido para formar una pareja tiene marcas que giran a su alrededor. Los anillos se inclinan como el terreno. Los conejos que llevas asoman en el canasto de tu espalda.
- **Granja** (`Farm3D`): el granero es rojo con esquinas blancas, techo a dos aguas, un portón con su cruz y la ventana del pajar (`Meshes3D.Barn`); sus cimientos bajan bajo el suelo para que no flote en una pendiente. Cada tramo de cerca tiene un poste en cada punta y al medio, y dos travesaños que siguen el terreno. Los comederos se ven llenos según las porciones que les quedan, y los bebederos con agua. Mientras llevas tramos o mantienes C, el tramo que pondrías se ve transparente, y rojo si lo vas a sacar. Las cercas, comederos y bebederos son una sola malla que se arma de nuevo cuando cambian, repetida en las 3 × 3 copias del toro.
- **Cuevas:** una roca grande con la entrada oscura y, si hay depredadores durmiendo, "zZ" con cuántos son (`Caves3D`).
- **Bosques:** pinos de tronco y copa de tres pisos (uno o dos por casilla de bosque, siempre en los mismos lugares: `ForestDecor`) y arbustos de tres matas, con el suelo del bosque más oscuro. Los árboles que quedan entre la cámara y el jugador no se dibujan, para que el bosque no lo tape (`World3D.SeeThrough`).
- **Toro:** el terreno se repite en 3 × 3 copias y cada ser se pone en la copia más cercana al jugador, así que se camina por el borde sin costura. La niebla termina antes de que algo se vea dos veces.
- **Solo lo que se ve:** no se dibujan los seres, árboles, arbustos ni madrigueras que la niebla tapa del todo (más lejos de la cámara que donde termina) ni los que quedan fuera de lo que ve la cámara, salvo que su sombra caiga adentro (con el sol bajo, la de un árbol a un lado de la pantalla). Con la cámara cerca (5 unidades) baja de ~2,8 a ~2,1 ms por cuadro, y lejos (25), de ~6,5 a ~2,9 ms: antes se dibujaban todos los seres del mapa. Con `--screenshot` se escribe cuántos seres se dibujaron (`World3D.Drawn`) y cuántos conejos están en un arbusto.

Opciones de línea de comandos (después de `--`): las mismas del juego 2D (`GameOptions`), más `--yaw <grados>` (hacia dónde mira la cámara: 0 = este, 90 = sur), `--pitch <grados>` (cuánto mira hacia abajo), y `--distance <d>`.

## Estructura

```
godot/
  project.godot, Main.tscn   escena mínima: un nodo con Main.cs; el resto se arma por código
  Inicio.tscn                el menú de inicio del juego: un nodo con StartMenu.cs
  src/StartMenu.cs           menú de inicio: modalidad, vista y modo avanzado (configuración, ajustes, semilla, día...);
                             arma las opciones del juego (GameStart) y recuerda lo elegido
  Juego.tscn                 el prototipo del juego: un nodo con Game.cs
  src/GameSession.cs         lógica del juego, sin dibujo (2D y 3D): jugador, bolsa, granero y su tienda, cosecha con la hoz,
                             semillas, cercas, comederos, parejas, avisos, opciones (y la lista de teclas para los controles)
  src/Inventory.cs           la barra de herramientas y los sacos, que solo juntan clones idénticos
  src/ToolSlotView.cs        un espacio de la barra de herramientas (dibuja la hoz y la azada)
  src/GameHud.cs             pantalla del juego (2D y 3D): hora, ayuda, monedas, corral, bolsa, aviso, barra de
                             herramientas, minimapa, mapa (M), tienda del granero (G), inventario (I), controles y menú (Esc)
                             con las opciones de desarrollador; captura de --screenshot
  src/MapView.cs             mapa del juego: el mundo entero con el jugador al centro, el granero, los corrales, los
                             surcos y (desarrollador) los seres
  src/Game.cs                juego 2D: camina con el teclado y dibuja el mundo, la granja y el jugador
  src/PlayerView.cs          el jugador, los conejos que lleva y el anillo del que puede atrapar
  src/PenView.cs             la granja en 2D (granero, cercas, comederos, bebederos, el tramo que pondría C, la casilla
                             de la azada) y los anillos de los domesticados y de las hijas de cruza
  src/FurrowView.cs          los surcos en 2D, debajo de los seres (WorldView.AddGroundLayer)
  src/CaveView.cs            cuevas de hibernación en 2D (visor y juego): roca, entrada y cuántos duermen
  src/ForestDecor.cs         dónde van los árboles de los bosques (solo dibujo; los usan el 2D y el 3D)
  Juego3D.tscn               el prototipo del juego en 3D: un nodo con Game3D.cs
  src/Game3D.cs              juego 3D: camina relativo a la cámara, salta; cámara detrás del jugador
  src/World3D.cs             mundo en 3D: terreno, agua, cielo y luz según la hora, seres (MultiMesh)
  src/Meshes3D.cs            formas en 3D (conejo, depredador, tallo, flor, madriguera, cueva, árbol, arbusto, granero,
                             jugador, anillo) hechas de primitivas
  src/InstanceLayer3D.cs     muchas copias de una malla en una llamada (MultiMesh), llenadas en cada cuadro
  src/GameMarks3D.cs         marcas del juego en 3D: anillos, líneas de las parejas, el elegido, el canasto
  src/Farm3D.cs              la granja en 3D: granero, surcos, cercas, comederos que se llenan, bebederos, el tramo que
                             pondría C y la casilla de la azada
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
