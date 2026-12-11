using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace UtopiaSim;

/// <summary>
/// La simulación completa. No sabe nada de gráficos: avanza con <see cref="Step"/> y expone su estado
/// para que un visor (Godot) o la consola lo lean.
///
/// Orden de un tick (igual que el original):
///   1. Todos los animales deciden (necesidades → buscar objetivo → "apretar teclas" → acelerar).
///   2. Todos se mueven; las plantas crecen y sueltan semillas; se come, se bebe y se aparea.
///   3. Se retiran los muertos.
/// </summary>
public sealed partial class Simulation
{
    // Umbrales de navegación del original (en fracciones de vuelta completa).
    const double TurnThreshold = 0.03;
    const double AimWindowNear = 0.3;
    const double AimWindowFar = 0.05;
    const double NearDistanceTiles = 3;
    const double StrafeChance = 0.5;
    const double StrafeMin = 0.05;
    const double StrafeMax = 0.45;
    const double FleeTurnThreshold = 0.1;
    const double FleeAimWindow = 0.25;
    const double MaxVzToJump = 1;
    const double SpawnHeightAboveGround = 0.1;
    /// <summary>Deambulando hacia un rumbo (foodMemory, wanderGene), avanza si mira a menos de esto (radianes, 45°).</summary>
    const double WanderAimWindow = Math.PI / 4;

    readonly List<Creature> creatures = [];
    readonly Rng rng;
    readonly SpatialGrid grid;
    readonly int[,] plantsPerTile;
    readonly int[,] tileSlotsTaken; // plantas que no caben en cada casilla porque hay una madriguera (burrows.plantSlots)
    readonly int[,] tileTilled;     // plantas extra que caben en cada casilla por tierra revuelta (burrows.collapse.tilledSlots)
    readonly bool[,] canEatSpecies; // [comedor, comida]
    readonly int[][] foodSpecies;
    readonly int[][] predatorSpecies;
    readonly int[][] ownSpecies;
    readonly int[] alive;
    readonly List<int> cellBuffer = [];
    readonly List<int> queryCells = [];
    readonly double visionPx;
    readonly double[] mateRangePx; // por especie
    readonly int[] burrSpecies;    // plantas que pueden tener abrojos
    // Por especie: su refugio y, para cada vértice del mapa, el vértice de refugio más cercano (null si no hay).
    readonly ((int X, int Y)[,]? Table, RefugeConfig? Config)[] refuges;
    readonly List<Burrow>?[] burrows; // por especie: sus madrigueras (null si no tiene)
    readonly List<Burrow> allBurrows = [];
    readonly List<Ruin>?[] ruins;     // por especie: ruinas que todavía impiden cavar cerca (null si no deja ruinas)
    readonly List<Cave> allCaves = [];
    readonly List<Cave> dens = []; // hibernation.places burrow/bush: madrigueras y arbustos donde se hiberna este invierno
    // world.forest: qué casillas son bosque, para cada casilla la de bosque más cercana, y hasta dónde se ve en el bosque.
    readonly bool[,]? forestTile;
    readonly (int X, int Y)[,]? closestForest;
    readonly double[] forestVisionPx; // por especie (infinito sin bosques)
    readonly SearchScratch mainSearch = new(); // la de las búsquedas de siempre (en paralelo, cada hilo tiene la suya)
    readonly bool[] plantMealSearch; // por especie: ¿busca su comida con FindBestMeal y solo come plantas? (UseHelperThreads)
    readonly List<Bush> bushes = [];
    readonly int[] sleepPlaces, noDrainPlaces; // por especie: species.sleep.places y noDrainIn, como bits 1 << SleepPlace
    readonly double[]? scheduledRest; // por especie con species.sleep.hours: el sueño a esta hora (NaN sin horario); null si ninguna
    readonly bool[] biasedWander; // por especie: ¿deambula con foodMemory o wanderGene?
    readonly bool[]? hibernationOpen; // por especie: ¿es tiempo de hibernar? (null si ninguna hiberna)
    readonly double[]? coldFactor; // por especie con hibernation.cold: por cuánto se multiplica ahora lo que les baja la comida afuera (1 sin frío); null si ninguna
    bool cavesPending;                // alguno llegó a su cueva en este tick
    readonly bool burrowsChange;      // alguna madriguera se puede derrumbar (por abandono o por el tiempo)
    readonly Rng burrowRng;           // cuánto dura cada madriguera: su propio generador, para no cambiar el resto
    readonly long[] arrivalTick;      // por especie: tick en que llega su población inicial (0 = desde el comienzo)
    readonly int[] plantSpecies;   // dónde buscar cobertura
    readonly SpeciesDef[] trampledPlants; // plantas que se pueden pisar (plant.trample)
    readonly List<int> plantCells = [];   // celdas de la grilla de una casilla o de un pie (replaceSprouts, trample)
    readonly Rng geneticsRng;      // genética diploide: su propio generador, para que activarla no cambie la población inicial
    Rng? landRng;                  // plant.drownInWater: re-sorteo en tierra de las plantas iniciales, aparte del resto
    // Estaciones: cuánto dura cada una, qué casillas son cerro, y su propio generador (quién se marchita, qué tierra se pierde).
    readonly long seasonTicks;
    readonly long witherEveryTicks;   // seasons.witherHalfLifeDays: cada cuánto se revisa (0 = se marchitan de una vez)
    readonly double witherChance;     // y la probabilidad de que una planta que sobra se marchite en cada revisión
    readonly long[]? leadTicks;       // seasons.list[].leadDays, en ticks, por estación (null si ninguna tiene)
    readonly bool[,]? hillTile;
    readonly Soil[,]? soil; // con world.fertility
    readonly Rng? seasonRng;
    readonly List<Creature> witherBuffer = [];
    int[,]? keptPerTile;
    readonly List<int> touchCells = [];
    int activeBurrs;               // abrojos esperando en plantas: si es 0, nadie revisa si toca uno
    bool playerPresent;            // el jugador del juego (SetPlayer); sin él, nadie le teme
    double playerX, playerY;
    int nextId;
    double daylight;
    bool gridFresh; // ¿la grilla refleja las posiciones actuales?
    bool gridInUse; // desde que la grilla se pone al día en el tick hasta que salen los muertos: ver Kill
    long listOrder; // el ListOrder del último que entró a la lista de seres
    // Por (especie, celda) de la grilla + 1 (el 0 es "muerto"): ¿no decide? Los muertos y las plantas no deciden.
    readonly bool[] notDeciding;

    public Simulation(SimConfig config, ulong? seed = null)
    {
        config.Validate();
        Config = config;
        Seed = seed ?? config.Seed;
        rng = new Rng(Seed);
        geneticsRng = new Rng(Seed ^ 0x6469706C6F696465UL); // "diploide"
        crossRng = new Rng(Seed ^ 0x6372757A61UL);           // "cruza": la de los surcos

        var genes = new GeneDef[config.Genes.Count];
        for (int i = 0; i < genes.Length; i++) genes[i] = new GeneDef(i, config.Genes[i]);
        Genes = genes;

        var species = new SpeciesDef[config.Species.Count];
        for (int i = 0; i < species.Length; i++) species[i] = new SpeciesDef(i, config.Species[i], genes);
        Species = species;

        MatchGene = string.IsNullOrEmpty(config.Predation.MatchGene)
            ? null
            : genes.First(g => g.Name == config.Predation.MatchGene);

        int s = species.Length;
        canEatSpecies = new bool[s, s];
        for (int a = 0; a < s; a++)
            foreach (var food in species[a].Config.Eats)
                canEatSpecies[a, Array.FindIndex(species, sp => sp.Name == food)] = true;
        foodSpecies = new int[s][];
        predatorSpecies = new int[s][];
        ownSpecies = new int[s][];
        for (int a = 0; a < s; a++)
        {
            foodSpecies[a] = Enumerable.Range(0, s).Where(b => canEatSpecies[a, b]).ToArray();
            predatorSpecies[a] = Enumerable.Range(0, s).Where(b => canEatSpecies[b, a]).ToArray();
            ownSpecies[a] = [a];
        }
        plantMealSearch = species.Select((sp, a) => !sp.IsPlant && sp.Config.FoodChoice == FoodChoice.BestValue &&
                                                    foodSpecies[a].Length > 0 && foodSpecies[a].All(b => species[b].IsPlant)).ToArray();

        Map = new WorldMap(config.World, rng);
        grid = new SpatialGrid(Map.Width, Math.Max(1, config.World.Size / 2), s);
        if (config.World.PlantUpdateEvery <= 255) grid.PlantTurns = config.World.PlantUpdateEvery; // con más, se mira a todas
        plantsPerTile = new int[Map.Size, Map.Size];
        crossPerTile = new int[Map.Size, Map.Size];
        tileSlotsTaken = new int[Map.Size, Map.Size];
        tileTilled = new int[Map.Size, Map.Size];
        if (config.World.Fertility is { } fertility)
        {
            soil = SoilMap.Generate(Map.Size, fertility, new Rng(Seed ^ 0x66657274696C6964UL), // "fertilid"
                (tx, ty) => !UnderWater((tx + 0.5) * Map.TileSize, (ty + 0.5) * Map.TileSize));
            if (config.World.Furrows?.Natural is { } natural) PlaceNaturalFurrows(natural);
        }
        if (config.World.Forest is { } forest)
        {
            var forestRng = new Rng(Seed ^ 0x626F737175657331UL); // "bosques1"
            var ft = ForestMap.Generate(Map.Size, forest, forestRng,
                (tx, ty) => !UnderWater((tx + 0.5) * Map.TileSize, (ty + 0.5) * Map.TileSize));
            forestTile = ft;
            closestForest = Map.ClosestVertices((tx, ty) => ft[tx, ty]); // aquí los índices son casillas, no vértices
            PlaceBushes(forest, forestRng);
        }
        if (config.Seasons is { } seasons)
        {
            seasonTicks = Math.Max(1, (long)Math.Round(seasons.LengthDays * config.World.TicksPerDay));
            seasonRng = new Rng(Seed ^ 0x6573746163696F6EUL); // "estacion"
            if (seasons.List.Any(se => se.LeadDays != null))
                leadTicks = seasons.List.Select(se => Math.Min(seasonTicks - 1, (long)Math.Round((se.LeadDays ?? 0) * config.World.TicksPerDay))).ToArray();
            if (seasons.WitherHalfLifeDays is double halfLife)
            {
                witherEveryTicks = Math.Max(1, config.World.TicksPerDay / 24);
                witherChance = 1 - Math.Pow(0.5, witherEveryTicks / (halfLife * config.World.TicksPerDay));
            }
            hillTile = new bool[Map.Size, Map.Size];
            for (int tx = 0; tx < Map.Size; tx++)
                for (int ty = 0; ty < Map.Size; ty++)
                    hillTile[tx, ty] = Map.NormalizedHeight((tx + 0.5) * Map.TileSize, (ty + 0.5) * Map.TileSize) >= seasons.HillMinHeight;
        }
        alive = new int[s];
        Stats = new SimStats(s);
        visionPx = config.Movement.VisionTiles * Map.TileSize;
        mateRangePx = species.Select(sp => (sp.Config.MateRangeTiles ?? config.Movement.VisionTiles) * Map.TileSize).ToArray();
        forestVisionPx = species.Select(sp => config.World.Forest is { } f
            ? (sp.Config.ForestVisionTiles ?? f.VisionTiles) * Map.TileSize
            : double.PositiveInfinity).ToArray();
        sleepPlaces = species.Select(sp => PlaceBits(sp.Config.Sleep?.Places)).ToArray();
        biasedWander = species.Select(sp => sp.Config.FoodMemory != null || sp.WanderGeneIndex >= 0).ToArray();
        noDrainPlaces = species.Select(sp => PlaceBits(sp.Config.Sleep?.NoDrainIn)).ToArray();
        if (species.Any(sp => sp.Config.Sleep?.Hours != null)) scheduledRest = new double[species.Length];
        burrSpecies = species.Where(sp => sp.Plant.Dispersal?.Burr != null && sp.IsPlant).Select(sp => sp.Index).ToArray();
        if (burrSpecies.Length > 0) grid.BurrCounts = new int[grid.BucketCount];
        notDeciding = new bool[grid.BucketCount + 1];
        notDeciding[0] = true;
        foreach (var sp in species)
            if (sp.IsPlant) Array.Fill(notDeciding, true, 1 + sp.Index * grid.CellCount, grid.CellCount);
        refuges = new ((int, int)[,]?, RefugeConfig?)[species.Length];
        foreach (var sp in species)
        {
            if (sp.Config.Refuge is not { } r) continue;
            double ef = config.World.ElevationFactor;
            refuges[sp.Index] = (Map.ClosestVertices((x, y) => InHeightRange(Map.Elevation(x, y) / ef, r)), r);
        }
        plantSpecies = species.Where(sp => sp.IsPlant).Select(sp => sp.Index).ToArray();
        trampledPlants = species.Where(sp => sp.IsPlant && sp.Plant.Trample != null).ToArray();
        burrowRng = new Rng(Seed ^ 0x646572727562656DUL); // "derrubem"
        ruins = species.Select(sp => sp.Config.Burrows?.Collapse is { RuinDays: > 0 } ? new List<Ruin>() : null).ToArray();
        burrows = PlaceBurrows();
        if (species.Any(sp => sp.Config.Hibernation != null))
        {
            PlaceCaves();
            hibernationOpen = new bool[s];
            if (species.Any(sp => sp.Config.Hibernation?.Cold != null))
            {
                coldFactor = new double[s];
                UpdateCold();
            }
        }
        burrowsChange = species.Any(sp => sp.Config.Burrows is { } b &&
            (b.Dig?.AbandonDays != null || b.Collapse?.HalfLifeDays != null || b.ColorLockDays != null));
        arrivalTick = species.Select(sp => (long)Math.Round(sp.Config.ArrivalDay * config.World.TicksPerDay)).ToArray();
        daylight = ComputeDaylight(0);
        UpdateScheduledRest();
        if (config.TimeDilation is { } td)
        {
            timeDilation = ScheduledDilation(td);
            dilatedBreedChance = td.BreedChance;
            dilatedHuntChance = td.HuntChance;
            dilatedHuntFailDays = td.HuntFailDays;
        }

        SpawnInitialPopulation();
    }

    public SimConfig Config { get; }
    public ulong Seed { get; }
    public WorldMap Map { get; }
    public IReadOnlyList<GeneDef> Genes { get; }
    public IReadOnlyList<SpeciesDef> Species { get; }
    /// <summary>Gen cuya similitud decide qué tan fácil es comerse a alguien (el color, en el original).</summary>
    public GeneDef? MatchGene { get; }
    public SimStats Stats { get; }
    /// <summary>El reloj: la hora, los días, las estaciones, las edades y todos los plazos (ver <see cref="TimeDilation"/>).</summary>
    public long Tick { get; private set; }
    /// <summary>
    /// Pasos dados (<see cref="Step"/>). Sin <see cref="TimeDilation"/> son los mismos que <see cref="Tick"/>; con ella hay
    /// varios pasos por tick del reloj. Los turnos de re-buscar (movement.tickBucketCount) y lo que adelantan los ayudantes
    /// van por paso.
    /// </summary>
    public long Steps { get; private set; }
    /// <summary>¿El último <see cref="Step"/> avanzó el reloj (<see cref="Tick"/>)? Sin <see cref="TimeDilation"/>, siempre.</summary>
    public bool ClockAdvanced { get; private set; }
    /// <summary>
    /// Con <see cref="TimeDilation"/>: cuánto del próximo tick del reloj ya hicieron los pasos (0-1). Sin ella, 0. Para que
    /// lo que se dibuja con la hora (las olas) avance fluido entre un tick y otro.
    /// </summary>
    public double ClockProgress => Math.Min(1, clockDebt / timeDilation);

    /// <summary>
    /// Día dilatado (1 = apagado, lo normal). Cada paso mueve a los animales y a las semillas en el aire como siempre, y los
    /// animales deciden, comen, beben, cazan, huyen y crían igual; pero el reloj (<see cref="Tick"/>: la hora y la luz, los
    /// días, las estaciones, las edades y todos los plazos) avanza un tick cada <c>TimeDilation</c> pasos (en promedio), las
    /// necesidades de los animales bajan esa fracción por paso (lo mismo por tick del reloj), las excursiones empiezan con esa
    /// fracción de la probabilidad, y las plantas plantadas y las semillas en el suelo crecen, y cavan los que duermen, solo
    /// cuando avanza el reloj. Así, en la jornada del juego, el día que vive el jugador puede durar 17,5 minutos con los
    /// animales a la velocidad de 1×. Con timeDilation en la configuración, la fija ella en cada tick del reloj.
    /// </summary>
    public double TimeDilation
    {
        get => timeDilation;
        set
        {
            if (!(value >= 1) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "TimeDilation debe ser 1 o más.");
            timeDilation = value;
        }
    }
    double timeDilation = 1;
    double dilatedBreedChance = 1;
    double clockDebt;        // pasos acumulados hacia el próximo tick del reloj (TimeDilation)
    double stepFraction = 1; // qué fracción de un tick del reloj es este paso: 1 / TimeDilation
    bool clockStep = true;   // este paso avanza el reloj

    /// <summary>
    /// Con <see cref="TimeDilation"/>, en sus pasos: qué fracción de los apareamientos da cría, fuera de los corrales (1 = todos,
    /// lo normal). Con el reloj lento, encontrar pareja casi no les cuesta tiempo y crían de más; en un apareamiento sin cría
    /// no pasa nada más que lo que pasa al criar con las ganas (needs.mateCooldown), así que el que lo intentó tarda lo mismo
    /// en volver a intentarlo. Sin TimeDilation no cambia nada. Con timeDilation en la configuración, es su breedChance.
    /// </summary>
    public double DilatedBreedChance
    {
        get => dilatedBreedChance;
        set
        {
            if (!(value > 0 && value <= 1))
                throw new ArgumentOutOfRangeException(nameof(value), value, "DilatedBreedChance debe estar entre 0 (sin incluirlo) y 1.");
            dilatedBreedChance = value;
        }
    }

    /// <summary>
    /// Con <see cref="TimeDilation"/>, en sus pasos: qué fracción de las cazas resulta (1 = todas, lo normal). Con el reloj
    /// lento, perseguir y alcanzar a la presa casi no les cuesta tiempo y cazan de más; en las demás, la presa escapa y el
    /// cazador no busca comida por <see cref="DilatedHuntFailDays"/> (como cuando falla por territorio). Sin TimeDilation no
    /// cambia nada. Con timeDilation en la configuración, es su huntChance.
    /// </summary>
    public double DilatedHuntChance
    {
        get => dilatedHuntChance;
        set
        {
            if (!(value > 0 && value <= 1))
                throw new ArgumentOutOfRangeException(nameof(value), value, "DilatedHuntChance debe estar entre 0 (sin incluirlo) y 1.");
            dilatedHuntChance = value;
        }
    }
    double dilatedHuntChance = 1;

    /// <summary>
    /// Días del reloj que no busca comida el cazador al que se le escapó la presa por <see cref="DilatedHuntChance"/> (0,05
    /// por defecto, ~1,2 horas). Con timeDilation en la configuración, es su huntFailDays.
    /// </summary>
    public double DilatedHuntFailDays
    {
        get => dilatedHuntFailDays;
        set
        {
            if (!(value >= 0) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "DilatedHuntFailDays no puede ser negativo.");
            dilatedHuntFailDays = value;
        }
    }
    double dilatedHuntFailDays = 0.05;

    public double Day => (double)Tick / Config.World.TicksPerDay;
    /// <summary>0 = medianoche, 1 = mediodía.</summary>
    public double Daylight => daylight;
    /// <summary>La hora del día, de 0 (medianoche; el tick 0 es medianoche) a 24.</summary>
    public double Hour => (double)(Tick % Config.World.TicksPerDay) * 24 / Config.World.TicksPerDay;
    /// <summary>Todos los seres vivos (después de cada <see cref="Step"/> no quedan muertos aquí).</summary>
    public IReadOnlyList<Creature> Creatures => creatures;
    /// <summary>Todas las madrigueras del mapa, de todas las especies (con dig, aparecen y se derrumban).</summary>
    public IReadOnlyList<Burrow> Burrows => allBurrows;
    /// <summary>Las cuevas donde hibernan las especies con hibernation (vacío si ninguna hiberna).</summary>
    public IReadOnlyList<Cave> Caves => allCaves;
    /// <summary>
    /// Las madrigueras y arbustos donde se hiberna este invierno (hibernation.places burrow o bush): se arman al empezar la
    /// hibernación de cada especie, con las que hay en ese momento, y se deshacen al despertar.
    /// </summary>
    public IReadOnlyList<Cave> Dens => dens;
    /// <summary>Los arbustos del mapa (world.forest; vacío sin bosques).</summary>
    public IReadOnlyList<Bush> Bushes => bushes;
    /// <summary>¿Hay bosques (world.forest)?</summary>
    public bool HasForest => forestTile != null;
    /// <summary>¿Es bosque la casilla (tx, ty)?</summary>
    public bool IsForestTile(int tx, int ty) => forestTile != null && forestTile[tx, ty];
    /// <summary>¿Es bosque el punto (x, y), en px?</summary>
    public bool InForest(double x, double y) => forestTile != null && ForestAt(x, y);
    /// <summary>Hasta dónde ve <paramref name="c"/> ahora, en px (menos si está en el bosque).</summary>
    public double VisionOf(Creature c) =>
        forestTile != null && ForestAt(c.X, c.Y) ? Math.Min(visionPx, forestVisionPx[c.Species]) : visionPx;

    /// <summary>Se dispara en cada nacimiento, muerte, comida, trago y apareamiento. Null = sin costo.</summary>
    public event Action<SimEvent>? EventRaised;

    public int Population(int species) => alive[species];

    /// <summary>Radio de visión de los animales, en px.</summary>
    public double VisionPx => visionPx;

    /// <summary>Índices de las especies que <paramref name="species"/> puede comer.</summary>
    public IReadOnlyList<int> PreySpeciesOf(int species) => foodSpecies[species];

    /// <summary>
    /// Seres vivos de una especie a distancia ≤ <paramref name="radius"/> de (x, y), sobre el toro.
    /// Para mediciones y visores; no altera la simulación.
    /// </summary>
    public void FindInRadius(double x, double y, double radius, int species, List<Creature> results)
    {
        results.Clear();
        if (!gridFresh)
        {
            grid.Update(creatures);
            gridFresh = true;
        }
        int rings = grid.RingsFor(radius);
        if (rings < 0)
        {
            for (int cell = 0; cell < grid.CellCount; cell++) AddInRadius(grid.Cell(species, cell), x, y, radius, results);
            return;
        }
        for (int r = 0; r <= rings; r++)
        {
            grid.CollectRing(x, y, r, queryCells);
            foreach (int cell in queryCells) AddInRadius(grid.Cell(species, cell), x, y, radius, results);
        }
    }

    void AddInRadius(ReadOnlySpan<Creature> cell, double x, double y, double radius, List<Creature> results)
    {
        foreach (var c in cell)
            if (!c.Dead && Map.LoopDistance(x, y, c.X, c.Y) <= radius) results.Add(c);
    }

    public GeneDef? FindGene(string name) => Genes.FirstOrDefault(g => g.Name == name);

    bool ForestAt(double x, double y)
    {
        int tx = (int)(x / Map.TileSize), ty = (int)(y / Map.TileSize);
        if ((uint)tx >= (uint)Map.Size || (uint)ty >= (uint)Map.Size) (tx, ty) = Map.TileOf(x, y);
        return forestTile![tx, ty];
    }

    static int PlaceBits(List<SleepPlace>? places) => places?.Aggregate(0, (bits, p) => bits | 1 << (int)p) ?? 0;

    public SpeciesDef? FindSpecies(string name) => Species.FirstOrDefault(s => s.Name == name);

    /// <summary>Avanza un tick.</summary>
    public void Step()
    {
        Steps++;
        clockStep = ClockAdvanced = AdvancesClock();
        if (clockStep)
        {
            Tick++;
            daylight = ComputeDaylight(Tick);
            UpdateScheduledRest();
            if (seasonRng != null) UpdateSeason();
            if (hibernationOpen != null) UpdateHibernation();
            if (coldFactor != null) UpdateCold();
            foreach (var sp in Species)
                if (arrivalTick[sp.Index] == Tick) SpawnPopulation(sp); // llega una especie que empezaba más tarde
            if (Config.TimeDilation is { } td) timeDilation = ScheduledDilation(td);
        }
        stepFraction = 1 / timeDilation;
        grid.Update(creatures);
        if (CheckGrid) grid.CheckSameAsRebuilt(creatures);
        gridFresh = true;
        gridInUse = true;
        if (HasPens) CountPens();
        bool searched = UseHelperThreads && StartSearches();

        int count = creatures.Count;
        try
        {
            // Solo deciden los animales: la grilla dice, sin mirarlos, quiénes eran plantas o estaban muertos.
            var buckets = grid.BucketOfEach;
            for (int i = 0; i < count; i++)
            {
                if (notDeciding[buckets[i] + 1]) continue;
                var c = creatures[i];
                if (!c.Dead) DoActions(c);
            }
        }
        finally
        {
            if (searchesRunning) FinishSearches();
        }

        // Las crías que nacen en este bucle se agregan al final y también se mueven este tick (como el original).
        bool ahead = searched && StartPhysics(); // la física, solo si los ayudantes ya están despiertos (ver UseHelperThreads)
        try
        {
            // world.plantUpdateEvery: una planta fija a la que no le toca no haría nada (PlantedPhysics), así que la grilla
            // dice, sin mirarla, que se la puede saltar. Con juego.json, en cada tick le toca a ~230 de ~2.300. En un paso que
            // no avanza el reloj (TimeDilation) no le toca a ninguna: el turno 0 no es de nadie.
            var turns = grid.PlantTurns > 1 && !VisitAllPlants ? grid.TurnOfEach : default;
            byte due = clockStep ? (byte)(1 + (grid.PlantTurns - Tick % grid.PlantTurns) % grid.PlantTurns) : (byte)0;
            for (int i = 0; i < creatures.Count; i++)
            {
                // Antes de saltarse a nadie: al empezar un trozo, lo que adelantaron los ayudantes tiene que estar listo para
                // los que siguen (si la espera se saltara, se leería a medio escribir; ningún test lo pillaría seguro).
                if (ahead && i < physicsCount && (i & (PhysicsChunk - 1)) == 0) AwaitChunk(i / PhysicsChunk);
                if (i < turns.Length && turns[i] != 0 && turns[i] != due) continue;
                var c = creatures[i];
                if (ahead && i < physicsCount)
                {
                    if (c.Dead) continue;
                    if (c.IsPlant && c.Landed) { if (clockStep) PlantedPhysics(c); }
                    else DoPhysics(c, ref motions[i]);
                }
                else if (!c.Dead)
                {
                    if (c.IsPlant && c.Landed) { if (clockStep) PlantedPhysics(c); }
                    else DoPhysics(c, ref serialMotion);
                }
            }
        }
        finally
        {
            if (physicsRunning) FinishPhysics();
        }

        grid.RemoveDead(creatures);
        gridInUse = false;
        if (CheckGrid && creatures.FirstOrDefault(c => c.Dead) is { } missed)
            throw new InvalidOperationException($"Quedó un muerto en la lista: {missed}.");
        if (cavesPending) MoveIntoCaves();
        if (burrowsChange) UpdateBurrows();
        gridFresh = false; // todos se movieron
    }

