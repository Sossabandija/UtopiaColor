using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>
/// La grilla se pone al día en cada tick sin mirar a las plantas plantadas (ver SpatialGrid). Con CheckGrid, cada vez revisa
/// que quede igual que armándola entera: las celdas con los seres en el mismo orden, la celda de cada ser y los abrojos.
/// </summary>
public class GridTests
{
    static SimConfig With(string config, string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath(config)),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    static SimConfig OriginalWith(string patch) => With("original.json", patch);

    static long Deaths(Simulation sim, DeathCause cause) =>
        Enumerable.Range(0, sim.Species.Count).Sum(s => sim.Stats.Deaths[s, (int)cause]);

    /// <summary>
    /// Semillas que vuelan, aterrizan, rebotan o no caben; abrojos que salen y se pegan; animales que nacen, se mueven,
    /// duermen, comen y mueren. Casi siempre se pone al día sin armarla.
    /// </summary>
    [Theory]
    [InlineData("juego.json", 1UL, 1.5)]
    [InlineData("juego_sin_llegada.json", 2UL, 1.0)] // con zorros desde el comienzo: conejos comidos
    public void Update_SameAsRebuildingIt_InEveryTick(string config, ulong seed, double days)
    {
        var cfg = SimConfig.Load(ConfigPath(config));
        var sim = new Simulation(cfg, seed) { CheckGrid = true };
        long end = (long)(days * cfg.World.TicksPerDay);
        while (sim.Tick < end) sim.Step();
        Assert.True(sim.GridUpdates > 0.95 * end, $"se puso al día sin armarla en {sim.GridUpdates} de {end} ticks");
        int plant = sim.FindSpecies("planta")!.Index;
        Assert.True(sim.Stats.Dispersal[plant, (int)DispersalCounter.BurrsAttached] > 20, "casi no se pegaron abrojos");
        Assert.True(Deaths(sim, DeathCause.Crowded) > 100, "casi no murieron semillas al caer");
        Assert.True(Deaths(sim, DeathCause.Starved) + Deaths(sim, DeathCause.Eaten) > 20, "casi no murieron animales");
    }
    /// <summary>
    /// Plantas plantadas con abrojos que mueren en el tick (de viejas, desde las 6 horas): sus abrojos dejan de contarse
    /// sin que la grilla las mire.
    /// </summary>
    [Fact]
    public void OldPlantsWithBurrs_SameAsRebuildingIt()
    {
        var sim = new Simulation(With("juego.json", """
            { "species": [ { "name": "planta", "plant": { "oldAge": { "fromDays": 0.25, "riskPerDay": 3 } } } ] }
            """), seed: 3) { CheckGrid = true };
        int withBurrs = 0;
        sim.EventRaised += e => withBurrs += e is { Type: SimEventType.Died, Cause: DeathCause.OldAge, Subject.Burrs: > 0 } ? 1 : 0;
        while (sim.Tick < sim.Config.World.TicksPerDay) sim.Step();
        Assert.True(withBurrs > 20, $"solo {withBurrs} murieron de viejas con abrojos");
        Assert.True(sim.GridUpdates > 0.95 * sim.Tick, $"se puso al día sin armarla en {sim.GridUpdates} de {sim.Tick} ticks");
    }

    /// <summary>
    /// Con world.plantUpdateEvery, la física se salta sin mirarlas a las plantas fijas a las que no les toca (con el turno
    /// que les anota la grilla): da lo mismo que mirarlas a todas, también con un número de turnos que no divide al día.
    /// Las plantas crecen, sueltan semillas y mueren de viejas (desde las 6 horas) en su turno.
    /// </summary>
    [Theory]
    [InlineData(10, 1UL)]
    [InlineData(7, 2UL)]
    public void SkippingPlantsNotInTheirTurn_SameAsVisitingThem(int every, ulong seed)
    {
        var cfg = With("juego.json", $$"""
            { "world": { "plantUpdateEvery": {{every}} },
              "species": [ { "name": "planta", "plant": { "oldAge": { "fromDays": 0.25, "riskPerDay": 1 } } } ] }
            """);
        var skipping = new Simulation(cfg, seed) { CheckGrid = true };
        var visiting = new Simulation(cfg, seed) { VisitAllPlants = true };
        static string State(Simulation sim) =>
            string.Join(";", sim.Creatures.Select(c => $"{c.Id}:{c.X:R}:{c.Y:R}:{c.PlantSize:R}"));
        while (skipping.Tick < cfg.World.TicksPerDay)
        {
            skipping.Step();
            visiting.Step();
            if (skipping.Tick % 100 == 0) Assert.Equal(State(visiting), State(skipping));
        }
        Assert.True(Deaths(skipping, DeathCause.OldAge) > 20, "casi no murieron plantas de viejas");
        Assert.True(skipping.Creatures.Where(c => c.IsPlant).Sum(c => c.Children) > 1000, "casi no soltaron semillas");
    }

