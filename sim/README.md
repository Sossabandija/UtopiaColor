# UtopiaSim: núcleo de la simulación en C#

Port del simulador de Processing (en la raíz del repo) a una librería C# **sin dependencias de Godot**.
El mismo código corre en tres lugares:

- **`UtopiaSim.Headless`**: consola sin gráficos, para experimentos largos y por lotes. Guarda CSV.
- **`UtopiaSim.Tests`**: tests automáticos.
- **Godot** ([`../godot`](../godot)): el visor solo lee el estado de `Simulation`.

## Estructura

```
sim/
  configs/               original.json (reproduce el original), etapa.json (gen de etapa preferida),
                         etapa_refugio.json (etapa + refugio parcial de las plantas adultas),
                         dispersion.json (etapa_refugio + fruto, viento y abrojo + dieta de los herbívoros),
                         agua_madrigueras.json (dispersion + agua + 30 madrigueras fijas: base de diploide y cavar),
                         madrigueras_cavadas.json (agua_madrigueras + los herbívoros cavan más: base de arranque),
                         madrigueras_derrumbe.json (madrigueras_cavadas + se caen con el tiempo: base de hambre),
                         arranque_comidos.json (madrigueras_derrumbe + parten comidos y las presas llenan más: 14/16),
                         zona_basica.json (arranque_comidos + zona básica de dispersión: base de salir_de_la_zona),
                         frutos_tragados.json (arranque_comidos + frutos tragados con la planta: base de fruto_planta_comida),
                         colores_blanco.json (arranque_comidos + las tres especies parten en el blanco, ±0,1: 12/16),
                         madrigueras_epigenetica.json (colores_blanco + madrigueras a 6 casillas, de un color por 3 días y
                           que se caen y reponen rápido + mutación ×1,25 + epigenética del último bocado),
                         ventana_carnivoros.json (madrigueras_epigenetica + veda: rango amplio 0,3 solo con presas viejas),
                         madrigueras_color.json (colores_blanco + madrigueras de un color por 3 días + epigenética de una generación: 14/16; con los
                           demás valores como antes),
                         plantas_tierra.json (madrigueras_color + las plantas no crecen en el agua: 15/16),
                         ecosistema.json (lo que funciona o debe estar; hoy, plantas_tierra; queda así),
                         estaciones.json (plantas_tierra + verano, otoño, invierno y primavera de 12 días),
                         ecosistema2.json (el ecosistema con estaciones: 13/16),
                         invierno_cerros.json (estaciones + en invierno 0 plantas en las tierras bajas y 2 en los cerros),
                         marchitar_gradual.json (invierno_cerros + las que sobran se marchitan con vida media de 4 días),
                         color_frutos.json (marchitar_gradual + los frutos de las especializadas piden un color más cercano),
                         ecosistema3.json (hoy, color_frutos: 12/16),
                         mapa_grande.json (color_frutos en 51 × 51 casillas, con el doble de población inicial y de madrigueras),
                         suelo.json (mapa_grande + malla de suelo: 30% fértil, 40% cultivable, 30% estéril),
                         ecosistema4.json (hoy, suelo: 13/16),
                         suelo_pobre.json (suelo con 10% fértil, 40% cultivable y 50% estéril: ~1.500 plantas),
                         ecosistema5.json (suelo_pobre: 15/16),
                         ecosistema6.json (ecosistema5 en 72 × 72, con relieve y suelo más suaves y 65% estéril, para
                                           que haya zonas con pocos conejos: 12/16),
                         ecosistema7.json (ecosistema6 con carnívoros que hibernan en 4 cuevas en invierno),
                         ecosistema8.json (ecosistema7 con bosques, arbustos, lugares para dormir y semillas que
                                           llegan a la mitad de lejos: 9/16),
                         ecosistema9.json (ecosistema8 con carnívoros que solo hibernan con poca hambre: 28/32,
                                           contra 19/32 de ecosistema8),
                         ecosistema10.json (hoy, para el juego: ecosistema9 con dispersión por densidad en verano:
                                            los amontonados se van hacia donde hay menos de los suyos),
                         juego.json (ecosistema10 con conejos que le temen al jugador y llevan dos colores: diploides,
                                     con colores recesivos desde el inicio y ~15% manchados, de fondo blanco,
                                     la etapa preferida como el promedio de los dos alelos, y que van a la
                                     comida que más les rinde por el camino: foodChoice bestValue; con la
                                     cosecha y los precios del granero, y las plantas que caen desde la
                                     mitad del otoño: leadDays, sin eso, juego_sin_otono.json; y 5 zorros
                                     hibernando por cueva, con frío para los de afuera: hibernation, sin
                                     eso, juego_sin_frio.json)
    experimentos/        comparaciones de mecanismos (--compare)
    guardadas/           las que se guardan desde los ajustes del visor (capas sobre otra configuración)
  UtopiaSim.Core/
    Simulation.cs        el tick: necesidades → buscar objetivo → moverse → comer/beber/aparearse
    Genetics/            formas de los genes: DiskSpace (rueda de color) y PolygonSpace (línea, triángulo, cuadrado...)
    Config/SimConfig.cs  todos los parámetros (los valores por defecto son los del original)
    Config/ConfigLayer.cs  compara configuraciones y escribe una editada como capa ("extends" + solo lo que cambió)
    World/               terreno (toro con ruido periódico) y grilla espacial para búsquedas rápidas
    Creatures/           Creature, SpeciesDef, necesidades
  UtopiaSim.Headless/    programa de consola
  UtopiaSim.Tests/       tests
```

## Cómo correrlo

Requiere el SDK de .NET 8 o superior. Desde la carpeta `sim/`:

```bash
dotnet test                                    # corre los tests

# una corrida de 30 días con la configuración original
dotnet run -c Release --project UtopiaSim.Headless -- -d 30

# 20 corridas (semillas 1..20) de 100 días, guardando también los genes una vez al día
dotnet run -c Release --project UtopiaSim.Headless -- -c configs/etapa.json -d 100 -r 20 --genes

# comparar mecanismos: todas sus combinaciones, mismas semillas (ver "Comparar mecanismos")
dotnet run -c Release --project UtopiaSim.Headless -- --compare configs/experimentos/coexistencia.json

dotnet run -c Release --project UtopiaSim.Headless -- --help
```

Cada corrida es **reproducible**: la misma configuración y la misma semilla dan exactamente el mismo resultado.

## Qué guarda

En `runs/<config>-<fecha>/` (o la carpeta de `-o`):

| Archivo | Contenido |
|---|---|
| `populations.csv` | tick, día, luz y población de cada especie, cada 150 ticks (`--sample-every`) |
| `metrics.csv` | mediciones cada 450 ticks (`--metrics-every`); detalle abajo |
| `deaths.csv` | tabla de supervivencia: muertes por especie, causa, etapa y rango de edad |
| `prey_stage.csv` | tamaño (planta) o peso (animal) de las presas cuando fueron comidas |
| `genes.csv` | con `--genes`: cada ser, cada gen, una vez al día (para dibujar la rueda de color en el tiempo) |
| `summary.csv` | una fila por corrida: población final/mín/máx, día de extinción, nacimientos y muertes por causa |
| `config.json` | la configuración completa usada (con sus `extends` resueltos): basta para repetir la corrida |

### metrics.csv

Medir no cambia la corrida: las métricas no consumen números aleatorios, y hay un test que lo verifica.

| Columnas | Qué miden |
|---|---|
| `{especie}_pop` | población |
| `{especie}_births_per_day`, `{especie}_deaths_{causa}_per_day` | nacimientos y muertes por día en el intervalo. Causas: `starved` hambre, `dehydrated` sed, `eaten` comido, `crowded` semilla que cayó en una casilla llena, `seedling` brote que murió antes de establecerse, `drowned` semilla que cayó al agua (con `plant.drownInWater`), `withered` planta que sobraba en su casilla cuando una estación empezó a admitir menos (con `seasons`) |
| `{comedor}_food_visible` | presas que ve, en promedio, cada individuo (dentro de su visión; con cobertura, sin contar las escondidas en plantas más allá de `visibleTiles`) |
| `{comedor}_food_right_stage` | de esas, las que tienen el tamaño o peso justo: las podría comer si su color coincidiera |
| `{comedor}_food_edible` | las que de verdad puede comer |
| `{comedor}_food_color_dist` | distancia de color promedio a las presas que ve |
| `{especie}_{gen}_x/_y/_spread/_hue/_pos` | centro del gen en la especie, dispersión (distancia promedio al centro), tono del centro si el gen es la rueda y posición de 0 a 1 si es una línea (para el gen de etapa: 0 temprano, 1 tardío) |
| `{especie}_{gen}_{esquina}` | polígonos de 3 o más lados: peso de cada esquina en el centro de la especie (con `vertexNames`, por ejemplo `planta_dispersion_fruto`) |
| `{planta}_seeds_parent/_wind/_gut/_burr_per_day` | con dispersión: semillas soltadas por día según cómo llegaron (cayeron de la madre, viento, salieron de un estómago, cayeron de un abrojo) |
| `{planta}_seeds_digested`, `_fruits_eaten`, `_fruits_fallen`, `_burrs_attached`, `_burrs_fallen`, `_fruits_lost_with_plant` (`_per_day`) | semillas destruidas en estómagos, frutos comidos o caídos sin comer, abrojos pegados a un animal o caídos, frutos que se perdieron porque se comieron la planta entera |
| `{planta}_mode_basica` o `_mode_sin_especializar`, `_mode_{esquina}` | con dispersión: fracción de las plantas establecidas en cada zona del gen. Con zona básica (`specializeAt`), las que sueltan semilla básica (`basica`) y las que se especializaron en cada esquina. Sin ella (cada semilla sortea su modo), `sin_especializar` son las que están en el círculo del centro donde ningún modo pasa del 50% (el inscrito en el triángulo de los puntos medios), y cada esquina, las de fuera que más pesan en ella: las mismas zonas que marca el visor |
| `season` | con estaciones: cuál es (posición en `seasons.list`, desde 0) |
| `{especie}_in_refuge` | con refugio, madrigueras o cobertura: fracción de la especie que está a salvo (en su zona de refugio o dentro de una madriguera) |
| `{especie}_in_burrow`, `_burrow_use` | con madrigueras: fracción de la especie dentro de una madriguera, y fracción del cupo total reclamada (dentro o en camino) |
| `{especie}_in_cover` | con cobertura: fracción de la especie escondida en una planta grande |
| `{especie}_burrows`, `_burrows_dug_per_day`, `_burrows_collapsed_per_day` | especies que cavan: madrigueras en el mapa, cavadas y derrumbadas por día |
| `{especie}_burrows_dug_fleeing_per_day` | especies que cavan al huir (`fleeDigDays`): de las cavadas, las de emergencia, por día |
| `{especie}_burrows_aged_per_day`, `_ruins` | especies con `collapse`: madrigueras derrumbadas por el tiempo por día, y ruinas que todavía impiden cavar cerca |
| `tilled_tiles`, `tilled_extra_plants` | con tierra revuelta (`collapse.tilledSlots`): casillas con lugar extra para plantas, y cuántas plantas extra caben en total |
| `plants_fertile`, `plants_cultivable`, `plants_sterile`, `fill_fertile`, `fill_cultivable`, `fill_sterile` | con malla de suelo (`world.fertility`): plantas establecidas en cada suelo, y qué parte del lugar para plantas de ese suelo está ocupada (con la estación, las madrigueras, la tierra revuelta y los surcos, con sus lugares de cruza) |
| `furrows`, `{planta}_crossed_per_day`, `_hybrids` | con `world.furrows`: casillas con surco, hijas de cruza que nacieron y plantas híbridas vivas (hijas de cruza y las que nacen de sus semillas) |
| `{especie}_{gen}_hidden_spread`, `_allele_gap` | genética diploide: distancia promedio del alelo oculto al centro de lo que se expresa (compárese con `_spread`) y distancia promedio entre los dos alelos de cada individuo |
| `{planta}_selfed_per_day`, `_unpollinated_per_day` | plantas diploides: semillas autopolinizadas por falta de vecina, y semillas que no se formaron (con `selfing: false`) |
| `{especie}_hunts_failed_per_day` | con territorio: cazas fallidas por rivales cerca |