    /// <summary>¿Avanza el reloj en este paso? Sin <see cref="TimeDilation"/>, siempre; con ella, uno de cada TimeDilation.</summary>
    bool AdvancesClock()
    {
        if (timeDilation == 1)
        {
            clockDebt = 0;
            return true;
        }
        clockDebt += 1;
        if (clockDebt < timeDilation) return false;
        clockDebt -= timeDilation;
        return true;
    }

    /// <summary>La dilatación que pide timeDilation para la hora del reloj: su factor en las horas del día vivido; si no, 1.</summary>
    double ScheduledDilation(TimeDilationConfig td)
    {
        long day = Tick / Config.World.TicksPerDay;
        if (day < td.FromDay || (day - td.FromDay) % td.EveryDays != 0) return 1;
        double hour = Hour;
        return hour >= td.FromHour && hour < td.ToHour ? td.Factor : 1;
    }

    /// <summary>
    /// ¿Puede <paramref name="eater"/> comerse a <paramref name="food"/> ahora mismo?
    /// Depende de la red trófica, de cuánto se parecen sus genes matchGene y de la etapa de la presa.
    /// </summary>
    public bool CanEat(Creature eater, Creature food)
    {
        if (!canEatSpecies[eater.Species, food.Species]) return false;
        var p = Config.Predation;
        double halfWidth = eater.Def.Config.PredationHalfWidth ?? p.HalfWidth;
        if (eater.Def.Config.OldPrey is { } old && AgeDays(food) >= old.MinAgeDays) halfWidth = old.HalfWidth; // veda de las jóvenes
        double center = PreferredStage(eater);
        double stage = food.IsPlant ? food.PlantSize : food.Needs[Need.Food];
        if (stage < center - halfWidth || stage > center + halfWidth) return false; // fuera incluso de la ventana más ancha
        if (InRefuge(food)) return false;
        double dist = MatchGene == null
            ? 0
            : MatchGene.Space.Distance(eater.Genes[MatchGene.Index], food.Genes[MatchGene.Index]);
        if (food.IsPlant && food.Def.Plant.Dispersal is { SpecializedColorNarrowing: > 0 } dc)
            dist *= 1 + dc.SpecializedColorNarrowing * Specialization(food); // especializada: rango de color más estrecho
        double window = halfWidth * Math.Pow(Math.Max(0, 1 - dist * p.DistanceFactor), p.Exponent);
        if (food.IsPlant && food.Def.Plant.Dispersal is { SpecializedDefense: > 0 } d)
            window *= 1 - d.SpecializedDefense * Specialization(food); // especializada: más difícil de comer entera
        return stage >= center - window && stage <= center + window;
    }

    /// <summary>Edad en días (desde que nació; los iniciales, desde el comienzo).</summary>
    public double AgeDays(Creature c) => (double)(Tick - c.BirthTick) / Config.World.TicksPerDay;

    /// <summary>Dieta de un animal: 0 = folívoro (celulosa), 1 = frugívoro (fructosa). Sin gen de dieta: 0.</summary>
    public double Diet(Creature c)
    {
        int g = c.Def.DietGeneIndex;
        return g < 0 ? 0 : ((PolygonSpace)Genes[g].Space).LinePosition(c.Genes[g]);
    }

    /// <summary>Fracción de las calorías de una presa entera que aprovecha: (1 − dieta)^dietExponent; 1 sin gen de dieta.</summary>
    double WholeFactor(Creature c) => c.Def.DietGeneIndex < 0 ? 1 : Math.Pow(1 - Diet(c), c.Def.Config.DietExponent);

    /// <summary>Fracción de las calorías de un fruto que aprovecha: dieta^dietExponent; 0 sin gen de dieta.</summary>
    double FruitFactor(Creature c) => c.Def.DietGeneIndex < 0 ? 0 : Math.Pow(Diet(c), c.Def.Config.DietExponent);

    /// <summary>¿Puede <paramref name="eater"/> comerse un fruto de <paramref name="food"/>? (planta con frutos, color parecido).</summary>
    public bool CanEatFruit(Creature eater, Creature food)
    {
        if (food.Fruits <= 0 || eater.Def.DietGeneIndex < 0 || !canEatSpecies[eater.Species, food.Species]) return false;
        var fruit = food.Def.Plant.Dispersal?.Fruit;
        if (fruit == null || FruitFactor(eater) <= 0) return false;
        if (MatchGene == null) return true;
        double dist = MatchGene.Space.Distance(eater.Genes[MatchGene.Index], food.Genes[MatchGene.Index]);
        if (food.Def.Plant.Dispersal!.SpecializedFruitColorNarrowing is > 0 and var k)
            dist *= 1 + k * Specialization(food); // especializada: rango de color de sus frutos más estrecho
        return dist <= fruit.MaxColorDistance;
    }

    /// <summary>
    /// Qué le conviene comer a <paramref name="eater"/> de <paramref name="food"/>: la presa entera (la mata),
    /// un fruto (la planta sigue viva) o nada. Elige lo que dé más calorías.
    /// </summary>
    public MealKind BestMeal(Creature eater, Creature food, out double calories)
    {
        var meal = MealKind.None;
        calories = 0;
        if (CanEat(eater, food))
        {
            double whole = WholeFactor(eater);
            if (whole > 0)
            {
                double value = food.IsPlant ? food.PlantSize : food.Needs[Need.Food];
                calories = food.Def.Config.CaloriesRate * value * whole;
                meal = MealKind.Whole;
            }
        }
        if (CanEatFruit(eater, food))
        {
            double fruit = food.Def.Plant.Dispersal!.Fruit!.Calories * FruitFactor(eater);
            if (meal == MealKind.None || fruit > calories)
            {
                calories = fruit;
                meal = MealKind.Fruit;
            }
        }
        return meal;
    }

    /// <summary>¿Está digiriendo (saciedad) y por eso no busca comida? Con digestMinFood, no si ya tiene hambre.</summary>
    public bool IsDigesting(Creature c) => Tick < c.DigestUntil && c.Needs[Need.Food] >= c.Def.Config.DigestMinFood;

    /// <summary>¿Está esperando después de una caza fallida (territorialidad)?</summary>
    public bool IsHuntCooldown(Creature c) => Tick < c.HuntCooldownUntil;

    /// <summary>¿Está escondido, donde nadie se lo puede comer: en su zona de refugio o dentro de su madriguera?</summary>
    public bool InRefuge(Creature c) => InRefugeZone(c) || InBurrow(c);

    /// <summary>¿Está en su zona de refugio (por la altura del suelo)?</summary>
    public bool InRefugeZone(Creature c) =>
        refuges[c.Species].Config is { } r && InHeightRange(Map.NormalizedHeight(c.X, c.Y), r);

    /// <summary>¿Está dentro de la madriguera que reclamó?</summary>
    public bool InBurrow(Creature c) =>
        c.Burrow is { } b && Map.LoopDistance(c.X, c.Y, b.X, b.Y) <= c.Def.Config.Burrows!.EnterTiles * Map.TileSize;

    static bool InHeightRange(double h, RefugeConfig r) => h >= r.MinHeight && h <= r.MaxHeight;

    /// <summary>¿Está dentro del arbusto donde va a dormir (species.sleep)? Para dibujarlo: ahí no se lo ve.</summary>
    public bool InBush(Creature c) =>
        c.SleepPlace == SleepPlace.Bush && c.Bush is { } b &&
        Map.LoopDistance(c.X, c.Y, b.X, b.Y) <= Config.World.Forest!.BushEnterTiles * Map.TileSize;

    /// <summary>¿Está escondido en la planta que reclamó (cobertura)? Ahí no es invulnerable: solo se lo ve de cerca.</summary>
    public bool InCover(Creature c) =>
        CoverStillThere(c) && Map.LoopDistance(c.X, c.Y, c.CoverPlant!.X, c.CoverPlant.Y) <= c.Def.Config.Cover!.EnterTiles * Map.TileSize;

    /// <summary>¿Sigue viva y grande la planta que reclamó?</summary>
    bool CoverStillThere(Creature c) =>
        c.CoverPlant is { Dead: false } p && p.PlantSize >= c.Def.Config.Cover!.MinPlantSize;

    /// <summary>
    /// ¿Se le esconde <paramref name="prey"/> a <paramref name="hunter"/>, que está a <paramref name="distance"/> px?
    /// Escondido en una planta, solo se lo ve a cover.visibleTiles o menos; quieto en un arbusto en el día dilatado
    /// (dilatedHide), solo a la fracción <see cref="BushVisibility"/> de la distancia a la que se lo vería normalmente.
    /// </summary>
    bool HiddenFrom(Creature hunter, Creature prey, double distance) =>
        prey.CoverPlant != null && distance > prey.Def.Config.Cover!.VisibleTiles * Map.TileSize && InCover(prey) ||
        prey.BushSince >= 0 && HiddenInBush(hunter, prey, distance);

    bool HiddenInBush(Creature hunter, Creature prey, double distance)
    {
        double visible = BushVisibility(prey);
        if (visible >= 1) return false;
        if (visible <= 0) return true;
        // A lo que lo vería normalmente: hasta la visión del cazador y, si la presa está en el bosque, su visión en el bosque.
        double sight = VisionOf(hunter);
        if (forestTile != null && ForestAt(prey.X, prey.Y)) sight = Math.Min(sight, forestVisionPx[hunter.Species]);
        return distance > visible * sight;
    }

    /// <summary>¿Puede <paramref name="hunter"/> ver a <paramref name="prey"/> (aunque esté escondido en una planta o un arbusto)?</summary>
    public bool CanSpot(Creature hunter, Creature prey) =>
        !HiddenFrom(hunter, prey, Map.LoopDistance(hunter.X, hunter.Y, prey.X, prey.Y));

    /// <summary>
    /// Con dilatedHide, en el día dilatado y quieto en un arbusto: qué fracción le queda de la distancia normal a la que lo
    /// ven (1 = como siempre, 0 = nadie lo ve). Si no, 1.
    /// </summary>
    public double BushVisibility(Creature c) =>
        HidesInBush(c) is { } h ? Fading(Steps - c.BushSince, h.InvisibleSteps, h.Stages) : 1;

    /// <summary>
    /// Con dilatedHide, en el día dilatado y quieto en un arbusto: qué fracción le queda de su visión normal para ver a sus
    /// depredadores y al jugador (1 = la de siempre, 0 = no los ve ni les teme). Si no, 1.
    /// </summary>
    public double BushAlertness(Creature c) =>
        HidesInBush(c) is { } h ? Fading(Steps - c.BushSince, h.CalmSteps, h.Stages) : 1;

    /// <summary>
    /// ¿Le corren ahora los relojes de dilatedHide (día dilatado, quieto en un arbusto, escondido o dormido)? Entonces
    /// <see cref="BushVisibility"/> dice cuánto se lo ve (así lo dibuja el juego).
    /// </summary>
    public bool BushClocksRun(Creature c) => HidesInBush(c) != null;

    /// <summary>
    /// Su dilatedHide, si ahora le corren los relojes: es día dilatado y está quieto en un arbusto, escondido (o dormido, con
    /// dilatedHide.asleep). Si no, null.
    /// </summary>
    DilatedHideConfig? HidesInBush(Creature c) =>
        c.BushSince >= 0 && timeDilation > 1 && c.Def.Config.DilatedHide is { } h && (c.HidingInBush || h.Asleep && c.Asleep) ? h : null;

    /// <summary>
    /// Baja de 1 a 0 en <paramref name="steps"/> pasos (null = nunca baja; 0 = de inmediato): parejo o, con
    /// <paramref name="stages"/>, a saltos, en ese número de periodos iguales.
    /// </summary>
    internal static double Fading(long elapsed, int? steps, int stages)
    {
        if (steps is not int n) return 1;
        if (elapsed >= n) return 0;
        if (stages > 0) return 1 - (double)(elapsed * stages / n) / stages; // los periodos ya cumplidos
        return 1 - (double)elapsed / n;
    }

    /// <summary>¿Tiene esta especie dónde esconderse (zona de refugio, madrigueras o plantas)?</summary>
    public bool HasRefuge(int species) => refuges[species].Config != null || burrows[species] != null || HasCover(species);

    /// <summary>¿Tiene madrigueras esta especie?</summary>
    public bool HasBurrows(int species) => burrows[species] != null;

    /// <summary>
    /// Cuántas plantas caben en la casilla (tx, ty): world.maxPlantsPerTile, o lo que da su suelo con world.fertility (o lo
    /// que diga la estación, en los cerros o en el resto; con suelo, sin pasar de lo que da el suelo), menos las que quita
    /// una madriguera (plantSlots), más las que agrega la tierra revuelta de las que se derrumbaron ahí (collapse.tilledSlots).
    /// En un surco, nunca menos de furrows.minPlants. Son los lugares comunes: aparte están los de cruza (<see cref="CrossSlots"/>).
    /// </summary>
    public int PlantCapacity(int tx, int ty)
    {
        if (built != null && built[tx, ty]) return 0;
        int room = Math.Max(0, SeasonPlantsPerTile(tx, ty) - tileSlotsTaken[tx, ty] + tileTilled[tx, ty]);
        return furrow != null && furrow[tx, ty] ? Math.Max(room, FurrowCfg.MinPlants) : room;
    }

    int SeasonPlantsPerTile(int tx, int ty)
    {
        int ground = soil != null ? SoilPlants(soil[tx, ty]) : Config.World.MaxPlantsPerTile;
        if (PlantSeason is not { } s) return ground;
        int? seasonal = hillTile![tx, ty] ? s.HillMaxPlantsPerTile ?? s.MaxPlantsPerTile : s.MaxPlantsPerTile;
        if (soil == null) return seasonal ?? ground;
        return seasonal is int v ? Math.Min(v, ground) : ground;
    }

    /// <summary>Suelo de la casilla (tx, ty), con world.fertility; null sin malla de suelo.</summary>
    public Soil? SoilOf(int tx, int ty) => soil?[tx, ty];

    /// <summary>Plantas que caben en un suelo (world.fertility), sin estación, madrigueras ni tierra revuelta.</summary>
    public int SoilPlants(Soil s)
    {
        var f = Config.World.Fertility!;
        return s switch { Soil.Fertile => f.FertilePlants, Soil.Cultivable => f.CultivablePlants, _ => f.SterilePlants };
    }

    /// <summary>Plantas extra que caben en la casilla (tx, ty) por tierra revuelta.</summary>
    public int TilledSlots(int tx, int ty) => tileTilled[tx, ty];

    /// <summary>
    /// Cuántas plantas hay en la casilla (tx, ty) en los lugares comunes (las que cuentan para <see cref="PlantCapacity"/>,
    /// también las semillas que vuelan sobre ella). Las del lugar de cruza: <see cref="CrossPlantsOnTile"/>.
    /// </summary>
    public int PlantsOnTile(int tx, int ty) => plantsPerTile[tx, ty];

    /// <summary>Para pruebas: fija la tierra revuelta de una casilla.</summary>
    internal void SetTilledSlots(int tx, int ty, int slots) => tileTilled[tx, ty] = slots;

    /// <summary>Estación actual (índice en seasons.list), o -1 sin estaciones.</summary>
    public int SeasonIndex => Config.Seasons is { } ss ? (int)(Tick / seasonTicks % ss.List.Count) : -1;

    /// <summary>Estación actual, o null sin estaciones.</summary>
    public SeasonConfig? Season => Config.Seasons?.List[SeasonIndex];

    /// <summary>
    /// La estación cuyas plantas por casilla rigen ahora: la actual o, en sus últimos días (tantos como el leadDays de la
    /// siguiente, seasons.list[].leadDays), la siguiente. Null sin estaciones.
    /// </summary>
    public SeasonConfig? PlantSeason
    {
        get
        {
            if (leadTicks == null) return Season;
            var list = Config.Seasons!.List;
            int i = SeasonIndex, next = (i + 1) % list.Count;
            return Tick % seasonTicks >= seasonTicks - leadTicks[next] ? list[next] : list[i];
        }
    }

    /// <summary>Días que lleva la estación actual (0 sin estaciones).</summary>
    public double SeasonDay => seasonTicks > 0 ? (double)(Tick % seasonTicks) / Config.World.TicksPerDay : 0;

    /// <summary>¿Es cerro la casilla (tx, ty)? (seasons.hillMinHeight; sin estaciones, ninguna lo es)</summary>
    public bool IsHillTile(int tx, int ty) => hillTile?[tx, ty] ?? false;

    /// <summary>
    /// Una vez al día, contando desde que empieza cada estación: si la estación pierde tierra revuelta, se revisa qué casillas
    /// la pierden. Al comenzar la estación (o cuando empiezan a regir las plantas de la siguiente, con su leadDays), o si
    /// alguna casilla perdió tierra revuelta, se marchitan las plantas que ya no caben.
    /// Con witherHalfLifeDays, en cambio, cada hora se marchita una parte de las que sobran.
    /// </summary>
    void UpdateSeason()
    {
        long into = Tick % seasonTicks;
        int ticksPerDay = Config.World.TicksPerDay;
        if (into % ticksPerDay == 0)
        {
            bool lost = Season!.TilledLoss is { } loss &&
                        LoseTilled(loss, (int)(into / ticksPerDay), (int)((seasonTicks + ticksPerDay - 1) / ticksPerDay));
            if (witherEveryTicks == 0 && (into == 0 || lost)) WitherExcessPlants(1);
        }
        // leadDays: las plantas de la siguiente estación rigen desde antes; las que sobran se marchitan ahí.
        if (witherEveryTicks == 0 && leadTicks is { } lt && lt[(SeasonIndex + 1) % lt.Length] is > 0 and var lead &&
            into == seasonTicks - lead) WitherExcessPlants(1);
        if (witherEveryTicks > 0 && Tick % witherEveryTicks == 0) WitherExcessPlants(witherChance);
    }

    /// <summary>
    /// Revisión del día <paramref name="day"/> (de <paramref name="days"/>) de una estación que pierde tierra revuelta. Cada
    /// casilla con tierra revuelta la pierde entera con una probabilidad diaria tal que, en toda la estación, la pierde la
    /// fracción loss.fraction; las que tienen más de loss.allAbove, con probabilidad 1 / (días que quedan): al terminar la
    /// estación no queda ninguna. Devuelve si alguna la perdió.
    /// </summary>
    bool LoseTilled(TilledLossConfig loss, int day, int days)
    {
        double daily = 1 - Math.Pow(1 - loss.Fraction, 1.0 / days);
        double untilTheEnd = 1.0 / (days - day);
        bool any = false;
        for (int tx = 0; tx < Map.Size; tx++)
        {
            for (int ty = 0; ty < Map.Size; ty++)
            {
                int slots = tileTilled[tx, ty];
                if (slots == 0) continue;
                double chance = loss.AllAbove is int above && slots > above ? untilTheEnd : daily;
                if (seasonRng!.NextDouble() >= chance) continue;
                tileTilled[tx, ty] = 0;
                any = true;
            }
        }
        return any;
    }

    /// <summary>
    /// En cada casilla con más plantas (ya caídas) de las que caben, cada una de las que sobran (al azar entre las de la
    /// casilla) se marchita con probabilidad <paramref name="chance"/> (1 = todas). La del lugar de cruza de un surco no
    /// cuenta: conserva su lugar.
    /// </summary>
    void WitherExcessPlants(double chance)
    {
        var plants = witherBuffer;
        plants.Clear();
        foreach (var c in creatures)
            if (c.IsPlant && c.Landed && !c.Dead && !c.InCrossSlot) plants.Add(c);
        for (int i = plants.Count - 1; i > 0; i--)
        {
            int j = seasonRng!.Below(i + 1);
            (plants[i], plants[j]) = (plants[j], plants[i]);
        }
        var kept = keptPerTile ??= new int[Map.Size, Map.Size];
        Array.Clear(kept);
        foreach (var c in plants)
        {
            if (kept[c.TileX, c.TileY] < PlantCapacity(c.TileX, c.TileY)) kept[c.TileX, c.TileY]++;
            else if (chance >= 1 || seasonRng!.NextDouble() < chance) Kill(c, DeathCause.Withered);
        }
        plants.Clear();
    }

    /// <summary>Ruinas de madrigueras de una especie que todavía impiden cavar cerca.</summary>
    public IReadOnlyList<Ruin> RuinsOf(int species) => ruins[species] ?? (IReadOnlyList<Ruin>)[];

    /// <summary>¿Se esconde esta especie en plantas grandes?</summary>
    public bool HasCover(int species) => Species[species].Config.Cover != null;

    /// <summary>¿Es un brote que todavía puede morir antes de establecerse?</summary>
    public static bool IsSeedling(Creature c) =>
        c.IsPlant && c.Landed && c.Def.Plant.Seedling is { } s && c.PlantSize < s.UntilSize;

    /// <summary>Etapa de presa que prefiere un comedor: su gen de etapa, o predation.center si no tiene.</summary>
    public double PreferredStage(Creature c)
    {
        int g = c.Def.StageGeneIndex;
        if (g < 0) return Config.Predation.Center;
        return ((PolygonSpace)Genes[g].Space).LinePosition(c.Genes[g]);
    }

    double ComputeDaylight(long tick) =>
        0.5 - 0.5 * Math.Cos((double)tick / Config.World.TicksPerDay * MathUtil.Tau);

    /// <summary>species.sleep.hours: el sueño de cada especie con horario a esta hora (ver <see cref="SleepConfig.RestAt"/>).</summary>
    void UpdateScheduledRest()
    {
        if (scheduledRest == null) return;
        double cap = Config.Needs.Caps[Need.Rest], hour = Hour;
        foreach (var sp in Species)
            scheduledRest[sp.Index] = sp.Config.Sleep is { Hours: not null } s ? s.RestAt(hour, cap) : double.NaN;
    }

    // ------------------------------------------------------------------ población

    /// <summary>
    /// Reparte las madrigueras de cada especie en tierra seca, separadas al menos minSpacingTiles.
    /// Usa su propio generador (derivado de la semilla) para que activarlas no cambie la población inicial:
    /// así una comparación con y sin madrigueras parte igual.
    /// </summary>
    List<Burrow>?[] PlaceBurrows()
    {
        var result = new List<Burrow>?[Species.Count];
        var placeRng = new Rng(Seed ^ 0x6D61647269677561UL); // "madrigua"
        foreach (var sp in Species)
        {
            if (sp.Config.Burrows is not { } cfg) continue;
            var list = new List<Burrow>();
            for (int attempt = 0; attempt < 1000 * cfg.Count && list.Count < cfg.Count; attempt++)
            {
                double x = placeRng.NextDouble() * Map.Width, y = placeRng.NextDouble() * Map.Width;
                if (BurrowSiteOk(sp.Index, cfg, list, x, y)) AddBurrow(list, new Burrow(sp.Index, x, y, cfg.Capacity));
            }
            result[sp.Index] = list;
        }
        return result;
    }

    /// <summary>
    /// Agrega una madriguera al mapa; si ocupa lugar de plantas (plantSlots), su casilla admite menos.
    /// Con collapse.halfLifeDays se sortea cuánto va a durar.
    /// </summary>
    void AddBurrow(List<Burrow> list, Burrow b)
    {
        list.Add(b);
        allBurrows.Add(b);
        TakePlantSlots(b, +1);
        if (Species[b.Species].Config.Burrows!.Collapse?.HalfLifeDays is double halfLife)
        {
            // Vida exponencial: la probabilidad de caerse no depende de la edad, y la mitad dura menos que halfLife.
            double days = -Math.Log(1 - burrowRng.NextDouble()) * halfLife / Math.Log(2);
            b.CollapseTick = Tick + Math.Max(1, (long)Math.Round(days * Config.World.TicksPerDay));
        }
    }

    /// <summary>Saca del mapa la madriguera <paramref name="index"/> de la lista de su especie (se derrumbó).</summary>
    void RemoveBurrow(List<Burrow> list, int index)
    {
        var b = list[index];
        list.RemoveAt(index);
        allBurrows.Remove(b);
        TakePlantSlots(b, -1);
    }

    void TakePlantSlots(Burrow b, int sign)
    {
        int slots = Species[b.Species].Config.Burrows!.PlantSlots;
        if (slots == 0) return;
        var (tx, ty) = Map.TileOf(b.X, b.Y);
        tileSlotsTaken[tx, ty] += sign * slots;
    }

    /// <summary>
    /// ¿Se puede hacer una madriguera en (x, y)? Tierra seca, a la altura permitida y lejos de las demás
    /// (y de las ruinas recientes, que cuentan como si siguieran ahí).
    /// </summary>
    bool BurrowSiteOk(int species, BurrowConfig cfg, List<Burrow> existing, double x, double y)
    {
        if (HasWalls && (InPen(x, y) || IsBuilt(x, y))) return false; // en un corral o en una construcción no se cava
        double h = Map.NormalizedHeight(x, y);
        if (Map.GroundLevel(x, y) <= Map.WaterLevelPx || h < cfg.MinHeight || h > cfg.MaxHeight) return false;
        double spacing = (cfg.ForestSpacingTiles is double inForest && forestTile != null && ForestAt(x, y) ? inForest : cfg.MinSpacingTiles) *
                         Map.TileSize;
        foreach (var b in existing)
            if (Map.LoopDistance(x, y, b.X, b.Y) < spacing) return false;
        if (ruins[species] is { } rs)
            foreach (var r in rs)
                if (Map.LoopDistance(x, y, r.X, r.Y) < spacing) return false;
        return true;
    }

