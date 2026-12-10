using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Hibernación en cuevas (species.hibernation).</summary>
public class HibernationTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    /// <summary>
    /// original.json con estaciones de 1 día (verano, invierno, primavera) y los 6 carnívoros hibernando en invierno, hasta
    /// el día <paramref name="wakeDay"/> de primavera, en <paramref name="caves"/> cuevas de <paramref name="capacity"/>.
    /// </summary>
    static Simulation Sleepy(int caves = 2, int capacity = 3, int wakeDay = 1, ulong seed = 1, double? minFood = null,
        string? cold = null) => new(OriginalWith($$"""
        { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
          "species": [ { "name": "carnivoro", "hibernation": { "season": "invierno", "wakeSeason": "primavera",
                         "wakeDay": {{wakeDay}}, "caves": {{caves}}, "capacity": {{capacity}}
                         {{(minFood is { } m ? $", \"minFood\": {m.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "")}}
                         {{(cold != null ? $", \"cold\": {cold}" : "")}} } } ] }
        """), seed);

    static void RunUntilDay(Simulation sim, double day)
    {
        long end = (long)Math.Round(day * sim.Config.World.TicksPerDay);
        while (sim.Tick < end) sim.Step();
    }

    static int Carnivore(Simulation sim) => sim.FindSpecies("carnivoro")!.Index;

    [Fact]
    public void Window_FromTheSeasonUntilTheWakeDay()
    {
        var sim = Sleepy(wakeDay: 1);
        int c = Carnivore(sim);
        Assert.Equal(2, sim.Caves.Count);
        Assert.All(sim.Caves, cv => Assert.Equal(c, cv.Species));
        RunUntilDay(sim, 0.99);
        Assert.False(sim.HibernationTime(c)); // verano
        RunUntilDay(sim, 1.01);
        Assert.True(sim.HibernationTime(c));  // invierno
        RunUntilDay(sim, 2.01);
        Assert.False(sim.HibernationTime(c)); // día 1 de primavera: salen
        Assert.False(sim.HibernationTime(sim.FindSpecies("herbivoro")!.Index)); // no hiberna

        // Con wakeSeason verano (día 1), siguen durmiendo toda la primavera.
        var late = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "species": [ { "name": "carnivoro", "hibernation": { "wakeSeason": "verano", "wakeDay": 1, "caves": 1 } } ] }
            """), 1);
        RunUntilDay(late, 1.5);
        Assert.True(late.HibernationTime(c));  // invierno
        RunUntilDay(late, 2.5);
        Assert.True(late.HibernationTime(c));  // primavera
        RunUntilDay(late, 3.01);
        Assert.False(late.HibernationTime(c)); // verano
    }

    [Fact]
    public void StartDay_AndWakingInTheSameSeason()
    {
        // Estaciones de 4 días: el invierno va del día 4 al 8. Hibernan desde su día 2 (día 5) hasta su día 4 (día 7).
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 4, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "species": [ { "name": "carnivoro", "hibernation": { "startDay": 2, "wakeSeason": "invierno", "wakeDay": 4, "caves": 2, "capacity": 3 } } ] }
            """), 1);
        int c = Carnivore(sim);
        RunUntilDay(sim, 4.5);
        Assert.False(sim.HibernationTime(c)); // invierno, día 1
        RunUntilDay(sim, 5.01);
        Assert.True(sim.HibernationTime(c));  // día 2
        RunUntilDay(sim, 6.9);
        Assert.True(sim.HibernationTime(c));
        Assert.True(sim.Hibernating(c) > 0);
        RunUntilDay(sim, 7.01);
        Assert.False(sim.HibernationTime(c)); // día 4: salen, todavía en invierno
        Assert.Equal(0, sim.Hibernating(c));
        RunUntilDay(sim, 12 + 5.01);
        Assert.True(sim.HibernationTime(c));  // el invierno del año siguiente
    }

    [Fact]
    public void BeforeTheFirstWinter_NobodyHibernates()
    {
        // Parte en verano, y salen el día 2 del verano: los primeros días no son "el final" de un invierno que no hubo.
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 2, "list": [ { "name": "verano" }, { "name": "invierno" } ] },
              "species": [ { "name": "carnivoro", "hibernation": { "wakeSeason": "verano", "wakeDay": 2, "caves": 1 } } ] }
            """), 1);
        int c = Carnivore(sim);
        RunUntilDay(sim, 0.5);
        Assert.False(sim.HibernationTime(c));
        RunUntilDay(sim, 2.5);
        Assert.True(sim.HibernationTime(c));  // invierno
        RunUntilDay(sim, 4.5);
        Assert.True(sim.HibernationTime(c));  // día 1 del verano siguiente: todavía duermen
        RunUntilDay(sim, 5.01);
        Assert.False(sim.HibernationTime(c)); // día 2: salen
    }

    [Fact]
    public void InWinter_TheyGoToTheirCaves_AndStillCount()
    {
        var sim = Sleepy(caves: 2, capacity: 3);
        int c = Carnivore(sim);
        RunUntilDay(sim, 1.9); // casi al final del invierno
        int population = sim.Population(c);
        int sleeping = sim.Hibernating(c);
        Assert.True(population > 0);
        Assert.Equal(population, sleeping); // los 6 caben (2 × 3) y todos llegaron
        Assert.DoesNotContain(sim.Creatures, x => x.Species == c); // fuera del mundo
        Assert.All(sim.Caves, cv => Assert.InRange(cv.Sleepers.Count, 0, cv.Capacity));
        Assert.All(sim.Caves.SelectMany(cv => cv.Sleepers), x => Assert.True(x.Hibernating));

        // Duermen sin gastar sus necesidades.
        var food = sim.Caves.SelectMany(cv => cv.Sleepers).ToDictionary(x => x, x => x.Needs[Need.Food]);
        RunUntilDay(sim, 1.99);
        Assert.All(food, kv => Assert.Equal(kv.Value, kv.Key.Needs[Need.Food]));
    }

    [Fact]
    public void AtTheWakeDay_TheyComeOutNextToTheirCave()
    {
        var sim = Sleepy(caves: 2, capacity: 3);
        int c = Carnivore(sim);
        RunUntilDay(sim, 1.9);
        var where = sim.Caves.SelectMany(cv => cv.Sleepers.Select(x => (Sleeper: x, Cave: cv))).ToList();
        Assert.NotEmpty(where);
        RunUntilDay(sim, 2.0 + 1.0 / sim.Config.World.TicksPerDay);
        Assert.Equal(0, sim.Hibernating(c));
        Assert.All(sim.Caves, cv => Assert.Equal(0, cv.Claims));
        foreach (var (x, cave) in where)
        {
            Assert.False(x.Hibernating);
            Assert.Null(x.Cave);
            Assert.Contains(x, sim.Creatures);
            Assert.True(sim.Map.LoopDistance(x.X, x.Y, cave.X, cave.Y) <= 2 * sim.Map.TileSize);
        }
        Assert.Equal(sim.Creatures.Count(x => x.Species == c), sim.Population(c)); // al salir no se cuentan dos veces
    }

    [Fact]
    public void Population_IsWhoIsInTheWorldPlusWhoSleeps_InEveryWinter()
    {
        // Estaciones de 1 día: tres inviernos en 9 días. La población es siempre los del mundo más los de las cuevas.
        var sim = Sleepy(caves: 2, capacity: 3);
        int c = Carnivore(sim);
        bool sawSleepers = false, sawWakeUp = false;
        int sleepingBefore = 0;
        while (sim.Tick < 9 * sim.Config.World.TicksPerDay)
        {
            for (int i = 0; i < 50; i++) sim.Step();
            int sleeping = sim.Hibernating(c);
            sawSleepers |= sleeping > 0;
            sawWakeUp |= sleepingBefore > 0 && sleeping == 0;
            sleepingBefore = sleeping;
            for (int s = 0; s < sim.Species.Count; s++)
                Assert.Equal(sim.Creatures.Count(x => x.Species == s) + sim.Hibernating(s), sim.Population(s));
        }
        Assert.True(sawSleepers && sawWakeUp);
    }

    [Fact]
    public void WithoutRoom_TheRestCarryOn()
    {
        var sim = Sleepy(caves: 1, capacity: 2);
        int c = Carnivore(sim);
        RunUntilDay(sim, 1.9);
        Assert.Equal(2, sim.Hibernating(c));
        Assert.Equal(2, sim.Caves[0].Claims);
        var awake = sim.Creatures.Where(x => x.Species == c).ToList();
        Assert.NotEmpty(awake); // los que no cupieron siguen afuera, como siempre
        Assert.All(awake, x => Assert.Null(x.Cave));
    }

    [Fact]
    public void HibernateCapacity_LimitsOnlyWhoHibernates()
    {
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "species": [ { "name": "carnivoro", "hibernation": { "wakeDay": 1, "caves": 1, "capacity": 4, "hibernateCapacity": 2 } } ] }
            """), 1);
        int c = Carnivore(sim);
        Assert.Equal(4, sim.Caves[0].Capacity);
        Assert.Equal(2, sim.Caves[0].HibernateCapacity);
        RunUntilDay(sim, 1.9);
        Assert.Equal(2, sim.Hibernating(c)); // caben 4, pero hibernan 2
        Assert.Equal(2, sim.Caves[0].Claims);
        Assert.True(sim.Caves[0].HasRoomToSleep); // el resto del cupo queda para dormir
        Assert.Contains(sim.Creatures, x => x.Species == c); // los demás siguen afuera
    }

    [Fact]
    public void Juego_HasFewerPlacesToHibernateAndCold_AndJuegoSinFrioIsTheGameOfBefore()
    {
        // juego_sin_hibernacion_conejos.json: juego.json sin los conejos que hibernan, que se adoptaron después.
        var game = SimConfig.Load(ConfigPath("juego_sin_hibernacion_conejos.json"));
        Assert.Equal(SimConfig.Load(ConfigPath("juego.json")).Species.Single(s => s.Name == "carnivoro").Hibernation!.Cold!.Factor,
            game.Species.Single(s => s.Name == "carnivoro").Hibernation!.Cold!.Factor);
        var h = game.Species.Single(s => s.Name == "carnivoro").Hibernation!;
        Assert.Equal(5, h.HibernateCapacity);
        Assert.Equal(20, h.Capacity); // para dormir de día, como antes
        Assert.Equal(2, h.Cold!.Factor);
        Assert.Equal(6, h.Cold.RampDays);
        (h.HibernateCapacity, h.Cold) = (null, null); // sin ellos, juego.json es juego_sin_frio.json
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_frio.json")).ToJson(), game.ToJson());
    }

    [Fact]
    public void InBurrowsAndBushes_OnePerPlace_ThenTheyComeOutNextToIt()
    {
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "world": { "forest": { "fraction": 0.3, "bushesPerForestTile": 0.02, "bushesPerOpenTile": 0 } },
              "species": [ { "name": "herbivoro", "burrows": { "count": 3 },
                             "hibernation": { "wakeDay": 1, "places": [ "burrow", "bush" ] } } ] }
            """), 1);
        int r = sim.FindSpecies("herbivoro")!.Index;
        Assert.Empty(sim.Caves); // sin cave en places no hay cuevas
        RunUntilDay(sim, 0.99);
        Assert.Empty(sim.Dens);
        int burrows = sim.Burrows.Count(b => b.Species == r), bushes = sim.Bushes.Count;
        Assert.True(burrows > 0 && bushes > 0);
        RunUntilDay(sim, 1.01);
        Assert.Equal(burrows, sim.Dens.Count(d => d.Kind == SleepPlace.Burrow)); // una por madriguera y una por arbusto
        Assert.Equal(bushes, sim.Dens.Count(d => d.Kind == SleepPlace.Bush));
        RunUntilDay(sim, 1.9);
        Assert.All(sim.Dens, d => Assert.InRange(d.Sleepers.Count, 0, 1)); // 1 en cada una
        int sleeping = sim.Hibernating(r);
        Assert.True(sleeping > 0);
        Assert.Equal(sim.Dens.Sum(d => d.Sleepers.Count), sleeping);
        Assert.Equal(sim.Creatures.Count(x => x.Species == r) + sleeping, sim.Population(r));
        var where = sim.Dens.SelectMany(d => d.Sleepers.Select(x => (Sleeper: x, Den: d))).ToList();

        RunUntilDay(sim, 2.0 + 1.0 / sim.Config.World.TicksPerDay); // primavera: salen
        Assert.Empty(sim.Dens);
        Assert.Equal(0, sim.Hibernating(r));
        foreach (var (x, den) in where)
        {
            Assert.False(x.Hibernating);
            Assert.Contains(x, sim.Creatures);
            Assert.True(sim.Map.LoopDistance(x.X, x.Y, den.X, den.Y) <= 2 * sim.Map.TileSize);
        }
    }

    [Fact]
    public void MaxHibernating_CapsTheWholeSpecies_EvenWithRoomLeft()
    {
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "world": { "forest": { "fraction": 0.3, "bushesPerForestTile": 0.05, "bushesPerOpenTile": 0 } },
              "species": [ { "name": "herbivoro", "burrows": { "count": 3 },
                             "hibernation": { "wakeDay": 1, "places": [ "burrow", "bush" ], "maxHibernating": 2 } } ] }
            """), 1);
        int r = sim.FindSpecies("herbivoro")!.Index;
        RunUntilDay(sim, 1.9);
        Assert.True(sim.Dens.Count > 2); // queda lugar...
        Assert.Equal(2, sim.Hibernating(r)); // ...pero hibernan 2
        Assert.Equal(2, sim.Dens.Sum(d => d.Claims));
        Assert.Contains(sim.Creatures, x => x.Species == r && x.Cave == null); // los demás siguen como siempre
    }

    [Fact]
    public void Juego_HasRabbitsHibernating_AndJuegoSinHibernacionConejosIsTheGameOfBefore()
    {
        // 20 en el mapa de 72 × 72 (juego_mapa_72.json), 45 en el de 108 × 108 (2,25 veces el área: juego_denso.json) y
        // 23 con la mitad de densidad (juego.json).
        var big = SimConfig.Load(ConfigPath("juego_denso.json")).Species.Single(s => s.Name == "herbivoro").Hibernation!;
        Assert.Equal(45, big.MaxHibernating);
        Assert.Equal(23, SimConfig.Load(ConfigPath("juego.json")).Species.Single(s => s.Name == "herbivoro").Hibernation!.MaxHibernating);
        var game = SimConfig.Load(ConfigPath("juego_mapa_72.json"));
        var rabbits = game.Species.Single(s => s.Name == "herbivoro");
        var h = rabbits.Hibernation!;
        Assert.Equal([SleepPlace.Burrow, SleepPlace.Bush], h.Places!);
        Assert.False(h.HibernatesIn(SleepPlace.Cave));
        Assert.Equal(1, h.DenCapacity);
        Assert.Equal(20, h.MaxHibernating);
        Assert.Equal("invierno", h.Season);
        Assert.Equal(1, h.StartDay); // empiezan con los zorros...
        Assert.Equal("invierno", h.WakeSeason);
        Assert.Equal(10, h.WakeDay); // ...y salen 6 días antes que ellos (día 4 de la primavera)
        var foxes = game.Species.Single(s => s.Name == "carnivoro").Hibernation!;
        Assert.Equal(("primavera", 4), (foxes.WakeSeason, foxes.WakeDay));
        // Sin ella, el juego de antes de la llegada de los zorros (juego_sin_llegada.json) es juego_sin_hibernacion_conejos.json.
        var before = SimConfig.Load(ConfigPath("juego_sin_llegada.json"));
        before.Species.Single(s => s.Name == "herbivoro").Hibernation = null;
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_hibernacion_conejos.json")).ToJson(), before.ToJson());
    }

    [Fact]
    public void Juego_FoxesArriveOnDaySixFromTheirCaves_AndJuegoSinLlegadaIsTheGameOfBefore()
    {
        // juego_sin_llegada.json es juego.json de antes (sin la vejez de las plantas, que se adoptó después:
        // juego_sin_vejez.json) sin la llegada.
        var game = SimConfig.Load(ConfigPath("juego_sin_vejez.json"));
        var foxes = game.Species.Single(s => s.Name == "carnivoro");
        Assert.Equal(6, foxes.ArrivalDay); // en pantalla, el día 7 a las 00:00 (el juego empieza a los 2,7 días)
        Assert.True(foxes.ArriveFromCaves);
        Assert.Equal(0, game.Species.Single(s => s.Name == "herbivoro").ArrivalDay);
        foxes.ArrivalDay = 0;
        foxes.ArriveFromCaves = false; // sin ella, juego.json es juego_sin_llegada.json
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_llegada.json")).ToJson(), game.ToJson());
    }

    /// <summary>Sleepy, con los carnívoros llegando el día <paramref name="arrivalDay"/> y, con <paramref name="fromCaves"/>, desde sus cuevas.</summary>
    static Simulation Arriving(double arrivalDay, bool fromCaves, ulong seed = 3) => new(OriginalWith($$"""
        { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
          "species": [ { "name": "carnivoro", "arrivalDay": {{arrivalDay.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
                         "arriveFromCaves": {{(fromCaves ? "true" : "false")}},
                         "hibernation": { "season": "invierno", "wakeSeason": "primavera", "wakeDay": 1, "caves": 2, "capacity": 3 } } ] }
        """), seed);

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.01)]
    public void ArriveFromCaves_TheyComeOutOfTheirCaves_TakingTurns_AndOtherwiseLikeAtRandom(double arrivalDay)
    {
        var caves = Arriving(arrivalDay, fromCaves: true);
        var random = Arriving(arrivalDay, fromCaves: false);
        int c = Carnivore(caves);
        RunUntilDay(caves, arrivalDay);
        RunUntilDay(random, arrivalDay);
        var foxes = caves.Creatures.Where(x => x.Species == c).ToList();
        Assert.Equal(caves.Config.Species[c].InitialCount, foxes.Count);
        Assert.Equal(2, caves.Caves.Count);

        // Cada uno a menos de una casilla de una cueva (más lo que caminó en el tick en que llegó), una cueva por turno: 3 y 3.
        var cave = foxes.Select(x => caves.Caves.Single(cv => caves.Map.LoopDistance(x.X, x.Y, cv.X, cv.Y) <= 1.5 * caves.Map.TileSize)).ToList();
        Assert.Equal(new[] { caves.Caves[0] }, cave.Where((_, i) => i % 2 == 0).Distinct());
        Assert.Equal(new[] { caves.Caves[1] }, cave.Where((_, i) => i % 2 == 1).Distinct());

        // Lo demás sale igual que al azar (no cambia los sorteos): los mismos zorros (nombre, genes) en otro lugar.
        var others = random.Creatures.Where(x => x.Species == c).ToList();
        Assert.Equal(others.Select(x => (x.Name, x.Genes[0])), foxes.Select(x => (x.Name, x.Genes[0])));
        Assert.NotEqual(others.Select(x => (x.X, x.Y)), foxes.Select(x => (x.X, x.Y)));
    }

    static void AssertClaimsMatch(Simulation sim)
    {
        foreach (var cv in sim.Caves)
            Assert.Equal(sim.Creatures.Count(x => x.Cave == cv) + cv.Sleepers.Count, cv.Claims);
    }

    [Fact]
    public void WithMinFood_OnlyTheFedGoToTheirCaves_AndTheHungryLetGo()
    {
        var sim = Sleepy(caves: 2, capacity: 3, minFood: 0.5);
        int c = Carnivore(sim);
        RunUntilDay(sim, 0.999); // justo antes del invierno
        var foxes = sim.Creatures.Where(x => x.Species == c).ToList();
        Assert.True(foxes.Count >= 4);
        var fed = foxes.Where((_, i) => i % 2 == 0).ToList();
        var hungry = foxes.Where((_, i) => i % 2 == 1).ToList();
        fed.ForEach(x => x.Needs[Need.Food] = 0.95);
        hungry.ForEach(x => x.Needs[Need.Food] = 0.2);

        // Al empezar el invierno, en su turno de re-buscar, los saciados reclaman su cueva y los con hambre no.
        long end = sim.Config.World.TicksPerDay + sim.Config.Movement.TickBucketCount + 1;
        while (sim.Tick < end) sim.Step();
        Assert.True(sim.HibernationTime(c));
        Assert.All(fed, x => Assert.True(x.Cave != null || x.Dead, $"{x} no fue a hibernar"));
        var stillHungry = hungry.Where(x => !x.Dead && x.Needs[Need.Food] < 0.5).ToList();
        Assert.NotEmpty(stillHungry);
        Assert.All(stillHungry, x => Assert.Null(x.Cave)); // siguen como siempre (van a comer)
        AssertClaimsMatch(sim);

        // Uno que iba en camino y le da hambre suelta la cueva.
        var onTheWay = fed.First(x => x.Cave != null && !x.Hibernating);
        var cave = onTheWay.Cave!;
        onTheWay.Needs[Need.Food] = 0.3;
        sim.Step();
        Assert.Null(onTheWay.Cave);
        Assert.False(onTheWay.Hibernating);
        AssertClaimsMatch(sim);
        Assert.Contains(cave, sim.Caves);
    }

    [Fact]
    public void Cold_RampsUpFromTheStartOfTheSeason_OnlyOutsideTheCaves()
    {
        // Una cueva con lugar para 1: los demás quedan afuera. Frío ×3, subiendo parejo en medio día.
        var sim = Sleepy(caves: 1, capacity: 1, cold: """{ "factor": 3, "rampDays": 0.5 }""");
        int c = Carnivore(sim);
        Creature Outside() => sim.Creatures.First(x => x.Species == c && !x.Hibernating);
        RunUntilDay(sim, 0.5);
        Assert.Equal(1, sim.ColdFactor(Outside()));      // verano: sin frío
        RunUntilDay(sim, 1.0);
        Assert.Equal(1, sim.ColdFactor(Outside()), 9);   // empieza el invierno: parte en 1
        RunUntilDay(sim, 1.25);
        Assert.Equal(2, sim.ColdFactor(Outside()), 9);   // a la mitad de la subida
        RunUntilDay(sim, 1.75);
        Assert.Equal(3, sim.ColdFactor(Outside()), 9);   // ya subió del todo
        var sleeper = Assert.Single(sim.Caves[0].Sleepers);
        Assert.Equal(1, sim.ColdFactor(sleeper));        // en la cueva no pasa frío
        RunUntilDay(sim, 2.5);
        Assert.Equal(1, sim.ColdFactor(Outside()));      // primavera: sin frío
    }

    [Fact]
    public void Cold_MakesTheFoodOfThoseOutsideDropFaster()
    {
        // Igual hasta que empieza el invierno; en el primer tick con frío (×2 de inmediato), la comida de los de afuera
        // baja el doble.
        var warm = Sleepy(caves: 1, capacity: 1);
        var cold = Sleepy(caves: 1, capacity: 1, cold: """{ "factor": 2, "rampDays": 0 }""");
        long lastSummerTick = cold.Config.World.TicksPerDay - 1;
        while (warm.Tick < lastSummerTick) warm.Step();
        while (cold.Tick < lastSummerTick) cold.Step();
        int c = Carnivore(cold);
        Assert.Equal(1, cold.ColdFactor(cold.Creatures.First(x => x.Species == c))); // todavía es verano
        Assert.Equal(warm.Creatures.Select(x => (x.Id, x.X, x.Y, x.Needs[Need.Food])),
            cold.Creatures.Select(x => (x.Id, x.X, x.Y, x.Needs[Need.Food])));
        var before = cold.Creatures.Select(x => x.Needs[Need.Food]).ToArray();
        warm.Step();
        cold.Step();
        int compared = 0;
        for (int i = 0; i < before.Length; i++)
        {
            var (w, k) = (warm.Creatures[i], cold.Creatures[i]);
            if (k.Species != c || k.Dead || k.Hibernating) continue;
            double dropWarm = before[i] - w.Needs[Need.Food], dropCold = before[i] - k.Needs[Need.Food];
            if (dropWarm <= 0) continue; // comió
            Assert.Equal(2 * dropWarm, dropCold, 12);
            compared++;
        }
        Assert.True(compared >= 3);
        // A los que no hibernan (los conejos), nada.
        Assert.All(cold.Creatures.Where(x => x.Species != c), x => Assert.Equal(1, cold.ColdFactor(x)));
    }

    [Fact]
    public void ColdFactorOne_IsTheSameAsWithout()
    {
        var without = Sleepy(caves: 1, capacity: 2);
        var one = Sleepy(caves: 1, capacity: 2, cold: """{ "factor": 1 }""");
        RunUntilDay(without, 3);
        RunUntilDay(one, 3);
        Assert.Equal(without.Creatures.Select(x => (x.Id, x.X, x.Y, x.Needs[Need.Food])),
            one.Creatures.Select(x => (x.Id, x.X, x.Y, x.Needs[Need.Food])));
    }

    [Theory]
    [InlineData("""{ "species": [ { "name": "carnivoro", "hibernation": {} } ] }""")] // sin estaciones
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "hibernateCapacity": 0 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "places": [] } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "maxHibernating": 0 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "startDay": 0 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "startDay": 5, "wakeSeason": "invierno", "wakeDay": 5 } } ] }""")] // misma estación: despertar después de dormirse
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "places": [ "forest" ] } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "places": [ "burrow" ] } } ] }""")] // sin madrigueras
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "places": [ "bush" ] } } ] }""")] // sin bosque
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "world": { "forest": {} }, "species": [ { "name": "herbivoro", "hibernation": { "places": [ "bush" ], "denCapacity": 0 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "capacity": 5, "hibernateCapacity": 6 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "cold": { "factor": 0.5 } } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "cold": { "rampDays": -1 } } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "verano" }, { "name": "invierno" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "wakeSeason": "otoño" } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "capacity": 0 } } ] }""")]
    [InlineData("""{ "seasons": { "lengthDays": 12, "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "wakeDay": 13 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "planta", "hibernation": {} } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "minFood": 1.5 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "minFood": -0.1 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "carnivoro", "arriveFromCaves": true } ] }""")] // sin cuevas
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "world": { "forest": {} }, "species": [ { "name": "herbivoro", "arriveFromCaves": true, "hibernation": { "places": [ "bush" ] } } ] }""")] // hiberna, pero no en cuevas
    public void Hibernation_Validation(string patch)
    {
        Assert.Throws<ConfigException>(() => OriginalWith(patch));
    }

    [Fact]
    public void WithoutHibernation_NoCaves()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("ecosistema6.json")), seed: 1);
        Assert.Empty(sim.Caves);
    }
}