Para separar las causas del hambre: si `right_stage` es bajo, falla el tamaño; si `right_stage` es alto pero `edible` es bajo, falla el color.

En `deaths.csv`, la etapa `juvenile` significa que nunca se reprodujo (una planta que nunca soltó semilla) y `adult` que sí.

Con varias corridas, cada semilla queda en `seed-N/` y la consola muestra en cuántas sobrevivieron todas las especies.

## Configuraciones que heredan (`extends`)

Una configuración puede partir de otra y cambiar solo lo necesario:

```jsonc
{
  "extends": "original.json",   // ruta relativa a este archivo
  "world": { "maxPlantsPerTile": 4 },
  "species": [ { "name": "carnivoro", "digestDays": 0.5 } ]
}
```

- Los objetos se mezclan campo por campo.
- Las listas de especies y genes se mezclan **por nombre**: aquí solo cambia `digestDays` del carnívoro, y el resto queda como en `original.json`. Un nombre nuevo agrega una especie o un gen.
- Lo demás (números, textos, listas de números) se reemplaza. Un campo en `null` se borra.

El panel **Ajustes** del visor ([`../godot`](../godot/README.md#ajustes)) edita cualquier configuración y la guarda en `configs/guardadas/` escrita así: `"extends"` de la que partió y solo lo que cambió (`ConfigLayer`). Si los cambios no caben en una capa (por ejemplo, se quitó una estación, o un campo vuelve a `null` cuando su valor por defecto no lo es), la guarda completa. Antes de escribirla comprueba que al leerla dé exactamente lo editado.

## Mecanismos de coexistencia

Todos vienen apagados: sin ellos, la simulación es exactamente el original.

| Mecanismo | Configuración | Qué hace |
|---|---|---|
| **Brotes frágiles** | `plant.seedling` | Desde que aterriza hasta `untilSize`, el brote puede morir en cada tick (causa `seedling`). Riesgo por día = `riskPerDay` + `shadeRiskPerDay` × otras plantas en su casilla + `terrainRiskPerDay` × (1 − qué tan bien crece a esa altura). Una planta establecida ya no muere así: solo muere comida. Conviene subir `world.maxPlantsPerTile`, porque la sombra pasa a hacer de límite suave. |
| **Miedo al jugador** | `fearsPlayer` (especie, false) | Para el juego: la especie le teme al jugador (`Simulation.SetPlayer`) como a un depredador. Lo nota a `movement.visionTiles`, en su turno de re-buscar, si está más cerca que su depredador; con `needs.fleeNearTiles` y `fleeRangeTiles` le urge escapar y reacciona igual que ante un carnívoro: madriguera, cavar, esconderse en una planta, refugio o huir. Sin jugador (la consola, los experimentos) no cambia nada. Lo usa `juego.json`. |
| **Corrales** | `pen`: `capacityPerTile` (2), `breedMinFood` (0,8), `feedCalories` (0,35), `maxFeed` (100); para `BuildPen`: `sizeTiles` (3), `startFeed` (50) | Para el juego: el jugador pone tramos de cerca en los bordes de las casillas (`Simulation.AddFence`, `RemoveFence`, `FenceEdge`) y lo que queda encerrado por todos lados (por cercas o paredes de construcciones) es un corral (`Enclosures`; se arman de nuevo con cada cambio: las regiones de casillas que se conectan sin cruzar cercas, la más grande es afuera). Ningún animal cruza una cerca, aunque no encierre nada (se desliza a lo largo de ella), y los de adentro y los de afuera no se ven (ni para comer, ni para criar, ni para huir). Al cerrar un corral sus madrigueras se tapan, sus arbustos se sacan y los animales salvajes de adentro salen a la casilla de afuera más cercana. Comederos y bebederos los pone el jugador dentro de un corral (`PlaceFeeder`, `PlaceTrough`). Los de adentro beben de un bebedero de su corral (o del agua, si queda adentro), comen de un comedero de su corral una porción de `feedCalories` cuando les cabe entera (o las plantas de adentro si no hay comida), no cavan y solo crían con la pareja que eligió el jugador (`Simulation.Pair`, `Creature.Partner`; los dos en el mismo corral), cuando los dos tienen al menos `breedMinFood` de comida y su corral no está lleno (`capacityPerTile` por casilla). Un animal que el jugador suelta adentro, o que nace ahí, queda domesticado (`Creature.Domesticated`): no le teme al jugador. `BuildPen(tx, ty)` arma el corral cuadrado de antes (cercas, comedero y bebedero), para las pruebas. Sin cercas no cambia nada. |
| **Construcciones** | `Simulation.Build(tx, ty, w, h)` | Para el juego (el granero): en esas casillas se sacan las plantas, surcos, madrigueras y arbustos, los animales salen, no crece nada (`PlantCapacity` 0) y ningún animal entra. Sus paredes cierran corrales como las cercas. Sin construcciones no cambia nada. |
| **Surcos** | `world.furrows`: `minPlants` (2), `crossSlots` (1), `crossChance` (0,5); `natural`: `blobsPerFertileTile` (0,05), `minTiles` (1), `maxTiles` (3) | Para el juego: el jugador hace un surco en una casilla de tierra sin construcciones (`Simulation.MakeFurrow`, `FurrowProblem`) y lo deshace si no tiene plantas (`RemoveFurrow`, `RemoveFurrowProblem`). En un surco caben las plantas que cabrían sin él (suelo, estación, tierra revuelta, madrigueras), pero nunca menos de `minPlants`, en todas las estaciones: son los lugares comunes (`PlantCapacity`), para las semillas que caen y las que planta el jugador. Aparte tiene `crossSlots` lugares de cruza (`CrossSlots`, `CrossPlantsOnTile`, `CrossSlotFree`), que solo ocupa la hija de dos plantas de la casilla (`Creature.InCrossSlot`): una estéril con surco tiene 2 + 1, una con 3, 3 + 1. La del lugar de cruza no se marchita cuando la estación admite menos, da sombra a los brotes de su casilla y cuenta en `fill_*`; si el jugador la saca, al plantarla ocupa un lugar común. Un granero encima se lleva el surco. **Cruza**: cuando una planta plantada en un surco suelta una semilla, si queda un lugar de cruza libre y hay otra adulta de su especie en la casilla (la más cercana es el padre), con `crossChance` esa semilla es la hija de las dos y cae en un punto de la casilla, en el lugar de cruza, en vez de salir volando. La hija es diploide aunque su especie no lo sea (`Creature.Alleles`): una copia de cada gen de cada madre (de una que ya es diploide, una de sus dos al azar), cada una con la mutación de su especie, y se ve el promedio de las dos (`Expression.Incomplete`). Así, dos hermanas híbridas de A × B dan hijas AA, AB y BB en proporción 1 : 2 : 1. Las semillas de una híbrida, donde sea que caigan, siguen diploides: llevan sus dos copias, cada una con su mutación. La cosecha y las semillas cosechadas (`Genome`) recuerdan las dos copias, así que sembrarlas da clones híbridos. Con una especie diploide (`diploid`), la hija se hereda y se expresa como dice la especie. La cruza usa su propio generador al azar. **Surcos naturales** (`natural`, con `world.fertility`): al crear el mundo, manchas de `minTiles` a `maxTiles` casillas de tierra fértil pegadas por los lados (el tamaño, al azar), una cada 1/`blobsPerFertileTile` casillas fértiles de tierra; las manchas no se tocan entre sí, ni en diagonal. Son permanentes y usan su propio generador al azar: el terreno, el suelo y la población inicial no cambian. En el mapa del juego, con los valores de arriba, salen unas 20 manchas (37 a 47 casillas). Sin `world.furrows` valen los números de arriba; sin surcos no cambia nada. |
| **Granero** | `shop`: `startMoney` (20), `strawberriesPrice` (3), `wheatPrice` (4), `vegetablePrice` (5), `fencePrice` (4), `feederPrice` (30), `troughPrice` (30), `feedPrice` (8), `feedPortions` (25) | Los precios de la tienda del granero del juego (en monedas). La simulación no los usa. |
| **Plantas solo en tierra** | `plant.drownInWater` | Una semilla que cae bajo el nivel del agua no prende: muere ahogada (causa `drowned`). Las plantas iniciales se reparten solo en tierra; las que caían al agua se vuelven a sortear con un generador aparte, así que los animales parten igual. Sin esto, como el original, crecen en el agua (lentas por la altura). |
| **Modo rápido de plantas** | `world.plantUpdateEvery` (1) | Cada planta ya establecida se actualiza (crece, suelta semilla, riesgo de brote) una vez cada tantos ticks, con ese múltiplo de crecimiento, en su propio turno (según su número). Las semillas en vuelo se mueven en cada tick. Cambia las corridas, no lo que pasa en promedio; con 10, ~6-8% más rápido en `ecosistema4.json` (ver `experimentos/plantas_rapidas.json`). |
| **Malla de suelo** | `world.fertility`: `fertile` (0,3), `sterile` (0,3), `fertilePlants` (2), `cultivablePlants` (1), `sterilePlants` (0), `noiseFrequency` (0,12), `noiseOctaves` (3) | Cada casilla es fértil, cultivable o estéril, y caben en ella `fertilePlants`, `cultivablePlants` o `sterilePlants` plantas en vez de `world.maxPlantsPerTile`. Las clases salen de un ruido propio (manchas de unas 1/`noiseFrequency` casillas, sin relación con la altura), cortado para que, entre las casillas de tierra, la fracción `fertile` sea fértil, `sterile` estéril y el resto cultivable. Con estaciones, el suelo es lo que cabe en las que no fijan `maxPlantsPerTile` (verano y primavera), y una estación que lo fija no pasa de lo que da el suelo: caben min(estación, suelo), también en los cerros. La tierra revuelta se suma encima (también en las estériles) y las madrigueras restan su `plantSlots`. La población inicial de plantas parte solo donde cabe alguna. Usa su propio generador: el terreno y todo lo demás quedan igual. |
| **Estaciones** | `seasons`: `lengthDays` (12), `hillMinHeight` (0,7), `witherHalfLifeDays`, `list` (cada una: `name`, `maxPlantsPerTile`, `hillMaxPlantsPerTile`, `tilledLoss`, `leadDays`) | Las estaciones de `list` se suceden en orden, partiendo en la primera, cada una de `lengthDays` días, y se repiten. Cada una puede cambiar cuántas plantas caben por casilla: `maxPlantsPerTile` (si falta, `world.maxPlantsPerTile`) y, en los cerros (suelo a altura `hillMinHeight` o más), `hillMaxPlantsPerTile` (si falta, lo mismo que en el resto). Al comenzar una estación, en cada casilla con más plantas de las que ahora caben se marchitan las que sobran, al azar (causa `withered`); también las que sobraban por una madriguera (`plantSlots`). Con `witherHalfLifeDays`, en cambio, se marchitan de a poco: cada hora, cada planta que sobra se marchita con la probabilidad que da esa vida media (con 4 días, a los 4 días queda la mitad de las que sobraban); las semillas nuevas igual no prenden donde ya no caben. La tierra revuelta se suma en todas. Con `tilledLoss` (`fraction`, `allAbove`), durante la estación se va perdiendo: una revisión por día, de modo que al terminar la perdió (entera) esa fracción de las casillas que la tenían, y todas las que tenían más de `allAbove` plantas extra; las que sobran en esas casillas se marchitan. Con `leadDays` (si falta, 0), las plantas que caben en una estación rigen desde esos días antes de que empiece, al final de la anterior (con 6 en el invierno, las plantas empiezan a caer a mitad del otoño); lo demás de la estación (su nombre, la tierra revuelta que pierde, la hibernación) empieza como siempre; lo usa `juego.json` desde 2026-12-07 (sin él: `juego_sin_otono.json`; ver `experimentos/caida_otono.json`). Usa su propio generador. En `estaciones.json`: verano y primavera como siempre (2 por casilla), otoño con 1 salvo en los cerros (2) e invierno con 1 y pérdida de ~2/3 de la tierra revuelta (toda la de +3). |
| **Saciedad** | `digestDays` (especie animal) | Después de comer, no busca comida durante `digestDays` × calorías de esa comida. El hambre sigue corriendo. |
| **Pareja a distancia** | `mateRangeTiles` (especie animal) | Hasta qué distancia encuentra pareja. Por defecto es la visión (`movement.visionTiles`). |
| **Refugio** | `refuge` (especie presa) | Mientras la presa está donde el suelo tiene una altura entre `minHeight` y `maxHeight` (0 lo más bajo del mapa, 1 lo más alto), nadie se la puede comer. El agua llega a ≈ 0.3 con la configuración original: `{ "maxHeight": 0.3 }` es el agua y `{ "minHeight": 0.7 }` los cerros. Con `fleeToRefuge` (por defecto sí), al huir corre al punto de refugio más cercano. |
| **Madrigueras** | `burrows` (especie presa) | `count` sitios fijos en tierra seca, repartidos al azar con la semilla y separados al menos `minSpacingTiles`, donde caben `capacity` individuos cada uno. Al sentirse amenazado corre a la madriguera con cupo más cercana a menos de `searchTiles` y la reclama (el cupo cuenta a los que van en camino); si no hay ninguna, huye como siempre. Dentro (a menos de `enterTiles` del centro) nadie se lo puede comer. Sale cuando otra necesidad pesa más que el miedo. A diferencia del refugio, protege a un número fijo: con muchos herbívoros casi todos quedan afuera; con pocos caben todos. `minHeight`/`maxHeight` limitan dónde se cavan. Se reparten con su propio generador: activarlas no cambia el mapa ni la población inicial. Con `dig`, la especie cava las suyas: un animal que duerme en tierra seca, sin otra madriguera a menos de `minSpacingTiles`, hace una donde está tras `digDays` de sueño (si se mueve, empieza de nuevo), hasta `maxCount` en el mapa; las que nadie reclama en `abandonDays` se derrumban (también las iniciales). Con `dig`, `count` puede ser 0. Con `dig.fleeDigDays`, también cava al huir: si no consiguió madriguera con cupo y el depredador está a más de `fleeSafeTiles` (2), se detiene a cavar una de emergencia donde está y al terminarla se mete; si el depredador se acerca, deja de cavar y arranca. Con `maxColorDistance`, la madriguera es de un solo color: el primero que la reclama le fija su color (gen `colorGene`, por defecto `color`) y solo entran los que estén a esa distancia o menos; vacía, pierde el color. Con `plantSlots`, en su casilla caben esas plantas menos (las que ya están no mueren; solo baja el cupo para las semillas nuevas). Con `collapse`: `halfLifeDays` = vida media (cada madriguera, también las iniciales, dura un tiempo al azar; la mitad se cae antes de ese plazo) y al caerse salen los que estaban dentro; cualquier derrumbe (por tiempo o por abandono) deja una ruina que impide cavar a menos de `minSpacingTiles` durante `ruinDays`, y tierra revuelta: en su casilla caben `tilledSlots` plantas más, acumulable hasta `maxTilledSlots` (para siempre). Cada parte está apagada por defecto. |
| **Hibernación** | `hibernation` (animal): `season` (invierno), `wakeSeason` (primavera), `wakeDay` (4), `caves` (4), `capacity` (20), `hibernateCapacity` (null = `capacity`), `enterTiles` (0,5), `minFood` (null), `cold` (null; `factor` 2, `rampDays` 6) | Requiere estaciones. Desde que empieza `season`, cada uno reclama la cueva más cercana con cupo (el cupo cuenta a los que van en camino), en su turno de re-buscar, y va hacia ella antes que cualquier necesidad; si no hay cupo, sigue como siempre y vuelve a probar en su próximo turno. Al llegar (a menos de `enterTiles`) duerme adentro, fuera del mundo: nadie lo ve, no se mueve ni gasta sus necesidades, pero sigue contando en la población (`Simulation.Hibernating`). Todos salen el día `wakeDay` de `wakeSeason`, junto a su cueva (los que iban en camino siguen como siempre); nunca antes de que llegue `season` por primera vez. Hay `caves` cuevas, en cerros (`seasons.hillMinHeight`) si hay suficientes, cada una en el mejor de 64 lugares al azar (el más lejos de las que ya hay). Usa su propio generador para ubicarlas: activarla no cambia el mapa ni la población inicial. Con `minFood`, solo va a hibernar (reclama, camina y entra) con la comida en `minFood` o más: con más hambre sigue como siempre (caza) hasta comer, y si le da hambre en el camino suelta la cueva. Con `hibernateCapacity` menor que `capacity`, en cada cueva hibernan a lo más esos; el resto del cupo queda para dormir con `sleep` (`Cave.HibernateCapacity`). **Frío** (`cold`, desde 2026-12-07): durante `season`, a los que no están en una cueva (hibernando, o durmiendo en una con `sleep`) la comida les baja más rápido: lo normal por un factor que parte en 1 al empezar la estación y sube parejo hasta `factor` a los `rampDays` días, y ahí se queda hasta que termina (`Simulation.ColdFactor`). Durmiendo, por el mismo factor lo que diga `sleep` (con `drainFactor` 0, nada). Sin `cold`, nada cambia. Lo usa `juego.json` desde 2026-12-07: `hibernateCapacity` 5 y `cold` con `factor` 2 en 6 días (sin ellos: `juego_sin_frio.json`; ver `experimentos/frio_zorros.json`). |
| **Bosques** | `world.forest`: `fraction` (0,2), `noiseFrequency` (0,06), `noiseOctaves` (3), `visionTiles` (3), `bushesPerForestTile` (0,1), `bushesPerOpenTile` (0,01), `bushCapacity` (10), `bushEnterTiles` (0,3) | La fracción `fraction` de la tierra es bosque, en manchas de un ruido propio (de unas 1/`noiseFrequency` casillas). En el bosque se ve menos: un animal que está en el bosque ve hasta `visionTiles`, y a uno que está en el bosque se lo ve también solo hasta `visionTiles`, al buscar comida y al ver a su depredador o al jugador (la búsqueda de pareja no cambia). Hay arbustos, en promedio `bushesPerForestTile` por casilla de bosque y `bushesPerOpenTile` por casilla de tierra afuera, donde duermen hasta `bushCapacity` animales (`sleep`); no protegen de nada. Una especie puede tener su propia visión en el bosque (`forestVisionTiles`, animal): la usa estando en el bosque y al mirar hacia adentro desde afuera. Los árboles son solo del dibujo. Usa su propio generador: activarlo no cambia el mapa ni la población inicial (`Simulation.IsForestTile`, `InForest`, `VisionOf`, `Bushes`). |
| **Madrigueras en el bosque** | `burrows.forestSpacingTiles` | Con bosques: la distancia mínima de una madriguera nueva en el bosque a las demás (y a las ruinas), en vez de `minSpacingTiles`. Así pueden quedar más juntas en el bosque que afuera. |
| **Dormir en un lugar** | `sleep` (animal): `places` (bush, burrow, forest), `searchTiles` (8), `forceAt` (0,65), `noDrainIn` (bush, burrow), `drainFactor` (0), `otherDrainFactor` (1), `hours` (null), `windDownHours` (1,5), `depth` (null = `needs.caps`) | Cuando el sueño pasa a ser su necesidad más urgente, va a dormir al arbusto, madriguera suya o cueva suya (`hibernation`) con cupo más cercano de los de `places`, a menos de `searchTiles` (reclamarlo ocupa su cupo); si no hay, al bosque más cercano a esa distancia, si `forest` está en `places`. Al llegar se duerme y no se mueve hasta que otra necesidad pese más (`Creature.Asleep`, `SleepPlace`). Si no hay ningún lugar a su alcance, o si el sueño baja a `forceAt` o menos antes de llegar (con `needs.caps` 0,6, 0,65 es hacia las 21:20), duerme donde está. Dormido en un lugar de `noDrainIn`, la comida y la sed le bajan a `drainFactor` de lo normal (0 = no le bajan). En una madriguera está protegido como siempre; en un arbusto o en el bosque, no (en el bosque solo se lo ve de cerca). Si lo despierta el miedo dentro de su madriguera, se queda escondido en ella. Con `sleep`, cava (`burrows.dig`) solo dormido. En el corral duerme donde está. Las cuevas comparten su cupo con los que hibernan; hibernar tiene prioridad. Dormido en otra parte (al aire libre, o en un lugar que no está en `noDrainIn`), la comida y la sed le bajan a `otherDrainFactor` de lo normal. **Horario** (`hours`, desde 2026-12-07): pares desde, hasta en horas del día (`[10, 16]`, o `[10, 16, 0, 3]` con dos tramos; un tramo puede cruzar la medianoche). Con horario, el sueño no sigue la luz: vale `depth` dentro de un tramo, baja parejo de 1 a `depth` en las `windDownHours` anteriores (le da sueño y va a su lugar) y vale 1 el resto del día (despierta al terminar el tramo). Con `forceAt` menor que `depth`, nunca se duerme en el camino. Un `depth` bajo el tope de las ganas de pareja (`needs.caps`, 0,6) hace que el sueño les gane: con 0,6 empatan, y en el empate gana la pareja. Lo que pide "de día" (`explore`, `idleWander`) pasa a ser "en sus horas despierto". Sin `hours`, todo como antes. `Simulation.Hour` es la hora del día (el tick 0 es medianoche). Lo usa `juego.json` desde 2026-12-07: conejos de 10 a 16 y zorros de 8 a 17 (sin horario: `juego_sin_horario.json`; ver `experimentos/horario.json`). |
| **Memoria de comida** | `foodMemory` (animal): `days` (1), `bias` (0,75), `forgetTiles` (1) | Cada vez que busca comida y la ve, recuerda dónde estaba (`Creature.FoodMemory`, `FoodMemoryTick`). Con hambre y sin comida a la vista, en cada turno de deambular (cada `tickBucketCount` ticks) va hacia ese lugar con probabilidad `bias`: gira hacia allá y avanza, a la aceleración de deambular. Si no, deambula al azar como siempre. Lo olvida a los `days` días, o al llegar a `forgetTiles` del lugar sin ver nada. |
| **Rumbo al deambular** | `wanderGene` (animal): un gen de disco | Al deambular (con hambre o buscando pareja, sin nada a la vista), en cada turno sigue su rumbo con probabilidad igual a la distancia del gen al centro del disco; la dirección del gen es el rumbo. En el centro deambula al azar como siempre. Con `foodMemory`, lo recordado va primero. Se hereda y muta como los demás genes; con `diploid`, el rumbo tiene dominante y recesivo. |
| **Saciedad con tope** | `digestMinFood` (animal, 0) | La saciedad (`digestDays`) se corta si la comida baja de esto: con hambre vuelve a buscar comida aunque no haya terminado de digerir. Con 0, como antes: saciado no come aunque se le acabe la comida. |
| **Esperar para criar** | `breedCooldownDays` (animal, 0) | Después de tener una cría, los dos padres no crían en estos días: no buscan pareja ni aceptan a quien los busca (`Creature.BreedReadyTick`). |
| **Deambular sin nada urgente** | `idleWander` (animal): `seasons` ([] = todo el año), `minRest` (0,9) | De día (el sueño en `minRest` o más), si lo más urgente es descansar, deambula en vez de quedarse quieto o ir a dormir, solo en esas estaciones. Con `foodMemory`, en su turno de re-buscar se fija si ve comida y la recuerda. |
| **Excursiones** | `explore` (animal): `seasons` ([] = todo el año), `perDay` (1), `distanceTiles` (10), `minFood` (0,5), `minRest` (0,9), `crowdMin` (null), `crowdRadiusTiles` (3), `towardEmpty` (false) | De día (el sueño en `minRest` o más), en esas estaciones y con la comida y el agua en `minFood` o más, en cada turno de re-buscar empieza una excursión con probabilidad `perDay` por día: camina a un punto en tierra a `distanceTiles` en una dirección al azar (`TargetKind.Explore`), antes que la comida, la pareja o el descanso. La deja al llegar (a 1 casilla), con peligro, hambre, sed, al atardecer o fuera de estación. Para que recorran el mapa y pasen por zonas sin comida. Dispersión por densidad: con `crowdMin`, solo sale si tiene más de esos de su especie a `crowdRadiusTiles`; con `towardEmpty`, de 8 direcciones va a la que tiene menos de los suyos al llegar. |
| **Cosecha** | `plant.harvest`: `afterAdultDays` (1), `ripenDays` (2), `minRipeness` (0,2), `earlySeedChance` (0,1), `extraSeedChance` (0,2) | Para el juego. Una planta es adulta desde que suelta su primera semilla (`Creature.FirstSeedTick`); `afterAdultDays` después pasa a ser cosechable y su cosecha madura en `ripenDays`. Qué da depende de su especialización en dispersión (`Simulation.HarvestKindOf`, por `DispersalZone`): fruto → frutillas (al cosecharlas vuelven a madurar desde cero), abrojo → trigo, sin especializar (o sin `plant.dispersal`) → hortaliza (trigo y hortaliza se llevan la planta, sin contar como muerte), viento → nada. Solo lleva la cuenta: sin el jugador la simulación es la misma (`HarvestTests`). El jugador cosecha (`Harvest`) desde `minRipeness` de madurez (`CanHarvest`); cuánto vale y las semillas que da (con `earlySeedChance` si no maduró del todo; madura, una segura y con `extraSeedChance` otra) los decide el juego, saca una planta (`Uproot`: sale del mundo con su tamaño, frutos, abrojos y cosecha) y la planta en otro lado (`Replant`; `PlantProblem` dice por qué no: en el agua, o donde ya no caben más plantas). Lo usa `juego.json`. La cosecha y las semillas recuerdan su planta (`Genome.Of`: genes, alelos y cómo los expresa; dos genomas son iguales solo si son clones exactos) y `Sow(genome, x, y)` planta un clon exacto, sin el leve cambio de las semillas de la naturaleza, que empieza como una semilla recién caída (no cuenta como nacimiento ni usa números al azar). |
| **Qué comer** | `foodChoice` (animal): `nearest` (por defecto), `bestValue` | Con `nearest`, al buscar comida va a lo más cercano que vea y le dé algo, aunque sea casi nada. Con `bestValue`, de lo que ve elige lo que más calorías le da por cada px de camino (a lo menos `movement.collisionDistancePx`), y no va por lo que le da menos de lo que gasta en llegar: la comida que pierde caminando (`needRates` de comida × `needs.rateScale` por tick, a su velocidad con el hambre que tiene). Con empate, lo más cercano. Las reglas de vista (bosque, arbustos, corral) son las mismas. |
| **Alcance de las semillas** | `plant.seedRangeFactor` (1) | Multiplica la velocidad con que sale disparada toda semilla: la normal, la de viento, la que sale de un estómago o de un abrojo, y cada rebote. Con 1, como el original: la mitad cae a menos de ~2,5 casillas de donde nace, pero los rebotes llevan a una de cada diez a más de ~7 y a algunas a más de 20 (las de viento, más lejos). Con 0,5, todo a la mitad. |
| **Cobertura** | `cover` (especie presa) | Las plantas de tamaño ≥ `minPlantSize` esconden hasta `capacity` animales cada una. Al sentirse amenazado, si no consiguió madriguera y el depredador todavía está a más de `visibleTiles`, corre a la planta grande con cupo más cercana a menos de `searchTiles`; si el depredador ya está a `visibleTiles` o menos, esconderse no sirve y sale arrancando. Escondido (a menos de `enterTiles` de la planta) se queda quieto y un cazador solo lo ve a `visibleTiles` o menos, en vez de a toda su visión. No es invulnerable: si el cazador se acerca, lo caza igual. Si se comen la planta o se achica, queda al descubierto. Orden al huir: madriguera, planta, zona de refugio; si no hay ninguna, se aleja del depredador. En `experimentos/cobertura.json` no ayudó en ninguna combinación: reemplaza al agua, que protege más, y al arranque deja a los carnívoros sin presas a la vista. |
| **Variación inicial por gen** | `initialJitterByGene` (especie) | La población inicial se reparte alrededor de `initialGenes` con `initialJitter` (salto máximo 0,1); con `initialJitterByGene`, algunos genes usan otro salto, por ejemplo `{ "dispersion": { "maxStep": 0.6 } }` para que las plantas partan con dispersiones variadas. El salto es `maxStep × U^exponent` en dirección al azar: con exponente 0,5 la población queda repartida parejo (por área) en un círculo de radio `maxStep`; con 1, amontonada hacia el centro. Con genética diploide, el segundo alelo usa la misma variación. |
| **Epigenética del último bocado** | `epigenetics` (animal): `gene` ("color"), `strength`, `heritable` | Cada animal recuerda el valor del gen (el color) de lo último que comió: una planta, un fruto o una presa. Su cría nace, después de la mutación, con ese gen corrido `strength` del camino hacia ese valor (si hereda de los dos padres, hacia el promedio de lo que comieron). Por defecto dura una generación: la cría lo muestra, pero a sus crías les pasa el gen sin correr. Con `heritable: true` (y sin diploide) el corrimiento se hereda y se acumula: es una fuerza que siempre empuja hacia el color de la comida, y con `strength` 0,05 dejaba la variación de color de herbívoros y carnívoros en ~0,15 (sin ella, ~0,45 los herbívoros y ~0,26 los carnívoros al día 100). |
| **Ventana de presas propia** | `predationHalfWidth` (animal) | Reemplaza a `predation.halfWidth` para esa especie: más ancha, come presas de más pesos y, como la distancia de color angosta la ventana en proporción, de colores más lejanos. En el ecosistema, los carnívoros con 0,3 (`ventana_carnivoros.json`). |
| **Color de madriguera por un tiempo** | `burrows.colorLockDays` | Con `maxColorDistance`: el color que fija el primero es su posesión por esos días, aunque la madriguera se vacíe entretanto; después queda abierta aunque siga ocupada (nadie sale) y el próximo que la reclama le fija el suyo. Sin esto, dura hasta que queda vacía (y pestañea: en el ecosistema, ~360 cambios de color al día entre 48 madrigueras, contra ~11 con 3 días). |
| **Veda de presas jóvenes** | `oldPrey` (animal): `halfWidth`, `minAgeDays` | Con presas de `minAgeDays` o más (viejas), la ventana de presas se ensancha a `halfWidth`; las más jóvenes solo se cazan con la ventana normal. En el ecosistema, los carnívoros: 0,3 con herbívoros de 1 día o más (cuando empiezan a poder criar), 0,21 con los más jóvenes (`ventana_carnivoros.json`). |
| **Criar bien comidos** | `breedMinFood` (especie animal) | Solo cría con al menos esa comida: con menos, no busca pareja ni acepta a quien lo busca. 0 = siempre, como el original. Tener una cría le quita a cada padre 1/3 de su comida y la cría recibe 1/3 de la suma, así que con 0,7 las crías nacen con al menos ~0,47. |
| **Comida inicial** | `initialFood` (especie animal) | La población inicial parte con esa comida (1 = recién comidos) en vez de al azar entre 1/3 y 2/3. El sorteo se hace igual, así que todo lo demás parte exactamente igual. Ojo: el peso es la comida, así que una presa llena queda fuera de la ventana de sus cazadores hasta que le vuelve el hambre. |
| **Llegada tardía** | `arrivalDay` (especie) | Su población inicial (`initialCount`, repartida al azar) aparece ese día en vez de al comienzo. Antes de llegar no cuenta como extinta (ni en `--compare` ni en el visor). Si es la última especie de la lista (como los carnívoros), las demás parten exactamente igual. |
| **Territorio** | `territory` (especie animal) | Rivales = otros de su especie a menos de `radiusTiles`. Con `maxRivalsToBreed`, si tiene más rivales que eso cerca no cría (se revisa cada 20 ticks). Con `interference` > 0, al alcanzar a una presa la caza resulta con probabilidad 1 / (1 + interference × (rivales − tolerance)); si falla, la presa escapa y espera `failCooldownDays`. Ojo: en las pruebas, la interferencia en la caza mató de hambre a los carnívoros, porque se juntan donde están las presas. |

## Dispersión de semillas (gen triangular)

Con `plant.dispersal`, un gen triangular reparte la reproducción de la planta entre tres modos, uno por esquina:

| Esquina | Modo | Qué pasa |
|---|---|---|
| 0 | **fruto** (endozoocoria) | La adulta cuelga un fruto con varias semillas. Un animal con gen de dieta se lo come **sin matar a la planta**. Cada semilla sobrevive al estómago con probabilidad igual a la dieta del animal, y las que sobreviven salen juntas `transitDays` después, donde esté el animal. |
| 1 | **viento** (anemocoria) | La semilla sale disparada hasta `maxRangeFactor` veces más lejos. |
| 2 | **abrojo** (epizoocoria) | La adulta tiene un abrojo con varias semillas que se pega al primer animal que la toca, de cualquier especie. El animal suelta una semilla cada `dropEveryDays`. |

- **Cómo se elige el modo:** cada vez que la planta se reproduce, sortea el modo usando los pesos de su gen como probabilidades.
- **La intensidad crece con el peso:** alcance del viento y semillas por fruto o abrojo = mínimo + (máximo − mínimo) × peso^`exponent`. Con `exponent` > 1 las mezclas rinden poco y conviene especializarse en una esquina; con borde `clamp`, salir de una esquina es difícil.
- **Fruto o abrojo sin dueño:** si la planta ya tiene el máximo (`maxOnPlant`), el más viejo cae bajo la madre como semilla normal.
- **Modo sin bloque:** un modo cuyo bloque (`wind`, `fruit`, `burr`) falta produce una semilla normal. Así se puede probar cada modo por separado.
- **Semillas que resisten (opcional):** cada semilla sobrevive al estómago con base + (1 − base) × dieta del animal, donde base = `fruit.minSeedSurvival` + `fruit.seedToughness` × intensidad del fruto de la planta (0 sin peso en la esquina del fruto, 1 en la esquina; hasta 1). Con las dos en 0, como siempre: sobrevive con probabilidad igual a la dieta. Con `seedToughness`, las plantas más especializadas en fruto tienen semillas más duras y hasta un folívoro deja pasar algunas.
- **Especializadas, más difíciles de comer (`dispersal.specializedDefense`, 0 a 1):** la ventana de presas de quien se quiere comer la planta entera se multiplica por 1 − `specializedDefense` × especialización. La especialización va de 0 en el centro del gen a 1 en una esquina: (peso de la esquina que más pesa − 1/3) / (2/3), o con `specializeAt` la intensidad de su modo. Con 1, una planta en una esquina no se puede comer entera. Los frutos se comen igual. 0 = apagado.
- **Especializadas, con rango de color más estrecho (`dispersal.specializedColorNarrowing` y `specializedFruitColorNarrowing`):** la distancia de color entre quien se la come y la planta cuenta 1 + valor × especialización veces: para comerla entera (en la ventana de presas) y para sus frutos (contra `fruit.maxColorDistance`). Con 1, una planta en una esquina necesita un animal a la mitad de distancia de color. Las calorías no dependen del color; como un herbívoro va a la comida comestible más cercana, esto cambia tanto lo que elige como lo que puede comer. 0 = apagado.
- **Frutos de una planta comida entera (`fruit.onPlantEaten`):** `lost` (por defecto) = se pierden; `fall` = caen ahí y cada fruto queda como una semilla normal (la planta murió y dejó lugar); `swallowed` = el animal se los traga con la planta y sus semillas pasan por su estómago como si hubiera comido los frutos.
- **Zona básica (`specializeAt`, opcional):** en vez de sortear, si ninguna esquina pesa más que `specializeAt`, la planta suelta semillas básicas (caen cerca de la madre). Fuera de esa zona usa siempre el modo de su esquina dominante, con intensidad = ((peso − `specializeAt`) / (1 − `specializeAt`))^`exponent`: casi básica en el borde de la zona, máxima en la esquina. Con 0,5 la zona básica es el triángulo central que une los puntos medios de los lados; con más, un hexágono más grande. Como dentro de la zona el gen no se nota, las plantas que parten en el centro solo salen por deriva.

```jsonc
"genes": [ { "name": "dispersion", "shape": "polygon", "sides": 3, "boundary": "clamp", "vertexNames": ["fruto", "viento", "abrojo"] } ],
...
"plant": { "dispersal": { "gene": "dispersion", "exponent": 2,
  "wind":  { "maxRangeFactor": 4 },
  "fruit": { "maxSeeds": 6, "calories": 0.5, "maxColorDistance": 0.6, "transitDays": 0.1, "maxOnPlant": 3 },
  "burr":  { "maxSeeds": 4, "dropEveryDays": 0.05, "maxOnPlant": 2 } } }
```

### Gen de dieta (fructosa contra celulosa)

Con `"dietGene": "dieta"` (un gen línea), un animal puede comer frutos:

| Dieta | Planta entera | Fruto | Semillas del fruto |
|---|---|---|---|
| 0 = folívoro (celulosa) | todas las calorías | no lo come | — |
| 1 = frugívoro (fructosa) | ninguna | todas las calorías | pasan intactas |
| entre medio | × (1 − dieta)^`dietExponent` | × dieta^`dietExponent` | sobrevive cada una con probabilidad = dieta |

- **Qué come:** al llegar a una planta, el animal come lo que le dé más calorías. A qué planta va depende de `foodChoice`: con `nearest` va a la más cercana aunque solo le dé frutos de casi nada (un conejo con dieta 0,04 saca 0,02 de un fruto); con `bestValue`, a la que más le rinde por el camino (`experimentos/frutos.json`).
- **Color:** el fruto solo se come si el color de la planta está a lo más a `maxColorDistance` del color del animal. A la planta le conviene parecerse a sus frugívoros y alejarse de los folívoros.
- **`dietExponent` > 1:** el generalista saca menos de ambas cosas, y conviene especializarse.

## Comparar mecanismos

`--compare <experimento.json>` corre **todas las combinaciones** de los mecanismos de un experimento (con 4 mecanismos son 16 variantes) con las mismas semillas, y cuenta en cuántas corridas coexisten todas las especies hasta el final. Cada corrida se detiene en su primera extinción, porque para esta pregunta no hace falta seguir.

```jsonc
// configs/experimentos/coexistencia.json (resumido)
{
  "base": "../original.json",
  "days": 100, "runs": 16, "firstSeed": 1,
  "mechanisms": {
    "saciedad": { "species": [ { "name": "carnivoro", "digestDays": 0.5 } ] },
    "pareja":   { "species": [ { "name": "carnivoro", "mateRangeTiles": 18 } ] }
  }
}
```

Experimentos incluidos:

- `coexistencia.json`: los tres mecanismos más "inicio" (1.000 plantas iniciales). Ninguna combinación coexiste 100 días.
- `refugio_adultas.json`: los mismos mecanismos más "adultas", donde la planta baja a 0.75 al soltar semilla en vez de 0.5 y queda fuera de la ventana comestible. Con el refugio, la saciedad y la pareja a distancia sí ayudan.
- `dispersion.json`: sobre `etapa_refugio.json`, cada modo de dispersión (viento, fruto, abrojo) por separado y combinados.
- `depredadores.json`: sobre `dispersion.json`, refugio de los herbívoros en el agua y territorio de cría de los carnívoros.
- `madrigueras.json`: sobre `dispersion.json`, refugio en el agua contra madrigueras con cupo (30 de 2 lugares).
- `cobertura.json`: sobre `dispersion.json`, todas las combinaciones de agua, madrigueras y cobertura en plantas grandes.
- `diploide.json`: sobre `agua_madrigueras.json`, genética diploide en las plantas, en los herbívoros y en ambos.
- `cavar.json`: sobre `agua_madrigueras.json`, madrigueras cavadas por los herbívoros (con tope de 30 o de 300) contra las 30 fijas.
- `cavar_huyendo.json`: sobre `madrigueras_cavadas.json`, parten 6 madrigueras de 4 lugares y los herbívoros también cavan al huir (`huida`), madrigueras de un solo color (`color`) y una planta menos en su casilla (`casilla`). Ninguna supera a la base (12/16): el arranque de los carnívoros falla igual en ~30% de las semillas, y con cupo 4 se esconden más herbívoros y los carnívoros pasan hambre después. El color no cambia la coexistencia, pero baja a la mitad la variación de color de los herbívoros.
- `derrumbe.json`: sobre `madrigueras_cavadas.json`, madrigueras que se caen con vida media de 30 días y dejan ruinas por 15 días (`derrumbe`), y tierra revuelta donde se caen (`tierra`). Sin efecto claro sobre la coexistencia (10-12/16; lo que decide sigue siendo el arranque). Con derrumbe hay ~60 madrigueras en vez de ~90 y se esconden menos; con las dos, ~8% más plantas.
- `dispersion_basica.json`: sobre `arranque_comidos.json`, plantas que parten con semilla básica y se especializan solo lejos del centro del triángulo (`specializeAt` 0,5). Empeora mucho: 3/16 (base 14/16). Sin frutos al comienzo los herbívoros se quedan sin su comida principal y los carnívoros caen entre los días 15 y 27. Las plantas salen de la zona por deriva, pero lento (el día 25, 82-99% sigue básica), y se especializan en viento o abrojo, casi nunca en fruto.
- `salir_de_la_zona.json`: sobre `zona_basica.json`, cómo hacer que las plantas salgan antes de la zona básica: zona más chica (`specializeAt` 0,4), más variedad inicial en el gen de dispersión (`initialJitterByGene`) y semillas que resisten el estómago. Zona chica + variedad: 10/16 (zona 0,5: 3/16; sin zona: 14/16); la especialización en fruto sigue siendo rara.
- `fruto_planta_comida.json`: sobre `frutos_tragados.json` (frutos tragados con la planta), frutos que caen ahí como semillas (`caen`) y semillas más duras mientras más especializada en fruto esté la planta (`dureza`, `seedToughness` 0,6). Sin efecto claro (11-13/16): esos frutos son pocos y el gen no se mueve hacia el fruto.
- `criar_llenos.json`: sobre `arranque_comidos.json`, el arranque de los carnívoros otra vez: que solo críen con comida 0,7 o más (`breedMinFood`) y 12 carnívoros al inicio en vez de 6. Ninguna ayuda: criar llenos baja 5 veces el recambio de carnívoros pero empeora (9/16), porque los carnívoros siguen más lento a sus presas y los herbívoros se comen las plantas; con 12 al inicio, 11/16.
- `semillas_fruto.json`: sobre `arranque_comidos.json`, semillas que sobreviven a un estómago folívoro (`minSeedSurvival` 0,25) y frutos que se tragan con la planta entera (`onPlantEaten` swallowed). Sin efecto claro (13-15/16): en la base se pierde solo ~6% de los frutos con su planta, y la mitad de las semillas que pasan por un estómago se destruye; `resisten` destruye un tercio menos.
- `hambre.json`: sobre `madrigueras_derrumbe.json`, carnívoros y herbívoros que parten comidos (`initialFood` 1) y presas que llenan más (`caloriesRate` del herbívoro 1,45 → 2). Las tres juntas: 14/16 (base 10/16), el mejor resultado; quedaron en el ecosistema (`arranque_comidos.json`). Lo que más ayuda es que las presas llenen más; partir comidos solo ayuda si parten comidos los dos (un herbívoro lleno queda fuera de la ventana del carnívoro).
- `ajustes.json`: sobre `colores_blanco.json`, madrigueras más separadas (9 casillas en vez de 3: caben 11), que se caen más rápido (vida media 10 días), se reponen antes (ruinas de 5 días) y son de un solo color (`maxColorDistance` 0,3) (`madrigueras`), mutación 25% más amplia en todos los genes (`mutacion`), epigenética del último bocado en herbívoros y carnívoros (`epigenetica`, `strength` 0,05) y 1 planta por casilla en vez de 2 (`una_planta`). Resultado parcial (se detuvo al ~60%): con madrigueras a 9 casillas los carnívoros se comen a casi todos los herbívoros y caen entre los días 5 y 25 (33 coexisten y 66 perdidas, contra 44 y 27 sin ellas); una planta por casilla parece ayudar; mutación sin efecto claro; epigenética parece empeorar un poco.
- `refugio_ventana.json`: sobre `ventana_carnivoros.json` cuando tenía color por 1 día y rango 0,3 para todas las presas, madrigueras otra vez a 3 casillas (`madrigueras_3`), carnívoros con la ventana normal 0,21 (`ventana_normal`) y 1 planta por casilla (`una_planta`). Parcial (se detuvo al ~55%): con madrigueras a 6, 3 coexisten y 10 perdidas (carnívoros, días 7-16); con 3 casillas, 4 y 2. El rango casi no cambia nada.
- `veda.json`: sobre `ventana_carnivoros.json` (madrigueras a 6 casillas con color por 3 días, veda de los herbívoros jóvenes), madrigueras otra vez a 3 casillas (`madrigueras_3`), 4 lugares por madriguera en vez de 2 (`cupo_4`) y 1 planta por casilla (`una_planta`). Parcial (~60%): con madrigueras a 6, 3 coexisten y 9 perdidas; ni la veda ni 4 lugares lo arreglan; lo mejor, 3 casillas y una planta por casilla (9 y 3). Se volvió a los valores de antes.
- `madrigueras_color.json`: sobre `madrigueras_color.json` (los valores de antes + madrigueras de un color por 3 días + epigenética, entonces heredable), sin epigenética (`sin_epigenetica`) y 1 planta por casilla (`una_planta`). Sin epigenética: 16/16, el mejor resultado; con la heredable, 11/16, y la variación de color de herbívoros y carnívoros se queda en ~0,15 (sin ella, 0,36 y 0,25 al día 100).
- `una_generacion.json`: sobre `madrigueras_color.json` (el ecosistema, con la epigenética de una generación), 1 planta por casilla (`una_planta`). Base 14/16, con variación de color 0,28 (herbívoros) y 0,22 (carnívoros); una planta por casilla no ayuda (13/16).
- `plantas_tierra.json`: sobre `madrigueras_color.json`, plantas que no crecen en el agua (`sin_agua`, `plant.drownInWater`). 15/16 (base 14/16): se ahogan ~3.500 semillas por día y hay ~4% menos plantas; herbívoros y carnívoros quedan igual.
- `estaciones.json`: sobre `ecosistema.json`, cuatro estaciones de 12 días (`estaciones`, la capa `estaciones.json`). 13/16 (base 15/16): cada otoño se marchitan ~1.000 plantas y en invierno hay la mitad; donde los herbívoros comen plantas enteras, las plantas no alcanzan a reponerse y caen (semillas 12 y 16), y tras ellas los herbívoros y los carnívoros. No acelera la especialización (al día 100, 67% sin especializar contra 61%). Lo que la decide es si los herbívoros comen plantas enteras: en 8 de 16 semillas se comen ~1.000-1.500 por día y las plantas se especializan casi todas (sobre todo en abrojo); en las otras 8 comen casi solo frutos y siguen 97-99% sin especializar.
- `invierno_cerros.json`: sobre `ecosistema2.json`, en invierno 0 plantas por casilla en las tierras bajas y 2 en los cerros (`cerros`, la capa `invierno_cerros.json`). 2/16 (base 13/16): al empezar el invierno quedan ~380 plantas de ~1.450, los herbívoros caen de ~300 a ~40-100 en dos días y los carnívoros mueren antes de la primavera (días 27-33). En las 2 que sobreviven, la primavera vuelve a poblar las tierras bajas en menos de 11 días y las plantas se especializan apenas algo más rápido (91-92% sin especializar al día 100, contra 96%).
- `marchitar_gradual.json`: sobre `invierno_cerros.json`, las plantas que sobran se marchitan con vida media de 4 días en vez de todas al comenzar la estación (`gradual`, `seasons.witherHalfLifeDays`; la capa `marchitar_gradual.json`, sobre la que está `ecosistema3.json`). 10/16 (base 2/16), todas las perdidas en el primer invierno, sobre todo donde los herbívoros comen plantas enteras (en una se acabaron las plantas). En invierno quedan ~900 plantas en promedio. No acelera la especialización: en las que sobreviven, 91% sin especializar al día 100, contra 85% en esas mismas semillas en `ecosistema.json`.
- `defensa_plantas.json` y `defensa_plantas_invierno.json`: plantas especializadas más difíciles de comer enteras (`defensa`, `specializedDefense` 1), sobre `ecosistema.json` y sobre `marchitar_gradual.json` (invierno duro). Sin estaciones, 7/16 (base 15/16): donde las plantas se especializan terminan casi todas en abrojo, no se las puede comer enteras y no dan frutos, y caen los herbívoros y luego los carnívoros; en las demás, como se comen menos plantas enteras desde el comienzo, ya no se especializan (96% sin especializar al día 100, contra 61%). Con invierno duro, 9/16 (base 10/16), pero acelera la especialización: 68% sin especializar al día 100, contra 91%, en distintos modos según la semilla (abrojo, fruto, viento). En las dos, 3 semillas fallan en el arranque (días 1-2). No adoptado.
- `plantas_rapidas.json`: sobre `ecosistema4.json`, el modo rápido de plantas (`cada10`, `world.plantUpdateEvery` 10). 14/16 (base 13/16), con poblaciones a menos de 3% de la base y la misma especialización, pero solo ~6-8% más rápido: las plantas son ~10% del costo de un tick y los animales ~80%. No adoptado.
- `suelo.json`: sobre `ecosistema3.json`, un mapa de 51 × 51 casillas con el doble de población inicial y de madrigueras (`grande`) y la malla de suelo con 30% fértil (2 plantas), 40% cultivable (1) y 30% estéril (0) (`suelo`, `world.fertility`). Base 12/16; `grande` 1/16: los cerros no crecen con el mapa (con `hillMinHeight` 0,7, relativo al pico más alto, son el 9,9% de la tierra contra 13,7%), así que el refugio de invierno crece ×1,45 con el doble de herbívoros y en invierno quedan ~90 plantas; `suelo` 11/16 (la mitad de lugar y de poblaciones); `grande+suelo` 13/16, con la capacidad total de la base, más carnívoros y un invierno más suave. Las casillas estériles casi no tienen plantas (~10, por tierra revuelta). No cambia la especialización. Adoptado `grande+suelo` como `ecosistema4.json` (las capas `mapa_grande.json` y `suelo.json`).
- `suelo_pobre.json`: sobre `ecosistema4.json`, ~1.500 plantas en vez de ~2.500, pensando en el juego: el mismo mapa con 10% de tierra fértil, 40% cultivable y 50% estéril (`suelo_pobre`), o un mapa de 40 × 40 con la misma densidad (`mapa40`). `suelo_pobre` 15/16 (base 13/16), con ~25% menos animales y +63% de velocidad; `mapa40` 10/16 (+87%): parten solo 7 carnívoros y en dos semillas se extinguen el día 2. Adoptado `suelo_pobre` como `ecosistema5.json` (la capa `suelo_pobre.json`).
- `expresion.json`: sobre `ecosistema5.json` (el `juego.json` de entonces, sin jugador), cómo se expresan los dos alelos de color de los conejos: dominancia completa, incompleta (el promedio), un gen que decide el modo de cada uno, y colores recesivos desde el inicio. La incompleta da menos variedad y la naturaleza la elimina sola; adoptado `liso_manchado` (completa con recesivos y un gen liso o manchado) en `juego.json`.
- `manchas_blanco.json`: sobre `ecosistema5.json`, los manchados con fondo del color más cercano al blanco (`blanco`, `codominanceBackground` whitest, 1 de cada 100 al revés). Coexiste igual (13 contra 14 de 16); los manchados pasan de ~14% a 17% al día 20 (sin el blanco bajan a 10%). Adoptado en `juego.json`.
- `mundo_grande.json`: sobre `ecosistema5.json`, un mapa de 72 × 72 con la misma densidad (`grande`), la mitad de la frecuencia del ruido del terreno y del suelo (`suave`) y 65% de tierra estéril (`esteril`), midiendo además qué parte de la tierra no tiene conejos a 5 casillas. Solo `suave` deja zonas sin conejos que duran; `esteril` sola es mala (7/16). `grande+suave+esteril` 12/16 (base 15/16), con 32% de lugares sin conejos cerca al día 3 y 15% al día 100 (base 2% y 0%); en las que fallan se extinguen los carnívoros, casi siempre en el primer invierno. Adoptado como `ecosistema6.json`.
- `hibernacion.json`: sobre `ecosistema6.json`, carnívoros que hibernan en invierno (`hibernation`): 4 cuevas de 20 saliendo el 4.º día de primavera (`primavera`) o de verano (`verano`), o 3 cuevas (`tres_cuevas`). Con la regla de siempre (menos de 2 = extinta), `primavera` 12/16, `verano` 13/16 y la base 12/16: hibernar no salva semillas, cambia quién cae (los carnívoros dejan de extinguirse en invierno; en esas semillas los conejos bajan a 1 en un invierno, o los carnívoros se extinguen justo al salir de la cueva). El 14/16 que se anotó primero contaba extinta una especie solo con 0. Duermen ~60 de ~70 carnívoros. Hay tantos carnívoros como sin hibernar y menos conejos (el "doble de carnívoros" que se anotó antes era un error de cuenta: `Simulation.WakeUp` sumaba de nuevo a la población a los que salían de la cueva, corregido el 2026-11-29). Adoptado `primavera` como `ecosistema7.json`.
- `bosques.json`: sobre `ecosistema7.json`, semillas a la mitad de alcance (`semillas`, `plant.seedRangeFactor` 0,5), bosques con arbustos y visión de 3 casillas (`bosque`, `world.forest`), madrigueras a 9 casillas fuera del bosque y a 5 en el bosque (`madrigueras`), zorros que ven a 4,5 casillas en el bosque (`zorros`, agregado después), y conejos que duermen en arbustos, madrigueras o el bosque y zorros que duermen en cuevas (`sueno`, `sleep`). Corregido (al salir de la cueva se contaba dos veces a los carnívoros, y no se notaba si se extinguían después del día 39): base 12/16; `semillas` sola 7/16; `bosque` 9/16; `bosque+zorros` 13/16; las demás 6-8/16; todo junto, con los zorros a 4,5, 9/16 (se había anotado 12/16). Lo que más ayuda es que los zorros vean a 4,5 en el bosque (`bosque` 9/16 → `bosque+zorros` 13/16); empeoran las semillas a la mitad (12 → 7/16) y las madrigueras más separadas (9 → 6/16); el sueño casi no cambia (9 → 8/16). Modos de falla: conejos en un invierno, carnívoros al comienzo y carnívoros justo después de salir de la cueva. Adoptado todo junto, con los zorros a 4,5, como `ecosistema8.json` (lo pedido para el juego).
- `hambre_refugios.json`: sobre `ecosistema8.json`, carnívoros que solo van a hibernar con la comida en 0,5 o 0,7 o más (`cueva50`, `cueva70`, `hibernation.minFood`), y conejos a los que la comida y la sed les bajan al 25% o 50% durmiendo en un arbusto o madriguera, en vez de nada (`refugio25`, `refugio50`, `sleep.drainFactor`). `cueva70` 28/32 contra 19/32 de la base (semillas 1-32): ningún conejo se extingue en un invierno (en la base, 6), porque los carnívoros con hambre cazan ~45 conejos más el primer día del invierno y con menos conejos las plantas del invierno duran más; y los carnívoros se extinguen justo al salir de la cueva en 3 semillas (en la base, 6), porque despiertan comidos. `cueva50` 11/16 (base 9/16); los refugios empeoran (6-9/16), sobre todo porque se extinguen más carnívoros al salir de la cueva. Ninguna de las dos opciones cuesta tiempo por sí misma. Adoptado `cueva70` como `ecosistema9.json`.
- `deambular.json`: sobre `ecosistema9.json`, memoria de dónde vieron comida por última vez para conejos (`memoria_conejos`) y carnívoros (`memoria_zorros`, `foodMemory`), un gen de rumbo al deambular (`rumbo`, `wanderGene`) y animales diploides (`diploide`). Hoy deambulan con hambre el 9% del tiempo (conejos; 27% en invierno) y el 7% (carnívoros), casi sin avanzar (0,8 px por tick), con la comida a ~8-9 casillas, justo más allá de lo que ven. Base 13/16; `memoria_conejos` 12/16 (recuerdan donde comieron, y ahí ya no queda comida); `memoria_zorros` 5/16 (los conejos se extinguen en los inviernos); `rumbo` 9/16 (los rumbos de cada especie se alinean); `diploide` 3/16 y `rumbo+diploide` 0/16. Ninguna opción cuesta tiempo por sí misma (~290-300 ns por animal y tick en todas). No adoptado. Ojo: `juego.json`, con conejos diploides, coexiste en 3/16 sin jugador (la causa, en `diploide_juego.json`).
- `saciedad.json`, `saciedad2.json` y `saciedad3.json`: sobre `ecosistema9.json` con la memoria de los carnívoros (`foodMemory`; sola, 5/16), más saciedad (`digestDays` y el tope `digestMinFood`), esperar para criar (`breedCooldownDays`) y deambular sin nada urgente en verano (`idleWander`). Hoy, de día, los carnívoros cuidan a su cría la mitad del tiempo y tienen ~2 crías por individuo y día (los conejos, 0,84), casi todas muertas de hambre. Más saciedad hunde a los carnívoros al comienzo (0-1/16): saciado no come aunque se le acabe la comida; con el tope cazan más, acaban con los conejos la primera semana y se mueren igual (0-2/16). Esperar para criar no deja crecer a los conejos (0/16); solo en los carnívoros, 6-7/16. Lo mejor con memoria: memoria más suave (`bias` 0,5) y deambular en verano, 17/32, contra 28/32 de `ecosistema9.json`; deambular en verano sin memoria, 16/32. Costo: +4% por animal (los que deambulan buscan comida para recordarla). No adoptado.
- `hambre_lenta.json`: el hambre de conejos y carnívoros subiendo al 75% o 50% de lo normal (`needRates` de comida), sobre `ecosistema9.json` (13/16) y sobre la memoria suave + deambular en verano (10/16). Empeora en todos los casos (0-9/16): con menos hambre, los carnívoros acaban con los conejos la primera semana y después se mueren, y los conejos comen más plantas y se extinguen en el primer invierno. No adoptado.
- `explorar.json`: excursiones en verano (`explore`: caminar a un punto a 10 o 20 casillas, 1 a 8 veces por día, si están comidos), para que conejos y carnívoros recorran el mapa y pasen por zonas estériles (hoy los conejos pasan ahí el 17% del tiempo, y es el 65% de la tierra). Con 4 por día, los conejos pisan cada día el 40% de las casillas estériles (28% sin excursiones) y los carnívoros se alejan 17,5 casillas por día (11). Empeoran la coexistencia: 43% juntando todas las variantes, contra 69% de un placebo (excursiones con `perDay` 0, que solo cambia el azar) y 81% de la base. Ojo: el placebo da 21/32 contra 28/32 de la base, así que diferencias de ±3 de 16 pueden ser azar. No adoptado.
- `dispersion_densidad.json`: dispersión por densidad (`explore` con `crowdMin` y `towardEmpty`): los amontonados se van 10 casillas hacia donde hay menos de los suyos. Con umbrales altos (conejos más de 20 a 3 casillas, carnívoros más de 8) casi nadie se va y no cambia nada (15/32 contra 18/32 del placebo). Con `fuerte` (más de 8 y más de 3, ~la mediana) exploran tanto como con 4 excursiones al día (los conejos pisan cada día el 40% de las casillas estériles, contra 28%) y la coexistencia queda como la del placebo: 20/32 todo el año y 19/32 solo en verano. Sin costo apreciable. En semillas nuevas (33-64): `ecosistema9.json` 20/32, `dispersion+verano+fuerte` 21/32, placebo 17/32 (`ecosistema9.json` se eligió por su resultado en las semillas 1-32, y ahí tuvo suerte). Adoptado `dispersion+verano+fuerte` como `ecosistema10.json`, para el juego.
- `diploide_juego.json`: por qué `juego.json` (conejos diploides) coexiste tan poco, sobre `ecosistema10.json`. Base 19/32, conejos diploides 6/32, los del juego 5/32. No es un error (sin variación genética, `clon`, diploide o no da lo mismo). Es la dominancia completa en el gen de etapa: su variación queda oculta en los recesivos y se acumula (en invierno la dispersión de la etapa es 0,20, contra 0,15 en la base), entre todos se comen plantas de todos los tamaños, en invierno quedan ~140 plantas en suelo fértil (base ~185) y los conejos se extinguen en el invierno o los carnívoros al despertar. Con la etapa como el promedio de los dos alelos (`diploid.incompleteGenes`), 27/32 los diploides y 24/32 los del juego (en semillas nuevas, 33-64: base 21/32, juego 6/32, juego con la etapa promediada 25/32). Promediar también la dieta empeora: un conejo con dieta apenas mayor que 0 come frutos que casi no alimentan (al comienzo, el 77% de lo que comen los conejos son frutos de ~0,02 calorías), y con el promedio hay menos conejos con dieta 0 exacta (24% contra 52%). Adoptado `juego+etapa` en `juego.json`.
- `frutos.json`: qué comer (`foodChoice`), sobre `ecosistema10.json`. Hoy los conejos van a lo más cercano que les dé algo: al comienzo, el 77% de lo que comen son frutos de ~0,02 calorías (con la dieta apenas sobre 0). Con `bestValue` (lo que más rinde por el camino, y nada que no lo pague) comen 1,4 veces más plantas enteras, y a las plantas no les quita nada: desde el día ~24 se comen más frutos y se siembran más semillas desde el estómago. En semillas 1-64: base 40/64, `conejos` 43/64 (sin efecto: los haploides se siguen extinguiendo en invierno), `juego` 49/64, `conejos+juego` 60/64 (sin extinciones de carnívoros en el primer verano; p ≈ 0,01). Los carnívoros con `bestValue` no ganan nada. Cuesta ~15% más por animal en `ecosistema10.json`, y nada en `juego`. Adoptado `conejos+juego` en `juego.json`.
- `horario.json`: conejos y zorros que descansan de día (`sleep.hours`), para que el jugador vea menos conejos: el horario (conejos de 10 a 16, zorros de 8 a 17), una ventana de tamaño más angosta para los conejos (0,16) y menos hambre al dormir (`otherDrainFactor`: conejos 0,5, zorros 0). Con todo, coexiste 51/64 contra 60/64 sin horario (semillas 1-64; p ≈ 0,04) y a mediodía, desde el granero, se ven ~8 conejos a 18 casillas contra ~71. Cuesta porque los conejos que duermen mientras crecen las plantas se las comen enteras y tardan en pasarse a los frutos; la ventana angosta lo corrige en parte (ensancharla empeora). El detalle, en el archivo. Adoptado en `juego.json` (2026-12-07): hoy la base es con horario y `sin_horario` es `juego_sin_horario.json`, el `juego.json` de antes. `surcos.json` usa de base `juego_sin_horario.json`, para seguir siendo lo que se midió. Desde la caída en otoño, `horario.json` usa de base `juego_sin_otono.json`, y `juego_sin_horario.json` lo extiende, por lo mismo.
- `caida_otono.json`: un invierno más malo en el juego. Las plantas del invierno rigen desde la mitad del otoño (`otono`, `seasons.list[invierno].leadDays` 6), 7% de tierra fértil en vez de 10% (`fertil`, lo que sobra queda cultivable) y 1 planta en los cerros en invierno (`cerros`). Coexiste 25/32 sin nada, 27/32 con la caída en otoño y 26-28/32 las demás (todo dentro del ruido). Con la caída, en el segundo invierno hay ~40% menos plantas, ~40% menos conejos y ~25% menos zorros, y el verano casi igual; sin ella, el invierno era cuando más conejos había (890 contra 478 en verano). Además evita que los conejos se extingan de hambre al empezar el invierno, cuando llegaba de golpe y se comían todo en dos días: 6 de 64 corridas sin ella, 1 de 96 con ella (p ≈ 0,02). `fertil` sola casi no cambia nada; `cerros` agrega poco. Adoptado `otono` en `juego.json` (2026-12-07): hoy la base es con la caída y `sin_otono` es `juego_sin_otono.json`, el `juego.json` de antes.
- `frio_zorros.json`: sobre `juego.json`, 7% de tierra fértil con el resto estéril (`esteril`), 5 zorros hibernando por cueva en vez de 20 (`cuevas`, `hibernation.hibernateCapacity`; con `capacity` 5, `cupo`, también baja el lugar para dormir de día y cambia las corridas desde el día ~2) y frío para los que quedan afuera en invierno (`frio`, `hibernation.cold`: el hambre les sube de a poco, hasta el doble a los 6 días). Hoy los zorros que no hibernan ya se mueren al empezar el invierno (no van con hambre, y sin comer duran ~1 día), así que `frio` sola no hace nada. Coexiste 27/32 la base, 22/32 `esteril` (el doble de extinciones de zorros al comienzo), 27/32 `cuevas`, 25/32 `cuevas+frio` y 24/32 todo junto (nada significativo). `cuevas` sola hace el segundo invierno peor para los conejos (-35%), no para los zorros (+50%: afuera cazan lo suficiente); con `frio`, en el segundo invierno quedan 26% menos zorros (mínimo 20 contra 39) y los conejos casi igual. `esteril` baja 12-16% las plantas todo el año. Adoptado `cuevas+frio` en `juego.json` (2026-12-07): la base del experimento sigue siendo la de cuando se midió, `juego_sin_frio.json` (el `juego.json` de antes); `caida_otono.json` también la usa de base, y `juego_sin_otono.json` la extiende, para seguir siendo lo que se midió.
- Epigenética de la dieta (probada y sacada, 2026-11-30): la cría nacía con la dieta corrida hacia los frutos si lo último que comió su madre fue un fruto, o hacia las plantas si fue una planta entera, por una generación. Sobre `juego.json`, semillas 1-64: base 60/64, corrida un 10% del camino 58/64, un 30% 42/64. Casi todas las crías nacían corridas hacia los frutos (las madres comen muchos más frutos que plantas), la dieta genética subía más lento (0,40 contra 0,62 al día 36) y los conejos, más generalistas, se extinguían en el segundo invierno.
- `color_especializadas.json`: sobre `marchitar_gradual.json`, la especialización angosta el rango de color para comer la planta entera (`planta`, `specializedColorNarrowing` 1) y sus frutos (`frutos`, `specializedFruitColorNarrowing` 1). Base 10/16 (91% sin especializar al día 100), `planta` 8/16 (73%; 4 fallan en el arranque), `frutos` 12/16 (86%), las dos 10/16 (80%). Adoptado `frutos` en `ecosistema3.json` (la capa `color_frutos.json`).
- `partir_del_blanco.json`: sobre `arranque_comidos.json`, colores iniciales en el centro del disco (`blanco`) y repartidos parejo hasta 0,5 alrededor del punto de partida (`repartidos`, `initialJitterByGene` con exponente 0,5). Repartidos alrededor del blanco: 9/16 (base, todos de un color: 14/16); casi todas las perdidas son carnívoros los días 1-2,5, porque la ventana de caza se angosta con la distancia de color. En las que sobreviven, ninguna especie elige un solo tono: el color medio queda casi en el blanco. Quedó en el ecosistema el blanco con ±0,1 (`colores_blanco.json`, 12/16).
- `arranque.json`: sobre `madrigueras_cavadas.json`, cómo evitar que los carnívoros mueran de hambre los primeros días: más carnívoros, más herbívoros o carnívoros que llegan el día 3 (`arrivalDay`). Ninguna ayuda: con más carnívoros coexisten 6/16 (se reparten las presas) y si llegan tarde la caída se atrasa a los días 12-15 (se disparan y se comen casi todo).
- `refugio_etapa.json`: el refugio de las adultas, pero con el gen de etapa (`etapa.json`): un herbívoro que evolucione hacia "tardío" sí puede comérselas. Incluye "lenta", que hace mutar más lento el gen de etapa de los herbívoros.

Cada mecanismo es un parche, con las mismas reglas que `extends`.

En `--compare`, una especie animal con menos de 2 individuos cuenta como extinta: ya no puede reproducirse, y como los animales no mueren de viejos, uno solo podría durar indefinidamente y parecer "vivo". Los resultados de `coexistencia`, `refugio_adultas`, `refugio_etapa` y `dispersion` anotados en sus archivos se midieron antes de este cambio (extinción = 0 individuos); con la regla nueva, los días hasta la primera extinción pueden ser algo menores. `-d`, `-r`, `-s`, `-p` y `-o` reemplazan lo que diga el archivo (por ejemplo, `-r 4 -d 20` para una prueba rápida). `--variants base,grande+suelo` corre solo esas variantes.

Cada hilo corre una corrida a la vez, y las variantes más pesadas (mapa más grande, más plantas por casilla) parten primero, para que no queden corridas largas para el final con núcleos sin trabajo. El orden no cambia los resultados: cada corrida es independiente. En un PC de 6 núcleos (12 hilos), 12 corridas a la vez rinden ×5,8 una sola (6 a la vez, ×4,4), así que conviene dejar `-p` como está. Para tantear un experimento, `-r 8 -d 45` cuesta ~4 veces menos que 16 semillas × 100 días y alcanza a pasar el primer invierno (en los experimentos con estaciones, casi todas las pérdidas son ahí).

Dónde se va el tiempo de un tick (`ecosistema4.json`, medido el 2026-11-28): ~50% en las decisiones de los animales (buscar comida y depredador, más un costo fijo por animal repartido en muchas comprobaciones chicas), ~37% en la física (animales y crecimiento de las plantas), ~8% en armar la grilla y ~4% en retirar a los muertos. Ninguna parte domina. Decidir cada 2 ticks se probó y se descartó: casi no ganaba tiempo (las búsquedas ya son una vez cada 20 ticks y no se reducen) y cambiaba el equilibrio, con 11-19% más herbívoros y hasta 10% menos carnívoros. Para medir una parte, conviene llamar dos veces a una función pura y comparar en las mismas condiciones: el perfilador por muestreo de .NET carga el tiempo a los puntos donde puede detener el hilo, y engaña dentro de un método.

La consola muestra, por variante:

- en cuántas corridas coexistieron todas las especies;
- la mediana de días hasta la primera extinción;
- cuál especie se extinguió primero;
- la población máxima de cada especie (mediana).

Al final muestra el efecto promedio de cada mecanismo: el % de coexistencia de las variantes que lo tienen, contra las que no lo tienen.

En la carpeta de salida queda:

- `comparison.csv`: la misma tabla;
- una carpeta por variante, con su `config.json` (se puede abrir en el visor con `--config`), su `summary.csv` y una carpeta por semilla con todos los CSV de siempre.

## Genes y formas

Cada gen es un punto dentro de una forma. La forma decide cómo se mueven las mutaciones:

```jsonc
"genes": [
  { "name": "color", "shape": "disk", "boundary": "reject" },               // rueda de color
  { "name": "etapa", "shape": "polygon", "sides": 2, "boundary": "clamp" }, // línea
  { "name": "estrategia", "shape": "polygon", "sides": 3, "boundary": "clamp" } // triángulo
]
```

Reglas de borde (qué pasa si una mutación cae fuera):

- **`reject`**: se sortea otra. Los bordes empujan hacia adentro. Así funciona el original.
- **`reflect`**: rebota. Neutral.
- **`clamp`**: queda en el borde. Las esquinas se vuelven pegajosas: desde una esquina de un polígono de N lados, 1/N de las mutaciones vuelve exactamente a ella (línea 50%, triángulo 33%, cuadrado 25%).

`PolygonSpace.VertexWeights(p)` dice cuánto "pertenece" un punto a cada esquina (pesos que suman 1), para leer un gen como mezcla de especialistas.

Cada especie define con qué valor parte cada gen (`initialGenes`) y cuánto muta (`mutation`). Un gen sin `mutation` no muta en esa especie.

### Gen de etapa preferida

Si una especie tiene `"preferredStageGene": "etapa"`, el centro de su ventana de comida deja de ser 0.5 fijo y pasa a ser su gen: 0 = prefiere plantas recién nacidas o presas flacas, 1 = plantas grandes o presas gordas. Con las reglas actuales "tardío" da más calorías y no tiene costo, así que hace falta agregar una contrapartida para que la elección sea interesante.

### Genética diploide (alelos recesivos)

Con `"diploid": {}` en una especie, cada gen tiene **dos alelos**, uno de la madre y otro del padre, y cada alelo tiene una **dominancia** de 0 a 1. Se expresa el alelo más dominante; si dominan igual, el punto medio. El otro queda **oculto**: la selección no lo ve (los herbívoros eligen por el color que se expresa), así que puede derivar lejos y reaparecer cuando se cruzan dos portadores.

- Al nacer, cada padre pasa uno de sus dos alelos al azar. El valor muta como siempre (`mutation`) y la dominancia cambia hasta ± `dominanceStep` (0.05).
- En la población inicial, el primer alelo es el sorteo de siempre, el segundo otro sorteo alrededor de `initialGenes`, y las dominancias son al azar.
- **Animales**: ya se aparean de a dos; `diploid` reemplaza a `inheritance`.
- **Plantas**: se vuelven sexuales. Al formarse cada semilla, el padre es la planta de su especie más cercana a la madre, a menos de `pollenTiles` (3) y de tamaño ≥ `minDonorSize` (0.5). Sin vecina se autopoliniza (`selfing`, por defecto sí); con `"selfing": false` la semilla no se forma (efecto Allee).
- Usa su propio generador al azar: activarlo no cambia el mapa ni las posiciones iniciales.

**Cómo se expresan los dos alelos** (`diploid.expression`):

| Modo | Qué se ve | Para comer y ser comido |
|---|---|---|
| `dominance` (por defecto) | Dominancia completa: el alelo más dominante; el otro queda oculto | Lo que se ve |
| `incomplete` | Dominancia incompleta: el promedio de los dos (rojo y blanco dan rosado); nada queda oculto | Lo que se ve |
| `codominance` | Codominancia: los dos, el más dominante de fondo y el otro como manchas (`Creature.PatchValue`) | El fondo: el mundo es el mismo que con `dominance`, las manchas solo se ven |

- **Gen de expresión** (`diploid.expressionGene`): en vez de un modo para toda la especie, un gen decide el de cada individuo: la esquina que más pesa en lo que expresa (`Allele.Mode`). Con 2 esquinas (`shape: polygon`, `sides: 2`, una línea): 1 liso (completa) y 2 manchado (codominancia); con 3 (`sides: 3`): 1 completa, 2 incompleta y 3 codominancia. Ese gen se expresa siempre con dominancia completa, y se hereda y muta como los demás (`Creature.Expression`): dos lisos que llevan el alelo manchado pueden tener una cría manchada.
- **Fondo de los manchados** (`diploid.codominanceBackground`, `codominanceSwap`): con codominancia, en los genes de color (disco), qué alelo queda de fondo (lo que se ve y cuenta para comer y ser comido). Por defecto (`dominant`) el más dominante; con `whitest`, el más cercano al blanco (el centro de la rueda), y las manchas son el otro. `codominanceSwap` es la probabilidad de que sea al revés, sorteada para cada individuo al nacer (`juego.json`: 0,01). Los genes que no son de disco (la dieta, la etapa) siguen la dominancia.
- **Recesivos desde el inicio** (`diploid.initialHidden`, `initialHiddenDominance`): en la población inicial y solo en los genes que nombra (por ejemplo `{ "color": { "maxStep": 0.8, "exponent": 0.5 } }`), el segundo alelo varía así (en vez de `initialJitter`) y su dominancia se sortea entre 0 e `initialHiddenDominance`. Así la mayoría muestra el primero y lleva el segundo oculto: un color guardado que aparece cuando se juntan dos que lo llevan. Por defecto (vacío y 1) el segundo alelo es como el primero. Ojo: aplicado a todos los genes, los conejos también sacaban dietas al azar y se acababan las plantas en 4 días.
- **Genes que se promedian** (`diploid.incompleteGenes`, lista de nombres, vacía por defecto): esos genes se expresan siempre con dominancia incompleta (el promedio de los dos alelos), sea cual sea el modo del individuo; los demás siguen el modo. Para rasgos cuantitativos como la etapa preferida: con dominancia completa, su variación queda oculta en los recesivos, la selección no la ve y se acumula (`experimentos/diploide_juego.json`). El visor muestra "promedio de ... y ..." en esos genes.
- Sin estas opciones todo da exactamente lo mismo que antes.
- `juego.json` usa dominancia completa con colores recesivos desde el inicio y el gen de 2 esquinas (liso o manchado, con el fondo más blanco), sin dominancia incompleta en el color: en `experimentos/expresion.json` la incompleta daba menos variedad y menos sorpresas, y la naturaleza la eliminaba sola. La etapa preferida sí se promedia (`incompleteGenes`): con dominancia completa coexistía 5-6 de 32, y así 24-25 de 32 (`experimentos/diploide_juego.json`).

En el visor, los alelos ocultos aparecen como puntos tenues en el panel de genes, y la ficha muestra el alelo oculto de cada gen.

## Ideas para evaluar después

- **Variabilidad genética en los carnívoros** (2026-11-25), quizás un gen cuadrado (4 esquinas) con compromisos:
  - velocidad de caza;
  - energía que tienen que juntar para tener crías (como `breedMinFood`, pero heredable);
  - hambre que baja más lento a cambio de menor velocidad promedio.

  Como valor fijo, `breedMinFood` 0,7 empeoró la coexistencia (`experimentos/criar_llenos.json`). Como rasgo heredable, la selección podría ajustarlo según haya muchas o pocas presas. Base natural: `ecosistema.json`.

## Diferencias con el original de Processing

1. **Azar con semilla.** Cada corrida es reproducible. No se reproduce la secuencia aleatoria exacta de Processing.
2. **Terreno.** Ruido Perlin periódico propio. El mundo sigue siendo un toro, ahora sin escalones en el borde.
3. **Un ser que muere en un tick ya no actúa el resto de ese tick.** En el original, un ser comido todavía podía, por ejemplo, aparearse en ese mismo tick.
4. **Comer y aparearse usan la distancia sobre el toro.** En el original fallaban cerca del borde del mapa.
5. **Generaciones de plantas.** Se cuentan bien; en el original siempre valían 1.
6. **Lo puramente visual no está en el núcleo:** sonidos, tripas, cámara y jugador. El visor los hará a partir de `Simulation.EventRaised`.
7. **Búsquedas con grilla espacial.** Encuentran exactamente al mismo "más cercano" que revisar a todos, pero mucho más rápido.

Se conserva a propósito un comportamiento que parece un bug del original: al acercarse a un objetivo, el desplazamiento lateral (strafe) empuja hacia el lado contrario. Está marcado en `Simulation.Pathfind`.

## Usarlo desde Godot (4.6 .NET)

El visor ya existe en [`../godot`](../godot). Así se conecta, por si quieres hacer otro proyecto. En el `.csproj` del proyecto de Godot:

```xml
<ItemGroup>
  <ProjectReference Include="..\sim\UtopiaSim.Core\UtopiaSim.Core.csproj" />
</ItemGroup>
```

Y en un nodo (esquema):

```csharp
Simulation sim;
int ticksPerFrame = 1; // velocidad: 1x, 10x, 100x...

public override void _Ready()
{
    // SimConfig.Load usa rutas de disco: hay que convertir las rutas res:// de Godot.
    string path = ProjectSettings.GlobalizePath("res://../sim/configs/original.json");
    sim = new Simulation(SimConfig.Load(path));
}

public override void _PhysicsProcess(double delta)
{
    for (int i = 0; i < ticksPerFrame; i++) sim.Step();
    // dibujar sim.Creatures (X, Y, Z, Angle, Genes, PlantSize...) y sim.Map
}
```

Para el juego (`godot/Juego.tscn`), entre ticks: `SetPlayer(x, y)` dice dónde está el jugador (los animales con `fearsPlayer` le temen; `ClearPlayer()` lo saca), `CanCapture(c)` dice si el jugador puede atrapar a un animal (vivo y no dentro de su madriguera), `Capture(c)` lo saca del mundo (nadie lo ve ni se lo come, no se mueve ni gasta sus necesidades, y deja de contar en `Population`) y `Release(c, x, y)` lo devuelve en (x, y), quieto y sin objetivo. `NearestEdge(x, y)` es el borde de casilla más cercano a un punto, `FenceProblem(e)` dice por qué no se puede poner ahí un tramo de cerca (null si se puede), `AddFence(e)` y `RemoveFence(e)` lo ponen y lo sacan, y `Enclosures`, `EnclosureId(x, y)`, `InPen(x, y)` y `PenPopulation(id)` dicen qué corrales hay y quién está adentro. `FeederProblem(x, y)`, `PlaceFeeder`, `PlaceTrough`, `RemoveFeeder`, `RemoveTrough` y `AddFeed(feeder, n)` manejan comederos y bebederos; `Build(tx, ty, w, h)` pone una construcción (el granero). `PenProblem` y `BuildPen(tx, ty)` arman el corral cuadrado de antes. `Pair(a, b)` empareja a dos del corral (deshace las parejas que tenían; `PairProblem(a, b)` dice por qué no se puede) y `Unpair(c)` separa a una pareja; se deshace sola si uno muere o lo sueltan afuera. Sin jugador, sin atrapar a nadie, sin cercas y sin construcciones, las corridas dan exactamente lo mismo que antes.
