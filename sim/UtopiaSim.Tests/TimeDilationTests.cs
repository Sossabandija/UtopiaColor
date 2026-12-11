using System.Text.Json.Nodes;
using UtopiaSim.Headless;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>
/// Día dilatado (Simulation.TimeDilation y timeDilation): los animales se mueven y deciden en cada paso, y el reloj, las
/// necesidades y las plantas van más lento.
/// </summary>
public class TimeDilationTests
{
    static SimConfig With(string config, string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath(config)),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    [Fact]
    public void Off_EveryStepIsATick()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), 1);
        Assert.Equal(1, sim.TimeDilation);
        for (int i = 0; i < 300; i++)
        {
            sim.Step();
            Assert.True(sim.ClockAdvanced);
        }
        Assert.Equal((300L, 300L), (sim.Steps, sim.Tick));
    }

    [Fact]
    public void Dilated_TheClockAdvancesOneTickEveryFactorSteps()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), 1) { TimeDilation = 2.5 };
        int advanced = 0;
        for (int i = 0; i < 1000; i++)
        {
            sim.Step();
            if (sim.ClockAdvanced) advanced++;
        }
        Assert.Equal((1000L, 400L, 400), (sim.Steps, sim.Tick, advanced));
        sim.TimeDilation = 1; // apagada: de nuevo un tick por paso
        sim.Step();
        Assert.Equal((1001L, 401L), (sim.Steps, sim.Tick));
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.TimeDilation = 0.5);
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.TimeDilation = double.NaN);
    }

    [Fact]
    public void ClockProgress_IsTheClockBetweenTicks()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), 1);
        sim.Step();
        Assert.Equal(0, sim.ClockProgress); // sin dilatar, cada paso es un tick entero
        sim.TimeDilation = 2.5;
        var clock = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            sim.Step();
            clock.Add(sim.Tick + sim.ClockProgress);
        }
        // Cada paso, 1 / 2,5 de tick: la hora avanza pareja, también cuando pasa de un tick al siguiente.
        Assert.Equal(new[] { 1.4, 1.8, 2.2, 2.6, 3.0 }, clock.Select(c => Math.Round(c, 9)).ToArray());
    }

    /// <summary>Un solo conejo, quieto (velocidad 0), al que solo le baja la comida, igual camine o no.</summary>
    static Simulation LoneRabbit(double dilation) => new(With("original.json", """
        { "needs": { "idleHungerFactor": 1 },
          "species": [ { "name": "planta", "initialCount": 0 },
                       { "name": "herbivoro", "initialCount": 1, "speed": 0, "needRates": [ 5, 0, 0, 0, 0, 0 ] },
                       { "name": "carnivoro", "initialCount": 0 } ] }
        """), seed: 1) { TimeDilation = dilation };

    [Fact]
    public void Dilated_NeedsDrainTheSamePerTickOfTheClock()
    {
        var normal = LoneRabbit(1);
        var dilated = LoneRabbit(9.6);
        double start = normal.Creatures.Single().Needs[Need.Food];
        while (normal.Tick < 2000) normal.Step();
        while (dilated.Tick < 2000) dilated.Step();
        Assert.InRange(dilated.Steps, 19190, 19210);
        double a = normal.Creatures.Single().Needs[Need.Food], b = dilated.Creatures.Single().Needs[Need.Food];
        Assert.True(start - a > 0.2, $"casi no le bajó la comida: de {start} a {a}");
        Assert.InRange(b, a - 1e-4, a + 1e-4); // a lo más un paso de diferencia
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void WithoutTheClock_AnimalsMove_ButPlantsDoNotGrow(int plantUpdateEvery)
    {
        var sim = new Simulation(With("original.json", $$"""{ "world": { "plantUpdateEvery": {{plantUpdateEvery}} } }"""), seed: 2);
        while (sim.Tick < 300) sim.Step();
        // Todas: las plantadas y las semillas, que crecen desde que tocan el suelo.
        var sizes = sim.Creatures.Where(c => c.IsPlant).ToDictionary(c => c.Id, c => c.PlantSize);
        var places = sim.Creatures.Where(c => !c.IsPlant).ToDictionary(c => c.Id, c => (c.X, c.Y));
        long tick = sim.Tick;
        sim.TimeDilation = 1000; // el reloj no avanza en 999 pasos
        for (int i = 0; i < 200; i++) sim.Step();

        Assert.Equal(tick, sim.Tick);
        var plants = sim.Creatures.Where(c => sizes.ContainsKey(c.Id)).ToList();
        Assert.True(plants.Count > 50, $"pocas plantas: {plants.Count}");
        Assert.All(plants, p => Assert.Equal(sizes[p.Id], p.PlantSize));
        int moved = sim.Creatures.Count(c => places.TryGetValue(c.Id, out var at) && (c.X, c.Y) != at);
        Assert.True(moved > places.Count / 2, $"se movieron {moved} de {places.Count} animales");
    }

    [Fact]
    public void WithoutTheClock_SeedsOnTheGroundDoNotGrow()
    {
        // Una semilla que tocó el suelo y todavía no queda plantada crece en cada tick (pasa en ~4% de los ticks).
        var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), seed: 2);
        bool OnGround(Creature c) => c.IsPlant && !c.Landed && c.Z <= sim.Map.GroundLevel(c.X, c.Y);
        while (!sim.Creatures.Any(OnGround) && sim.Tick < 3000) sim.Step();
        var seeds = sim.Creatures.Where(OnGround).ToDictionary(c => c.Id, c => c.PlantSize);
        Assert.NotEmpty(seeds);
        sim.TimeDilation = 1000;
        sim.Step();
        Assert.All(sim.Creatures.Where(c => seeds.ContainsKey(c.Id)), c => Assert.Equal(seeds[c.Id], c.PlantSize));
    }

    [Fact]
    public void WithoutTheClock_SeasonsDoNotAdvance()
    {
        // marchitar_gradual.json, solo plantas: en otoño las que sobran se marchitan de a poco, en una revisión por hora.
        var sim = new Simulation(With("marchitar_gradual.json", """
            { "world": { "plantUpdateEvery": 10 },
              "species": [ { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 1);
        int hourly = sim.Config.World.TicksPerDay / 24, plant = sim.FindSpecies("planta")!.Index;
        long Withered() => sim.Stats.Deaths[plant, (int)DeathCause.Withered];
        while (sim.Day < 12.2 || sim.Tick % hourly != 0) sim.Step(); // en otoño, justo en una revisión
        long before = Withered();
        sim.TimeDilation = 1000;
        for (int i = 0; i < 200; i++) sim.Step();
        Assert.Equal(before, Withered());
        sim.TimeDilation = 1;
        while (sim.Day < 13.2) sim.Step();
        Assert.True(Withered() > before + 10, $"se marchitaron {Withered() - before} en un día"); // con el reloj, sí
    }

    [Fact]
    public void WithoutTheClock_SleepersDoNotDig()
    {
        // madrigueras_cavadas.json de noche: con más sueño que todo lo demás, los herbívoros cavan donde duermen.
        var sim = new Simulation(SimConfig.Load(ConfigPath("madrigueras_cavadas.json")), seed: 1);
        Dictionary<int, int> digging;
        do
        {
            sim.Step();
            digging = sim.Creatures.Where(c => c.DigTicks > 0).ToDictionary(c => c.Id, c => c.DigTicks);
        } while (digging.Count < 3 && sim.Tick < sim.Config.World.TicksPerDay);
        Assert.True(digging.Count >= 3, $"cavan {digging.Count}");
        sim.TimeDilation = 1000;
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.All(sim.Creatures.Where(c => digging.ContainsKey(c.Id)), c => Assert.True(c.DigTicks <= digging[c.Id]));
        sim.TimeDilation = 1;
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.Contains(sim.Creatures, c => digging.TryGetValue(c.Id, out int before) && c.DigTicks > before); // con el reloj, sí
    }

    [Fact]
    public void Dilated_WalkingCostsThatFractionOfFoodPerPx()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), seed: 1) { TimeDilation = 1000 };
        sim.Step();
        var rabbit = sim.Creatures.First(c => !c.IsPlant);
        double dilated = sim.WalkCostPerPx(rabbit);
        sim.TimeDilation = 1;
        sim.Step();
        double normal = sim.WalkCostPerPx(rabbit);
        Assert.InRange(dilated * 1000, normal * 0.99, normal * 1.01);
    }

    /// <summary>Excursiones que empiezan los conejos en un día del reloj (original.json, todos de excursión 6 veces por día).</summary>
    static int ExcursionsInADay(double dilation)
    {
        var sim = new Simulation(With("original.json", """
            { "species": [ { "name": "herbivoro", "explore": { "perDay": 6, "minFood": 0, "minRest": 0 } },
                           { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 3) { TimeDilation = dilation };
        var exploring = new HashSet<int>();
        int started = 0;
        while (sim.Tick < sim.Config.World.TicksPerDay)
        {
            sim.Step();
            foreach (var c in sim.Creatures)
            {
                if (c.IsPlant) continue;
                bool now = c.TargetKind == TargetKind.Explore;
                if (now && exploring.Add(c.Id)) started++;
                else if (!now) exploring.Remove(c.Id);
            }
        }
        return started;
    }

    [Fact]
    public void Dilated_ExcursionsStartAsOftenPerDayOfTheClock()
    {
        int normal = ExcursionsInADay(1), dilated = ExcursionsInADay(8);
        Assert.True(normal > 50, $"pocas excursiones: {normal}");
        Assert.InRange(dilated, normal * 0.6, normal * 1.8); // un poco más: cada una termina antes
    }

    /// <summary>Crías de conejo en un día del reloj de original.json (semillas 4 a 6), con el día dilatado ×9,6.</summary>
    static long RabbitBirths(double breedChance)
    {
        long births = 0;
        for (ulong seed = 4; seed <= 6; seed++)
        {
            var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), seed)
            {
                TimeDilation = 9.6,
                DilatedBreedChance = breedChance,
            };
            while (sim.Tick < sim.Config.World.TicksPerDay) sim.Step();
            births += sim.Stats.Births[sim.FindSpecies("herbivoro")!.Index];
        }
        return births;
    }

    [Fact]
    public void Dilated_BreedChance_OnlyThatFractionOfMatingsHaveYoung()
    {
        long all = RabbitBirths(1), some = RabbitBirths(0.4);
        Assert.True(all > 100, $"pocas crías: {all}");
        Assert.InRange(some, all * 0.25, all * 0.65);
    }

    [Fact]
    public void Off_BreedChanceChangesNothing()
    {
        var cfg = SimConfig.Load(ConfigPath("original.json"));
        var normal = new Simulation(cfg, seed: 4);
        var withChance = new Simulation(cfg, seed: 4) { DilatedBreedChance = 0.4 };
        for (int i = 0; i < 1500; i++)
        {
            normal.Step();
            withChance.Step();
        }
        Assert.Equal(Fingerprint(normal), Fingerprint(withChance));
        Assert.Throws<ArgumentOutOfRangeException>(() => withChance.DilatedBreedChance = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => withChance.DilatedBreedChance = 1.5);
    }

    /// <summary>
    /// Conejos cazados y cazas fallidas en dos días del reloj de original.json (semillas 4 a 6), con el día dilatado ×9,6.
    /// Cada vez que falla una, el cazador queda sin buscar comida por huntFailDays.
    /// </summary>
    static (long Eaten, long Failed) Hunts(double huntChance)
    {
        long eaten = 0, failed = 0;
        for (ulong seed = 4; seed <= 6; seed++)
        {
            var sim = new Simulation(SimConfig.Load(ConfigPath("original.json")), seed)
            {
                TimeDilation = 9.6,
                DilatedHuntChance = huntChance,
                DilatedHuntFailDays = 0.05,
            };
            int rabbit = sim.FindSpecies("herbivoro")!.Index, fox = sim.FindSpecies("carnivoro")!.Index;
            long cooldown = (long)Math.Round(0.05 * sim.Config.World.TicksPerDay);
            while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
            {
                long before = sim.Stats.HuntsFailed[fox];
                sim.Step();
                if (sim.Stats.HuntsFailed[fox] > before)
                    Assert.Contains(sim.Creatures, c => c.Species == fox && c.HuntCooldownUntil == sim.Tick + cooldown && c.TargetCreature == null);
            }
            eaten += sim.Stats.Deaths[rabbit, (int)DeathCause.Eaten];
            failed += sim.Stats.HuntsFailed[fox];
            Assert.Equal(0, sim.Stats.HuntsFailed[rabbit]); // comerse una planta no es cazar
            Assert.True(sim.Stats.Deaths[sim.FindSpecies("planta")!.Index, (int)DeathCause.Eaten] > 0);
        }
        return (eaten, failed);
    }

    [Fact]
    public void Dilated_HuntChance_OnlyThatFractionOfHuntsSucceeds()
    {
        var all = Hunts(1);
        Assert.True(all.Eaten > 30, $"pocas cazas: {all.Eaten}");
        Assert.Equal(0, all.Failed);
        var some = Hunts(0.4);
        double success = (double)some.Eaten / (some.Eaten + some.Failed);
        Assert.True(some.Failed > 20, $"pocas cazas fallidas: {some.Failed}");
        Assert.InRange(success, 0.25, 0.55);
        Assert.True(some.Eaten < all.Eaten * 0.85, $"cazan casi lo mismo: {some.Eaten} contra {all.Eaten}");
    }

    [Fact]
    public void Off_HuntChanceChangesNothing()
    {
        var cfg = SimConfig.Load(ConfigPath("original.json"));
        var normal = new Simulation(cfg, seed: 4);
        var withChance = new Simulation(cfg, seed: 4) { DilatedHuntChance = 0.4, DilatedHuntFailDays = 0.5 };
        for (int i = 0; i < 4500; i++)
        {
            normal.Step();
            withChance.Step();
        }
        Assert.Equal(Fingerprint(normal), Fingerprint(withChance));
        Assert.Throws<ArgumentOutOfRangeException>(() => withChance.DilatedHuntChance = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => withChance.DilatedHuntChance = 1.5);
        Assert.Throws<ArgumentOutOfRangeException>(() => withChance.DilatedHuntFailDays = -1);
    }

    [Fact]
    public void Schedule_DilatesOnlyTheHoursOfTheLivedDays()
    {
        var sim = new Simulation(With("original.json",
            """{ "timeDilation": { "factor": 4, "fromDay": 1, "everyDays": 2, "fromHour": 6, "toHour": 18 } }"""), seed: 1);
        int tpd = sim.Config.World.TicksPerDay;
        while (sim.Tick < 4 * tpd)
        {
            sim.Step();
            long day = sim.Tick / tpd;
            bool lived = (day == 1 || day == 3) && sim.Hour >= 6 && sim.Hour < 18;
            Assert.Equal(lived ? 4 : 1, sim.TimeDilation);
        }
        // Dos días vividos de 12 horas, con 3 pasos de más por tick.
        Assert.InRange(sim.Steps - sim.Tick, 2 * (tpd / 2) * 3 - 8, 2 * (tpd / 2) * 3 + 8);
    }

    [Fact]
    public void Schedule_DefaultsAreTheJornada_AndBadValuesAreRejected()
    {
        var td = With("original.json", """{ "timeDilation": {} }""").TimeDilation!;
        Assert.Equal((9.6, 2, 4, 5.5, 23.0, 1.0), (td.Factor, td.FromDay, td.EveryDays, td.FromHour, td.ToHour, td.BreedChance));
        var sim = new Simulation(With("original.json", """{ "timeDilation": { "breedChance": 0.5 } }"""), seed: 1);
        Assert.Equal(0.5, sim.DilatedBreedChance);
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "breedChance": 0 } }"""));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "breedChance": 1.5 } }"""));
        Assert.Equal((1.0, 0.05), (td.HuntChance, td.HuntFailDays));
        sim = new Simulation(With("original.json", """{ "timeDilation": { "huntChance": 0.3, "huntFailDays": 0.2 } }"""), seed: 1);
        Assert.Equal((0.3, 0.2), (sim.DilatedHuntChance, sim.DilatedHuntFailDays));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "huntChance": 0 } }"""));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "huntChance": 1.5 } }"""));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "huntFailDays": -0.1 } }"""));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "factor": 0.5 } }"""));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "everyDays": 0 } }"""));
        Assert.Throws<ConfigException>(() => With("original.json", """{ "timeDilation": { "fromHour": 20, "toHour": 8 } }"""));
    }

    [Fact]
    public void Runner_SamplesByTheClock()
    {
        var cfg = With("original.json", """{ "timeDilation": { "factor": 4, "fromDay": 0, "everyDays": 1, "fromHour": 0, "toHour": 24 } }""");
        string dir = Path.Combine(Path.GetTempPath(), "utopia-dilatado-" + Guid.NewGuid().ToString("N"));
        try
        {
            Runner.Run(cfg, 1, dir, new RunSettings(0.5, 150, 450, false, StopRule.Never), progress: null);
            var ticks = File.ReadLines(Path.Combine(dir, "populations.csv")).Skip(1).Select(l => long.Parse(l.Split(',')[0])).ToList();
            Assert.Equal(Enumerable.Range(0, 16).Select(i => 150L * i), ticks); // una fila cada 150 ticks del reloj, sin repetir
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
