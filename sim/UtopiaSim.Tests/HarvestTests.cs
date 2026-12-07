using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>La cosecha (plant.harvest) y el trasplante, para el juego.</summary>
public class HarvestTests
{
    // Esquinas del gen de dispersión: 0 fruto (arriba), 1 viento (abajo a la izquierda), 2 abrojo (abajo a la derecha).
    const string Fruit = "[0, 1]";
    const string Wind = "[-0.8660254, -0.5]";
    const string Burr = "[0.8660254, -0.5]";
    const string Center = "[0, 0]";

    /// <summary>Original con plantas de dispersión fija en <paramref name="start"/> y cosecha (1 día de adulta, 2 para madurar).</summary>
    static SimConfig Farm(string start, bool harvest = true, int herbivores = 0)
    {
        string json = $$"""
            { "genes": [ { "name": "dispersion", "shape": "polygon", "sides": 3, "boundary": "clamp" } ],
              "species": [
                { "name": "planta", "initialGenes": { "dispersion": {{start}} },
                  "plant": { "dispersal": { "gene": "dispersion", "wind": { "maxRangeFactor": 2 } }
                             {{(harvest ? """, "harvest": { "afterAdultDays": 1, "ripenDays": 2 }""" : "")}} } },
                { "name": "herbivoro", "initialCount": {{herbivores}} },
                { "name": "carnivoro", "initialCount": 0 } ] }
            """;
        var patched = JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")), SimConfig.ParseObject(json, "parche"));
        return SimConfig.FromJson((JsonObject)patched!, "parche");
    }

    static Creature AnyPlant(Simulation sim) => sim.Creatures.First(c => c.IsPlant && c.Landed);

    static long Days(Simulation sim, double days) => (long)Math.Round(days * sim.Config.World.TicksPerDay);

    [Fact]
    public void Harvest_OnlyKeepsTheCount_TheSimulationIsTheSame()
    {
        var with = new Simulation(Farm(Center, harvest: true, herbivores: 26), seed: 3);
        var without = new Simulation(Farm(Center, harvest: false, herbivores: 26), seed: 3);
        for (int i = 0; i < with.Config.World.TicksPerDay; i++)
        {
            with.Step();
            without.Step();
        }
        Assert.Equal(without.Creatures.Select(c => (c.X, c.Y, c.PlantSize)), with.Creatures.Select(c => (c.X, c.Y, c.PlantSize)));
        Assert.Contains(with.Creatures, c => c.IsPlant && c.FirstSeedTick != long.MinValue); // ya hay adultas
    }

