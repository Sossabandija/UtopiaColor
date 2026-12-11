using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Simulation.UseHelperThreads: los ayudantes buscan y mueven sin cambiar nada.</summary>
public class HelperThreadsTests
{
    /// <summary>Todo lo que importa de cada ser, en orden: si algo cambió, cambia.</summary>
    static string Digest(Simulation sim) => string.Join(";", sim.Creatures.Select(c =>
        $"{c.Id}:{c.X:R},{c.Y:R},{c.Z:R},{c.Vx:R},{c.Vy:R},{c.Vz:R},{c.PlantSize:R},{c.Landed},{c.Fruits},{c.Burrs}," +
        $"{c.BurrsCarried},{c.SeedsInGut},{string.Join(",", c.Needs.Select(n => n.ToString("R")))},{c.Dead}," +
        $"{c.Predator?.Id},{c.TargetCreature?.Id},{c.HidingInBush},{c.BushSince},{c.PatrolBush?.X:R}"));

    /// <summary>
    /// Avanza las dos simulaciones juntas hasta el tick <paramref name="end"/>, comparándolas cada 500 ticks.
    /// <paramref name="beforeStep"/>, si está, se llama antes de cada tick.
    /// </summary>
    static void Lockstep(Simulation serial, Simulation helped, long end, Action? beforeStep = null)
    {
        while (serial.Tick < end)
        {
            beforeStep?.Invoke();
            serial.Step();
            helped.Step();
            if (serial.Tick % 500 == 0) Assert.True(Digest(serial) == Digest(helped), $"distintos en el tick {serial.Tick}");
        }
        Assert.Equal(Digest(serial), Digest(helped));
        Assert.Equal(0, serial.ParallelSearchTicks + serial.ParallelPhysicsTicks);
    }

    [Theory]
    [InlineData("juego.json", 1UL)]            // conejos que comen plantas; los zorros llegan después
    [InlineData("juego_sin_llegada.json", 2UL)] // con zorros desde el comienzo: depredadores que se mueren en el tick
    public void SameWorld_AsInOneThread(string config, ulong seed)
    {
        if (HelperThreads.Shared == null) return; // con menos de 4 procesadores no hay ayudantes
        var cfg = SimConfig.Load(ConfigPath(config));
        var serial = new Simulation(cfg, seed);
        var helped = new Simulation(cfg, seed) { UseHelperThreads = true, CheckSearchBatch = true, CheckGrid = true };
        Lockstep(serial, helped, (long)(2.5 * cfg.World.TicksPerDay));
        Assert.True(helped.ParallelSearchTicks > 1000, $"los ayudantes buscaron en {helped.ParallelSearchTicks} ticks");
        Assert.True(helped.ParallelPhysicsTicks > 1000, $"los ayudantes adelantaron la física en {helped.ParallelPhysicsTicks} ticks");
        Assert.True(helped.SkippedMealSearches > 1000, $"solo en {helped.SkippedMealSearches} casos no se adelantó la comida");
    }

