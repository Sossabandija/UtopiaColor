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
        var game = SimConfig.Load(ConfigPath("juego.json"));
        var h = game.Species.Single(s => s.Name == "carnivoro").Hibernation!;
        Assert.Equal(5, h.HibernateCapacity);
        Assert.Equal(20, h.Capacity); // para dormir de día, como antes
        Assert.Equal(2, h.Cold!.Factor);
        Assert.Equal(6, h.Cold.RampDays);
        (h.HibernateCapacity, h.Cold) = (null, null); // sin ellos, juego.json es juego_sin_frio.json
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_frio.json")).ToJson(), game.ToJson());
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
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "capacity": 5, "hibernateCapacity": 6 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "cold": { "factor": 0.5 } } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "cold": { "rampDays": -1 } } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "verano" }, { "name": "invierno" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "wakeSeason": "otoño" } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "capacity": 0 } } ] }""")]
    [InlineData("""{ "seasons": { "lengthDays": 12, "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "wakeDay": 13 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "planta", "hibernation": {} } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "minFood": 1.5 } } ] }""")]
    [InlineData("""{ "seasons": { "list": [ { "name": "invierno" }, { "name": "primavera" } ] }, "species": [ { "name": "carnivoro", "hibernation": { "minFood": -0.1 } } ] }""")]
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