    /// <summary>
    /// Cava una madriguera donde está (ver <see cref="DigConfig"/>): mientras duerme o, si empezó al huir, de emergencia.
    /// Si deja de dormir o se mueve más de media casilla, pierde lo avanzado. La de emergencia la reclama al terminarla.
    /// </summary>
    void Dig(Creature c, BurrowConfig cfg)
    {
        if (HasPens && InPen(c)) return; // en un corral no se cava
        if (c.FleeDigging)
        {
            if (++c.DigTicks < FleeDigTicksNeeded(cfg)) return;
            c.FleeDigging = false;
            c.DigTicks = 0;
            var own = burrows[c.Species]!;
            if (own.Count >= cfg.Dig!.MaxCount || !BurrowSiteOk(c.Species, cfg, own, c.DigX, c.DigY)) return; // otro terminó antes
            var dug = new Burrow(c.Species, c.DigX, c.DigY, cfg.Capacity) { Dug = true, LastUsedTick = Tick };
            AddBurrow(own, dug);
            Stats.BurrowsDug[c.Species]++;
            Stats.BurrowsDugFleeing[c.Species]++;
            Claim(c, dug);
            c.TargetKind = TargetKind.Refuge;
            c.TargetCreature = null;
            c.TargetPoint = new Vec2(dug.X, dug.Y);
            return;
        }
        if (c.TopNeed != Need.Rest || (sleepPlaces[c.Species] != 0 && !c.Asleep))
        {
            c.DigTicks = 0;
            return;
        }
        var list = burrows[c.Species]!;
        if (c.DigTicks > 0 && Map.LoopDistance(c.X, c.Y, c.DigX, c.DigY) > 0.5 * Map.TileSize) c.DigTicks = 0;
        if (!clockStep) return; // cava mientras duerme, y el sueño va con la hora: con TimeDilation, cuando avanza el reloj
        if (c.DigTicks == 0)
        {
            // Si puede empezar se revisa cada tickBucketCount ticks: es la parte cara.
            if (!IsBucketTick(c) || list.Count >= cfg.Dig!.MaxCount || !BurrowSiteOk(c.Species, cfg, list, c.X, c.Y)) return;
            (c.DigX, c.DigY) = (c.X, c.Y);
        }
        if (++c.DigTicks < DigTicksNeeded(cfg)) return;
        c.DigTicks = 0;
        if (list.Count >= cfg.Dig!.MaxCount || !BurrowSiteOk(c.Species, cfg, list, c.DigX, c.DigY)) return; // otro terminó antes
        AddBurrow(list, new Burrow(c.Species, c.DigX, c.DigY, cfg.Capacity) { Dug = true, LastUsedTick = Tick });
        Stats.BurrowsDug[c.Species]++;
    }

    /// <summary>Ticks de sueño en el mismo lugar para terminar una madriguera.</summary>
    public int DigTicksNeeded(BurrowConfig cfg) =>
        Math.Max(1, (int)Math.Round(cfg.Dig!.DigDays * Config.World.TicksPerDay));

    /// <summary>Ticks para cavar una madriguera de emergencia al huir (dig.fleeDigDays).</summary>
    public int FleeDigTicksNeeded(BurrowConfig cfg) =>
        Math.Max(1, (int)Math.Round(cfg.Dig!.FleeDigDays!.Value * Config.World.TicksPerDay));

    /// <summary>Cuánto lleva de la madriguera que está cavando (0 a 1); 0 si no cava.</summary>
    public double DigProgress(Creature c)
    {
        if (c.DigTicks == 0 || c.Def.Config.Burrows is not { Dig: not null } cfg) return 0;
        return (double)c.DigTicks / (c.FleeDigging ? FleeDigTicksNeeded(cfg) : DigTicksNeeded(cfg));
    }

    /// <summary>
    /// Al huir sin madriguera con cupo: si cava de emergencia (fleeDigDays), el depredador está lejos y ahí se puede cavar,
    /// se detiene a cavar. Devuelve si empezó.
    /// </summary>
    bool StartFleeDig(Creature c)
    {
        if (c.Def.Config.Burrows is not { Dig: { FleeDigDays: not null } dig } cfg || !FleeDigSafe(c, dig)) return false;
        var list = burrows[c.Species]!;
        if (list.Count >= dig.MaxCount || !BurrowSiteOk(c.Species, cfg, list, c.X, c.Y)) return false;
        c.FleeDigging = true;
        c.DigTicks = 0;
        (c.DigX, c.DigY) = (c.X, c.Y);
        return true;
    }

    /// <summary>¿Está el depredador todavía a más de fleeSafeTiles?</summary>
    bool FleeDigSafe(Creature c, DigConfig dig) =>
        !HasThreat(c) || ThreatDistance(c) > dig.FleeSafeTiles * Map.TileSize;

    /// <summary>¿Puede seguir cavando de emergencia? Sigue con miedo, el depredador lejos y no se ha movido.</summary>
    bool KeepFleeDigging(Creature c, int next) =>
        next == Need.Safety && FleeDigSafe(c, c.Def.Config.Burrows!.Dig!) &&
        Map.LoopDistance(c.X, c.Y, c.DigX, c.DigY) <= 0.5 * Map.TileSize;