    /// <summary>Las hijas de una cruza entran a la lista ya plantadas, en el lugar de cruza de un surco.</summary>
    [Fact]
    public void CrossChildren_SameAsRebuildingIt()
    {
        var sim = new Simulation(OriginalWith("""
            { "world": { "fertility": { "fertile": 0.3, "sterile": 0.3 }, "furrows": { "crossChance": 0.5 } },
              "species": [ { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 4) { CheckGrid = true };
        for (int tx = 0; tx < sim.Map.Size; tx++)
            for (int ty = 0; ty < sim.Map.Size; ty++)
                if (sim.SoilOf(tx, ty) == Soil.Sterile && sim.FurrowProblem(tx, ty) == null) sim.MakeFurrow(tx, ty);
        int crossed = 0;
        sim.EventRaised += e => crossed += e.Type == SimEventType.Born && e.Subject.InCrossSlot ? 1 : 0;
        while (crossed <= 5 && sim.Tick < 30000) sim.Step();
        Assert.True(crossed > 5, $"solo {crossed} hijas de cruza");
    }

    /// <summary>
    /// Los que se van a sus cuevas y los que salen cambian la lista de otra forma: la grilla se arma entera y después se
    /// sigue poniendo al día. Lo mismo con las plantas que se marchitan al empezar el invierno, antes de ponerla al día.
    /// </summary>
    [Fact]
    public void Hibernation_AndWitheringAtTheStartOfTheTick_SameAsRebuildingIt()
    {
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno", "maxPlantsPerTile": 1 },
                                                    { "name": "primavera" } ] },
              "species": [ { "name": "carnivoro", "hibernation": { "season": "invierno", "wakeSeason": "primavera",
                             "wakeDay": 1, "caves": 2, "capacity": 3 } } ] }
            """), seed: 1) { CheckGrid = true };
        int fox = sim.FindSpecies("carnivoro")!.Index;
        bool slept = false;
        while (sim.Tick < 3.5 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            slept |= sim.Hibernating(fox) > 0;
        }
        Assert.True(slept, "nadie hibernó");
        Assert.Equal(0, sim.Hibernating(fox));
        Assert.True(Deaths(sim, DeathCause.Withered) > 5, "casi no se marchitaron plantas");
        Assert.InRange(sim.GridRebuilds, 3, 100);
    }

    /// <summary>
    /// Entre ticks: plantas que se marchitan (como al cambiar la estación), animales que el jugador atrapa y suelta en otro
    /// lado, plantas que saca y vuelve a plantar, semillas que siembra, y consultas de los visores (que la ponen al día).
    /// </summary>
    [Fact]
    public void ChangesBetweenTicks_SameAsRebuildingIt()
    {
        var cfg = SimConfig.Load(ConfigPath("juego.json"));
        var sim = new Simulation(cfg, 6) { CheckGrid = true };
        var carried = new List<Creature>();
        var uprooted = new List<(Creature Plant, double X, double Y)>();
        var found = new List<Creature>();
        int withered = 0, released = 0, replanted = 0, sown = 0, queries = 0;
        var genome = Genome.Of(sim.Creatures.First(c => c.IsPlant));
        while (sim.Tick < 1.5 * cfg.World.TicksPerDay)
        {
            sim.Step();
            var list = sim.Creatures;
            int from = (int)(sim.Tick * 7919 % list.Count);
            if (sim.Tick % 3 == 0 && list.Skip(from).FirstOrDefault(c => c.IsPlant && c.Landed && !c.Dead) is { } dying)
            {
                sim.Wither(dying);
                withered++;
            }
            if (sim.Tick % 5 == 0)
            {
                var near = list[from];
                sim.FindInRadius(near.X, near.Y, 3 * sim.Map.TileSize, near.Species, found);
                queries++;
            }
            if (sim.Tick % 50 != 0) continue;
            if (carried.Count > 0 && list[from] is { Dead: false } here)
            {
                sim.Release(carried[0], here.X, here.Y);
                carried.RemoveAt(0);
                released++;
            }
            if (list.Skip(from).FirstOrDefault(sim.CanCapture) is { } animal)
            {
                sim.Capture(animal);
                carried.Add(animal);
            }
            if (uprooted.Count > 0 && sim.PlantProblem(uprooted[0].X, uprooted[0].Y) == null)
            {
                sim.Replant(uprooted[0].Plant, uprooted[0].X, uprooted[0].Y);
                uprooted.RemoveAt(0);
                replanted++;
            }
            if (list.Skip(from).FirstOrDefault(sim.CanUproot) is { } plant)
            {
                uprooted.Add((plant, plant.X, plant.Y));
                sim.Uproot(plant);
            }
            var spot = list[Math.Min(from, list.Count - 1)]; // atrapar y sacar acortan la lista
            if (sim.PlantProblem(spot.X, spot.Y) == null)
            {
                sim.Sow(genome, spot.X, spot.Y);
                sown++;
            }
        }
        Assert.True(withered > 300 && queries > 1000, $"{withered} marchitas, {queries} consultas");
        Assert.True(released > 50 && replanted > 50 && sown > 10, $"{released} soltados, {replanted} replantadas, {sown} sembradas");
    }
}