    [Fact]
    public void APlant_IsAdultFromItsFirstSeed()
    {
        var sim = new Simulation(Farm(Center), seed: 2);
        var first = new Dictionary<int, long>();
        int repeats = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born || e.Other is not { IsPlant: true } mother) return;
            if (!first.TryAdd(mother.Id, mother.FirstSeedTick)) repeats++;
            Assert.Equal(first[mother.Id], mother.FirstSeedTick); // no cambia con las semillas siguientes
            Assert.InRange(mother.FirstSeedTick, 0, sim.Tick);
        };
        for (int i = 0; i < 2000; i++) sim.Step();
        Assert.True(first.Count > 10 && repeats > 0, $"{first.Count} madres, {repeats} repetidas");
    }

    [Fact]
    public void Harvestable_ADayAfterItsFirstSeed_RipeInTwoMore()
    {
        var sim = new Simulation(Farm(Center), seed: 2);
        for (int i = 0; i < 10; i++) sim.Step();
        var p = AnyPlant(sim);
        p.FirstSeedTick = long.MinValue; // aún no es adulta
        Assert.False(sim.IsHarvestable(p));
        Assert.True(double.IsNaN(sim.Ripeness(p)));
        p.FirstSeedTick = sim.Tick - Days(sim, 0.5);
        Assert.False(sim.IsHarvestable(p));
        p.FirstSeedTick = sim.Tick - Days(sim, 1);
        Assert.True(sim.IsHarvestable(p));
        Assert.Equal(0, sim.Ripeness(p), 9);
        Assert.Equal(2, sim.DaysToRipe(p), 9);
        p.FirstSeedTick = sim.Tick - Days(sim, 2);
        Assert.Equal(0.5, sim.Ripeness(p), 9);
        Assert.False(sim.IsRipe(p));
        p.FirstSeedTick = sim.Tick - Days(sim, 3);
        Assert.True(sim.IsRipe(p));
        Assert.Equal(0, sim.DaysToRipe(p), 9);
    }

    [Theory]
    [InlineData(Fruit, HarvestKind.Strawberries)]
    [InlineData(Burr, HarvestKind.Wheat)]
    [InlineData(Center, HarvestKind.Vegetable)]
    [InlineData(Wind, HarvestKind.None)]
    public void WhatItGives_DependsOnItsSpecialization(string start, HarvestKind kind)
    {
        var sim = new Simulation(Farm(start), seed: 2);
        var p = AnyPlant(sim);
        Assert.Equal(kind, sim.HarvestKindOf(p));
        p.FirstSeedTick = sim.Tick - Days(sim, 5);
        Assert.Equal(kind != HarvestKind.None, sim.IsHarvestable(p)); // el diente de león no se cosecha
        Assert.Equal(kind != HarvestKind.None, sim.IsRipe(p));

        // Sin plant.harvest no da nada.
        var plain = new Simulation(Farm(start, harvest: false), seed: 2);
        Assert.Equal(HarvestKind.None, plain.HarvestKindOf(AnyPlant(plain)));
    }

    [Fact]
    public void Strawberries_RipenAgain_WheatAndVegetablesTakeThePlant()
    {
        var sim = new Simulation(Farm(Fruit), seed: 2);
        var berry = AnyPlant(sim);
        berry.FirstSeedTick = sim.Tick - Days(sim, 3);
        Assert.Equal(HarvestKind.Strawberries, sim.Harvest(berry));
        Assert.Contains(berry, sim.Creatures);
        Assert.Equal(sim.Tick, berry.LastHarvestTick);
        Assert.Equal(0, sim.Ripeness(berry), 9); // vuelve a madurar desde ahora
        Assert.Throws<InvalidOperationException>(() => sim.Harvest(berry));

        foreach (var (start, kind) in new[] { (Burr, HarvestKind.Wheat), (Center, HarvestKind.Vegetable) })
        {
            var farm = new Simulation(Farm(start), seed: 2);
            var p = AnyPlant(farm);
            p.FirstSeedTick = farm.Tick - Days(farm, 3);
            int population = farm.Population(0), onTile = farm.PlantsOnTile(p.TileX, p.TileY);
            Assert.Equal(kind, farm.Harvest(p));
            Assert.DoesNotContain(p, farm.Creatures);
            Assert.Equal(population - 1, farm.Population(0));
            Assert.Equal(onTile - 1, farm.PlantsOnTile(p.TileX, p.TileY));
            Assert.Equal(0, farm.Stats.Deaths[0, (int)DeathCause.Eaten]); // no cuenta como muerte
            farm.Step(); // y la simulación sigue sin ella
        }
    }

    [Fact]
    public void CanHarvest_BeforeItIsFullyRipe_FromMinRipeness()
    {
        var sim = new Simulation(Farm(Center), seed: 2);
        var p = AnyPlant(sim);
        p.FirstSeedTick = sim.Tick - Days(sim, 1.2); // cosechable hace 0,2 días: madura un 10%
        Assert.True(sim.IsHarvestable(p));
        Assert.False(sim.CanHarvest(p)); // todavía no hay nada que cosechar (minRipeness 0,2)
        Assert.Throws<InvalidOperationException>(() => sim.Harvest(p));
        p.FirstSeedTick = sim.Tick - Days(sim, 2); // madura a la mitad
        Assert.True(sim.CanHarvest(p));
        Assert.False(sim.IsRipe(p));
        Assert.Equal(HarvestKind.Vegetable, sim.Harvest(p));
        Assert.DoesNotContain(p, sim.Creatures);
    }

    [Fact]
    public void Genome_OnlyExactClonesAreEqual()
    {
        var sim = new Simulation(Farm(Center), seed: 2);
        for (int i = 0; i < 2000; i++) sim.Step();
        var plants = sim.Creatures.Where(c => c.IsPlant && c.Landed).ToList();
        var genomes = plants.Select(Genome.Of).ToList();
        Assert.Equal(plants.Count, genomes.Distinct().Count()); // en la naturaleza no hay dos iguales
        Assert.Equal(genomes[0], Genome.Of(plants[0]));
        Assert.True(genomes[0].IsCloneOf(plants[0]));
        Assert.False(genomes[0].IsCloneOf(plants[1]));
    }

    [Fact]
    public void Sow_PlantsAnExactClone_ThatGrowsLikeASeed()
    {
        var sim = new Simulation(Farm(Center), seed: 2);
        for (int i = 0; i < 300; i++) sim.Step();
        var mother = AnyPlant(sim);
        var genome = Genome.Of(mother);
        var map = sim.Map;
        var (x, y) = Enumerable.Range(0, map.Size * map.Size)
            .Select(k => ((k % map.Size + 0.5) * map.TileSize, (k / map.Size + 0.5) * map.TileSize))
            .First(p => sim.PlantProblem(p.Item1, p.Item2) == null);
        int population = sim.Population(0);
        var clone = sim.Sow(genome, x, y);
        Assert.Contains(clone, sim.Creatures);
        Assert.Equal(population + 1, sim.Population(0));
        Assert.True(genome.IsCloneOf(clone));
        Assert.True(clone.Landed);
        Assert.Equal(0, clone.PlantSize);
        for (int i = 0; i < 300 && !clone.Dead; i++) sim.Step();
        Assert.True(clone.Dead || clone.PlantSize > 0, "no creció");
        Assert.True(genome.IsCloneOf(clone)); // crecer no le cambia los genes

        var water = Enumerable.Range(0, map.Size * map.Size)
            .Select(k => ((k % map.Size + 0.5) * map.TileSize, (k / map.Size + 0.5) * map.TileSize))
            .First(p => sim.UnderWater(p.Item1, p.Item2));
        Assert.Throws<InvalidOperationException>(() => sim.Sow(genome, water.Item1, water.Item2));
    }

    [Fact]
    public void Uproot_ThenReplant_KeepsThePlantAsItWas()
    {
        var sim = new Simulation(Farm(Center), seed: 2);
        for (int i = 0; i < 300; i++) sim.Step();
        var map = sim.Map;
        var p = AnyPlant(sim);
        double size = p.PlantSize;
        int population = sim.Population(0), onTile = sim.PlantsOnTile(p.TileX, p.TileY);
        var (oldX, oldY) = (p.TileX, p.TileY);

        sim.Uproot(p);
        Assert.DoesNotContain(p, sim.Creatures);
        Assert.Equal(population - 1, sim.Population(0));
        Assert.Equal(onTile - 1, sim.PlantsOnTile(oldX, oldY));
        Assert.False(sim.CanUproot(p));

        // Dónde no: en el agua y donde ya no caben más.
        var tiles = Enumerable.Range(0, map.Size * map.Size).Select(k => (X: k % map.Size, Y: k / map.Size)).ToList();
        (double, double) Mid((int X, int Y) t) => ((t.X + 0.5) * map.TileSize, (t.Y + 0.5) * map.TileSize);
        var water = tiles.First(t => sim.UnderWater(Mid(t).Item1, Mid(t).Item2));
        Assert.Equal("En el agua no crece.", sim.PlantProblem(Mid(water).Item1, Mid(water).Item2));
        var full = tiles.First(t => !sim.UnderWater(Mid(t).Item1, Mid(t).Item2) && sim.PlantCapacity(t.X, t.Y) > 0 &&
                                    sim.PlantsOnTile(t.X, t.Y) >= sim.PlantCapacity(t.X, t.Y));
        Assert.NotNull(sim.PlantProblem(Mid(full).Item1, Mid(full).Item2));
        Assert.Throws<InvalidOperationException>(() => sim.Replant(p, Mid(full).Item1, Mid(full).Item2));

        var room = tiles.First(t => (t.X, t.Y) != (oldX, oldY) && !sim.UnderWater(Mid(t).Item1, Mid(t).Item2) &&
                                    sim.PlantsOnTile(t.X, t.Y) < sim.PlantCapacity(t.X, t.Y));
        var (x, y) = Mid(room);
        Assert.Null(sim.PlantProblem(x, y));
        int there = sim.PlantsOnTile(room.X, room.Y);
        sim.Replant(p, x, y);
        Assert.Contains(p, sim.Creatures);
        Assert.Equal(population, sim.Population(0));
        Assert.Equal(there + 1, sim.PlantsOnTile(room.X, room.Y));
        Assert.Equal((x, y, map.GroundLevel(x, y)), (p.X, p.Y, p.Z));
        Assert.True(p.Landed);
        Assert.Equal(size, p.PlantSize);
        Assert.True(double.IsNaN(p.HeightFactorCache)); // a otra altura: crece según el lugar nuevo
        Assert.Throws<InvalidOperationException>(() => sim.Replant(p, x, y)); // ya está plantada
        for (int i = 0; i < 50; i++) sim.Step();
        Assert.Equal(sim.HeightFactor(p), p.HeightFactorCache);
    }
}