    /// <summary>
    /// Derrumba las madrigueras que nadie reclamó durante abandonDays y las que cumplieron su tiempo (collapse.halfLifeDays),
    /// y olvida las ruinas que ya no impiden cavar.
    /// </summary>
    void UpdateBurrows()
    {
        for (int s = 0; s < burrows.Length; s++)
        {
            if (burrows[s] is not { } list) continue;
            long limit = Species[s].Config.Burrows!.Dig?.AbandonDays is double days
                ? (long)Math.Round(days * Config.World.TicksPerDay)
                : long.MaxValue;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var b = list[i];
                if (Tick >= b.ColorUntilTick)
                {
                    b.Color = null; // se le acabó el color (colorLockDays): queda abierta
                    b.ColorUntilTick = long.MaxValue;
                }
                if (Tick >= b.CollapseTick)
                {
                    CollapseBurrow(list, i, aged: true);
                }
                else if (b.Claims > 0)
                {
                    b.LastUsedTick = Tick;
                }
                else if (Tick - b.LastUsedTick > limit)
                {
                    CollapseBurrow(list, i, aged: false);
                }
            }
            if (ruins[s] is { Count: > 0 } rs)
                for (int i = rs.Count - 1; i >= 0; i--)
                    if (rs[i].UntilTick <= Tick) rs.RemoveAt(i);
        }
    }

    /// <summary>
    /// Se cae una madriguera: salen los que estaban dentro o iban hacia ella, y (con collapse) deja una ruina y tierra revuelta.
    /// </summary>
    void CollapseBurrow(List<Burrow> list, int index, bool aged)
    {
        var b = list[index];
        if (b.Claims > 0)
        {
            foreach (var c in creatures)
            {
                if (c.Burrow != b) continue;
                if (c.SleepPlace == SleepPlace.Burrow) (c.SleepPlace, c.Asleep) = (SleepPlace.None, false); // lo despierta
                LeaveBurrow(c);
                FleeFromThreat(c); // a la intemperie: huye hasta decidir de nuevo
            }
        }
        RemoveBurrow(list, index);
        Stats.BurrowsCollapsed[b.Species]++;
        if (aged) Stats.BurrowsAged[b.Species]++;
        if (Species[b.Species].Config.Burrows!.Collapse is not { } col) return;
        if (col.RuinDays > 0)
            ruins[b.Species]!.Add(new Ruin(b.Species, b.X, b.Y, Tick + (long)Math.Round(col.RuinDays * Config.World.TicksPerDay)));
        if (col.TilledSlots > 0)
        {
            var (tx, ty) = Map.TileOf(b.X, b.Y);
            tileTilled[tx, ty] = Math.Max(tileTilled[tx, ty], Math.Min(col.MaxTilledSlots, tileTilled[tx, ty] + col.TilledSlots));
        }
    }

    /// <summary>¿Llegó ya la población inicial de esta especie (arrivalDay)?</summary>
    public bool HasArrived(int species) => Tick >= arrivalTick[species];

    void SpawnInitialPopulation()
    {
        foreach (var sp in Species)
            if (arrivalTick[sp.Index] == 0) SpawnPopulation(sp);
    }

    /// <summary>¿Está el suelo en (x, y) bajo el nivel del agua (sin olas)?</summary>
    public bool UnderWater(double x, double y) => Map.GroundLevel(x, y) <= Map.WaterLevelPx;

    /// <summary>
    /// (x, y) si es tierra; si no, otro punto al azar en tierra. Usa su propio generador para que el resto de la población
    /// inicial parta igual que sin plant.drownInWater.
    /// </summary>
    (double X, double Y) OnLand(double x, double y)
    {
        landRng ??= new Rng(Seed ^ 0x7469657272616C61UL); // "tierrala"
        for (int i = 0; i < 1000 && UnderWater(x, y); i++)
            (x, y) = (landRng.Range(0, Map.Width), landRng.Range(0, Map.Width));
        return (x, y);
    }

    /// <summary>
    /// Con world.fertility: (x, y) si en su casilla cabe alguna planta (y es tierra, con <paramref name="land"/>); si no, otro
    /// punto al azar que cumpla. Con el mismo generador aparte que <see cref="OnLand"/>.
    /// </summary>
    (double X, double Y) WherePlantsFit(double x, double y, bool land)
    {
        landRng ??= new Rng(Seed ^ 0x7469657272616C61UL); // "tierrala"
        bool Fits(double px, double py)
        {
            var (tx, ty) = Map.TileOf(px, py);
            return (!land || !UnderWater(px, py)) && PlantCapacity(tx, ty) > 0;
        }
        for (int i = 0; i < 1000 && !Fits(x, y); i++)
            (x, y) = (landRng.Range(0, Map.Width), landRng.Range(0, Map.Width));
        return (x, y);
    }

    /// <summary>
    /// Los initialCount individuos de una especie, repartidos al azar (al comienzo o al llegar, con arrivalDay), o saliendo
    /// de sus cuevas (arriveFromCaves).
    /// </summary>
    void SpawnPopulation(SpeciesDef sp)
    {
        var jitter = sp.Config.InitialJitter;
        var caves = sp.Config.ArriveFromCaves ? allCaves.Where(cv => cv.Species == sp.Index).ToList() : null;
        for (int i = 0; i < sp.Config.InitialCount; i++)
        {
            double x = rng.Range(0, Map.Width), y = rng.Range(0, Map.Width), angle = rng.Angle();
            if (caves is { Count: > 0 })
            {
                // Una cueva por turno; el lugar al azar ya sorteado da el rumbo y la distancia (hasta una casilla, como al
                // despertar), para que el resto de la población salga igual que al azar.
                var cave = caves[i % caves.Count];
                double a = x / Map.Width * 2 * Math.PI, r = y / Map.Width * Map.TileSize;
                (x, y, angle) = (Map.Wrap(cave.X + r * Math.Cos(a)), Map.Wrap(cave.Y + r * Math.Sin(a)), a);
            }
            if (sp.IsPlant && soil != null) (x, y) = WherePlantsFit(x, y, sp.Plant.DrownInWater);
            else if (sp.IsPlant && sp.Plant.DrownInWater) (x, y) = OnLand(x, y);
            var genes = new Vec2[Genes.Count];
            for (int g = 0; g < Genes.Count; g++)
            {
                var j = sp.Config.InitialJitterByGene.GetValueOrDefault(Genes[g].Name, jitter);
                genes[g] = Genes[g].Space.Mutate(sp.InitialGenes[g], rng, j.MaxStep, j.Exponent);
            }

            var c = CreateCreature(sp, x, y, angle, genes, generation: 0, parentA: null, parentB: null);
            if (sp.Config.Diploid != null) InitialAlleles(sp, c);
            c.Z = Map.GroundLevel(x, y);
            if (sp.IsPlant)
            {
                c.PlantSize = rng.NextDouble();
                c.Landed = true;
            }
            else
            {
                double food = rng.Range(0.3333, 0.6666); // se sortea igual, para que el resto de la población parta igual
                c.Needs[Need.Food] = sp.Config.InitialFood ?? food;
                c.Needs[Need.Water] = rng.Range(0.3333, 0.6666);
            }
            Add(c);
        }
    }

    Creature CreateCreature(SpeciesDef sp, double x, double y, double angle, Vec2[] genes,
        int generation, Creature? parentA, Creature? parentB)
    {
        var c = new Creature(nextId++, sp, genes)
        {
            X = x,
            Y = y,
            Angle = angle,
            Generation = generation,
            BirthTick = Tick,
            ParentA = parentA?.Id,
            ParentB = parentB?.Id,
        };
        if (!sp.IsPlant)
        {
            c.Name = NameGenerator.Next(rng);
            c.TickBucket = rng.Below(Config.Movement.TickBucketCount);
            for (int i = 0; i < Need.Count; i++) c.Needs[i] = rng.NextDouble();
            c.Needs[Need.Mate] = 1;
            c.Needs[Need.Rest] = 1;
            c.Needs[Need.Care] = 1;
        }
        return c;
    }

    void Add(Creature c)
    {
        Append(c);
        alive[c.Species]++;
        if (c.IsPlant)
        {
            (c.TileX, c.TileY) = Map.TileOf(c.X, c.Y);
            TileCount(c)++;
        }
    }

    /// <summary>Agrega a <paramref name="c"/> al final de la lista de seres (así entra a la lista, siempre).</summary>
    void Append(Creature c)
    {
        c.ListOrder = ++listOrder;
        creatures.Add(c);
    }

    /// <summary>
    /// La lista de seres cambió de otra forma que con nacimientos al final y muertes en un tick, o alguien cambió de lugar
    /// entre ticks: la grilla se arma entera la próxima vez.
    /// </summary>
    void ListChanged()
    {
        gridFresh = false;
        grid.Invalidate();
    }

    /// <summary>Dónde cuenta la planta <paramref name="c"/> en su casilla: en los lugares comunes o en el de cruza.</summary>
    ref int TileCount(Creature c) => ref c.InCrossSlot ? ref crossPerTile[c.TileX, c.TileY] : ref plantsPerTile[c.TileX, c.TileY];

    // ------------------------------------------------------------------ genética diploide

    /// <summary>
    /// Población inicial: el primer alelo es el gen que se sorteó como siempre; el segundo, otro sorteo alrededor
    /// del valor inicial (con la misma variación inicial de ese gen). Dominancias al azar. En los genes de
    /// diploid.initialHidden, el segundo varía como dice ahí y su dominancia llega solo hasta diploid.initialHiddenDominance.
    /// </summary>
    void InitialAlleles(SpeciesDef sp, Creature c)
    {
        var dip = sp.Config.Diploid!;
        var jitter = sp.Config.InitialJitter;
        var alleles = new Allele[2 * Genes.Count];
        for (int g = 0; g < Genes.Count; g++)
        {
            bool hidden = dip.InitialHidden.TryGetValue(Genes[g].Name, out var hj);
            var j = hidden ? hj! : sp.Config.InitialJitterByGene.GetValueOrDefault(Genes[g].Name, jitter);
            var second = Genes[g].Space.Mutate(sp.InitialGenes[g], geneticsRng, j.MaxStep, j.Exponent);
            alleles[2 * g] = new Allele(c.Genes[g], geneticsRng.NextDouble());
            alleles[2 * g + 1] = new Allele(second, geneticsRng.NextDouble() * (hidden ? dip.InitialHiddenDominance : 1));
        }
        c.Alleles = alleles;
        ExpressAlleles(sp, alleles, c.Genes).ApplyTo(c);
    }

    /// <summary>Cómo se expresaron los alelos de un ser: el modo y, con codominanceBackground, qué alelo quedó de fondo.</summary>
    readonly record struct Expressed(Expression Mode, ulong ByRule, ulong Second)
    {
        public void ApplyTo(Creature c)
        {
            c.Expression = Mode;
            c.BackgroundByRule = ByRule;
            c.BackgroundIsSecond = Second;
        }
    }

    /// <summary>
    /// Llena <paramref name="genes"/> con lo que expresan los alelos y devuelve cómo: el modo de expresión es el de la
    /// especie o, con diploid.expressionGene, la esquina que más pesa en ese gen (que se expresa con dominancia completa).
    /// Con codominancia y codominanceBackground whitest, en los genes de disco el fondo es el alelo más cercano al blanco
    /// (o, con probabilidad codominanceSwap, el otro).
    /// </summary>
    Expressed ExpressAlleles(SpeciesDef sp, Allele[] alleles, Vec2[] genes)
    {
        var dip = sp.Config.Diploid!;
        var mode = dip.Expression;
        int eg = sp.ExpressionGeneIndex;
        if (eg >= 0)
        {
            genes[eg] = Allele.Express(Genes[eg].Space, alleles[2 * eg], alleles[2 * eg + 1]);
            mode = Allele.Mode((PolygonSpace)Genes[eg].Space, genes[eg]);
        }
        bool whitest = mode == Expression.Codominance && dip.CodominanceBackground == CodominanceBackground.Whitest;
        ulong byRule = 0, second = 0;
        for (int g = 0; g < Genes.Count; g++)
        {
            if (g == eg) continue;
            Allele a = alleles[2 * g], b = alleles[2 * g + 1];
            if (sp.IsIncompleteGene(g)) genes[g] = Genes[g].Space.Blend(a.Value, b.Value); // diploid.incompleteGenes
            else if (whitest && Genes[g].Space is DiskSpace)
            {
                double wa = a.Value.LengthSquared, wb = b.Value.LengthSquared;
                int shown = wa < wb ? 0 : wb < wa ? 1 : a.Dominance >= b.Dominance ? 0 : 1;
                if (dip.CodominanceSwap > 0 && geneticsRng.NextDouble() < dip.CodominanceSwap) shown = 1 - shown;
                genes[g] = alleles[2 * g + shown].Value;
                byRule |= 1UL << g;
                if (shown == 1) second |= 1UL << g;
            }
            else genes[g] = Allele.Express(Genes[g].Space, a, b, mode);
        }
        return new Expressed(mode, byRule, second);
    }

    /// <summary>
    /// Cría diploide: un alelo al azar de cada padre por gen, con mutación. Devuelve los genes que se expresan y, en
    /// <paramref name="expressed"/>, cómo se expresan.
    /// </summary>
    Vec2[] InheritAlleles(SpeciesDef sp, Creature mother, Creature father, out Allele[] alleles, out Expressed expressed)
    {
        alleles = new Allele[2 * Genes.Count];
        var genes = new Vec2[Genes.Count];
        for (int g = 0; g < Genes.Count; g++)
        {
            alleles[2 * g] = Gamete(sp, mother, g);
            alleles[2 * g + 1] = Gamete(sp, father, g);
        }
        expressed = ExpressAlleles(sp, alleles, genes);
        return genes;
    }

    /// <summary>El alelo que <paramref name="parent"/> pasa a una cría para el gen <paramref name="g"/>.</summary>
    Allele Gamete(SpeciesDef sp, Creature parent, int g)
    {
        var a = parent.Alleles![2 * g + geneticsRng.Below(2)];
        var m = sp.Mutation[g];
        var value = m == null ? a.Value : Genes[g].Space.Mutate(a.Value, geneticsRng, m.MaxStep, m.Exponent);
        double step = sp.Config.Diploid!.DominanceStep;
        double dominance = step > 0 ? Math.Clamp(a.Dominance + geneticsRng.Range(-step, step), 0, 1) : a.Dominance;
        return new Allele(value, dominance);
    }

    /// <summary>
    /// Planta diploide: la planta de su especie más cercana a la madre que puede dar polen. Null si no hay ninguna.
    /// </summary>
    Creature? PollenDonor(Creature mother)
    {
        var cfg = mother.Def.Config.Diploid!;
        return NearestPlant(mother.X, mother.Y, ownSpecies[mother.Species], cfg.PollenTiles * Map.TileSize,
            p => p != mother && p.PlantSize >= cfg.MinDonorSize);
    }

    /// <summary>Lo que un ser pasa a sus crías en el gen g: su gen, o con epigenética no heredable, el gen sin correr.</summary>
    static Vec2 HeritableGene(Creature c, int g) =>
        g == c.Def.EpigeneticGeneIndex && c.EpigeneticBase is { } inherited ? inherited : c.Genes[g];

    Vec2[] InheritGenes(SpeciesDef sp, Creature parent, Creature? other)
    {
        var result = new Vec2[Genes.Count];
        for (int g = 0; g < Genes.Count; g++)
        {
            var space = Genes[g].Space;
            Vec2 start = other == null ? HeritableGene(parent, g) : space.Blend(HeritableGene(parent, g), HeritableGene(other, g));
            var m = sp.Mutation[g];
            result[g] = m == null ? start : space.Mutate(start, rng, m.MaxStep, m.Exponent);
        }
        return result;
    }

    /// <summary>Suelta una semilla de <paramref name="parent"/> en (x, y). <paramref name="speedFactor"/> &gt; 1 = viento.</summary>
    void SpawnSeed(Creature parent, double x, double y, SeedOrigin origin, double speedFactor = 1)
    {
        var sp = parent.Def;
        Creature? father = null;
        Allele[]? alleles = null;
        Expressed expressed = default;
        Vec2[] genes;
        if (sp.Config.Diploid is { } dip)
        {
            father = PollenDonor(parent);
            if (father == null)
            {
                if (!dip.Selfing)
                {
                    Stats.Unpollinated[sp.Index]++;
                    return; // sin polen no hay semilla
                }
                father = parent;
                Stats.Selfed[sp.Index]++;
            }
            genes = InheritAlleles(sp, parent, father, out alleles, out expressed);
        }
        else if (parent.Alleles != null)
        {
            genes = HybridSeedGenes(sp, parent, out alleles, out expressed); // hija de una cruza: sigue diploide
        }
        else
        {
            genes = InheritGenes(sp, parent, null);
        }
        var seed = CreateCreature(sp, x, y, parent.Angle, genes, parent.Generation + 1, parent, father);
        seed.Alleles = alleles;
        expressed.ApplyTo(seed);
        seed.Origin = origin;
        seed.SeedSpeedFactor = speedFactor * sp.Plant.SeedRangeFactor;
        seed.Z = Map.GroundLevel(seed.X, seed.Y) + SpawnHeightAboveGround;
        Burst(seed, rng.Angle());
        Add(seed);
        Stats.Births[sp.Index]++;
        Stats.Dispersal[sp.Index, (int)origin]++;
        Raise(SimEventType.Born, seed, parent);
    }

    // ------------------------------------------------------------------ dispersión de semillas

    /// <summary>
    /// La planta se reproduce. Sin gen de dispersión suelta una semilla normal. Con él, sortea el modo
    /// (fruto, viento, abrojo) con los pesos de su gen; un modo apagado en la configuración da una semilla normal.
    /// Con specializeAt no sortea: en la zona básica suelta una semilla normal y fuera usa el modo de su esquina.
    /// </summary>
    void Reproduce(Creature plant)
    {
        var d = plant.Def.Plant.Dispersal;
        if (d is { SpecializeAt: not null })
        {
            var (mode, strength) = DispersalMode(plant);
            switch (mode)
            {
                case 0 when d.Fruit != null:
                    AddFruit(plant, d.Fruit);
                    return;
                case 1 when d.Wind != null:
                    SpawnSeed(plant, plant.X, plant.Y, SeedOrigin.Wind, 1 + (d.Wind.MaxRangeFactor - 1) * Math.Pow(strength, d.Exponent));
                    return;
                case 2 when d.Burr != null:
                    AddBurr(plant, d.Burr);
                    return;
            }
        }
        else if (d != null)
        {
            var w = DispersalWeights(plant);
            double r = rng.NextDouble();
            if (r < w[0])
            {
                if (d.Fruit != null)
                {
                    AddFruit(plant, d.Fruit);
                    return;
                }
            }
            else if (r < w[0] + w[1])
            {
                if (d.Wind != null)
                {
                    SpawnSeed(plant, plant.X, plant.Y, SeedOrigin.Wind, 1 + (d.Wind.MaxRangeFactor - 1) * Math.Pow(w[1], d.Exponent));
                    return;
                }
            }
            else if (d.Burr != null)
            {
                AddBurr(plant, d.Burr);
                return;
            }
        }
        SpawnSeed(plant, plant.X, plant.Y, SeedOrigin.Parent);
    }

    /// <summary>Cuelga un fruto. Si ya tiene el máximo, el más viejo cae bajo la madre como semilla normal.</summary>
    void AddFruit(Creature plant, FruitConfig f)
    {
        if (plant.Fruits < f.MaxOnPlant)
        {
            plant.Fruits++;
            return;
        }
        Stats.Dispersal[plant.Species, (int)DispersalCounter.FruitsFallen]++;
        SpawnSeed(plant, plant.X, plant.Y, SeedOrigin.Parent);
    }

    /// <summary>
    /// Un animal se come un fruto: la planta sigue viva. Cada semilla sobrevive al estómago con probabilidad
    /// igual a la dieta del animal (0 folívoro, 1 frugívoro); las que sobreviven salen juntas transitDays después.
    /// </summary>
    void EatFruit(Creature eater, Creature plant)
    {
        var d = plant.Def.Plant.Dispersal!;
        var f = d.Fruit!;
        int s = plant.Species;
        plant.Fruits--;
        Stats.Dispersal[s, (int)DispersalCounter.FruitsEaten]++;
        SwallowSeeds(eater, plant, f, d);
    }

    /// <summary>
    /// Se comen entera una planta con frutos colgando (fruit.onPlantEaten): se pierden, caen ahí como semillas normales
    /// (uno por fruto) o el animal se los traga y sus semillas pasan por su estómago.
    /// </summary>
    void FruitsOfEatenPlant(Creature eater, Creature plant)
    {
        var d = plant.Def.Plant.Dispersal!;
        int s = plant.Species;
        switch (d.Fruit?.OnPlantEaten ?? FruitsOnEatenPlant.Lost)
        {
            case FruitsOnEatenPlant.Swallowed:
                for (; plant.Fruits > 0; plant.Fruits--)
                {
                    Stats.Dispersal[s, (int)DispersalCounter.FruitsEaten]++;
                    SwallowSeeds(eater, plant, d.Fruit!, d);
                }
                break;
            case FruitsOnEatenPlant.Fall:
                for (; plant.Fruits > 0; plant.Fruits--)
                {
                    Stats.Dispersal[s, (int)DispersalCounter.FruitsFallen]++;
                    SpawnSeed(plant, plant.X, plant.Y, SeedOrigin.Parent);
                }
                break;
            default:
                Stats.Dispersal[s, (int)DispersalCounter.FruitsLostWithPlant] += plant.Fruits;
                plant.Fruits = 0;
                break;
        }
    }

    /// <summary>
    /// Supervivencia base de las semillas de una planta en un estómago (sin contar la dieta del animal):
    /// fruit.minSeedSurvival + fruit.seedToughness × intensidad del fruto de la planta, hasta 1.
    /// </summary>
    public double SeedToughness(Creature plant)
    {
        var d = plant.Def.Plant.Dispersal!;
        var f = d.Fruit!;
        double tough = f.SeedToughness > 0 ? f.SeedToughness * Math.Pow(ModeStrength(plant, 0), d.Exponent) : 0;
        return Math.Min(1, f.MinSeedSurvival + tough);
    }

    /// <summary>Probabilidad de que una semilla de <paramref name="plant"/> sobreviva al estómago de <paramref name="eater"/>.</summary>
    public double SeedSurvival(Creature eater, Creature plant)
    {
        double baseline = SeedToughness(plant);
        return baseline + (1 - baseline) * Diet(eater);
    }

    /// <summary>
    /// Las semillas de un fruto pasan por el estómago de <paramref name="eater"/>: cada una sobrevive con
    /// <see cref="SeedSurvival"/>; las que sobreviven salen juntas transitDays después.
    /// </summary>
    void SwallowSeeds(Creature eater, Creature plant, FruitConfig f, DispersalConfig d)
    {
        int s = plant.Species;
        int seeds = SeedCount(f.MaxSeeds, ModeStrength(plant, 0), d);
        double survival = SeedSurvival(eater, plant);
        int passed = 0;
        for (int i = 0; i < seeds; i++)
            if (rng.NextDouble() < survival) passed++;
        Stats.Dispersal[s, (int)DispersalCounter.SeedsDigested] += seeds - passed;
        if (passed > 0)
            (eater.Gut ??= []).Add(new SeedPacket(plant, passed, Tick + (long)Math.Round(f.TransitDays * Config.World.TicksPerDay)));
    }

    /// <summary>Le sale un abrojo. Si ya tiene el máximo, el más viejo cae bajo la madre como semilla normal.</summary>
    void AddBurr(Creature plant, BurrConfig b)
    {
        if (plant.Burrs < b.MaxOnPlant)
        {
            plant.Burrs++;
            activeBurrs++;
            // Si estaba en la grilla de este tick, TryPickBurr tiene que seguir revisando su celda.
            if (grid.BurrCounts != null && plant.GridBucket >= 0) grid.BurrCounts[plant.GridBucket]++;
            grid.BurrsChanged(plant, plant.Burrs - 1);
            return;
        }
        Stats.Dispersal[plant.Species, (int)DispersalCounter.BurrsFallen]++;
        SpawnSeed(plant, plant.X, plant.Y, SeedOrigin.Parent);
    }

    /// <summary>
    /// Si el animal toca una planta con abrojos, se le pega uno (a lo más uno por tick). <paramref name="cells"/>: las celdas
    /// de la grilla que toca (CollectOverlapping con collisionDistancePx). Las celdas sin plantas con abrojos
    /// (grid.BurrCounts) se saltan sin mirar sus plantas.
    /// </summary>
    void TryPickBurr(Creature c, ReadOnlySpan<int> cells)
    {
        double reach = Config.Movement.CollisionDistancePx;
        foreach (int s in burrSpecies)
        {
            foreach (int cell in cells)
            {
                if (grid.BurrCounts![s * grid.CellCount + cell] == 0) continue;
                foreach (var p in grid.Cell(s, cell))
                {
                    if (p.Burrs <= 0 || p.Dead || Map.LoopDistance(c.X, c.Y, p.X, p.Y) >= reach) continue;
                    var d = p.Def.Plant.Dispersal!;
                    p.Burrs--;
                    activeBurrs--;
                    grid.BurrsChanged(p, p.Burrs + 1);
                    Stats.Dispersal[p.Species, (int)DispersalCounter.BurrsAttached]++;
                    int seeds = SeedCount(d.Burr!.MaxSeeds, ModeStrength(p, 2), d);
                    (c.CarriedBurrs ??= []).Add(new SeedPacket(p, seeds, Tick + DropTicks(d.Burr)));
                    return;
                }
            }
        }
    }

    long DropTicks(BurrConfig b) => Math.Max(1, (long)Math.Round(b.DropEveryDays * Config.World.TicksPerDay));

    /// <summary>Cada abrojo pegado suelta una semilla cada dropEveryDays, donde esté el animal.</summary>
    void DropBurrSeeds(Creature c)
    {
        var burrs = c.CarriedBurrs!;
        for (int i = burrs.Count - 1; i >= 0; i--)
        {
            var b = burrs[i];
            if (b.NextTick > Tick) continue;
            SpawnSeed(b.Parent, c.X, c.Y, SeedOrigin.Burr);
            b.Seeds--;
            b.NextTick = Tick + DropTicks(b.Parent.Def.Plant.Dispersal!.Burr!);
            if (b.Seeds <= 0) burrs.RemoveAt(i);
        }
    }

    /// <summary>Las semillas que terminaron de atravesar el estómago salen donde está el animal.</summary>
    void ReleaseGut(Creature c)
    {
        var gut = c.Gut!;
        for (int i = gut.Count - 1; i >= 0; i--)
        {
            var packet = gut[i];
            if (packet.NextTick > Tick) continue;
            gut.RemoveAt(i);
            for (int k = 0; k < packet.Seeds; k++) SpawnSeed(packet.Parent, c.X, c.Y, SeedOrigin.Gut);
        }
    }

    /// <summary>Pesos del gen de dispersión de una planta: [fruto, viento, abrojo], suman 1.</summary>
    public double[] DispersalWeights(Creature plant) =>
        ((PolygonSpace)Genes[plant.Def.DispersalGeneIndex].Space).VertexWeights(plant.Genes[plant.Def.DispersalGeneIndex]);

    /// <summary>
    /// Con dispersal.specializeAt: el modo de la planta (-1 = semilla básica; 0 fruto, 1 viento, 2 abrojo) y su intensidad,
    /// de 0 en el borde de la zona básica a 1 en la esquina (sin elevar a exponent).
    /// </summary>
    public (int Mode, double Strength) DispersalMode(Creature plant)
    {
        double at = plant.Def.Plant.Dispersal!.SpecializeAt!.Value;
        Span<double> w = stackalloc double[3];
        ((PolygonSpace)Genes[plant.Def.DispersalGeneIndex].Space).VertexWeights(plant.Genes[plant.Def.DispersalGeneIndex], w);
        int k = w[0] >= w[1] && w[0] >= w[2] ? 0 : w[1] >= w[2] ? 1 : 2;
        return w[k] <= at ? (-1, 0) : (k, (w[k] - at) / (1 - at));
    }

    /// <summary>
    /// En qué zona del gen de dispersión está la planta: -1 sin especialización, o la esquina en que se especializó
    /// (0 fruto, 1 viento, 2 abrojo). Con specializeAt es su modo (<see cref="DispersalMode"/>). Sin ella (cada semilla sortea
    /// su modo con los pesos) es solo una forma de mirar: sin especialización dentro de un círculo al centro, el más grande
    /// donde ningún modo pasa de la mitad (<see cref="UnspecializedRadius"/>); fuera, la esquina que más pesa.
    /// </summary>
    public int DispersalZone(Creature plant)
    {
        if (plant.Def.Plant.Dispersal!.SpecializeAt != null) return DispersalMode(plant).Mode;
        var space = (PolygonSpace)Genes[plant.Def.DispersalGeneIndex].Space;
        var g = plant.Genes[plant.Def.DispersalGeneIndex];
        if ((g - TriangleCenter(space)).Length < UnspecializedRadius(space)) return -1;
        Span<double> w = stackalloc double[3];
        space.VertexWeights(g, w);
        return w[0] >= w[1] && w[0] >= w[2] ? 0 : w[1] >= w[2] ? 1 : 2;
    }

    /// <summary>
    /// Qué tan especializada está una planta en dispersión, de 0 (sin especializar) a 1 (en una esquina). Con specializeAt,
    /// la intensidad de su modo (0 en la zona básica); sin ella, (peso de la esquina que más pesa − 1/3) / (2/3).
    /// </summary>
    public double Specialization(Creature plant)
    {
        if (plant.Def.Plant.Dispersal!.SpecializeAt != null) return DispersalMode(plant).Strength;
        Span<double> w = stackalloc double[3];
        ((PolygonSpace)Genes[plant.Def.DispersalGeneIndex].Space).VertexWeights(plant.Genes[plant.Def.DispersalGeneIndex], w);
        return Math.Max(0, (Math.Max(w[0], Math.Max(w[1], w[2])) - 1.0 / 3) * 1.5);
    }

    /// <summary>Centro de un gen de 3 esquinas (donde las tres pesan 1/3).</summary>
    public static Vec2 TriangleCenter(PolygonSpace triangle) =>
        (triangle.Vertices[0] + triangle.Vertices[1] + triangle.Vertices[2]) * (1.0 / 3);

    /// <summary>
    /// Radio del círculo sin especialización de <see cref="DispersalZone"/>: el inscrito en el triángulo que une los puntos
    /// medios de los lados (donde ningún peso pasa de 0,5), o sea la mitad de la distancia del centro a un lado.
    /// </summary>
    public static double UnspecializedRadius(PolygonSpace triangle) =>
        ((triangle.Vertices[0] + triangle.Vertices[1]) * 0.5 - TriangleCenter(triangle)).Length / 2;

    /// <summary>Cuánto pesa un modo en la planta: su peso en el gen o, con specializeAt, su intensidad (0 si no es su modo).</summary>
    double ModeStrength(Creature plant, int mode)
    {
        if (plant.Def.Plant.Dispersal!.SpecializeAt == null) return DispersalWeights(plant)[mode];
        var (m, strength) = DispersalMode(plant);
        return m == mode ? strength : 0;
    }

    /// <summary>Semillas de un fruto o abrojo: de 1 (peso 0) a maxSeeds (peso 1), redondeando al azar.</summary>
    int SeedCount(int maxSeeds, double weight, DispersalConfig d)
    {
        double n = 1 + (maxSeeds - 1) * Math.Pow(weight, d.Exponent);
        int whole = (int)n;
        return whole + (rng.NextDouble() < n - whole ? 1 : 0);
    }

    Creature SpawnBaby(Creature a, Creature b, SpeciesDef sp, double food, double water)
    {
        Allele[]? alleles = null;
        Expressed expressed = default;
        var genes = sp.Config.Diploid != null
            ? InheritAlleles(sp, a, b, out alleles, out expressed)
            : InheritGenes(sp, a, sp.Config.Inheritance == Inheritance.Blend ? b : null);
        Vec2? epigeneticBase = sp.EpigeneticGeneIndex >= 0
            ? MealImprint(sp, genes, a, sp.Config.Diploid != null || sp.Config.Inheritance == Inheritance.Blend ? b : null)
            : null;
        var baby = CreateCreature(sp, a.X, a.Y, a.Angle, genes, a.Generation + 1, a, b);
        baby.EpigeneticBase = epigeneticBase;
        baby.Alleles = alleles;
        expressed.ApplyTo(baby);
        baby.Z = Map.GroundLevel(baby.X, baby.Y) + SpawnHeightAboveGround;
        Burst(baby, rng.Angle());
        baby.Needs[Need.Food] = food;
        baby.Needs[Need.Water] = water;
        Add(baby);
        if (HasPens && InPen(baby)) baby.Domesticated = true; // nació en un corral
        Stats.Births[sp.Index]++;
        Raise(SimEventType.Born, baby, a);
        return baby;
    }

    /// <summary>
    /// Epigenética: corre el gen epigenético de la cría <c>strength</c> del camino hacia lo último que comió la madre, o
    /// hacia el promedio de lo que comieron los dos padres si hereda de ambos. Si ninguno ha comido, no cambia.
    /// Devuelve el gen sin correr si el corrimiento no se hereda (lo que la cría pasará a las suyas), o null.
    /// </summary>
    Vec2? MealImprint(SpeciesDef sp, Vec2[] genes, Creature mother, Creature? father)
    {
        int g = sp.EpigeneticGeneIndex;
        var space = Genes[g].Space;
        var cfg = sp.Config.Epigenetics!;
        Vec2? meal = (mother.LastMealGene, father?.LastMealGene) switch
        {
            ({ } m, { } f) => space.Blend(m, f),
            ({ } m, null) => m,
            (null, { } f) => f,
            _ => null,
        };
        if (meal is not { } target) return null;
        var inherited = genes[g];
        genes[g] = space.Project(inherited + (target - inherited) * cfg.Strength);
        return cfg.Heritable || sp.Config.Diploid != null ? null : inherited;
    }

    /// <summary>Salto al nacer (o rebote de una semilla) en la dirección dada.</summary>
    void Burst(Creature c, double angle)
    {
        var m = Config.Movement;
        double speed = rng.Range(m.BirthBurstSpeedMin, m.BirthBurstSpeedMax) * c.SeedSpeedFactor;
        c.Vx = Math.Cos(angle) * speed;
        c.Vy = Math.Sin(angle) * speed;
        c.Vz = m.BirthBurstUp;
    }

    void Kill(Creature c, DeathCause cause, Creature? killer = null)
    {
        if (c.Dead) return;
        c.Dead = true;
        grid.Died(c);
        // Fuera del tramo del tick en que se usa la grilla (entre ticks, o al empezar el tick, como las plantas que se
        // marchitan al cambiar la estación): la grilla no mira a las plantas fijas al ponerse al día, así que se arma entera.
        if (!gridInUse) grid.Invalidate();
        c.CauseOfDeath = cause;
        alive[c.Species]--;
        if (c.Partner != null) Unpair(c);
        if (c.SleepPlace != SleepPlace.None) StopSleeping(c, keepBurrow: false);
        if (c.HidingInBush) StopHiding(c);
        if (c.Burrow != null) LeaveBurrow(c);
        if (c.CoverPlant != null) LeaveCover(c); // si muere una planta con escondidos, ellos la sueltan al notarlo
        if (c.Cave != null) LeaveCave(c);
        if (c.IsPlant)
        {
            TileCount(c)--;
            activeBurrs -= c.Burrs;
        }
        Stats.Deaths[c.Species, (int)cause]++;
        Raise(SimEventType.Died, c, killer, cause);
    }

    void Raise(SimEventType type, Creature subject, Creature? other = null, DeathCause cause = default) =>
        EventRaised?.Invoke(new SimEvent(type, subject, other, cause));

    // ------------------------------------------------------------------ hibernación

    /// <summary>
    /// ¿Es tiempo de hibernar para <paramref name="species"/>? Desde el día hibernation.startDay de hibernation.season hasta
    /// el día hibernation.wakeDay de hibernation.wakeSeason (pasando por las estaciones de entremedio; si es la misma, en
    /// ella). Nunca antes de la primera vez que llega ese día (si la corrida parte entremedio, no hibernan). False si no
    /// hiberna.
    /// </summary>
    public bool HibernationTime(int species)
    {
        if (Species[species].Config.Hibernation is not { } h || Config.Seasons is not { } ss) return false;
        long day = Config.World.TicksPerDay, year = ss.List.Count * seasonTicks;
        long start = ss.List.FindIndex(x => x.Name == h.Season) * seasonTicks + (h.StartDay - 1) * day;
        long end = ss.List.FindIndex(x => x.Name == h.WakeSeason) * seasonTicks + (h.WakeDay - 1) * day;
        if (Tick < start) return false; // todavía no llega la primera vez: la corrida partió después
        return (Tick - start) % year < ((end - start) % year + year) % year;
    }

    /// <summary>Cuántos de <paramref name="species"/> reclamaron un lugar para hibernar: los que duermen y los que van en camino.</summary>
    int HibernationClaims(int species)
    {
        int n = 0;
        foreach (var cv in allCaves) if (cv.Species == species) n += cv.Claims;
        foreach (var cv in dens) if (cv.Species == species) n += cv.Claims;
        return n;
    }

    /// <summary>Cuántos de <paramref name="species"/> duermen en sus cuevas.</summary>
    public int Hibernating(int species) =>
        allCaves.Concat(dens).Where(cv => cv.Species == species).Sum(cv => cv.sleepers.Count);

    /// <summary>Abre o cierra la hibernación de cada especie: al cerrarse, todos salen de sus cuevas.</summary>
    void UpdateHibernation()
    {
        foreach (var sp in Species)
        {
            if (sp.Config.Hibernation == null) continue;
            bool open = HibernationTime(sp.Index);
            if (open && !hibernationOpen![sp.Index]) OpenDens(sp);
            if (hibernationOpen![sp.Index] && !open) WakeUp(sp.Index);
            hibernationOpen[sp.Index] = open;
        }
    }

    /// <summary>
    /// hibernation.cold: durante hibernation.season, el factor sube parejo de 1 (al empezar) a cold.factor (a los
    /// cold.rampDays días); fuera de esa estación es 1.
    /// </summary>
    void UpdateCold()
    {
        foreach (var sp in Species)
        {
            if (sp.Config.Hibernation is not { Cold: { } cold } h) continue;
            double ramp = cold.RampDays > 0 ? Math.Min(1, SeasonDay / cold.RampDays) : 1;
            coldFactor![sp.Index] = Season?.Name == h.Season ? 1 + (cold.Factor - 1) * ramp : 1;
        }
    }

    /// <summary>
    /// Por cuánto se multiplica ahora lo que le baja la comida por el frío (hibernation.cold): 1 si no hay frío, o si está
    /// en una cueva (hibernando o durmiendo en ella) o es del jugador.
    /// </summary>
    public double ColdFactor(Creature c) =>
        coldFactor is { } cf && cf[c.Species] > 1 && !c.Hibernating && !c.Domesticated &&
        !(c.Asleep && c.SleepPlace == SleepPlace.Cave) ? cf[c.Species] : 1;

    /// <summary>
    /// Hibernación: reclama la cueva más cercana con cupo (en su turno de re-buscar) y va hacia ella antes que cualquier
    /// necesidad; al llegar se duerme. Devuelve false si sigue como siempre: no hay cupo, es del jugador, o tiene más hambre
    /// que hibernation.minFood (entonces suelta la cueva que tenía).
    /// </summary>
    bool GoToCave(Creature c)
    {
        if (c.Domesticated || InPen(c)) return false;
        if (c.Def.Config.Hibernation!.MinFood is { } minFood && c.Needs[Need.Food] < minFood)
        {
            if (c.Cave != null)
            {
                LeaveCave(c);
                SetTarget(c, null);
                c.TopNeed = -1; // decide de nuevo: va a comer
            }
            return false;
        }
        if (c.Cave == null)
        {
            if (!IsBucketTick(c)) return false;
            if (c.Def.Config.Hibernation!.MaxHibernating is { } max && HibernationClaims(c.Species) >= max) return false; // tope
            Cave? best = null;
            double bestDist = double.MaxValue;
            for (int list = 0; list < 2; list++)
            {
                foreach (var cv in list == 0 ? allCaves : dens)
                {
                    if (cv.Species != c.Species || !cv.HasRoom) continue;
                    double d = Map.LoopDistance(c.X, c.Y, cv.X, cv.Y);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = cv;
                    }
                }
            }
            if (best == null) return false; // no queda cupo: sigue como siempre
            c.Cave = best;
            best.Claims++;
            if (c.SleepPlace != SleepPlace.None) StopSleeping(c, keepBurrow: false);
            if (c.HidingInBush) StopHiding(c);
            if (c.Burrow != null) LeaveBurrow(c);
            if (c.CoverPlant != null) LeaveCover(c);
            c.FleeDigging = false;
            c.DigTicks = 0;
        }
        var cave = c.Cave;
        c.TopNeed = -1; // al salir (o si se cierra la hibernación en el camino) decide de nuevo
        if (Map.LoopDistance(c.X, c.Y, cave.X, cave.Y) <= c.Def.Config.Hibernation!.EnterTiles * Map.TileSize)
        {
            c.Hibernating = true; // entra al terminar el tick (MoveIntoCaves)
            c.Intent = Intent.None;
            cavesPending = true;
            return true;
        }
        c.TargetKind = TargetKind.Cave;
        c.TargetCreature = null;
        c.TargetPoint = new Vec2(cave.X, cave.Y);
        Pathfind(c, Need.Rest);
        ApplyIntent(c);
        return true;
    }

    /// <summary>Los que llegaron a su cueva en este tick salen del mundo (siguen contando en la población).</summary>
    void MoveIntoCaves()
    {
        cavesPending = false;
        int w = 0;
        for (int i = 0; i < creatures.Count; i++)
        {
            var c = creatures[i];
            if (!c.Hibernating)
            {
                creatures[w++] = c;
                continue;
            }
            (c.Vx, c.Vy, c.Vz) = (0, 0, 0);
            c.Intent = Intent.None;
            SetTarget(c, null);
            c.Predator = null;
            c.Cave!.sleepers.Add(c);
        }
        creatures.RemoveRange(w, creatures.Count - w);
        ListChanged();
    }

    /// <summary>Termina la hibernación de una especie: todos salen junto a su cueva, y los que iban en camino siguen como siempre.</summary>
    void WakeUp(int species)
    {
        foreach (var cave in allCaves.Concat(dens))
        {
            if (cave.Species != species) continue;
            foreach (var c in cave.sleepers)
            {
                c.Hibernating = false;
                c.Cave = null;
                double a = rng.Angle(), r = rng.NextDouble() * Map.TileSize;
                c.X = Map.Wrap(cave.X + r * Math.Cos(a));
                c.Y = Map.Wrap(cave.Y + r * Math.Sin(a));
                c.Z = Map.GroundLevel(c.X, c.Y);
                c.Angle = a;
                c.TopNeed = -1; // decide de nuevo qué hacer
                Append(c); // solo vuelve al mundo: en la población (alive) siguió contando mientras dormía
            }
            cave.sleepers.Clear();
            cave.Claims = 0;
        }
        foreach (var c in creatures)
        {
            if (c.Species != species || c.Cave == null) continue;
            c.Cave = null; // iba en camino
            SetTarget(c, null);
        }
        dens.RemoveAll(d => d.Species == species);
        ListChanged();
    }

    /// <summary>
    /// hibernation.places burrow/bush: al empezar la hibernación de la especie, cada madriguera suya y cada arbusto que hay
    /// pasa a ser un lugar para hibernar, con cupo para hibernation.denCapacity.
    /// </summary>
    void OpenDens(SpeciesDef sp)
    {
        var h = sp.Config.Hibernation!;
        if (h.HibernatesIn(SleepPlace.Burrow))
            foreach (var b in allBurrows)
                if (b.Species == sp.Index) dens.Add(new Cave(sp.Index, b.X, b.Y, h.DenCapacity, h.DenCapacity, SleepPlace.Burrow));
        if (h.HibernatesIn(SleepPlace.Bush))
            foreach (var b in bushes)
                dens.Add(new Cave(sp.Index, b.X, b.Y, h.DenCapacity, h.DenCapacity, SleepPlace.Bush));
    }

    /// <summary>Suelta la cueva que reclamó (al morir en el camino).</summary>
    void LeaveCave(Creature c)
    {
        if (!c.Hibernating) c.Cave!.Claims--;
        c.Cave = null;
    }

    /// <summary>
    /// Las cuevas de las especies que hibernan: en cerros (seasons.hillMinHeight) si hay suficientes, si no en cualquier
    /// tierra; cada una en el mejor de 64 lugares al azar (el más lejos de las que ya hay), para que queden repartidas.
    /// Usa su propio generador al azar: no cambia el resto del mapa.
    /// </summary>
    void PlaceCaves()
    {
        var caveRng = new Rng(Seed ^ 0x6375657661733031UL); // "cuevas01"
        var land = new List<(double X, double Y)>();
        var hills = new List<(double X, double Y)>();
        for (int tx = 0; tx < Map.Size; tx++)
        {
            for (int ty = 0; ty < Map.Size; ty++)
            {
                double x = (tx + 0.5) * Map.TileSize, y = (ty + 0.5) * Map.TileSize;
                if (UnderWater(x, y)) continue;
                land.Add((x, y));
                if (hillTile != null && hillTile[tx, ty]) hills.Add((x, y));
            }
        }
        int total = Species.Sum(sp => sp.Config.Hibernation is { } h && h.HibernatesIn(SleepPlace.Cave) ? h.Caves : 0);
        var candidates = hills.Count >= 4 * total ? hills : land;
        foreach (var sp in Species)
        {
            if (sp.Config.Hibernation is not { } h || !h.HibernatesIn(SleepPlace.Cave)) continue;
            for (int k = 0; k < h.Caves; k++)
            {
                (double X, double Y) best = candidates[caveRng.Below(candidates.Count)];
                double bestDist = -1;
                for (int t = 0; t < 64 && allCaves.Count > 0; t++)
                {
                    var p = candidates[caveRng.Below(candidates.Count)];
                    double d = allCaves.Min(cv => Map.LoopDistance(p.X, p.Y, cv.X, cv.Y));
                    if (d > bestDist)
                    {
                        bestDist = d;
                        best = p;
                    }
                }
                allCaves.Add(new Cave(sp.Index, best.X, best.Y, h.Capacity, h.HibernateCapacity ?? h.Capacity));
            }
        }
    }

    /// <summary>
    /// Reparte los arbustos de world.forest: en cada casilla de tierra, en promedio bushesPerForestTile (bosque) o
    /// bushesPerOpenTile (fuera), en lugares al azar de la casilla. Con el generador de los bosques.
    /// </summary>
    void PlaceBushes(ForestConfig f, Rng r)
    {
        for (int tx = 0; tx < Map.Size; tx++)
        {
            for (int ty = 0; ty < Map.Size; ty++)
            {
                bool inForest = forestTile![tx, ty];
                double density = inForest ? f.BushesPerForestTile : f.BushesPerOpenTile;
                int n = (int)density;
                if (r.NextDouble() < density - n) n++;
                for (int k = 0; k < n; k++)
                {
                    double x = (tx + r.NextDouble()) * Map.TileSize, y = (ty + r.NextDouble()) * Map.TileSize;
                    if (!UnderWater(x, y)) bushes.Add(new Bush(x, y, f.BushCapacity, inForest));
                }
            }
        }
    }

    // ------------------------------------------------------------------ dormir en un lugar (species.sleep)

    /// <summary>¿Se quedaría a dormir en la madriguera que tiene (la eligió para dormir, o todavía no elige y puede)?</summary>
    bool SleepsInBurrow(Creature c) =>
        c.SleepPlace == SleepPlace.Burrow ||
        (c.SleepPlace == SleepPlace.None && (sleepPlaces[c.Species] & 1 << (int)SleepPlace.Burrow) != 0);

    /// <summary>
    /// El sueño es lo más urgente: va a su lugar de dormir (lo elige si todavía no tiene) y al llegar se duerme; si no hay
    /// dónde, o no aguanta más (sleep.forceAt), se duerme donde está. Dormido no se mueve.
    /// </summary>
    void Sleep(Creature c, SleepConfig s)
    {
        if (c.Asleep)
        {
            c.Intent = Intent.None;
            return;
        }
        if (c.SleepPlace == SleepPlace.Burrow && c.Burrow == null) c.SleepPlace = SleepPlace.None; // se le derrumbó
        if (c.SleepPlace == SleepPlace.None) ChooseSleepPlace(c, s);
        if (c.SleepPlace == SleepPlace.Open || AtSleepPlace(c))
        {
            if (c.SleepPlace == SleepPlace.Bush && c.BushSince < 0) c.BushSince = Steps; // quieto en su arbusto desde ahora
            FallAsleep(c);
            return;
        }
        if (c.Needs[Need.Rest] <= s.ForceAt)
        {
            StopSleeping(c, keepBurrow: false); // no aguantó hasta llegar: suelta su lugar y duerme aquí
            c.SleepPlace = SleepPlace.Open;
            FallAsleep(c);
            return;
        }
        c.TargetKind = TargetKind.Sleep;
        c.TargetCreature = null;
        Pathfind(c, Need.Rest);
    }

    /// <summary>Se duerme: se detiene ahí (sin seguir de largo por el impulso) y no se mueve hasta despertar.</summary>
    static void FallAsleep(Creature c)
    {
        c.Asleep = true;
        c.Intent = Intent.None;
        (c.Vx, c.Vy) = (0, 0);
    }

    /// <summary>
    /// Elige dónde dormir: la madriguera que ya tenía (si huía hacia ella); si no, el arbusto, madriguera o cueva con cupo
    /// más cercano a menos de sleep.searchTiles (y lo reclama); si no hay, el bosque más cercano a esa distancia; si tampoco,
    /// donde está (Open).
    /// </summary>
    void ChooseSleepPlace(Creature c, SleepConfig s)
    {
        int places = sleepPlaces[c.Species];
        bool Allows(SleepPlace p) => (places & 1 << (int)p) != 0;
        if (c.Burrow is { } own && Allows(SleepPlace.Burrow))
        {
            c.SleepPlace = SleepPlace.Burrow;
            c.TargetPoint = new Vec2(own.X, own.Y);
            return;
        }
        double range = s.SearchTiles * Map.TileSize, best = range;
        var kind = SleepPlace.None;
        Bush? bush = null;
        Burrow? burrow = null;
        Cave? cave = null;
        if (Allows(SleepPlace.Bush))
        {
            foreach (var b in bushes)
            {
                if (!b.HasRoom) continue;
                double d = Map.LoopDistance(c.X, c.Y, b.X, b.Y);
                if (d >= best) continue;
                (best, kind, bush) = (d, SleepPlace.Bush, b);
            }
        }
        if (Allows(SleepPlace.Burrow) && burrows[c.Species] is { } list)
        {
            var cfg = c.Def.Config.Burrows!;
            foreach (var b in list)
            {
                if (!b.HasRoom || !ColorAdmitted(c, b, cfg)) continue;
                double d = Map.LoopDistance(c.X, c.Y, b.X, b.Y);
                if (d >= best) continue;
                (best, kind, burrow) = (d, SleepPlace.Burrow, b);
            }
        }
        if (Allows(SleepPlace.Cave))
        {
            foreach (var cv in allCaves)
            {
                if (cv.Species != c.Species || !cv.HasRoomToSleep) continue;
                double d = Map.LoopDistance(c.X, c.Y, cv.X, cv.Y);
                if (d >= best) continue;
                (best, kind, cave) = (d, SleepPlace.Cave, cv);
            }
        }
        switch (kind)
        {
            case SleepPlace.Bush:
                bush!.Claims++;
                c.Bush = bush;
                c.TargetPoint = new Vec2(bush.X, bush.Y);
                break;
            case SleepPlace.Burrow:
                Claim(c, burrow!);
                c.TargetPoint = new Vec2(burrow!.X, burrow.Y);
                break;
            case SleepPlace.Cave:
                cave!.NightClaims++;
                c.SleepCave = cave;
                c.TargetPoint = new Vec2(cave.X, cave.Y);
                break;
            default:
                if (Allows(SleepPlace.Forest) && closestForest != null)
                {
                    var (tx, ty) = Map.TileOf(c.X, c.Y);
                    var (fx, fy) = closestForest[tx, ty];
                    var point = new Vec2((fx + 0.5) * Map.TileSize, (fy + 0.5) * Map.TileSize);
                    if (forestTile![tx, ty] || Map.LoopDistance(c.X, c.Y, point.X, point.Y) < range)
                    {
                        kind = SleepPlace.Forest;
                        c.TargetPoint = point;
                        break;
                    }
                }
                kind = SleepPlace.Open;
                break;
        }
        c.SleepPlace = kind;
    }

    /// <summary>¿Llegó a su lugar de dormir?</summary>
    public bool AtSleepPlace(Creature c) => c.SleepPlace switch
    {
        SleepPlace.Bush => Map.LoopDistance(c.X, c.Y, c.Bush!.X, c.Bush.Y) <= Config.World.Forest!.BushEnterTiles * Map.TileSize,
        SleepPlace.Burrow => InBurrow(c),
        SleepPlace.Forest => InForest(c.X, c.Y),
        SleepPlace.Cave => Map.LoopDistance(c.X, c.Y, c.SleepCave!.X, c.SleepCave.Y) <= c.Def.Config.Hibernation!.EnterTiles * Map.TileSize,
        SleepPlace.Open => true,
        _ => false,
    };

    /// <summary>
    /// Deja de dormir o de ir a dormir: suelta el arbusto o la cueva que reclamó, y la madriguera salvo con
    /// <paramref name="keepBurrow"/> (se despertó asustado: se queda escondido en ella).
    /// </summary>
    static void StopSleeping(Creature c, bool keepBurrow)
    {
        if (c.Bush != null)
        {
            c.Bush.Claims--;
            c.Bush = null;
        }
        if (c.SleepCave != null)
        {
            c.SleepCave.NightClaims--;
            c.SleepCave = null;
        }
        if (c.SleepPlace == SleepPlace.Burrow && c.Burrow != null && !keepBurrow) LeaveBurrow(c);
        c.SleepPlace = SleepPlace.None;
        c.Asleep = false;
        c.BushSince = -1;
    }

    // ------------------------------------------------------------------ esconderse y revisar arbustos (día dilatado)

    /// <summary>
    /// dilatedHide: ¿tiene tiempo libre? Lo más urgente es la comida o el agua, las dos están en minFood y minWater o más, y
    /// anda suelto.
    /// </summary>
    bool HasFreeTime(Creature c, DilatedHideConfig h, int next) =>
        next is Need.Food or Need.Water && c.Needs[Need.Food] >= h.MinFood && c.Needs[Need.Water] >= h.MinWater &&
        !c.Domesticated && !(HasPens && InPen(c));

    /// <summary>
    /// dilatedHide: reclama el arbusto con cupo más cercano a menos de searchTiles (el cupo es el de dormir) y empieza a
    /// esconderse. False si no hay ninguno.
    /// </summary>
    bool ClaimHidingBush(Creature c, DilatedHideConfig h)
    {
        double best = h.SearchTiles * Map.TileSize;
        Bush? result = null;
        foreach (var b in bushes)
        {
            if (!b.HasRoom) continue;
            if (HasPens && EnclosureId(b.X, b.Y) != EnclosureId(c)) continue; // al otro lado de la cerca
            double d = Map.LoopDistance(c.X, c.Y, b.X, b.Y);
            if (d < best) (best, result) = (d, b);
        }
        if (result == null) return false;
        result.Claims++;
        c.Bush = result;
        c.HidingInBush = true;
        return true;
    }

    /// <summary>dilatedHide: va a su arbusto y, al llegar, se queda quieto ahí; desde ese paso corren sus relojes.</summary>
    void HideInBush(Creature c, int next)
    {
        var b = c.Bush!;
        c.TargetKind = TargetKind.Bush;
        c.TargetCreature = null;
        c.TargetPoint = new Vec2(b.X, b.Y);
        if (Map.LoopDistance(c.X, c.Y, b.X, b.Y) <= Config.World.Forest!.BushEnterTiles * Map.TileSize)
        {
            if (c.BushSince < 0)
            {
                c.BushSince = Steps;
                (c.Vx, c.Vy) = (0, 0); // se detiene ahí, sin seguir de largo por el impulso
            }
            c.Intent = Intent.None;
            return;
        }
        Pathfind(c, next);
    }

    /// <summary>Deja de esconderse: suelta su arbusto.</summary>
    static void StopHiding(Creature c)
    {
        c.Bush!.Claims--;
        c.Bush = null;
        c.HidingInBush = false;
        c.BushSince = -1;
        if (c.TargetKind == TargetKind.Bush) c.TargetKind = TargetKind.None;
    }

    /// <summary>Escondido, le toca dormir: se duerme en el mismo arbusto (lo sigue reclamando y sus relojes siguen).</summary>
    static void HideToSleep(Creature c)
    {
        c.HidingInBush = false;
        c.SleepPlace = SleepPlace.Bush;
        c.TargetPoint = new Vec2(c.Bush!.X, c.Bush.Y);
    }

    /// <summary>Despierta en su arbusto con tiempo libre: se queda escondido ahí (lo sigue reclamando y sus relojes siguen).</summary>
    static void WakeHidden(Creature c)
    {
        c.SleepPlace = SleepPlace.None;
        c.Asleep = false;
        c.HidingInBush = true;
    }

    /// <summary>
    /// dilatedPatrol: con hambre y sin presa a la vista, va a revisar un arbusto (lo elige en su turno de re-buscar); al
    /// llegar lo revisa y vuelve a buscar presa. Sin arbusto que revisar, deambula.
    /// </summary>
    void Patrol(Creature c, DilatedPatrolConfig p)
    {
        var b = c.PatrolBush;
        if (b != null && b.CheckedStep >= Steps - p.RecheckSteps) b = c.PatrolBush = null; // otro lo revisó hace poco
        if (b == null && IsBucketTick(c)) b = c.PatrolBush = NearestUncheckedBush(c, p);
        if (b == null)
        {
            SetTarget(c, null);
            return;
        }
        if (Map.LoopDistance(c.X, c.Y, b.X, b.Y) <= p.InspectTiles * Map.TileSize)
        {
            InspectBush(c, b);
            c.PatrolBush = null;
            Search(c, Need.Food); // los que se escondían ahí ya se ven
            return;
        }
        c.TargetKind = TargetKind.Bush;
        c.TargetCreature = null;
        c.TargetPoint = new Vec2(b.X, b.Y);
    }

    /// <summary>dilatedPatrol: el arbusto más cercano a menos de searchTiles que nadie revisó en los últimos recheckSteps pasos.</summary>
    Bush? NearestUncheckedBush(Creature c, DilatedPatrolConfig p)
    {
        double best = p.SearchTiles * Map.TileSize;
        long recent = Steps - p.RecheckSteps;
        Bush? result = null;
        foreach (var b in bushes)
        {
            if (b.CheckedStep >= recent) continue;
            if (HasPens && EnclosureId(b.X, b.Y) != EnclosureId(c)) continue; // al otro lado de la cerca
            double d = Map.LoopDistance(c.X, c.Y, b.X, b.Y);
            if (d < best) (best, result) = (d, b);
        }
        return result;
    }

    /// <summary>
    /// dilatedPatrol: <paramref name="hunter"/> revisa el arbusto: a sus presas que estaban quietas en él se les reinician los
    /// relojes (dilatedHide): se las ve, y ven, como siempre.
    /// </summary>
    void InspectBush(Creature hunter, Bush b)
    {
        b.CheckedStep = Steps;
        Stats.BushChecks[hunter.Species]++;
        // Quietas en el arbusto están a bushEnterTiles de él; una casilla más, por si algo las movió un poco.
        grid.CollectOverlapping(b.X, b.Y, (Config.World.Forest!.BushEnterTiles + 1) * Map.TileSize, cellBuffer);
        foreach (int s in foodSpecies[hunter.Species])
            foreach (int cell in cellBuffer)
                foreach (var o in grid.Cell(s, cell))
                {
                    if (o.Dead || o.Bush != b || o.BushSince < 0) continue;
                    o.BushSince = Steps;
                    if (o.Def.Config.DilatedHide != null) Stats.BushFlushed[o.Species]++;
                }
    }

    // ------------------------------------------------------------------ el jugador (juego)

    /// <summary>
    /// El jugador del juego está en (x, y): los animales con fearsPlayer le temen como a un depredador. Se llama entre ticks,
    /// cada vez que se mueve. Sin llamarlo (la consola, los experimentos) no hay jugador y nada cambia.
    /// </summary>
    public void SetPlayer(double x, double y)
    {
        playerPresent = true;
        playerX = Map.Wrap(x);
        playerY = Map.Wrap(y);
    }

    /// <summary>
    /// El jugador revisa de cerca el arbusto <paramref name="b"/>, como un cazador con dilatedPatrol: a los que estaban quietos
    /// en él (escondidos, o dormidos) se les reinician los relojes de dilatedHide (se los ve, y ven, como siempre), y los que
    /// le temen (fearsPlayer) lo ven en el acto, sin esperar su turno de mirar, y huyen. Para los cazadores no cuenta como
    /// revisado. Devuelve cuántos había. Se llama entre pasos, con el jugador puesto (<see cref="SetPlayer"/>).
    /// </summary>
    public int PlayerChecksBush(Bush b)
    {
        int found = 0;
        // Quietos en el arbusto están a bushEnterTiles de él; una casilla más, por si algo los movió un poco (como InspectBush).
        grid.CollectOverlapping(b.X, b.Y, (Config.World.Forest!.BushEnterTiles + 1) * Map.TileSize, cellBuffer);
        foreach (var sp in Species)
        {
            if (sp.IsPlant) continue;
            foreach (int cell in cellBuffer)
                foreach (var o in grid.Cell(sp.Index, cell))
                {
                    if (o.Dead || o.Bush != b || o.BushSince < 0) continue;
                    o.BushSince = Steps;
                    found++;
                    if (!o.ThreatIsPlayer && SeesPlayer(o, VisionOf(o)))
                    {
                        o.ThreatIsPlayer = true;
                        UpdateSafety(o);
                    }
                }
        }
        return found;
    }

    /// <summary>Ya no hay jugador: quienes huían de él dejan de hacerlo cuando vuelvan a mirar.</summary>
    public void ClearPlayer() => playerPresent = false;

    /// <summary>Dónde está el jugador (null si no hay).</summary>
    public Vec2? Player => playerPresent ? new Vec2(playerX, playerY) : null;

    /// <summary>¿Tiene de qué huir? Su depredador más cercano a la vista o, con fearsPlayer, el jugador.</summary>
    bool HasThreat(Creature c) => c.ThreatIsPlayer || c.Predator != null;

    /// <summary>Distancia (px) a lo que lo amenaza (con <see cref="HasThreat"/>).</summary>
    double ThreatDistance(Creature c) => c.ThreatIsPlayer
        ? Map.LoopDistance(c.X, c.Y, playerX, playerY)
        : Map.LoopDistance(c.X, c.Y, c.Predator!.X, c.Predator.Y);

    /// <summary>Huye de lo que lo amenaza: su depredador o el jugador (sin amenaza, queda sin objetivo).</summary>
    void FleeFromThreat(Creature c)
    {
        if (!c.ThreatIsPlayer)
        {
            SetTarget(c, c.Predator);
            return;
        }
        c.TargetKind = TargetKind.Player;
        c.TargetCreature = null;
        c.TargetPoint = new Vec2(playerX, playerY); // por si el jugador se va
    }

    /// <summary>¿Lo puede atrapar el jugador? Un animal vivo, en el mundo y no dentro de su madriguera.</summary>
    public bool CanCapture(Creature c) => !c.IsPlant && !c.Dead && !c.Captured && !InBurrow(c);

    /// <summary>
    /// El jugador atrapa a <paramref name="c"/> y se lo lleva: sale del mundo (nadie lo ve, no se mueve ni gasta sus
    /// necesidades) y deja de contar en <see cref="Population"/> hasta que lo suelte con <see cref="Release"/>.
    /// Se llama entre ticks.
    /// </summary>
    public void Capture(Creature c)
    {
        if (!CanCapture(c)) throw new InvalidOperationException($"No se puede atrapar a {c.Name}.");
        if (c.SleepPlace != SleepPlace.None) StopSleeping(c, keepBurrow: false);
        if (c.HidingInBush) StopHiding(c);
        if (c.Burrow != null) LeaveBurrow(c);
        if (c.CoverPlant != null) LeaveCover(c);
        c.FleeDigging = false;
        c.DigTicks = 0;
        (c.Vx, c.Vy, c.Vz) = (0, 0, 0);
        c.Captured = true;
        creatures.Remove(c);
        alive[c.Species]--;
        ListChanged();
    }

    /// <summary>
    /// El jugador suelta en (x, y) a un animal que había atrapado: vuelve al mundo, quieto en el suelo y sin objetivo (en su
    /// próxima decisión busca uno). Se llama entre ticks.
    /// </summary>
    public void Release(Creature c, double x, double y)
    {
        if (!c.Captured) throw new InvalidOperationException($"{c.Name} no está atrapado.");
        c.Captured = false;
        c.X = Map.Wrap(x);
        c.Y = Map.Wrap(y);
        c.Z = Map.GroundLevel(c.X, c.Y);
        (c.Vx, c.Vy, c.Vz) = (0, 0, 0);
        c.Intent = Intent.None;
        SetTarget(c, null);
        c.Predator = null;
        c.ThreatIsPlayer = false;
        c.TopNeed = -1; // así decide de nuevo qué hacer
        if (InPen(c.X, c.Y)) c.Domesticated = true; // soltado en el corral: ahora es del jugador
        else if (c.Partner != null) Unpair(c);     // las parejas son del corral
        Add(c);
        ListChanged();
    }

    // ------------------------------------------------------------------ cosecha y trasplante (juego)

    /// <summary>
    /// Qué da <paramref name="plant"/> al cosecharla (plant.harvest), según su especialización en dispersión
    /// (<see cref="DispersalZone"/>): fruto → frutillas, abrojo → trigo, sin especializar → hortaliza, viento → nada.
    /// </summary>
    public HarvestKind HarvestKindOf(Creature plant)
    {
        if (!plant.IsPlant || plant.Def.Plant.Harvest == null) return HarvestKind.None;
        if (plant.Def.Plant.Dispersal == null) return HarvestKind.Vegetable;
        return DispersalZone(plant) switch
        {
            0 => HarvestKind.Strawberries,
            1 => HarvestKind.None, // viento: diente de león
            2 => HarvestKind.Wheat,
            _ => HarvestKind.Vegetable,
        };
    }

    /// <summary>Desde qué tick es cosechable: plant.harvest.afterAdultDays después de su primera semilla (MaxValue si aún no es adulta).</summary>
    long HarvestableFrom(Creature plant) =>
        plant.FirstSeedTick == long.MinValue
            ? long.MaxValue
            : plant.FirstSeedTick + (long)Math.Round(plant.Def.Plant.Harvest!.AfterAdultDays * Config.World.TicksPerDay);

    /// <summary>¿Está en su etapa cosechable? (Plantada, con algo que dar, y adulta hace plant.harvest.afterAdultDays.)</summary>
    public bool IsHarvestable(Creature plant) =>
        HarvestKindOf(plant) != HarvestKind.None && plant.Landed && !plant.Dead && !plant.Captured && Tick >= HarvestableFrom(plant);

    /// <summary>
    /// Cuánto maduró su cosecha, de 0 (recién empieza: al pasar a cosechable o al cosechar las frutillas) a 1 (madura, a los
    /// plant.harvest.ripenDays). NaN si no es cosechable.
    /// </summary>
    public double Ripeness(Creature plant)
    {
        if (!IsHarvestable(plant)) return double.NaN;
        long start = Math.Max(HarvestableFrom(plant), plant.LastHarvestTick);
        return Math.Clamp((Tick - start) / (plant.Def.Plant.Harvest!.RipenDays * Config.World.TicksPerDay), 0, 1);
    }

    /// <summary>¿Tiene la cosecha madura?</summary>
    public bool IsRipe(Creature plant) => Ripeness(plant) >= 1;

    /// <summary>Días que le faltan a su cosecha para madurar (0 si ya está madura; NaN si no es cosechable).</summary>
    public double DaysToRipe(Creature plant) => (1 - Ripeness(plant)) * plant.Def.Plant.Harvest!.RipenDays;

    /// <summary>¿Se puede cosechar ya? Cosechable y con al menos plant.harvest.minRipeness de madurez.</summary>
    public bool CanHarvest(Creature plant) => IsHarvestable(plant) && Ripeness(plant) >= plant.Def.Plant.Harvest!.MinRipeness;

    /// <summary>
    /// El jugador cosecha <paramref name="plant"/> (ver <see cref="CanHarvest"/>; madura o no del todo): las frutillas vuelven
    /// a madurar desde ahora; el trigo y la hortaliza se llevan la planta (sale del mundo, como al sacarla, sin contar como
    /// muerte). Cuánto había madurado es <see cref="Ripeness"/> justo antes. Se llama entre ticks.
    /// </summary>
    public HarvestKind Harvest(Creature plant)
    {
        if (!CanHarvest(plant)) throw new InvalidOperationException($"{plant.Name} todavía no tiene nada que cosechar.");
        var kind = HarvestKindOf(plant);
        if (kind == HarvestKind.Strawberries) plant.LastHarvestTick = Tick;
        else TakePlant(plant);
        return kind;
    }

    /// <summary>
    /// El jugador planta en (x, y) una semilla de <paramref name="genome"/> (una planta): nace un clon exacto, sin el leve
    /// cambio de las semillas de la naturaleza, que empieza como una semilla recién caída (tamaño 0; con plant.seedling,
    /// es un brote que se puede morir). <see cref="PlantProblem"/> dice por qué no se puede. No cuenta como nacimiento.
    /// Entre ticks.
    /// </summary>
    public Creature Sow(Genome genome, double x, double y)
    {
        x = Map.Wrap(x);
        y = Map.Wrap(y);
        if (PlantProblem(x, y) is { } problem) throw new InvalidOperationException(problem);
        return SowAt(genome, x, y, cross: false);
    }

    Creature SowAt(Genome genome, double x, double y, bool cross)
    {
        var sp = Species[genome.Species];
        if (!sp.IsPlant) throw new InvalidOperationException("Solo se plantan semillas de plantas.");
        var c = CreateCreature(sp, x, y, 0, new Vec2[Genes.Count], generation: 0, parentA: null, parentB: null);
        genome.ApplyTo(c);
        c.Z = Map.GroundLevel(x, y);
        c.Landed = true;
        c.InCrossSlot = cross;
        Add(c);
        ListChanged();
        return c;
    }

    /// <summary>¿La puede sacar el jugador? Una planta viva y plantada (no una semilla en el aire).</summary>
    public bool CanUproot(Creature plant) => plant.IsPlant && plant.Landed && !plant.Dead && !plant.Captured;

    /// <summary>
    /// El jugador saca <paramref name="plant"/> para plantarla en otro lado (<see cref="Replant"/>): sale del mundo y deja de
    /// contar en <see cref="Population"/> y en su casilla; guarda su tamaño, sus frutos y abrojos, y su cosecha. Entre ticks.
    /// </summary>
    public void Uproot(Creature plant)
    {
        if (!CanUproot(plant)) throw new InvalidOperationException($"No se puede sacar a {plant.Name}.");
        TakePlant(plant);
    }

    void TakePlant(Creature plant)
    {
        if (plant.CoverClaims > 0)
            foreach (var c in creatures)
                if (c.CoverPlant == plant) LeaveCover(c); // los que se escondían en ella
        plant.Captured = true;
        creatures.Remove(plant);
        alive[plant.Species]--;
        TileCount(plant)--;
        plant.InCrossSlot = false; // si vuelve a plantarse, es en un lugar común
        activeBurrs -= plant.Burrs;
        ListChanged();
    }

    /// <summary>Por qué no se puede plantar en (x, y), o null si se puede: en el agua no, ni donde ya no caben más plantas.</summary>
    public string? PlantProblem(double x, double y)
    {
        if (UnderWater(Map.Wrap(x), Map.Wrap(y))) return "En el agua no crece.";
        var (tx, ty) = Map.TileOf(Map.Wrap(x), Map.Wrap(y));
        int capacity = PlantCapacity(tx, ty);
        if (capacity == 0) return "Aquí no crece nada.";
        if (plantsPerTile[tx, ty] < capacity) return null;
        if (CrossSlots(tx, ty) > 0) return $"Ya hay {capacity} plantas en este surco: el otro lugar es solo para una cruza de ellas.";
        return capacity == 1 ? "Ya hay una planta aquí: no cabe otra." : $"Ya hay {capacity} plantas aquí: no caben más.";
    }

    /// <summary>El jugador planta en (x, y) una planta que había sacado: vuelve al mundo, plantada, tal como estaba. Entre ticks.</summary>
    public void Replant(Creature plant, double x, double y)
    {
        if (!plant.IsPlant || !plant.Captured) throw new InvalidOperationException($"{plant.Name} no está sacada.");
        if (PlantProblem(x, y) is { } problem) throw new InvalidOperationException(problem);
        plant.Captured = false;
        plant.X = Map.Wrap(x);
        plant.Y = Map.Wrap(y);
        plant.Z = Map.GroundLevel(plant.X, plant.Y);
        (plant.Vx, plant.Vy, plant.Vz) = (0, 0, 0);
        plant.Landed = true;
        plant.HeightFactorCache = double.NaN; // otra altura: se calcula de nuevo
        Add(plant);
        activeBurrs += plant.Burrs;
        ListChanged();
    }

    // ------------------------------------------------------------------ decisiones (animales)

    bool IsBucketTick(Creature c) => Steps % Config.Movement.TickBucketCount == c.TickBucket;

    void DoActions(Creature c)
    {
        if (c.SearchScheduled == Steps) AwaitSearch(c); // UseHelperThreads: lo que le están buscando los ayudantes
        UpdateNeeds(c);
        if (c.Dead) return;
        if (hibernationOpen != null && hibernationOpen[c.Species] && GoToCave(c)) return;

        // Saciado o tras una caza fallida: la comida no compite por su atención (aunque el hambre sigue corriendo).
        // Con demasiados rivales cerca (territorio), tampoco busca pareja; en el corral, solo si tiene la suya y hay lugar.
        if (IsBucketTick(c) && c.Def.Config.Territory is { MaxRivalsToBreed: int maxRivals } t)
            c.TooCrowdedToBreed = CountNearby(c, t.RadiusTiles * Map.TileSize) > maxRivals;
        int skip = (IsDigesting(c) || IsHuntCooldown(c) ? 1 << Need.Food : 0) |
                   (c.TooCrowdedToBreed || !FedEnoughToBreed(c) || Tick < c.BreedReadyTick || (HasPens && !CanBreedInPen(c)) ? 1 << Need.Mate : 0);
        int next = ArgMin(c.Needs, skip);
        bool explores = c.Def.Config.Explore is { } ex && Explores(c, ex, next);
        bool idle = !explores && next == Need.Rest && c.Def.Config.IdleWander is { } iw && c.Needs[Need.Rest] >= iw.MinRest && InSeason(iw.Seasons) &&
                    !(HasPens && InPen(c));
        bool sleeps = sleepPlaces[c.Species] != 0 && next == Need.Rest && !idle && !explores && !(HasPens && InPen(c));
        // Día dilatado: con tiempo libre, se esconde en un arbusto (dilatedHide) o, satisfecho, pasea (dilatedPatrol).
        bool hideTime = timeDilation > 1 && !explores && !idle && !sleeps && c.Def.Config.DilatedHide is { } dh && HasFreeTime(c, dh, next);
        bool strolls = timeDilation > 1 && !explores && !idle && !sleeps && !hideTime && c.Def.Config.DilatedPatrol is { Wander: true } dp &&
                       next == Need.Water && (skip & 1 << Need.Food) != 0 && c.Needs[Need.Water] >= dp.MinWater;
        if (c.HidingInBush && !hideTime)
        {
            if (sleeps && (sleepPlaces[c.Species] & 1 << (int)SleepPlace.Bush) != 0) HideToSleep(c); // se duerme ahí mismo
            else
            {
                StopHiding(c);
                c.TopNeed = -1; // decide de nuevo qué hacer
            }
        }
        if (c.SleepPlace != SleepPlace.None && !sleeps)
        {
            if (hideTime && c.SleepPlace == SleepPlace.Bush) WakeHidden(c); // despierta con tiempo libre: se queda escondido ahí
            else StopSleeping(c, keepBurrow: next == Need.Safety);
        }
        bool hides = hideTime && (c.HidingInBush || IsBucketTick(c) && ClaimHidingBush(c, c.Def.Config.DilatedHide!));
        if (next != Need.Safety)
        {
            // El peligro ya no es lo más urgente: sale de donde estaba escondido (salvo que se quede a dormir en su madriguera).
            if (c.Burrow != null && !(sleeps && SleepsInBurrow(c))) LeaveBurrow(c);
            if (c.CoverPlant != null) LeaveCover(c);
        }
        bool research = false;
        if (c.FleeDigging && !KeepFleeDigging(c, next))
        {
            // Pasó el miedo o el depredador se acercó: deja de cavar (pierde lo avanzado) y decide de nuevo.
            c.FleeDigging = false;
            c.DigTicks = 0;
            research = true;
        }
        if (sleeps)
        {
            Sleep(c, c.Def.Config.Sleep!);
        }
        else if (explores)
        {
            Pathfind(c, next); // hacia el punto de su excursión
        }
        else if (idle || strolls)
        {
            IdleWander(c);
        }
        else if (hides)
        {
            HideInBush(c, next);
        }
        else
        {
            if (IsBucketTick(c) || next != c.TopNeed || research) Search(c, next);
            if (next == Need.Food && c.TargetKind is TargetKind.None or TargetKind.Bush && timeDilation > 1 &&
                c.Def.Config.DilatedPatrol is { CheckBushes: true } patrol)
                Patrol(c, patrol);
            Pathfind(c, next);
        }
        c.TopNeed = next;
        ApplyIntent(c);
        if (c.Def.Config.Burrows is { Dig: not null } dig) Dig(c, dig);
    }

    /// <summary>
    /// species.explore: ¿sigue (o empieza) una excursión? La deja al llegar, con peligro, hambre, sed, al atardecer o fuera de
    /// estación (y entonces decide de nuevo qué hacer); la empieza en su turno de re-buscar con probabilidad perDay por día.
    /// </summary>
    bool Explores(Creature c, ExploreConfig ex, int next)
    {
        bool can = next != Need.Safety && c.Needs[Need.Food] >= ex.MinFood && c.Needs[Need.Water] >= ex.MinFood &&
                   c.Needs[Need.Rest] >= ex.MinRest && InSeason(ex.Seasons) && !c.Domesticated && !(HasPens && InPen(c));
        if (c.TargetKind == TargetKind.Explore)
        {
            if (can && Map.LoopDistance(c.X, c.Y, c.TargetPoint.X, c.TargetPoint.Y) > Map.TileSize) return true;
            SetTarget(c, null);
            c.TopNeed = -1; // terminó: decide de nuevo qué hacer
            return false;
        }
        if (!can || !IsBucketTick(c)) return false;
        double crowdRadius = ex.CrowdRadiusTiles * Map.TileSize;
        if (ex.CrowdMin is int crowdMin && CountNearby(c, crowdRadius) <= crowdMin) return false; // no está amontonado
        if (rng.NextDouble() >= ex.PerDay * Config.Movement.TickBucketCount / Config.World.TicksPerDay * stepFraction) return false;
        double d = ex.DistanceTiles * Map.TileSize;
        if (ex.TowardEmpty)
        {
            // Hacia donde hay menos de los suyos: de 8 direcciones parejas (con un giro al azar), la de menos vecinos al llegar.
            double start = rng.Angle(), bestX = 0, bestY = 0;
            int best = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                double a = start + k * Math.PI / 4;
                double x = Map.Wrap(c.X + d * Math.Cos(a)), y = Map.Wrap(c.Y + d * Math.Sin(a));
                if (UnderWater(x, y)) continue;
                int n = CountAround(c, x, y, crowdRadius);
                if (n >= best) continue;
                (best, bestX, bestY) = (n, x, y);
            }
            if (best == int.MaxValue) return false;
            if (c.SleepPlace != SleepPlace.None) StopSleeping(c, keepBurrow: false);
            c.TargetKind = TargetKind.Explore;
            c.TargetCreature = null;
            c.TargetPoint = new Vec2(bestX, bestY);
            return true;
        }
        for (int i = 0; i < 8; i++)
        {
            double a = rng.Angle();
            double x = Map.Wrap(c.X + d * Math.Cos(a)), y = Map.Wrap(c.Y + d * Math.Sin(a));
            if (UnderWater(x, y)) continue; // al agua no: prueba otra dirección
            if (c.SleepPlace != SleepPlace.None) StopSleeping(c, keepBurrow: false);
            c.TargetKind = TargetKind.Explore;
            c.TargetCreature = null;
            c.TargetPoint = new Vec2(x, y);
            return true;
        }
        return false;
    }

    /// <summary>¿Es una de estas estaciones (por nombre)? Vacío = todo el año.</summary>
    bool InSeason(List<string> seasons) =>
        seasons.Count == 0 || Config.Seasons is { } ss && seasons.Contains(ss.List[SeasonIndex].Name);

    /// <summary>
    /// idleWander: sin nada urgente, de día, deambula. Con foodMemory, en su turno de re-buscar se fija si ve comida y la
    /// recuerda (sin ir hacia ella).
    /// </summary>
    void IdleWander(Creature c)
    {
        SetTarget(c, null);
        if (c.Def.Config.FoodMemory != null && IsBucketTick(c) &&
            FindNearest(c, foodSpecies[c.Species], requireEdible: true, VisionOf(c), bySight: true) is { } seen)
        {
            c.FoodMemory = new Vec2(seen.X, seen.Y);
            c.FoodMemoryTick = Tick;
        }
        c.Intent = Intent.Wander;
    }

    void UpdateNeeds(Creature c)
    {
        var nc = Config.Needs;
        double[] needs = c.Needs;
        double[] rates = c.Def.Config.NeedRates!;
        // Dormido: la comida y la sed le bajan a sleep.drainFactor de lo normal en un lugar de sleep.noDrainIn (0 = nada), y a
        // sleep.otherDrainFactor en otra parte.
        bool restful = c.Asleep && (noDrainPlaces[c.Species] >> (int)c.SleepPlace & 1) != 0;
        double restfulDrain = restful ? c.Def.Config.Sleep!.DrainFactor : c.Asleep ? c.Def.Config.Sleep!.OtherDrainFactor : 1;
        bool slowed = restful || restfulDrain != 1;
        double cold = coldFactor != null ? ColdFactor(c) : 1; // hibernation.cold: afuera, en su estación, la comida baja más
        for (int i = 0; i < Need.Count; i++)
        {
            double rate = rates[i] * nc.RateScale * stepFraction; // TimeDilation: por tick del reloj, lo mismo
            if (slowed && i <= Need.Water)
            {
                if (restfulDrain == 0) continue;
                rate *= restfulDrain;
            }
            if (rate == 0) continue;
            if (i == Need.Mate) rate *= nc.MateDrainMinFactor + (1 - nc.MateDrainMinFactor) * needs[Need.Food];
            // Se usa la intención del tick anterior, como el original.
            if (i == Need.Food && !IsExerting(c.Intent)) rate *= nc.IdleHungerFactor;
            if (i == Need.Food && cold > 1) rate *= cold;
            needs[i] = MathUtil.Clamp(needs[i] - rate, nc.Caps[i], 1);
            if (needs[i] <= 0 && (i == Need.Food || i == Need.Water))
            {
                Kill(c, i == Need.Food ? DeathCause.Starved : DeathCause.Dehydrated);
                return;
            }
        }

        double restCap = nc.Caps[Need.Rest];
        needs[Need.Rest] = scheduledRest is { } sr && !double.IsNaN(sr[c.Species]) ? sr[c.Species] : restCap + (1 - restCap) * daylight;

        if (IsBucketTick(c))
        {
            double sight = VisionOf(c);
            double alert = c.BushSince >= 0 ? BushAlertness(c) : 1;
            if (alert < 1)
            {
                // Quieto en un arbusto en el día dilatado (dilatedHide): vigila menos lejos. Lo busca este hilo (el ayudante
                // buscó con la visión de siempre).
                sight *= alert;
                c.Predator = FindNearest(c, predatorSpecies[c.Species], requireEdible: false, sight, bySight: true);
            }
            else c.Predator = c.SearchTick == Steps && c.PrePredator is not { Dead: true }
                ? c.PrePredator // lo buscó un ayudante (UseHelperThreads): el mismo resultado
                : FindNearest(c, predatorSpecies[c.Species], requireEdible: false, sight, bySight: true);
            c.ThreatIsPlayer = SeesPlayer(c, sight);
            UpdateSafety(c);
        }
    }

    /// <summary>
    /// Con fearsPlayer (y sin domesticar), ¿el jugador es su amenaza? Lo es si está a la vista (a <paramref name="sight"/> px,
    /// o menos si el jugador está en el bosque) y más cerca que su depredador.
    /// </summary>
    bool SeesPlayer(Creature c, double sight)
    {
        if (!playerPresent || !c.Def.Config.FearsPlayer || c.Domesticated) return false;
        double toPlayer = Map.LoopDistance(c.X, c.Y, playerX, playerY);
        if (forestTile != null && ForestAt(playerX, playerY)) sight = Math.Min(sight, forestVisionPx[c.Species]);
        return toPlayer < sight && (c.Predator == null || toPlayer < Map.LoopDistance(c.X, c.Y, c.Predator.X, c.Predator.Y));
    }

    /// <summary>La seguridad según lo que lo amenaza: 1 sin amenaza; si no, baja al acercarse (needs.fleeNearTiles, fleeRangeTiles).</summary>
    void UpdateSafety(Creature c)
    {
        var nc = Config.Needs;
        if (!HasThreat(c))
        {
            c.Needs[Need.Safety] = 1;
        }
        else
        {
            double d = ThreatDistance(c) / Map.TileSize;
            c.Needs[Need.Safety] = MathUtil.Clamp((d - nc.FleeNearTiles) / nc.FleeRangeTiles, 0, 1);
        }
    }

    static bool IsExerting(Intent it) =>
        (it & (Intent.Forward | Intent.Back | Intent.StrafeNeg | Intent.StrafePos | Intent.Jump)) != 0;

    /// <summary>
    /// Índice del menor valor sin contar los marcados en <paramref name="skipMask"/> (bit i = necesidad i);
    /// en empate gana el primero (como el argsort estable del original).
    /// </summary>
    static int ArgMin(double[] values, int skipMask)
    {
        int best = -1;
        for (int i = 0; i < values.Length; i++)
            if ((skipMask & (1 << i)) == 0 && (best < 0 || values[i] < values[best])) best = i;
        return best;
    }

    void Search(Creature c, int need)
    {
        switch (need)
        {
            case Need.Food:
                if (HasPens && InPen(c) && EatsFeed(c) && NearestFeeder(c) is { } feeder)
                {
                    c.TargetKind = TargetKind.Feeder; // en un corral, primero el comedero
                    c.TargetCreature = null;
                    c.TargetPoint = new Vec2(feeder.X, feeder.Y);
                    break;
                }
                SetTarget(c, c.Def.Config.FoodChoice == FoodChoice.BestValue
                    ? (c.SearchTick == Steps && plantMealSearch[c.Species] ? PrecomputedMeal(c) : FindBestMeal(c, VisionOf(c)))
                    : FindNearest(c, foodSpecies[c.Species], requireEdible: true, VisionOf(c), bySight: true));
                if (c.TargetCreature is { } seen && c.Def.Config.FoodMemory != null)
                {
                    c.FoodMemory = new Vec2(seen.X, seen.Y); // la recuerda donde la vio
                    c.FoodMemoryTick = Tick;
                }
                break;
            case Need.Water:
                c.TargetKind = TargetKind.Water;
                c.TargetCreature = null;
                // En un corral, su bebedero; si no tiene, el agua (si queda dentro del corral, la alcanza).
                c.TargetPoint = HasPens && InPen(c) && NearestTrough(c) is { } trough
                    ? new Vec2(trough.X, trough.Y)
                    : Map.ClosestWaterPoint(c.X, c.Y);
                break;
            case Need.Mate:
                if (HasPens && InPen(c))
                {
                    SetTarget(c, PartnerHere(c) ? c.Partner : null); // en un corral, solo su pareja
                    break;
                }
                SetTarget(c, FindNearest(c, ownSpecies[c.Species], requireEdible: false, mateRangePx[c.Species]));
                break;
            case Need.Safety:
                // Dónde esconderse, en orden: su madriguera, cavar una (fleeDigDays), una planta grande cerca, su zona de
                // refugio; si no, huye.
                // Esconderse en una planta solo sirve si el depredador todavía no lo puede ver ahí: si ya está a
                // cover.visibleTiles o menos, sale arrancando (si no, se quedaría quieto al lado del que lo caza).
                bool coverUseful = c.Def.Config.Cover is { } cover &&
                    (!HasThreat(c) || ThreatDistance(c) > cover.VisibleTiles * Map.TileSize);
                if (c.CoverPlant != null && (!coverUseful || !CoverStillThere(c))) LeaveCover(c);
                if (c.FleeDigging)
                {
                    FleeFromThreat(c); // sigue cavando; si el depredador se acerca, DoActions lo hace arrancar
                }
                else if (c.Burrow != null || (c.CoverPlant == null && burrows[c.Species] != null && ClaimBurrow(c) != null))
                {
                    c.TargetKind = TargetKind.Refuge;
                    c.TargetCreature = null;
                    c.TargetPoint = new Vec2(c.Burrow!.X, c.Burrow.Y);
                }
                else if (c.CoverPlant == null && burrows[c.Species] != null && StartFleeDig(c))
                {
                    FleeFromThreat(c); // se queda quieto cavando (Pathfind)
                }
                else if (coverUseful && (c.CoverPlant != null || ClaimCover(c) != null))
                {
                    c.TargetKind = TargetKind.Refuge;
                    c.TargetCreature = null;
                    c.TargetPoint = new Vec2(c.CoverPlant!.X, c.CoverPlant.Y);
                }
                else if (refuges[c.Species] is { Table: { } table, Config.FleeToRefuge: true })
                {
                    c.TargetKind = TargetKind.Refuge;
                    c.TargetCreature = null;
                    c.TargetPoint = Map.ClosestPoint(table, c.X, c.Y);
                }
                else
                {
                    FleeFromThreat(c);
                }
                break;
            case Need.Care:
                SetTarget(c, c.RecentChild);
                break;
            // Need.Rest: se mantiene el objetivo anterior (como el original); dormido no se mueve.
        }
    }

    /// <summary>
    /// Reclama la madriguera con cupo más cercana a menos de searchTiles (con maxColorDistance, solo una vacía o del color
    /// de quienes ya la ocupan). Null si no hay ninguna.
    /// </summary>
    Burrow? ClaimBurrow(Creature c)
    {
        var cfg = c.Def.Config.Burrows!;
        double best = cfg.SearchTiles * Map.TileSize;
        Burrow? result = null;
        foreach (var b in burrows[c.Species]!)
        {
            if (!b.HasRoom || !ColorAdmitted(c, b, cfg)) continue;
            if (HasPens && EnclosureId(b.X, b.Y) != EnclosureId(c)) continue; // al otro lado de la cerca
            double d = Map.LoopDistance(c.X, c.Y, b.X, b.Y);
            if (d < best)
            {
                best = d;
                result = b;
            }
        }
        if (result != null) Claim(c, result);
        return result;
    }

    /// <summary>
    /// ¿Lo dejan entrar por su color? Sí si la madriguera no tiene color (vacía, o se le acabó con colorLockDays) o no
    /// tiene regla de color.
    /// </summary>
    bool ColorAdmitted(Creature c, Burrow b, BurrowConfig cfg)
    {
        int g = c.Def.BurrowColorGeneIndex;
        return g < 0 || ActiveColor(b) is not { } color || Genes[g].Space.Distance(color, c.Genes[g]) <= cfg.MaxColorDistance!.Value;
    }

    /// <summary>El color que fija la madriguera ahora; null si no tiene o ya se le acabó (colorLockDays).</summary>
    Vec2? ActiveColor(Burrow b) => Tick < b.ColorUntilTick ? b.Color : null;

    /// <summary>¿Dejaría entrar a <paramref name="c"/> esta madriguera ahora (por su color)? Para visores y pruebas.</summary>
    public bool BurrowAdmits(Burrow b, Creature c) => ColorAdmitted(c, b, c.Def.Config.Burrows!);

    void Claim(Creature c, Burrow b)
    {
        int g = c.Def.BurrowColorGeneIndex;
        if (g >= 0 && ActiveColor(b) == null)
        {
            // El primero (o el primero después de que se le acabó el color) le fija el suyo.
            b.Color = c.Genes[g];
            b.ColorUntilTick = c.Def.Config.Burrows!.ColorLockDays is double days
                ? Tick + (long)Math.Round(days * Config.World.TicksPerDay)
                : long.MaxValue;
        }
        b.Claims++;
        c.Burrow = b;
    }

    /// <summary>
    /// Suelta su madriguera. Si queda vacía pierde el color, salvo con colorLockDays: entonces el color es una posesión
    /// que dura su plazo aunque la madriguera se vacíe un rato (si no, pestañea cada vez que el último sale y vuelve).
    /// </summary>
    static void LeaveBurrow(Creature c)
    {
        var b = c.Burrow!;
        if (--b.Claims == 0 && c.Def.Config.Burrows!.ColorLockDays == null) b.Color = null;
        c.Burrow = null;
    }

    /// <summary>Reclama la planta grande con cupo más cercana a menos de cover.searchTiles. Null si no hay ninguna.</summary>
    Creature? ClaimCover(Creature c)
    {
        var cfg = c.Def.Config.Cover!;
        var result = NearestPlant(c.X, c.Y, plantSpecies, cfg.SearchTiles * Map.TileSize,
            p => p.PlantSize >= cfg.MinPlantSize && p.CoverClaims < cfg.Capacity);
        if (result != null)
        {
            result.CoverClaims++;
            c.CoverPlant = result;
        }
        return result;
    }

    /// <summary>
    /// La planta establecida (viva y en el suelo) más cercana a (x, y), a menos de <paramref name="range"/> px,
    /// de las especies dadas y que cumpla <paramref name="ok"/>. Revisa anillos de celdas como
    /// <see cref="FindNearest(Creature, int[], bool, double, bool)"/>.
    /// </summary>
    Creature? NearestPlant(double x, double y, int[] speciesList, double range, Func<Creature, bool> ok)
    {
        double best = range;
        Creature? result = null;
        int rings = grid.RingsFor(range);
        if (rings < 0)
        {
            cellBuffer.Clear();
            for (int i = 0; i < grid.CellCount; i++) cellBuffer.Add(i);
            ScanPlants(x, y, speciesList, ok, ref best, ref result);
            return result;
        }
        for (int r = 0; r <= rings; r++)
        {
            if ((r - 1) * grid.CellSize >= best) break;
            grid.CollectRing(x, y, r, cellBuffer);
            ScanPlants(x, y, speciesList, ok, ref best, ref result);
        }
        return result;
    }

    void ScanPlants(double x, double y, int[] speciesList, Func<Creature, bool> ok, ref double best, ref Creature? result)
    {
        foreach (int s in speciesList)
        {
            foreach (int cell in cellBuffer)
            {
                foreach (var p in grid.Cell(s, cell))
                {
                    if (p.Dead || !p.Landed) continue;
                    if (HasPens && EnclosureId(p) != EnclosureId(x, y)) continue; // al otro lado de la cerca
                    double d = Map.LoopDistance(x, y, p.X, p.Y);
                    if (d >= best || !ok(p)) continue;
                    best = d;
                    result = p;
                }
            }
        }
    }

    static void LeaveCover(Creature c)
    {
        c.CoverPlant!.CoverClaims--;
        c.CoverPlant = null;
    }

    static void SetTarget(Creature c, Creature? target)
    {
        c.TargetCreature = target;
        c.TargetKind = target == null ? TargetKind.None : TargetKind.Creature;
    }

    /// <summary>
    /// El ser vivo más cercano (a menos de <paramref name="range"/> px) de las especies dadas.
    /// Revisa anillos de celdas de adentro hacia afuera y para cuando ningún anillo restante
    /// puede tener a alguien más cerca: el resultado es el mismo que revisar a todos.
    /// Con <paramref name="bySight"/> y bosques, a los que están en el bosque solo los encuentra hasta su visión en el bosque
    /// (forestVisionTiles de su especie, o world.forest.visionTiles).
    /// </summary>
    Creature? FindNearest(Creature self, int[] speciesList, bool requireEdible, double range, bool bySight = false) =>
        FindNearest(mainSearch, self, speciesList, requireEdible, range, bySight);

    /// <summary>
    /// <see cref="FindNearest(Creature, int[], bool, double, bool)"/> con su propio <paramref name="search"/> (para buscar en
    /// paralelo).
    /// </summary>
    Creature? FindNearest(SearchScratch search, Creature self, int[] speciesList, bool requireEdible, double range, bool bySight)
    {
        if (speciesList.Length == 0) return null;
        search.SightCut = bySight && forestTile != null ? forestVisionPx[self.Species] : double.PositiveInfinity;
        double best = range;
        Creature? result = null;
        int rings = grid.RingsFor(range);
        if (rings < 0)
        {
            search.Cells.Clear();
            for (int i = 0; i < grid.CellCount; i++) search.Cells.Add(i);
            ScanCells(search, self, speciesList, requireEdible, ref best, ref result);
            return result;
        }
        for (int r = 0; r <= rings; r++)
        {
            if ((r - 1) * grid.CellSize >= best) break;
            grid.CollectRing(self.X, self.Y, r, search.Cells);
            ScanCells(search, self, speciesList, requireEdible, ref best, ref result);
        }
        return result;
    }

    void ScanCells(SearchScratch search, Creature self, int[] speciesList, bool requireEdible, ref double best, ref Creature? result)
    {
        double sightCut = search.SightCut;
        foreach (int s in speciesList)
        {
            foreach (int cell in search.Cells)
            {
                foreach (var other in grid.Cell(s, cell))
                {
                    if (other == self || other.Dead) continue;
                    if (HasPens && !SameSide(self, other)) continue; // al otro lado de la cerca: no lo ve
                    double d = Map.LoopDistance(self.X, self.Y, other.X, other.Y);
                    if (d >= best) continue;
                    if (d > sightCut && ForestAt(other.X, other.Y)) continue; // en el bosque: de lejos no se lo ve
                    if (requireEdible && HiddenFrom(self, other, d)) continue; // escondido en una planta o un arbusto: no lo ve
                    if (requireEdible && BestMeal(self, other, out _) == MealKind.None) continue;
                    best = d;
                    result = other;
                }
            }
        }
    }

    /// <summary>
    /// foodChoice bestValue: de lo que ve y puede comer, lo que más calorías le da por cada px de camino (a lo menos
    /// collisionDistancePx), si le da más de lo que gasta en llegar (<see cref="WalkCostPerPx"/>). En un empate, lo más
    /// cercano. Null si nada vale la pena. Mismas reglas de vista que
    /// <see cref="FindNearest(Creature, int[], bool, double, bool)"/> con bySight.
    /// </summary>
    Creature? FindBestMeal(Creature self, double range)
    {
        var meal = FindBestMeal(mainSearch, self, range, WalkCostPerPx(self), out _);
        if (CheckMeals) CheckMeal(self, range, meal);
        return meal;
    }

    /// <summary>
    /// <see cref="FindBestMeal(Creature, double)"/> con su propio <paramref name="search"/> (para buscar en paralelo) y desde
    /// <paramref name="floor"/> calorías por px (lo que vale la pena; ahí, WalkCostPerPx). <paramref name="bestValue"/>: lo que
    /// rinde la que encontró (si no encontró, <paramref name="floor"/>).
    /// </summary>
    /// <remarks>
    /// Con otro <paramref name="floor"/> el resultado no cambia mientras lo encontrado rinda al menos lo que se pide: es
    /// siempre la que más rinde de todas (en un empate, la más cercana y, si también empatan, la primera que revisa), porque
    /// los cortes solo saltan lo que no puede superar a lo ya encontrado. Lo usa <see cref="PrecomputedMeal"/>.
    /// </remarks>
    Creature? FindBestMeal(SearchScratch search, Creature self, double range, double floor, out double bestValue)
    {
        bestValue = floor; // por debajo, no vale la pena
        var speciesList = foodSpecies[self.Species];
        if (speciesList.Length == 0) return null;
        search.SightCut = forestTile != null ? forestVisionPx[self.Species] : double.PositiveInfinity;
        double reach = Config.Movement.CollisionDistancePx;
        double bestDistance = double.PositiveInfinity;
        double whole = WholeFactor(self), fruit = FruitFactor(self);
        // Entera solo se come una presa de su etapa preferida, ± la ventana más ancha que le puede tocar (ver CanEat).
        double halfWidth = self.Def.Config.PredationHalfWidth ?? Config.Predation.HalfWidth;
        if (self.Def.Config.OldPrey is { } old) halfWidth = Math.Max(halfWidth, old.HalfWidth);
        double center = PreferredStage(self), low = center - halfWidth, high = center + halfWidth;
        double maxCalories = MaxMealCalories(self, high);
        Creature? result = null;
        int rings = grid.RingsFor(range);
        if (rings < 0)
        {
            search.Cells.Clear();
            for (int i = 0; i < grid.CellCount; i++) search.Cells.Add(i);
            ScanMeals(search, self, speciesList, range, reach, whole, fruit, low, high, ref bestValue, ref bestDistance,
                ref result);
            return result;
        }
        for (int r = 0; r <= rings; r++)
        {
            // Más allá, ni la mejor comida posible rinde más que lo que ya encontró.
            if (r > 0 && maxCalories / Math.Max((r - 1) * grid.CellSize, reach) < bestValue) break;
            grid.CollectRing(self.X, self.Y, r, search.Cells);
            ScanMeals(search, self, speciesList, range, reach, whole, fruit, low, high, ref bestValue, ref bestDistance,
                ref result);
        }
        return result;
    }

    /// <param name="whole">WholeFactor de <paramref name="self"/>.</param>
    /// <param name="fruit">FruitFactor de <paramref name="self"/>.</param>
    /// <param name="low">La etapa más chica que podría comerse entera (fuera de [low, high], solo un fruto).</param>
    /// <param name="high">La más grande.</param>
    void ScanMeals(SearchScratch search, Creature self, int[] speciesList, double range, double reach, double whole, double fruit,
        double low, double high, ref double bestValue, ref double bestDistance, ref Creature? result)
    {
        double sightCut = search.SightCut;
        foreach (int s in speciesList)
        {
            var sp = Species[s];
            double rate = sp.Config.CaloriesRate;
            double fruitCalories = sp.Plant.Dispersal?.Fruit is { } f ? f.Calories * fruit : 0;
            foreach (int cell in search.Cells)
            {
                foreach (var other in grid.Cell(s, cell))
                {
                    if (other == self || other.Dead) continue;
                    if (HasPens && !SameSide(self, other)) continue; // al otro lado de la cerca: no lo ve
                    double d = Map.LoopDistance(self.X, self.Y, other.X, other.Y);
                    if (d >= range) continue;
                    // Lo más que le podría dar (las cuentas de BestMeal sin el color ni el refugio, que es lo
                    // caro): si ni eso rinde más que lo que ya encontró, lo salta. El resultado es el mismo que
                    // revisarlo. En juego.json, ~80% de las plantas que pasaban este corte sin mirar la etapa eran de
                    // otra y sin frutos: no le daban nada.
                    double stage = other.IsPlant ? other.PlantSize : other.Needs[Need.Food];
                    double most = whole > 0 && stage >= low && stage <= high ? rate * stage * whole : 0;
                    if (other.Fruits > 0 && fruitCalories > most) most = fruitCalories;
                    if (most / Math.Max(d, reach) < bestValue) continue;
                    if (d > sightCut && ForestAt(other.X, other.Y)) continue; // en el bosque: de lejos no se lo ve
                    if (HiddenFrom(self, other, d)) continue; // escondido en una planta o un arbusto: no lo ve
                    if (BestMeal(self, other, out double calories) == MealKind.None) continue;
                    double value = calories / Math.Max(d, reach);
                    if (value < bestValue || (value == bestValue && d >= bestDistance)) continue;
                    bestValue = value;
                    bestDistance = d;
                    result = other;
                }
            }
        }
    }

    /// <summary>Para los tests: cada FindBestMeal de este hilo se compara con revisar a todos los seres.</summary>
    internal bool CheckMeals { get; set; }

    /// <summary>Cuántas búsquedas revisó <see cref="CheckMeals"/> y en cuántas había algo (para los tests).</summary>
    internal (long Checked, long Found) MealChecks => (mealChecks, mealsFound);
    long mealChecks, mealsFound;

    /// <summary>
    /// <see cref="CheckMeals"/>: lo que encontró <see cref="FindBestMeal(Creature, double)"/> tiene que ser lo que más
    /// rinde de todo lo que ve (o, si hay un empate exacto, rendir lo mismo a la misma distancia).
    /// </summary>
    void CheckMeal(Creature self, double range, Creature? found)
    {
        double reach = Config.Movement.CollisionDistancePx;
        double sightCut = forestTile != null ? forestVisionPx[self.Species] : double.PositiveInfinity;
        double bestValue = WalkCostPerPx(self), bestDistance = double.PositiveInfinity;
        double foundValue = double.NaN, foundDistance = double.NaN;
        Creature? best = null;
        foreach (var other in creatures)
        {
            if (other == self || other.Dead || Array.IndexOf(foodSpecies[self.Species], other.Species) < 0) continue;
            if (HasPens && !SameSide(self, other)) continue;
            double d = Map.LoopDistance(self.X, self.Y, other.X, other.Y);
            if (d >= range || (d > sightCut && ForestAt(other.X, other.Y)) || HiddenFrom(self, other, d)) continue;
            if (BestMeal(self, other, out double calories) == MealKind.None) continue;
            double value = calories / Math.Max(d, reach);
            if (other == found) (foundValue, foundDistance) = (value, d);
            if (value < bestValue || (value == bestValue && d >= bestDistance)) continue;
            (bestValue, bestDistance, best) = (value, d, other);
        }
        mealChecks++;
        if (best != null) mealsFound++;
        if (found == best || (found != null && foundValue == bestValue && foundDistance == bestDistance)) return;
        string Name(Creature? c) => c?.Id.ToString() ?? "nada";
        throw new InvalidOperationException(
            $"FindBestMeal: {Name(found)} en vez de {Name(best)} (tick {Tick}, animal {self.Id})");
    }

    // ------------------------------------------------------------------ hilos ayudantes: búsquedas en paralelo

    /// <summary>
    /// Opcional (lo prende el juego): parte del trabajo de cada tick se adelanta en otros hilos (<see cref="HelperThreads"/>),
    /// con exactamente el mismo resultado que en uno solo.
    /// <list type="bullet">
    /// <item>Búsquedas: al empezar el tick, para los animales en su turno de re-buscar, los ayudantes buscan el depredador más
    /// cercano (UpdateNeeds) y, si solo comen plantas y parece que la van a buscar (<see cref="MaySearchFood"/>), la
    /// mejor comida (Search), mientras este hilo sigue con las decisiones de los demás; al llegar a uno de esos, espera
    /// lo suyo si todavía no está. Da lo mismo porque en la fase de decisiones nadie se mueve y las plantas no cambian.
    /// Lo que sí puede cambiar se revisa al usarlo: el depredador, si murió en este tick (se busca de nuevo), y cuánto
    /// vale la pena una comida, que depende del hambre del que busca (ver <see cref="PrecomputedMeal"/>).</item>
    /// <item>Física: después, los ayudantes adelantan lo que cada animal y cada semilla en el aire calcula solo para sí:
    /// cómo se mueve (<see cref="ComputeMotion"/>), qué celdas toca (para los abrojos) y si algo de su estómago o de sus
    /// abrojos sale en este tick. Este hilo hace todo lo demás en el orden de siempre (las plantas crecen, se come, se cría
    /// y las semillas aterrizan, con los mismos números al azar) y usa lo adelantado al llegar a cada uno. Da lo mismo
    /// porque en esa fase nadie le cambia a otro la posición, la velocidad, el estómago ni los abrojos; lo que un ser cambia
    /// en su turno antes de usarlo se revisa (si se tragó semillas, ver DoPhysics).</item>
    /// </list>
    /// Con pocos animales (menos de 8 búsquedas por tick) no se reparte nada, porque cuesta más de lo que ahorra. La
    /// física se reparte solo en los ticks en que se repartieron las búsquedas: despertar a los ayudantes solo para la
    /// física costaba más de lo que ahorraba, porque mientras esperan girando le quitan al hilo de la simulación parte de
    /// su núcleo y de su caché. Con juego.json, la primera noche de la jornada (días 3 a 7) toma ~30% menos de tiempo que
    /// en un solo hilo. (La grilla también se armaba repartida, hasta que ponerla al día en este hilo salió más barato:
    /// ver <see cref="SpatialGrid"/>.) Apagado por defecto: la consola ya corre una semilla por núcleo.
    /// </summary>
    public bool UseHelperThreads { get; set; }

    /// <summary>
    /// Lo que usa una búsqueda (FindNearest, FindBestMeal) mientras corre: las celdas por revisar y hasta dónde ve en el
    /// bosque. Las de siempre usan <see cref="mainSearch"/>; las de los ayudantes, una cada uno.
    /// </summary>
    sealed class SearchScratch
    {
        public readonly List<int> Cells = [];
        public double SightCut = double.PositiveInfinity; // a los que están en el bosque, no los ve más allá de esto
    }

    /// <summary>En cuántos ticks buscaron los ayudantes (para los tests).</summary>
    internal long ParallelSearchTicks { get; private set; }

    /// <summary>Cuántas veces se armó la grilla entera y cuántas se puso al día sin armarla (para los tests).</summary>
    internal long GridRebuilds => grid.Rebuilds;
    internal long GridUpdates => grid.Updates;

    /// <summary>
    /// Para los tests: cada vez que la grilla se pone al día, revisa que quede igual que armándola entera, y al sacar a los
    /// muertos, que no quede ninguno.
    /// </summary>
    internal bool CheckGrid { get; set; }

    /// <summary>Para los tests: la física mira a todas las plantas fijas, también a las que no les toca (para comparar).</summary>
    internal bool VisitAllPlants { get; set; }

    /// <summary>Para los tests: la planta se marchita ya, entre ticks (como las que sobran al cambiar la estación).</summary>
    internal void Wither(Creature plant) => Kill(plant, DeathCause.Withered);

    /// <summary>Cuántas comidas no adelantaron los ayudantes porque no parecía que fueran a buscarla (para los tests).</summary>
    internal long SkippedMealSearches => skippedMealSearches;
    long skippedMealSearches;

    /// <summary>
    /// Cuánto más alta que la más baja de las otras necesidades puede estar la comida para que igual se adelante la búsqueda
    /// (ver <see cref="MaySearchFood"/>). Para los tests: con −∞ no se adelanta ninguna (las busca este hilo).
    /// </summary>
    internal double MealPredictionMargin { get; set; } = 0.02;

    /// <summary>Para los tests: StartSearches revisa que el lote sea el mismo que recorriendo a todos los seres.</summary>
    internal bool CheckSearchBatch { get; set; }

    /// <summary>Con menos búsquedas por tick que estas, repartirlas cuesta más de lo que ahorra: se busca como siempre.</summary>
    const int MinParallelSearches = 8;
    readonly List<Creature> searchBatch = [];
    bool[]? searchBuckets; // por (especie, celda) de la grilla: ¿es de una especie a la que se le busca? (SearchesAhead)
    SearchScratch[] searchScratches = [];
    int searchNext;        // el último de searchBatch que tomó un ayudante
    bool searchesRunning;  // los ayudantes están buscando para este tick
    Action<int>? searchWorker;

    /// <summary>
    /// Al empezar el tick (UseHelperThreads): les pasa a los ayudantes las búsquedas de los que están en su turno. False si
    /// no conviene o no se puede.
    /// </summary>
    bool StartSearches()
    {
        if (HelperThreads.Shared is not { } helpers) return false; // con menos de 4 procesadores, no hay
        int animals = 0;
        for (int s = 0; s < Species.Count; s++)
            if (SearchesAhead(s)) animals += alive[s];
        if (animals < MinParallelSearches * Config.Movement.TickBucketCount) return false;
        searchBatch.Clear();
        CollectSearchBatch();
        if (CheckSearchBatch && !searchBatch.SequenceEqual(creatures.Where(c => !c.Dead && IsBucketTick(c) && SearchesAhead(c.Species))))
            throw new InvalidOperationException($"El lote de búsquedas del paso {Steps} no es el de recorrer a todos.");
        if (searchBatch.Count < MinParallelSearches || !helpers.TryAcquire()) return false; // otra simulación los está usando
        if (searchScratches.Length < helpers.Count)
            searchScratches = Enumerable.Range(0, helpers.Count).Select(_ => new SearchScratch()).ToArray();
        foreach (var c in searchBatch) c.SearchScheduled = Steps;
        searchNext = -1;
        searchesRunning = true;
        ParallelSearchTicks++;
        helpers.Start(searchWorker ??= SearchWorker);
        return true;
    }

    /// <summary>¿Los ayudantes les buscan algo a los de la especie <paramref name="s"/>? (Depredadores o comida entre plantas.)</summary>
    bool SearchesAhead(int s) => !Species[s].IsPlant && (predatorSpecies[s].Length > 0 || plantMealSearch[s]);

    /// <summary>
    /// Anota en searchBatch, en el orden de la lista, a los vivos de esas especies que están en su turno de re-buscar. Mira
    /// la celda que les anotó la grilla (un arreglo de enteros) y solo toca a los animales: recorrer a todos los seres,
    /// que casi siempre son plantas, costaba unos 7 µs por tick con juego.json, antes de que los ayudantes pudieran empezar.
    /// </summary>
    void CollectSearchBatch()
    {
        int cells = grid.CellCount;
        if (searchBuckets == null)
        {
            searchBuckets = new bool[Species.Count * cells];
            for (int s = 0; s < Species.Count; s++)
                if (SearchesAhead(s)) Array.Fill(searchBuckets, true, s * cells, cells);
        }
        var buckets = grid.BucketOfEach; // de este tick: la lista no ha cambiado
        System.Diagnostics.Debug.Assert(buckets.Length == creatures.Count);
        int turn = (int)(Steps % Config.Movement.TickBucketCount);
        for (int i = 0; i < buckets.Length; i++)
        {
            int b = buckets[i];
            if (b >= 0 && searchBuckets[b] && creatures[i].TickBucket == turn) searchBatch.Add(creatures[i]);
        }
    }

    /// <summary>Un ayudante: toma el siguiente de searchBatch (en el orden en que este hilo los va a necesitar) hasta que no quedan.</summary>
    void SearchWorker(int helper)
    {
        var search = searchScratches[helper];
        int n = searchBatch.Count;
        for (int i = Interlocked.Increment(ref searchNext); i < n; i = Interlocked.Increment(ref searchNext))
            PrecomputeSearch(searchBatch[i], search);
    }

    /// <summary>Solo lee (corre en un ayudante): anota en el animal lo que encontró, para este tick.</summary>
    void PrecomputeSearch(Creature c, SearchScratch search)
    {
        double sight = VisionOf(c);
        c.PrePredator = FindNearest(search, c, predatorSpecies[c.Species], requireEdible: false, sight, bySight: true);
        if (plantMealSearch[c.Species] && MaySearchFood(c, c.PrePredator))
        {
            // Un poco menos de lo que vale la pena ahora: en este tick el hambre le sube, y eso lo baja un poquito (ver
            // PrecomputedMeal; si no alcanzara, igual da lo mismo).
            c.PreMealFloor = WalkCostPerPx(c) * 0.999;
            c.PreMeal = FindBestMeal(search, c, sight, c.PreMealFloor, out c.PreMealValue);
        }
        else if (plantMealSearch[c.Species])
        {
            c.PreMeal = null;
            c.PreMealFloor = double.NaN; // no la adelantó: si la busca, la busca el hilo de la simulación (PrecomputedMeal)
            Interlocked.Increment(ref skippedMealSearches);
        }
        Volatile.Write(ref c.SearchTick, Steps); // listo: lo de arriba ya se ve desde el hilo de la simulación
    }

    /// <summary>
    /// (Corre en un ayudante.) ¿Vale la pena adelantarle la comida? No, si es casi seguro que en este tick no la va a buscar:
    /// está digiriendo o esperando tras una caza fallida, o la sed, el sueño o el peligro (con el depredador que acaba de
    /// encontrar) le urgen claramente más que el hambre (por más de <see cref="MealPredictionMargin"/>). Sin esto, en la
    /// jornada se adelantaban entre un cuarto y casi la mitad de comidas que nadie usaba, y el hilo de la simulación esperaba
    /// más por las que sí usaba.
    /// </summary>
    /// <remarks>
    /// Es solo una apuesta y no cambia ningún resultado, solo quién busca: si se equivoca y la busca, la busca el hilo de la
    /// simulación. Por eso basta con lo aproximado: las necesidades del tick anterior (el hilo de la simulación todavía no
    /// llega a él), sin la pareja ni el jugador.
    /// </remarks>
    bool MaySearchFood(Creature c, Creature? predator)
    {
        if (IsDigesting(c) || IsHuntCooldown(c)) return false;
        var nc = Config.Needs;
        double[] needs = c.Needs;
        double restCap = nc.Caps[Need.Rest];
        double rest = scheduledRest is { } sr && !double.IsNaN(sr[c.Species]) ? sr[c.Species] : restCap + (1 - restCap) * daylight;
        double other = Math.Min(needs[Need.Water], rest);
        if (predator != null)
        {
            double tiles = Map.LoopDistance(c.X, c.Y, predator.X, predator.Y) / Map.TileSize;
            other = Math.Min(other, MathUtil.Clamp((tiles - nc.FleeNearTiles) / nc.FleeRangeTiles, 0, 1));
        }
        return needs[Need.Food] <= other + MealPredictionMargin;
    }

    /// <summary>DoActions de uno al que le están buscando los ayudantes: espera a que esté listo.</summary>
    void AwaitSearch(Creature c)
    {
        var spin = new SpinWait();
        while (Volatile.Read(ref c.SearchTick) != Steps)
        {
            if (HelperThreads.Shared!.Failed) FinishSearches(); // lanza el error del ayudante
            spin.SpinOnce(sleep1Threshold: -1);
        }
    }

    /// <summary>Al terminar la fase de decisiones: los ayudantes terminan antes de que alguien se mueva.</summary>
    void FinishSearches()
    {
        searchesRunning = false;
        HelperThreads.Shared!.Finish();
    }

    /// <summary>
    /// Lo que daría FindBestMeal ahora, con lo que buscó un ayudante al empezar el tick (<see cref="PrecomputeSearch"/>).
    /// Solo cambió cuánto vale la pena (WalkCostPerPx, con el hambre de este tick). Si encontró algo, es lo que más rinde de
    /// todo, y sirve si rinde al menos eso. Si no encontró nada desde un piso más bajo, tampoco hay nada ahora; si el piso
    /// quedó más alto, o si no la buscó (<see cref="MaySearchFood"/>: el piso es NaN), se busca ahora.
    /// </summary>
    Creature? PrecomputedMeal(Creature c)
    {
        double floor = WalkCostPerPx(c);
        if (c.PreMeal != null) return c.PreMealValue >= floor ? c.PreMeal : null;
        return c.PreMealFloor <= floor ? null : FindBestMeal(c, VisionOf(c)); // con NaN, la comparación da false
    }

    /// <summary>
    /// Comida que pierde por cada px que camina: needRates de comida × needs.rateScale por tick, dividido por la velocidad a
    /// la que llega caminando con el hambre que tiene (accel × speed × (1 − hungerSpeedPenalty × comida) × friction /
    /// (1 − friction) px por tick).
    /// </summary>
    internal double WalkCostPerPx(Creature c)
    {
        var m = Config.Movement;
        double drain = c.Def.Config.NeedRates![Need.Food] * Config.Needs.RateScale * stepFraction;
        double speed = m.Accel * c.Def.Config.Speed * (1 - m.HungerSpeedPenalty * Math.Min(c.Needs[Need.Food], 1)) *
                       m.Friction / (1 - m.Friction);
        return speed > 0 ? drain / speed : double.PositiveInfinity;
    }

    /// <summary>
    /// Lo más que le puede dar una comida a <paramref name="eater"/> (para cortar la búsqueda de FindBestMeal): un
    /// fruto, o una presa entera de etapa <paramref name="high"/> como mucho (la más grande que se puede comer entera).
    /// </summary>
    double MaxMealCalories(Creature eater, double high)
    {
        double max = 0, whole = WholeFactor(eater), fruit = FruitFactor(eater);
        double stage = Math.Clamp(high, 0, 1); // tamaño de la planta o comida de la presa: a lo más 1
        foreach (int s in foodSpecies[eater.Species])
        {
            var sp = Species[s];
            max = Math.Max(max, sp.Config.CaloriesRate * whole * stage);
            if (sp.Plant.Dispersal?.Fruit is { } f) max = Math.Max(max, f.Calories * fruit);
        }
        return max;
    }

    void GetTargetPosition(Creature c, double lookAhead, out double x, out double y)
    {
        if (c.TargetKind == TargetKind.Creature)
        {
            var t = c.TargetCreature!;
            x = t.X + lookAhead * t.Vx;
            y = t.Y + lookAhead * t.Vy;
        }
        else if (c.TargetKind == TargetKind.Player && playerPresent)
        {
            x = playerX; // donde está ahora
            y = playerY;
        }
        else
        {
            x = c.TargetPoint.X;
            y = c.TargetPoint.Y;
        }
    }

    void Pathfind(Creature c, int need)
    {
        var m = Config.Movement;
        if (need == Need.Safety && (InBurrow(c) || InCover(c) || c.FleeDigging))
        {
            c.Intent = Intent.None; // escondido (o cavando): se queda quieto mientras dure el peligro
            return;
        }
        if (c.TargetKind == TargetKind.None)
        {
            // Con hambre, sed o ganas de pareja pero sin objetivo a la vista: deambular.
            c.Intent = need <= Need.Mate ? Intent.Wander : Intent.None;
            return;
        }

        Intent it = Intent.None;
        if (need <= Need.Mate || need == Need.Care || c.TargetKind is TargetKind.Refuge or TargetKind.Cave or TargetKind.Sleep or TargetKind.Explore or TargetKind.Bush)
        {
            GetTargetPosition(c, m.LookAheadTicks, out double tx, out double ty);
            double sx = c.X + m.LookAheadTicks * c.Vx, sy = c.Y + m.LookAheadTicks * c.Vy;
            double dx = Map.Delta(tx - sx), dy = Map.Delta(ty - sy);
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double angle = MathUtil.WrapAngle(Math.Atan2(dy, dx) - c.Angle) / MathUtil.Tau;
            if (angle <= -TurnThreshold) it |= Intent.TurnNeg;
            else if (angle >= TurnThreshold) it |= Intent.TurnPos;

            double window = dist <= NearDistanceTiles * Map.TileSize ? AimWindowNear : AimWindowFar;
            if (Math.Abs(angle) < window)
            {
                it |= Intent.Forward;
                if (rng.NextDouble() < m.JumpChance && dist >= Map.TileSize) it |= Intent.Jump;
                if (rng.NextDouble() < StrafeChance)
                {
                    // Ojo: en el original este strafe empuja hacia el lado CONTRARIO al objetivo.
                    // Se conserva igual para que el comportamiento sea comparable.
                    if (angle >= StrafeMin && angle < StrafeMax) it |= Intent.StrafeNeg;
                    else if (angle <= -StrafeMin && angle > -StrafeMax) it |= Intent.StrafePos;
                }
            }
        }
        else if (need == Need.Safety)
        {
            GetTargetPosition(c, 0, out double tx, out double ty);
            double dx = Map.Delta(c.X - tx), dy = Map.Delta(c.Y - ty);
            double angle = MathUtil.WrapAngle(Math.Atan2(dy, dx) - c.Angle) / MathUtil.Tau;
            if (angle <= -FleeTurnThreshold) it |= Intent.TurnNeg;
            else if (angle >= FleeTurnThreshold) it |= Intent.TurnPos;
            if (Math.Abs(angle) < FleeAimWindow) it |= Intent.Forward;
            it |= Intent.Jump; // huyendo, siempre salta
        }
        c.Intent = it;
    }

    void ApplyIntent(Creature c)
    {
        var m = Config.Movement;
        var it = c.Intent;
        double speed = c.Def.Config.Speed;
        double hungerMult = 1 - m.HungerSpeedPenalty * Math.Min(c.Needs[Need.Food], 1);
        double a = m.Accel * speed * hungerMult;
        double cos = Math.Cos(c.Angle), sin = Math.Sin(c.Angle);

        if ((it & Intent.Back) != 0) { c.Vx -= cos * a; c.Vy -= sin * a; }
        if ((it & Intent.Forward) != 0) { c.Vx += cos * a; c.Vy += sin * a; }
        if ((it & Intent.StrafePos) != 0) { c.Vx -= sin * a; c.Vy += cos * a; }
        if ((it & Intent.StrafeNeg) != 0) { c.Vx += sin * a; c.Vy -= cos * a; }

        if ((it & Intent.Wander) != 0)
        {
            if (IsBucketTick(c)) c.WanderAction = biasedWander[c.Species] ? ChooseWander(c) : rng.Below(4); // 0 quieto, 1 avanzar, 2 y 3 girar
            double wa = m.WanderAccel * speed * hungerMult;
            switch (c.WanderAction)
            {
                case 1: c.Vx += cos * wa; c.Vy += sin * wa; break;
                case 2: c.Angle -= m.TurnSpeed; break;
                case 3: c.Angle += m.TurnSpeed; break;
                case 4:
                    double mdx = Map.Delta(c.FoodMemory.X - c.X), mdy = Map.Delta(c.FoodMemory.Y - c.Y);
                    if (mdx * mdx + mdy * mdy <= Sq(c.Def.Config.FoodMemory!.ForgetTiles * Map.TileSize))
                    {
                        c.FoodMemoryTick = -1; // llegó y no ve nada: lo olvida y se queda quieto hasta su próximo turno
                        c.WanderAction = 0;
                        break;
                    }
                    SteerWander(c, Math.Atan2(mdy, mdx), wa, cos, sin);
                    break;
                case 5:
                    var heading = c.Genes[c.Def.WanderGeneIndex];
                    SteerWander(c, Math.Atan2(heading.Y, heading.X), wa, cos, sin);
                    break;
            }
        }

        if ((it & Intent.Jump) != 0 && OnGround(c) && c.Vz <= MaxVzToJump) c.Vz = m.JumpVelocity;
        if ((it & Intent.TurnNeg) != 0) c.Angle -= m.TurnSpeed;
        if ((it & Intent.TurnPos) != 0) c.Angle += m.TurnSpeed;
        c.Angle = MathUtil.WrapAngle(c.Angle);
    }

    static double Sq(double x) => x * x;

    /// <summary>
    /// En su turno de deambular, con foodMemory o wanderGene: con hambre y recordando dónde vio comida, va hacia allá con
    /// probabilidad foodMemory.bias (4); si no, sigue su rumbo con probabilidad igual al largo de su gen (5); si no, al azar.
    /// </summary>
    int ChooseWander(Creature c)
    {
        if (c.Def.Config.FoodMemory is { } mem && c.TopNeed == Need.Food && c.FoodMemoryTick >= 0)
        {
            if (Tick - c.FoodMemoryTick > mem.Days * Config.World.TicksPerDay) c.FoodMemoryTick = -1; // se le olvidó
            else if (rng.NextDouble() < mem.Bias) return 4;
        }
        if (c.Def.WanderGeneIndex >= 0 && rng.NextDouble() < c.Genes[c.Def.WanderGeneIndex].Length) return 5;
        return rng.Below(4);
    }

    /// <summary>Deambula hacia <paramref name="heading"/>: gira hacia allá y avanza si ya mira más o menos hacia allá.</summary>
    void SteerWander(Creature c, double heading, double wa, double cos, double sin)
    {
        double turn = Config.Movement.TurnSpeed;
        double diff = MathUtil.WrapAngle(heading - c.Angle);
        if (diff <= -turn) c.Angle -= turn;
        else if (diff >= turn) c.Angle += turn;
        if (Math.Abs(diff) < WanderAimWindow)
        {
            c.Vx += cos * wa;
            c.Vy += sin * wa;
        }
    }

    // ------------------------------------------------------------------ hilos ayudantes: física en paralelo

    /// <summary>En cuántos ticks adelantaron la física los ayudantes (para los tests).</summary>
    internal long ParallelPhysicsTicks { get; private set; }

    /// <summary>Cómo queda un ser después de moverse en este tick y, con UseHelperThreads, lo demás que adelanta un ayudante.</summary>
    struct Motion
    {
        public long Tick;            // en qué paso lo adelantó un ayudante (si no es este, DoPhysics lo calcula)
        public double X, Y, Z, Vx, Vy, Vz;
        public int TileX, TileY;     // semilla: la casilla donde queda
        public bool Lands;           // toca el suelo (una semilla aterriza o rebota)
        public bool GutDue, BurrDue; // animal: algo del estómago o de un abrojo sale en este tick
        public int GutCount;         // animal: paquetes en el estómago cuando se adelantó
        public int CellCount;        // animal: cuántas celdas toca (TryPickBurr); -1 si no cupieron en Cells
        public TouchedCells Cells;
    }

    [InlineArray(4)]
    struct TouchedCells
    {
        int first;
    }

    /// <summary>Seres por trozo: los ayudantes toman trozos en orden, y este hilo espera cada uno al llegar a él.</summary>
    const int PhysicsChunk = 64;
    Creature[] physicsBatch = []; // los seres al empezar la física: la lista crece en el tick, y los ayudantes leen esto
    Motion[] motions = [];
    int[] chunkState = [];        // por trozo: 0 libre, 1 tomado, 2 listo
    int physicsCount, physicsChunks, physicsNext;
    bool physicsRunning;          // los ayudantes están adelantando la física de este tick
    Action<int>? physicsWorker;
    Motion serialMotion;          // la de los que no adelantó nadie (su Tick nunca es el de ahora)

    /// <summary>
    /// Al empezar la fase de física, si los ayudantes buscaron en este tick: les pasa los seres que hay. Este hilo va
    /// detrás, de a un trozo (ver AwaitChunk); si los ayudantes van atrasados, adelanta él mismo el que le toca. False si
    /// otra simulación los está usando.
    /// </summary>
    bool StartPhysics()
    {
        var helpers = HelperThreads.Shared!;
        if (!helpers.TryAcquire()) return false;
        int count = creatures.Count;
        if (physicsBatch.Length < count)
        {
            physicsBatch = new Creature[count * 2];
            motions = new Motion[count * 2];
            chunkState = new int[(count * 2 + PhysicsChunk - 1) / PhysicsChunk];
        }
        creatures.CopyTo(physicsBatch);
        physicsCount = count;
        physicsChunks = (count + PhysicsChunk - 1) / PhysicsChunk;
        Array.Clear(chunkState, 0, physicsChunks);
        physicsNext = -1;
        physicsRunning = true;
        ParallelPhysicsTicks++;
        helpers.Start(physicsWorker ??= PhysicsWorker);
        return true;
    }

    /// <summary>Un ayudante: toma el siguiente trozo libre (en el orden en que este hilo los va a necesitar) hasta que no quedan.</summary>
    void PhysicsWorker(int helper)
    {
        int chunks = physicsChunks;
        for (int k = Interlocked.Increment(ref physicsNext); k < chunks; k = Interlocked.Increment(ref physicsNext))
        {
            if (Interlocked.CompareExchange(ref chunkState[k], 1, 0) != 0) continue; // lo tomó este hilo
            PrecomputeChunk(k);
            Volatile.Write(ref chunkState[k], 2); // listo: lo de arriba ya se ve desde el hilo de la simulación
        }
    }

    /// <summary>
    /// Este hilo llega al trozo <paramref name="k"/>: si ningún ayudante lo tomó todavía, lo adelanta él mismo; si no,
    /// espera a que esté listo.
    /// </summary>
    void AwaitChunk(int k)
    {
        if (Interlocked.CompareExchange(ref chunkState[k], 1, 0) == 0)
        {
            PrecomputeChunk(k);
            return;
        }
        var spin = new SpinWait();
        while (Volatile.Read(ref chunkState[k]) != 2)
        {
            if (HelperThreads.Shared!.Failed) FinishPhysics(); // lanza el error del ayudante
            spin.SpinOnce(sleep1Threshold: -1);
        }
    }

    /// <summary>
    /// Adelanta lo de cada animal y semilla en el aire del trozo <paramref name="k"/>. Solo lee, y solo del mismo ser, del
    /// suelo y de las cercas: corre en un ayudante mientras este hilo hace la física de los anteriores.
    /// </summary>
    void PrecomputeChunk(int k)
    {
        int end = Math.Min(physicsCount, (k + 1) * PhysicsChunk);
        for (int i = k * PhysicsChunk; i < end; i++)
        {
            var c = physicsBatch[i];
            // Las plantas plantadas y las semillas en el suelo crecen con números al azar: las hace este hilo, en orden. A
            // los muertos no los mira nadie.
            if (c.Dead || c.IsPlant && (c.Landed || OnGround(c))) continue;
            ref var mv = ref motions[i];
            ComputeMotion(c, ref mv);
            if (!c.IsPlant)
            {
                mv.GutCount = c.Gut?.Count ?? 0;
                mv.GutDue = SomeDue(c.Gut);
                mv.BurrDue = SomeDue(c.CarriedBurrs);
                mv.CellCount = burrSpecies.Length == 0
                    ? 0
                    : grid.CollectOverlapping(mv.X, mv.Y, Config.Movement.CollisionDistancePx, mv.Cells);
            }
            mv.Tick = Steps;
        }
    }

    /// <summary>¿Le toca salir en este tick a alguno de estos paquetes de semillas (estómago o abrojos)?</summary>
    bool SomeDue(List<SeedPacket>? packets)
    {
        if (packets == null) return false;
        foreach (var p in packets)
            if (p.NextTick <= Tick) return true;
        return false;
    }

    /// <summary>Al terminar la fase de física: los ayudantes terminan (ya no les queda nada) y se liberan.</summary>
    void FinishPhysics()
    {
        physicsRunning = false;
        try
        {
            HelperThreads.Shared!.Finish();
        }
        finally
        {
            Array.Clear(physicsBatch, 0, physicsCount); // no retener a los que se mueren en el tick
        }
    }

    // ------------------------------------------------------------------ física y acciones

    bool OnGround(Creature c) => c.Z <= Map.GroundLevel(c.X, c.Y);

    /// <summary>
    /// La física de un animal o de una semilla en el aire en este tick: se mueve, y si es animal come, bebe, cría, suelta
    /// semillas y recoge abrojos (una semilla en el suelo, además, crece). <paramref name="mv"/> es cómo se mueve: si es de
    /// este tick lo adelantó un ayudante (ver <see cref="UseHelperThreads"/>); si no, se calcula aquí, en él. Las plantas
    /// plantadas van a <see cref="PlantedPhysics"/>.
    /// </summary>
    void DoPhysics(Creature c, ref Motion mv)
    {
        bool ahead = mv.Tick == Steps; // lo adelantó un ayudante: un animal, o una semilla que iba en el aire
        if (!ahead)
        {
            if (c.IsPlant && clockStep) GrowPlant(c, 1); // una semilla crece si está en el suelo (con el reloj)
            ComputeMotion(c, ref mv);
        }
        c.X = mv.X;
        c.Y = mv.Y;
        c.Z = mv.Z;
        c.Vx = mv.Vx;
        c.Vy = mv.Vy;
        c.Vz = mv.Vz;
        if (c.IsPlant)
        {
            UpdatePlantTile(c, mv.TileX, mv.TileY);
            if (mv.Lands && !c.Landed) LandSeed(c);
            return;
        }

        if (trampledPlants.Length > 0) Trample(c);
        TryEat(c);
        TryDrink(c);
        TryMate(c);
        // Lo que adelantó un ayudante sirve aunque haya comido recién: si se tragó semillas, el estómago tiene más paquetes.
        if (c.Gut != null && (!ahead || mv.GutDue || c.Gut.Count != mv.GutCount)) ReleaseGut(c);
        if (activeBurrs > 0)
        {
            if (ahead && mv.CellCount >= 0) TryPickBurr(c, ((ReadOnlySpan<int>)mv.Cells)[..mv.CellCount]);
            else
            {
                grid.CollectOverlapping(c.X, c.Y, Config.Movement.CollisionDistancePx, touchCells);
                TryPickBurr(c, CollectionsMarshal.AsSpan(touchCells));
            }
        }
        // Un abrojo que recogió recién suelta su primera semilla en un tick que viene (DropTicks es al menos 1).
        if (ahead ? mv.BurrDue : c.CarriedBurrs is { Count: > 0 }) DropBurrSeeds(c);
    }

    /// <summary>
    /// Una planta ya plantada crece y puede morir (como brote o de vieja). No se mueve: su física no cambiaría nada.
    /// En cada tick (lo normal) hace lo mismo que GrowPlant, SeedlingRisk y OldAgeRisk con 1 tick, con las mismas cuentas y
    /// los mismos números al azar, sin volver a revisar lo que ya se sabe de una planta plantada: es lo que más se repite en
    /// un tick (con juego.json, ~2.300 plantas por tick).
    /// </summary>
    void PlantedPhysics(Creature c)
    {
        int every = Config.World.PlantUpdateEvery;
        if (every > 1)
        {
            // Modo rápido: una vez cada `every` ticks, en su turno, con `every` ticks de crecimiento. En los demás ticks
            // Step casi nunca la llama: la grilla le dice cuáles saltarse (SpatialGrid.PlantTurns).
            if ((Tick + c.Id) % every != 0) return;
            GrowPlant(c, every);
            SeedlingRisk(c, every);
            OldAgeRisk(c, every);
            return;
        }
        var p = c.Def.Plant;
        double height = c.HeightFactorCache;
        if (double.IsNaN(height)) height = HeightFactor(c);
        double growth = p.BaseGrowth + height * p.CrowdingFactor * daylight;
        c.PlantSize += growth * rng.Range(p.GrowthNoiseMin, p.GrowthNoiseMax) * p.GrowthRate;
        if (c.PlantSize >= p.SeedAtSize) DropSeed(c, p);
        if (p.Seedling is { } s && c.PlantSize < s.UntilSize)
        {
            double risk = SeedlingRiskPerDay(c, s);
            if (risk > 0 && rng.NextDouble() < risk / Config.World.TicksPerDay) Kill(c, DeathCause.Seedling);
        }
        if (p.OldAge is { } old && !c.Dead && Tick - c.BirthTick >= old.FromDays * Config.World.TicksPerDay
            && rng.NextDouble() < old.RiskPerDay / Config.World.TicksPerDay)
            Kill(c, DeathCause.OldAge);
    }

    /// <summary>
    /// Cómo queda <paramref name="c"/> (un animal o una semilla en vuelo) después de moverse en este tick, sin tocarlo: solo
    /// depende de su posición y velocidad, del suelo y de las cercas, así que un ayudante lo puede calcular antes de su turno.
    /// </summary>
    void ComputeMotion(Creature c, ref Motion mv)
    {
        var m = Config.Movement;
        bool startedOnGround = OnGround(c);
        double x = Map.Wrap(c.X + c.Vx), y = Map.Wrap(c.Y + c.Vy), vx = c.Vx, vy = c.Vy;
        if (HasWalls && !c.IsPlant) KeepWalls(c.X, c.Y, ref x, ref y, ref vx, ref vy);
        double z = c.Z + c.Vz, vz = c.Vz;
        if (c.IsPlant)
        {
            (mv.TileX, mv.TileY) = Map.TileOf(x, y); // las semillas en vuelo no tienen roce
        }
        else
        {
            vx *= m.Friction;
            vy *= m.Friction;
        }

        double ground = Map.GroundLevel(x, y);
        if (vz <= 0 && startedOnGround) z = ground; // pegado al suelo al bajar una pendiente
        mv.Lands = z <= ground;
        if (mv.Lands)
        {
            z = ground;
            vz = 0;
        }
        else
        {
            vz -= m.Gravity;
        }
        (mv.X, mv.Y, mv.Z, mv.Vx, mv.Vy, mv.Vz) = (x, y, z, vx, vy, vz);
    }

    /// <summary>Una semilla toca el suelo: rebota, o se planta (y puede ahogarse o no caber).</summary>
    void LandSeed(Creature c)
    {
        if (rng.NextDouble() < c.Def.Plant.SeedBounceChance)
        {
            Burst(c, Math.Atan2(c.Vy, c.Vx)); // rebota y sigue en la misma dirección
            return;
        }
        c.Vx = 0;
        c.Vy = 0;
        c.Landed = true;
        if (c.Def.Plant.DrownInWater && UnderWater(c.X, c.Y))
            Kill(c, DeathCause.Drowned);
        else if (plantsPerTile[c.TileX, c.TileY] > PlantCapacity(c.TileX, c.TileY) && !ReplaceSprout(c))
            Kill(c, DeathCause.Crowded);
    }

    /// <summary>Crece lo de <paramref name="ticks"/> ticks (más de 1 solo con world.plantUpdateEvery).</summary>
    void GrowPlant(Creature c, int ticks)
    {
        if (!c.Landed && !OnGround(c)) return;
        var p = c.Def.Plant;
        double growth = p.BaseGrowth + HeightFactor(c) * p.CrowdingFactor * daylight;
        double step = growth * rng.Range(p.GrowthNoiseMin, p.GrowthNoiseMax) * p.GrowthRate;
        c.PlantSize += ticks == 1 ? step : step * ticks;
        if (c.PlantSize >= p.SeedAtSize) DropSeed(c, p);
    }

    /// <summary>La planta llegó a plant.seedAtSize: suelta una semilla (o se cruza) y se achica.</summary>
    void DropSeed(Creature c, PlantConfig p)
    {
        c.PlantSize -= p.SizeLossOnSeed;
        c.LastSeedTick = Tick;
        if (c.FirstSeedTick == long.MinValue) c.FirstSeedTick = Tick; // desde ahora es adulta
        c.Children++;
        if (!TryCross(c)) Reproduce(c);
    }

    /// <summary>Qué tan bien crece una planta a su altura: 1 = altura ideal, plant.minHeightFactor = lo peor.</summary>
    public double HeightFactor(Creature c)
    {
        // Una planta plantada no se mueve más: se calcula una vez (con una potencia, en cada tick costaba).
        if (c.Landed && !double.IsNaN(c.HeightFactorCache)) return c.HeightFactorCache;
        // Una planta plantada está exactamente a nivel del suelo (Z = suelo), así que Z sirve de altura.
        var p = c.Def.Plant;
        double height = c.Z / Map.TileSize / Config.World.ElevationFactor;
        double offBy = Math.Abs(height - p.IdealHeight);
        double factor = p.MinHeightFactor + (1 - p.MinHeightFactor) *
            Math.Pow(MathUtil.Clamp(1 - offBy / p.HeightTolerance, 0, 1), p.HeightExponent);
        if (c.Landed) c.HeightFactorCache = factor;
        return factor;
    }

    /// <summary>Riesgo de morir como brote, por día. 0 si no es brote.</summary>
    public double SeedlingRiskPerDay(Creature c) => IsSeedling(c) ? SeedlingRiskPerDay(c, c.Def.Plant.Seedling!) : 0;

    /// <summary>Riesgo de morir por día de un brote (ya se sabe que lo es).</summary>
    double SeedlingRiskPerDay(Creature c, SeedlingConfig s)
    {
        int others = plantsPerTile[c.TileX, c.TileY] + crossPerTile[c.TileX, c.TileY] - 1; // también la del lugar de cruza
        return s.RiskPerDay + s.ShadeRiskPerDay * others + s.TerrainRiskPerDay * (1 - HeightFactor(c));
    }

    /// <summary>Riesgo de morir como brote durante <paramref name="ticks"/> ticks (más de 1 solo con world.plantUpdateEvery).</summary>
    void SeedlingRisk(Creature c, int ticks)
    {
        if (c.Def.Plant.Seedling == null) return; // apagado: sin costo y sin gastar números al azar
        double risk = SeedlingRiskPerDay(c);
        if (risk <= 0) return;
        double perTick = risk / Config.World.TicksPerDay;
        double chance = ticks == 1 ? perTick : 1 - Math.Pow(1 - Math.Min(1, perTick), ticks);
        if (rng.NextDouble() < chance) Kill(c, DeathCause.Seedling);
    }

    /// <summary>Vejez (plant.oldAge) durante <paramref name="ticks"/> ticks: desde fromDays de edad, muere con riskPerDay por día.</summary>
    void OldAgeRisk(Creature c, int ticks)
    {
        if (c.Def.Plant.OldAge is not { } old || c.Dead) return; // apagada: sin costo y sin gastar números al azar
        if (Tick - c.BirthTick < old.FromDays * Config.World.TicksPerDay) return;
        double perTick = old.RiskPerDay / Config.World.TicksPerDay;
        double chance = ticks == 1 ? perTick : 1 - Math.Pow(1 - Math.Min(1, perTick), ticks);
        if (rng.NextDouble() < chance) Kill(c, DeathCause.OldAge);
    }

    /// <summary>
    /// plant.replaceSprouts: <paramref name="seed"/> cayó en una casilla llena. Si con un lugar le basta, se lo quita a un
    /// brote de su especie en la casilla (que muere desplazado) y devuelve true; si no hay a quién, false.
    /// </summary>
    bool ReplaceSprout(Creature seed)
    {
        if (seed.Def.Plant.ReplaceSprouts is not { } rs) return false;
        int tx = seed.TileX, ty = seed.TileY;
        if (plantsPerTile[tx, ty] - 1 > PlantCapacity(tx, ty)) return false; // ni sacando uno cabe
        if (rs.Seasons != null && !rs.Seasons.Contains(Season?.Name ?? "")) return false;
        int g = seed.Def.ReplaceSproutsGeneIndex;
        double strength = g >= 0 ? seed.Genes[g].Length : 0;
        Creature? victim = null;
        double victimKey = double.MaxValue;
        double half = Map.TileSize / 2;
        // Las plantas caídas no se mueven: la grilla del comienzo del tick las tiene donde están.
        grid.CollectOverlapping((tx + 0.5) * Map.TileSize, (ty + 0.5) * Map.TileSize, half * 0.999, plantCells);
        foreach (int cell in plantCells)
        {
            foreach (var o in grid.Cell(seed.Species, cell))
            {
                if (o == seed || o.Dead || !o.Landed || o.InCrossSlot || o.TileX != tx || o.TileY != ty || o.PlantSize >= rs.UntilSize) continue;
                double key = g >= 0 ? o.Genes[g].Length : o.PlantSize; // el más pálido o el más chico
                if (g >= 0 && key > strength - rs.MinAdvantage) continue; // con strongerGene, solo uno más débil que la semilla
                if (key < victimKey)
                {
                    victim = o;
                    victimKey = key;
                }
            }
        }
        if (victim == null) return false;
        Kill(victim, DeathCause.Displaced, seed);
        return true;
    }

    /// <summary>plant.trample: si <paramref name="c"/> camina, puede pisar las plantas chicas que tiene debajo.</summary>
    void Trample(Creature c)
    {
        if (c.Captured || !OnGround(c)) return;
        double speed = Math.Sqrt(c.Vx * c.Vx + c.Vy * c.Vy);
        foreach (var sp in trampledPlants)
        {
            var t = sp.Plant.Trample!;
            if (speed < t.MinSpeedPx) continue;
            double chance = Math.Min(1, t.ChancePerPass * speed / (2 * t.RadiusPx));
            grid.CollectOverlapping(c.X, c.Y, t.RadiusPx, plantCells);
            foreach (int cell in plantCells)
            {
                foreach (var p in grid.Cell(sp.Index, cell))
                {
                    if (p.Dead || !p.Landed || p.PlantSize >= t.MaxSize) continue;
                    if (Map.LoopDistance(c.X, c.Y, p.X, p.Y) >= t.RadiusPx) continue;
                    if (HasPens && !SameSide(c, p)) continue; // la cerca está entre los dos
                    if (rng.NextDouble() < chance) Kill(p, DeathCause.Trampled, c);
                }
            }
        }
    }

    /// <summary>Una semilla en vuelo pasó a la casilla (tx, ty): ahí se cuenta.</summary>
    void UpdatePlantTile(Creature c, int tx, int ty)
    {
        if (tx == c.TileX && ty == c.TileY) return;
        plantsPerTile[c.TileX, c.TileY]--;
        plantsPerTile[tx, ty]++;
        c.TileX = tx;
        c.TileY = ty;
    }

    double Distance3(Creature a, Creature b)
    {
        double dx = Map.Delta(a.X - b.X), dy = Map.Delta(a.Y - b.Y), dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    void TryEat(Creature c)
    {
        if (c.TargetKind == TargetKind.Feeder)
        {
            if (c.TopNeed == Need.Food) EatFeed(c);
            return;
        }
        if (c.TopNeed != Need.Food || c.TargetKind != TargetKind.Creature) return;
        var prey = c.TargetCreature!;
        if (prey.Dead || prey.Captured || prey.Hibernating) return; // se murió, se lo llevó el jugador o está en su cueva
        // Primero la distancia: casi siempre está lejos, y ver qué le conviene comer (BestMeal) es más caro.
        if (Distance3(c, prey) >= Config.Movement.CollisionDistancePx) return;
        if (HasPens && !SameSide(c, prey)) return; // la cerca está entre los dos
        var meal = BestMeal(c, prey, out double calories);
        if (meal == MealKind.None) return;
        if (meal == MealKind.Whole && c.Def.Config.Territory is { Interference: > 0 } territory && HuntFails(c, territory)) return;
        if (meal == MealKind.Whole && !prey.IsPlant && DilatedHuntFails(c)) return;

        if (meal == MealKind.Whole)
        {
            if (prey.Fruits > 0) FruitsOfEatenPlant(c, prey);
            Kill(prey, DeathCause.Eaten, c);
        }
        else EatFruit(c, prey);
        c.Needs[Need.Food] = Math.Min(1, c.Needs[Need.Food] + calories);
        c.LastMealTick = Tick;
        if (c.Def.EpigeneticGeneIndex >= 0) c.LastMealGene = prey.Genes[c.Def.EpigeneticGeneIndex];
        c.Meals++;
        double digest = c.Def.Config.DigestDays;
        if (digest > 0) c.DigestUntil = Tick + (long)Math.Round(digest * calories * Config.World.TicksPerDay);
        Raise(meal == MealKind.Whole ? SimEventType.Ate : SimEventType.AteFruit, c, prey);
    }

    /// <summary>
    /// Territorialidad: con rivales de su especie cerca, la caza puede fallar. Si falla, la presa escapa
    /// y el cazador no vuelve a buscar comida por failCooldownDays.
    /// </summary>
    bool HuntFails(Creature hunter, TerritoryConfig t)
    {
        int excess = CountNearby(hunter, t.RadiusTiles * Map.TileSize) - t.Tolerance;
        if (excess <= 0 || rng.NextDouble() < 1 / (1 + t.Interference * excess)) return false;
        Stats.HuntsFailed[hunter.Species]++;
        hunter.HuntCooldownUntil = Tick + (long)Math.Round(t.FailCooldownDays * Config.World.TicksPerDay);
        SetTarget(hunter, null);
        return true;
    }

    /// <summary>
    /// Día dilatado (<see cref="DilatedHuntChance"/>): en sus pasos solo esa fracción de las cazas resulta. Si falla, la presa
    /// escapa y el cazador no busca comida por <see cref="DilatedHuntFailDays"/>.
    /// </summary>
    bool DilatedHuntFails(Creature hunter)
    {
        if (timeDilation == 1 || dilatedHuntChance >= 1 || rng.NextDouble() < dilatedHuntChance) return false;
        Stats.HuntsFailed[hunter.Species]++;
        hunter.HuntCooldownUntil = Tick + (long)Math.Round(dilatedHuntFailDays * Config.World.TicksPerDay);
        SetTarget(hunter, null);
        return true;
    }

    /// <summary>Otros vivos de su especie a menos de <paramref name="radius"/> px (posiciones del inicio del tick).</summary>
    int CountNearby(Creature c, double radius) => CountAround(c, c.X, c.Y, radius);

    /// <summary>Cuántos de la especie de <paramref name="self"/> (sin contarlo) hay a menos de radius de (x, y).</summary>
    int CountAround(Creature self, double x, double y, double radius)
    {
        int count = 0, rings = grid.RingsFor(radius);
        if (rings < 0)
        {
            for (int cell = 0; cell < grid.CellCount; cell++) count += CountIn(grid.Cell(self.Species, cell), self, x, y, radius);
            return count;
        }
        for (int r = 0; r <= rings; r++)
        {
            grid.CollectRing(x, y, r, touchCells);
            foreach (int cell in touchCells) count += CountIn(grid.Cell(self.Species, cell), self, x, y, radius);
        }
        return count;
    }

    int CountIn(ReadOnlySpan<Creature> cell, Creature self, double x, double y, double radius)
    {
        int n = 0;
        foreach (var o in cell)
            if (o != self && !o.Dead && SameSide(self, o) && Map.LoopDistance(x, y, o.X, o.Y) < radius) n++;
        return n;
    }

    void TryDrink(Creature c)
    {
        if (c.TopNeed != Need.Water) return;
        bool trough = HasPens && InPen(c) && AtTrough(c); // en un corral, del bebedero (o del agua, si queda adentro)
        if (!trough && c.Z >= Map.WaterLevel(c.X, c.Y, Tick)) return;
        c.Needs[Need.Water] = Math.Min(1, c.Needs[Need.Water] + Config.Needs.WaterGain);
        c.Drinks++;
        Raise(SimEventType.Drank, c);
    }

    /// <summary>¿Tiene la comida que pide su especie para criar (breedMinFood)?</summary>
    public static bool FedEnoughToBreed(Creature c) => c.Needs[Need.Food] >= c.Def.Config.BreedMinFood;

    void TryMate(Creature c)
    {
        if (c.TopNeed != Need.Mate || c.TargetKind != TargetKind.Creature) return;
        var partner = c.TargetCreature!;
        if (partner.Dead || partner.Captured || partner.Hibernating || partner == c || partner.Species != c.Species) return;
        if (c.TooCrowdedToBreed || partner.TooCrowdedToBreed) return; // territorio: con demasiados rivales cerca no se cría
        if (!FedEnoughToBreed(c) || !FedEnoughToBreed(partner)) return; // breedMinFood: con hambre no se cría
        if (Tick < c.BreedReadyTick || Tick < partner.BreedReadyTick) return; // breedCooldownDays: crió hace poco
        if (Distance3(c, partner) >= Config.Movement.CollisionDistancePx) return;
        if (HasPens)
        {
            if (!SameSide(c, partner)) return; // la cerca está entre los dos
            // En un corral, solo con la pareja que eligió el jugador y los dos bien comidos.
            if (EnclosureId(c) is int pen and > 0)
            {
                if (partner != c.Partner || Math.Min(c.Needs[Need.Food], partner.Needs[Need.Food]) < PenCfg.BreedMinFood) return;
                if (PenPopulation(pen) >= enclosures[pen - 1].Capacity) return; // el corral está lleno
            }
        }

        // Día dilatado (DilatedBreedChance): solo esa fracción de los apareamientos da cría; en los demás, al que lo intentó se
        // le pasan las ganas como si hubiera criado.
        if (timeDilation > 1 && dilatedBreedChance < 1 && !(HasPens && InPen(c)) && rng.NextDouble() >= dilatedBreedChance)
        {
            c.Needs[Need.Mate] = Math.Min(1, c.Needs[Need.Mate] + Config.Needs.MateCooldown);
            return;
        }

        // Tener una cría cansa: cada padre pierde 1/3 de su comida, y la cría recibe 1/3 de la suma.
        double childFood = (c.Needs[Need.Food] + partner.Needs[Need.Food]) / 3.0;
        c.Needs[Need.Food] -= c.Needs[Need.Food] / 3.0;
        partner.Needs[Need.Food] -= partner.Needs[Need.Food] / 3.0;
        c.Needs[Need.Care] = 0;
        partner.Needs[Need.Care] = 0;
        double childWater = (c.Needs[Need.Water] + partner.Needs[Need.Water]) / 2.0;

        var baby = SpawnBaby(c, partner, c.Def, childFood, childWater);
        c.Needs[Need.Mate] = Math.Min(1, c.Needs[Need.Mate] + Config.Needs.MateCooldown);
        if (c.Def.Config.BreedCooldownDays > 0)
            c.BreedReadyTick = partner.BreedReadyTick = Tick + (long)Math.Round(c.Def.Config.BreedCooldownDays * Config.World.TicksPerDay);
        c.Children++;
        partner.Children++;
        c.RecentChild = baby;
        partner.RecentChild = baby;
        Raise(SimEventType.Mated, c, partner);
    }
}