    /// <summary>
    /// Con el día dilatado (TimeDilation) los ayudantes trabajan por paso, no por tick del reloj: dan lo mismo aunque en
    /// varios pasos seguidos el reloj no avance.
    /// </summary>
    [Fact]
    public void Dilated_SameWorld_AsInOneThread()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego_sin_llegada.json"));
        var serial = new Simulation(cfg, 2);
        var helped = new Simulation(cfg, 2) { UseHelperThreads = true, CheckSearchBatch = true, CheckGrid = true };
        Lockstep(serial, helped, (long)(1.5 * cfg.World.TicksPerDay)); // hasta que hay animales para repartir
        long searches = helped.ParallelSearchTicks, physics = helped.ParallelPhysicsTicks, steps = helped.Steps;
        serial.TimeDilation = helped.TimeDilation = 9.6;
        Lockstep(serial, helped, (long)(1.8 * cfg.World.TicksPerDay));
        Assert.True(helped.Steps - steps > 12000, $"solo {helped.Steps - steps} pasos dilatados");
        Assert.True(helped.ParallelSearchTicks - searches > 1000, $"los ayudantes buscaron en {helped.ParallelSearchTicks - searches} pasos");
        Assert.True(helped.ParallelPhysicsTicks - physics > 1000, $"los ayudantes adelantaron la física en {helped.ParallelPhysicsTicks - physics} pasos");
    }

    /// <summary>
    /// Conejos que se esconden en arbustos y zorros que los revisan en el día dilatado (dilatedHide, dilatedPatrol): el conejo
    /// tranquilo vigila menos lejos (lo busca el hilo de la simulación) y el escondido se ve menos (lo decide quien busca).
    /// </summary>
    [Fact]
    public void Dilated_HidingAndPatrol_SameWorld_AsInOneThread()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("juego_sin_llegada.json")),
            SimConfig.ParseObject("""
                { "species": [ { "name": "herbivoro", "dilatedHide": { "invisibleSteps": 200, "calmSteps": 400, "stages": 2 } },
                               { "name": "carnivoro", "dilatedPatrol": { "recheckSteps": 300 } } ] }
                """, "parche"))!, "parche");
        var serial = new Simulation(cfg, 2);
        var helped = new Simulation(cfg, 2) { UseHelperThreads = true, CheckSearchBatch = true, CheckGrid = true };
        Lockstep(serial, helped, (long)(1.5 * cfg.World.TicksPerDay));
        long searches = helped.ParallelSearchTicks;
        serial.TimeDilation = helped.TimeDilation = 9.6;
        int maxHiding = 0;
        Lockstep(serial, helped, (long)(1.8 * cfg.World.TicksPerDay),
            () => maxHiding = Math.Max(maxHiding, helped.Creatures.Count(c => c.HidingInBush && c.BushSince >= 0)));
        int rabbit = helped.FindSpecies("herbivoro")!.Index, fox = helped.FindSpecies("carnivoro")!.Index;
        Assert.True(maxHiding >= 5, $"a lo más {maxHiding} escondidos a la vez");
        Assert.True(helped.Stats.BushChecks[fox] > 10, $"solo {helped.Stats.BushChecks[fox]} arbustos revisados");
        Assert.Equal(serial.Stats.BushFlushed[rabbit], helped.Stats.BushFlushed[rabbit]);
        Assert.True(helped.ParallelSearchTicks - searches > 1000, $"los ayudantes buscaron en {helped.ParallelSearchTicks - searches} pasos");
    }

    /// <summary>
    /// Las comidas que no adelantaron los ayudantes las busca el hilo de la simulación, aunque al animal le hayan adelantado
    /// una en su turno anterior. Por turnos se adelantan todas o ninguna.
    /// </summary>
    [Fact]
    public void MealsNotPrecomputed_AreSearchedAsInOneThread()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego.json"));
        var serial = new Simulation(cfg, 5);
        var helped = new Simulation(cfg, 5) { UseHelperThreads = true };
        int turns = cfg.Movement.TickBucketCount;
        Lockstep(serial, helped, (long)(1.5 * cfg.World.TicksPerDay), () =>
            helped.MealPredictionMargin = (helped.Tick + 1) / turns % 2 == 0 ? double.PositiveInfinity : double.NegativeInfinity);
        Assert.True(helped.ParallelSearchTicks > 1000, $"los ayudantes buscaron en {helped.ParallelSearchTicks} ticks");
        Assert.True(helped.SkippedMealSearches > 5000, $"solo en {helped.SkippedMealSearches} casos no se adelantó la comida");
    }

    /// <summary>Un depredador que se muere de hambre en la fase de decisiones ya no cuenta: se busca otro, como de a uno.</summary>
    [Fact]
    public void PredatorsThatDieInTheTick_AreSearchedAgain()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego_sin_llegada.json"));
        var serial = new Simulation(cfg, 2);
        var helped = new Simulation(cfg, 2) { UseHelperThreads = true };
        long start = (long)((1 + 20.0 / 24) * cfg.World.TicksPerDay), used = 0; // el día 2 a las 20, con los zorros despiertos
        while (serial.Tick < start || helped.ParallelSearchTicks == used) // hasta un tick en que buscaron los ayudantes
        {
            used = helped.ParallelSearchTicks;
            serial.Step();
            helped.Step();
        }
        int fox = serial.FindSpecies("carnivoro")!.Index, foxes = serial.Population(fox);
        foreach (var sim in new[] { serial, helped })
            foreach (var c in sim.Creatures.Where(c => c.Species == fox && !c.Dead))
                c.Needs[Need.Food] = 1e-12; // los que no duermen se mueren de hambre en su turno del próximo tick
        long before = helped.ParallelSearchTicks;
        serial.Step();
        helped.Step();
        Assert.Equal(before + 1, helped.ParallelSearchTicks);
        Assert.InRange(helped.Population(fox), 0, foxes - 5);
        Assert.Equal(Digest(serial), Digest(helped));
    }

    /// <summary>
    /// Con transitDays 0, las semillas de un fruto salen del estómago en el mismo tick en que se lo come: lo que adelantó el
    /// ayudante (antes de comer) no lo sabía, y aun así salen en ese tick.
    /// </summary>
    [Fact]
    public void SeedsSwallowedInTheTick_LeaveInTheSameTick()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego.json"));
        cfg.Species.Single(s => s.Name == "planta").Plant!.Dispersal!.Fruit!.TransitDays = 0;
        var serial = new Simulation(cfg, 3);
        var helped = new Simulation(cfg, 3) { UseHelperThreads = true };
        Lockstep(serial, helped, (long)(1.5 * cfg.World.TicksPerDay));
        Assert.True(helped.ParallelPhysicsTicks > 500, $"los ayudantes adelantaron la física en {helped.ParallelPhysicsTicks} ticks");
        int plant = helped.FindSpecies("planta")!.Index;
        Assert.True(helped.Stats.Dispersal[plant, (int)DispersalCounter.SeedsGut] > 20, "casi no salieron semillas de estómagos");
        Assert.True(helped.Creatures.Count(c => c.SeedsInGut > 0) == 0, "con transitDays 0 no queda nada en los estómagos");
    }

    /// <summary>
    /// Los que ya están muertos cuando la grilla se pone al día (como las plantas que se marchitan al empezar el tick) no
    /// están en ella, y los ayudantes no los ven. Aquí se marchitan plantas entre ticks.
    /// </summary>
    [Fact]
    public void DeadBeforeTheGrid_SameWorld_AsInOneThread()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego.json"));
        var serial = new Simulation(cfg, 6);
        var helped = new Simulation(cfg, 6) { UseHelperThreads = true, CheckGrid = true };
        int withered = 0;
        Lockstep(serial, helped, (long)(1.5 * cfg.World.TicksPerDay), () =>
        {
            if (helped.Tick % 3 != 0 || helped.ParallelSearchTicks == 0) return;
            foreach (var sim in new[] { serial, helped })
            {
                var list = sim.Creatures;
                int from = (int)(sim.Tick * 7919 % list.Count);
                var plant = list.Skip(from).FirstOrDefault(c => c.IsPlant && c.Landed && !c.Dead);
                if (plant == null) continue;
                sim.Wither(plant);
                if (sim == helped) withered++;
            }
        });
        Assert.True(helped.ParallelSearchTicks > 300, $"los ayudantes buscaron en {helped.ParallelSearchTicks} ticks");
        Assert.True(withered > 300, $"solo se marchitaron {withered} plantas");
    }

    /// <summary>Con cercas y un corral: los ayudantes mueven a los animales sin cruzarlas, igual que de a uno.</summary>
    [Fact]
    public void Fences_SameWorld_AsInOneThread()
    {
        if (HelperThreads.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego.json"));
        var serial = new Simulation(cfg, 4);
        var helped = new Simulation(cfg, 4) { UseHelperThreads = true, CheckGrid = true };
        int n = serial.Map.Size, fences = 0;
        foreach (var sim in new[] { serial, helped })
        {
            // Tramos sueltos de cerca por todo el mapa (no cierran nada: son paredes) y un corral en el medio.
            fences = 0;
            for (int x = 3; x < n; x += 7)
            {
                for (int y = 0; y < n; y += 13)
                {
                    for (int k = 0; k < 6; k++)
                    {
                        var e = new FenceEdge(x, (y + k) % n, Vertical: true);
                        if (sim.FenceProblem(e) != null) continue;
                        sim.AddFence(e);
                        fences++;
                    }
                }
            }
            if (sim.PenProblem(n / 2, n / 2) == null) sim.BuildPen(n / 2, n / 2);
        }
        Assert.True(fences > 100, $"solo {fences} tramos de cerca");
        Lockstep(serial, helped, (long)(1.5 * cfg.World.TicksPerDay));
        Assert.True(helped.ParallelPhysicsTicks > 500, $"los ayudantes adelantaron la física en {helped.ParallelPhysicsTicks} ticks");
    }
}
