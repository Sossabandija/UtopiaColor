# Visor 2D en Godot

Visor de la simulación de [`../sim`](../sim). El visor no tiene lógica propia: dibuja lo que calcula
`UtopiaSim.Core`, así que con la misma configuración y semilla ves exactamente la misma corrida que
produce la consola (`UtopiaSim.Headless`).

## Abrirlo

La forma más simple es con doble clic:

- **`abrir_visor.bat`**: compila y abre el visor directamente.
- **`abrir_editor.bat`**: abre el editor de Godot en este proyecto. En el editor no se ve nada porque la pantalla se arma por código; presiona **F5** (o ▶) para ejecutarlo.

Ambos buscan Godot en `Documentos\Godot_v4.6.3-stable_mono_win64\...`. Si lo mueves, define la variable de entorno `GODOT` con la ruta al `.exe`.

Desde el administrador de proyectos de Godot: *Importar* → `godot/project.godot` → *Editar* → **F5**.

### Depurar desde VS Code (F5)

Abre la carpeta del repo en VS Code y presiona **F5**: compila el visor y abre Godot con el depurador de C# conectado. Los breakpoints funcionan en `godot/src` y en la simulación (`sim/UtopiaSim.Core`). Requiere la extensión **C#** (`ms-dotnettools.csharp`); VS Code la sugiere al abrir el repo.

En la vista *Ejecutar y depurar* (Ctrl+Shift+D) hay tres opciones:

| Opción | Qué hace |
|---|---|
| **Visor Godot (debug)** | Abre el visor como siempre. |
| **Visor Godot: elegir configuración y semilla (debug)** | Pregunta la configuración (por defecto `ecosistema.json`) y la semilla antes de abrir. |
| **Consola: simulación (debug)** | Corre la simulación sin gráficos, 5 días de `ecosistema.json`, y guarda los resultados en `sim/runs/debug`. |

Las tres configuraciones están en `.vscode/launch.json`. Si Godot está en otra carpeta, cambia `"program"` en las dos opciones del visor. Ctrl+Shift+B solo compila.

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
  - Animales: flechas que apuntan hacia donde miran. El relleno es el color de su gen y el borde el de su especie. Más gordo = más lleno.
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
  - Con genética diploide, cada gen muestra también su alelo oculto (o "codominantes" si los dos dominan igual).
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

## Estructura

```
godot/
  project.godot, Main.tscn   escena mínima: un nodo con Main.cs; el resto se arma por código
  src/Main.cs                interfaz, velocidad, configuración, línea de comandos
  src/WorldView.cs           terreno, seres (MultiMesh: miles de seres en pocas llamadas), cámara, clic
  src/SelectionOverlay.cs    anillo, línea al objetivo y rango de visión del seleccionado
  src/TimeSeriesChart.cs     gráfico de curvas en el tiempo (población, comida, muertes, color)
  src/PopulationHistory.cs   poblaciones en el tiempo (cada 30 ticks)
  src/MetricsHistory.cs      mediciones de SimMetrics en el tiempo (cada 450 ticks)
  src/GeneView.cs            forma de un gen con los seres encima
  src/InspectorView.cs       ficha del ser seleccionado
  src/ConfigEditor.cs        panel de ajustes: los campos de SimConfig por reflexión, guardar como capa
  src/ConfigDocs.cs          ayuda de cada campo (los comentarios /// del núcleo, en UtopiaSim.Core.xml)
```
