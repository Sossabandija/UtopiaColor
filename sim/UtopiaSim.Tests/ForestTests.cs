using System.Globalization;
using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Bosques y arbustos (world.forest), dormir en un lugar (species.sleep) y el alcance de las semillas.</summary>
public class ForestTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    static void RunUntilDay(Simulation sim, double day)
    {
        long end = (long)Math.Round(day * sim.Config.World.TicksPerDay);
        while (sim.Tick < end) sim.Step();
    }

    static bool LandTile(Simulation sim, int tx, int ty) =>
        !sim.UnderWater((tx + 0.5) * sim.Map.TileSize, (ty + 0.5) * sim.Map.TileSize);

    // ------------------------------------------------------------------ el bosque

    [Fact]
    public void Forest_CoversItsFractionOfTheLand_AndNeverWater()
    {
        var sim = new Simulation(OriginalWith("""{ "world": { "forest": { "fraction": 0.3 } } }"""), 1);
        int land = 0, forest = 0;
        for (int x = 0; x < sim.Map.Size; x++)
        {
            for (int y = 0; y < sim.Map.Size; y++)
            {
                if (!LandTile(sim, x, y))
                {
                    Assert.False(sim.IsForestTile(x, y));
                    continue;
                }
                land++;
                if (sim.IsForestTile(x, y)) forest++;
            }
        }
        Assert.Equal((int)Math.Round(0.3 * land), forest);
        Assert.NotEmpty(sim.Bushes);
        Assert.All(sim.Bushes, b => Assert.False(sim.UnderWater(b.X, b.Y)));
        Assert.All(sim.Bushes, b => Assert.Equal(sim.InForest(b.X, b.Y), b.InForest));
    }

    [Fact]
    public void Forest_DoesNotChangeTheStart()
    {
        var plain = new Simulation(Original(), 3);
        var wooded = new Simulation(OriginalWith("""{ "world": { "forest": {} } }"""), 3);
        Assert.False(plain.HasForest);
        Assert.Empty(plain.Bushes);
        Assert.True(wooded.HasForest);
        Assert.Equal(plain.Creatures.Select(c => (c.X, c.Y, c.Species)), wooded.Creatures.Select(c => (c.X, c.Y, c.Species)));
    }

    /// <summary>Un conejo y un zorro quietos, sin hambre ni sed; el conejo revisa su entorno en el próximo tick.</summary>
    static (Simulation Sim, Creature Rabbit, Creature Fox) RabbitAndFox(double forestVision)
    {
        var sim = new Simulation(OriginalWith($$"""
            { "world": { "forest": { "fraction": 0.3, "visionTiles": {{forestVision.ToString(CultureInfo.InvariantCulture)}} } },
              "species": [ { "name": "planta", "initialCount": 0 },
                           { "name": "herbivoro", "initialCount": 1 },
                           { "name": "carnivoro", "initialCount": 1 } ] }
            """), seed: 1);
        var rabbit = sim.Creatures.Single(c => c.Def.Name == "herbivoro");
        var fox = sim.Creatures.Single(c => c.Def.Name == "carnivoro");
        Array.Fill(rabbit.Needs, 1.0);
        Array.Fill(fox.Needs, 1.0);
        rabbit.TickBucket = (int)((sim.Tick + 1) % sim.Config.Movement.TickBucketCount);
        return (sim, rabbit, fox);
    }

    /// <summary>Una casilla de bosque y otra de tierra sin bosque 5 casillas al este.</summary>
    static ((double X, double Y) Forest, (double X, double Y) Open) ForestAndOpen(Simulation sim)
    {
        double t = sim.Map.TileSize;
        for (int x = 0; x < sim.Map.Size; x++)
        {
            for (int y = 0; y < sim.Map.Size; y++)
            {
                int ox = (x + 5) % sim.Map.Size;
                if (sim.IsForestTile(x, y) && LandTile(sim, ox, y) && !sim.IsForestTile(ox, y))
                    return (((x + 0.5) * t, (y + 0.5) * t), ((ox + 0.5) * t, (y + 0.5) * t));
            }
        }
        throw new InvalidOperationException("No hay bosque con tierra abierta a 5 casillas.");
    }

    [Theory]
    [InlineData(true)]  // el conejo en el bosque no ve al zorro afuera
    [InlineData(false)] // el conejo afuera no ve al zorro en el bosque
    public void InTheForest_TheyOnlySeeUpClose(bool rabbitInForest)
    {
        foreach (double vision in new[] { 3.0, 8.6 })
        {
            var (sim, rabbit, fox) = RabbitAndFox(vision);
            var (forest, open) = ForestAndOpen(sim);
            ((rabbit.X, rabbit.Y), (fox.X, fox.Y)) = rabbitInForest ? (forest, open) : (open, forest);
            Assert.Equal(rabbitInForest ? Math.Min(vision, 8.6) * sim.Map.TileSize : sim.VisionPx, sim.VisionOf(rabbit), 6);
            sim.Step();
            if (vision < 5) Assert.Null(rabbit.Predator); // a 5 casillas: con 3 de visión en el bosque no lo ve
            else Assert.Same(fox, rabbit.Predator);       // control: mismo lugar, sin bajar la visión
        }

        // De cerca (2 casillas) se ven igual.
        var (near, nearRabbit, nearFox) = RabbitAndFox(3);
        var (f, _) = ForestAndOpen(near);
        (nearRabbit.X, nearRabbit.Y) = f;
        (nearFox.X, nearFox.Y) = (near.Map.Wrap(f.X + 2 * near.Map.TileSize), f.Y);
        near.Step();
        Assert.Same(nearFox, nearRabbit.Predator);
    }

    [Fact]
    public void EachSpecies_CanHaveItsOwnForestVision()
    {
        var sim = new Simulation(OriginalWith("""
            { "world": { "forest": { "fraction": 0.3, "visionTiles": 3 } },
              "species": [ { "name": "planta", "initialCount": 0 },
                           { "name": "herbivoro", "initialCount": 1, "forestVisionTiles": 6 },
                           { "name": "carnivoro", "initialCount": 1, "forestVisionTiles": 4.5 } ] }
            """), seed: 1);
        var rabbit = sim.Creatures.Single(c => c.Def.Name == "herbivoro");
        var fox = sim.Creatures.Single(c => c.Def.Name == "carnivoro");
        Array.Fill(rabbit.Needs, 1.0);
        var (forest, open) = ForestAndOpen(sim);
        double t = sim.Map.TileSize;

        ((rabbit.X, rabbit.Y), (fox.X, fox.Y)) = (open, forest);
        Assert.Equal(4.5 * t, sim.VisionOf(fox), 6);
        Assert.Equal(sim.VisionPx, sim.VisionOf(rabbit), 6);
        // A 5 casillas: con su visión de 6 en el bosque, el conejo ve al zorro que está en el bosque (con 3 no lo vería).
        rabbit.TickBucket = (int)((sim.Tick + 1) % sim.Config.Movement.TickBucketCount);
        sim.Step();
        Assert.Same(fox, rabbit.Predator);
        ((rabbit.X, rabbit.Y), (fox.X, fox.Y)) = (forest, open);
        Assert.Equal(6 * t, sim.VisionOf(rabbit), 6);
    }

    [Fact]
    public void InTheForest_BurrowsCanBeCloser()
    {
        var sim = new Simulation(OriginalWith("""
            { "world": { "forest": { "fraction": 0.3 } },
              "species": [ { "name": "herbivoro", "burrows": { "count": 300, "minSpacingTiles": 12, "forestSpacingTiles": 2 } } ] }
            """), 1);
        var list = sim.Burrows;
        int inForest = list.Count(b => sim.InForest(b.X, b.Y));
        Assert.True(inForest > 3 * (list.Count - inForest), $"{inForest} en el bosque de {list.Count}");
        for (int i = 0; i < list.Count; i++)
        {
            // Cada una respeta, con las que ya estaban, la distancia de donde quedó.
            double spacing = (sim.InForest(list[i].X, list[i].Y) ? 2 : 12) * sim.Map.TileSize;
            for (int j = 0; j < i; j++)
                Assert.True(sim.Map.LoopDistance(list[i].X, list[i].Y, list[j].X, list[j].Y) >= spacing);
        }
    }

    // ------------------------------------------------------------------ dormir en un lugar

    /// <summary>original.json con bosques, arbustos de sobra y conejos que duermen en un lugar.</summary>
    static Simulation Sleepers(string sleep = "{}", ulong seed = 1) => new(OriginalWith($$"""
        { "world": { "forest": { "fraction": 0.3, "bushesPerForestTile": 0.3, "bushesPerOpenTile": 0.05, "bushCapacity": 4 } },
          "species": [ { "name": "herbivoro", "sleep": {{sleep}} } ] }
        """), seed);

    [Fact]
    public void AtNight_RabbitsSleepInBushesOrTheForest()
    {
        var sim = Sleepers();
        int h = sim.FindSpecies("herbivoro")!.Index;
        RunUntilDay(sim, 0.95); // ~23 h
        var rabbits = sim.Creatures.Where(c => c.Species == h).ToList();
        Assert.Contains(rabbits, c => c.Asleep && c.SleepPlace == SleepPlace.Bush);
        foreach (var c in rabbits.Where(c => c.Asleep))
        {
            Assert.NotEqual(SleepPlace.None, c.SleepPlace);
            Assert.True(sim.AtSleepPlace(c), $"{c} duerme en {c.SleepPlace} sin estar ahí");
            Assert.Equal(c.SleepPlace == SleepPlace.Bush, sim.InBush(c)); // dentro de su arbusto (el juego no lo dibuja)
        }
        Assert.DoesNotContain(rabbits, c => c.SleepPlace != SleepPlace.Bush && sim.InBush(c));
        // Fuera de su arbusto (a una casilla) ya no está en él, aunque lo tenga reclamado.
        var sleeper = rabbits.First(c => c.Asleep && c.SleepPlace == SleepPlace.Bush);
        double x = sleeper.X;
        sleeper.X = sim.Map.Wrap(x + sim.Map.TileSize);
        Assert.False(sim.InBush(sleeper));
        sleeper.X = x;
        Assert.All(sim.Bushes, b => Assert.InRange(b.Claims, 0, b.Capacity));
        Assert.DoesNotContain(rabbits, c => c.SleepPlace != SleepPlace.None && c.TopNeed != Need.Rest);

        // De día nadie duerme ni va a dormir.
        RunUntilDay(sim, 1.5);
        Assert.DoesNotContain(sim.Creatures, c => c.Asleep || c.SleepPlace != SleepPlace.None || sim.InBush(c));
        Assert.All(sim.Bushes, b => Assert.Equal(0, b.Claims));
    }

    [Fact]
    public void SleepingInABush_FoodAndWaterDoNotDrop()
    {
        var sim = Sleepers();
        RunUntilDay(sim, 0.95);
        var inBush = sim.Creatures.Where(c => c.Asleep && c.SleepPlace == SleepPlace.Bush).ToList();
        var outside = sim.Creatures.Where(c => c.Asleep && c.SleepPlace == SleepPlace.Open).ToList();
        Assert.NotEmpty(inBush);
        Assert.NotEmpty(outside);
        var before = sim.Creatures.ToDictionary(c => c, c => (Food: c.Needs[Need.Food], Water: c.Needs[Need.Water]));
        var stayed = inBush.ToHashSet(); // los que siguen dormidos en su arbusto en cada tick
        for (int i = 0; i < 20; i++)
        {
            sim.Step();
            stayed.RemoveWhere(c => !c.Asleep || c.SleepPlace != SleepPlace.Bush);
        }
        Assert.NotEmpty(stayed);
        foreach (var c in stayed)
            Assert.Equal(before[c], (c.Needs[Need.Food], c.Needs[Need.Water]));
        Assert.Contains(outside, c => c.Asleep && c.Needs[Need.Food] < before[c].Food); // afuera sí les baja
    }

    [Fact]
    public void SleepingInABush_WithDrainFactor_FoodAndWaterDropSlower()
    {
        var sim = Sleepers("""{ "drainFactor": 0.25 }""");
        RunUntilDay(sim, 0.95);
        var rates = sim.FindSpecies("herbivoro")!.Config.NeedRates!;
        var nc = sim.Config.Needs;
        var before = sim.Creatures.ToDictionary(c => c, c => (Food: c.Needs[Need.Food], Water: c.Needs[Need.Water]));
        var stayed = sim.Creatures.Where(c => c.Asleep && c.SleepPlace == SleepPlace.Bush).ToHashSet();
        const int ticks = 20;
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
            stayed.RemoveWhere(c => !c.Asleep || c.SleepPlace != SleepPlace.Bush);
        }
        Assert.NotEmpty(stayed);
        // Dormidos no hacen esfuerzo: el hambre ya corre a idleHungerFactor, y en el arbusto además a drainFactor.
        double food = ticks * 0.25 * rates[Need.Food] * nc.RateScale * nc.IdleHungerFactor;
        double water = ticks * 0.25 * rates[Need.Water] * nc.RateScale;
        foreach (var c in stayed)
        {
            Assert.Equal(food, before[c].Food - c.Needs[Need.Food], 9);
            Assert.Equal(water, before[c].Water - c.Needs[Need.Water], 9);
        }
    }

    [Fact]
    public void TooSleepy_TheySleepWhereTheyAre()
    {
        var sim = Sleepers("""{ "forceAt": 1 }""");
        for (int day = 0; day < 1; day++)
        {
            while (sim.Tick < 4500) // un día, revisando cada 100 ticks
            {
                for (int i = 0; i < 100; i++) sim.Step();
                // Con forceAt 1 nadie camina a dormir: se duerme al tiro donde esté (o ya estaba en su lugar).
                Assert.DoesNotContain(sim.Creatures, c => !c.Asleep && c.SleepPlace != SleepPlace.None);
            }
        }
    }

    [Fact]
    public void WithoutSleep_TheySleepWhereTheyAre_AsBefore()
    {
        var sim = new Simulation(OriginalWith("""{ "world": { "forest": {} } }"""), 1);
        RunUntilDay(sim, 0.95);
        Assert.DoesNotContain(sim.Creatures, c => c.Asleep || c.SleepPlace != SleepPlace.None);
        Assert.Contains(sim.Creatures, c => !c.IsPlant && c.TopNeed == Need.Rest);
    }

    /// <summary>Estaciones de 1 día, zorros que hibernan en 2 cuevas de 4 y duermen de noche en ellas, conejos que cavan.</summary>
    static Simulation Everything(ulong seed) => new(OriginalWith("""
        { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
          "world": { "forest": { "fraction": 0.3, "bushesPerForestTile": 0.2, "bushesPerOpenTile": 0.02, "bushCapacity": 3 } },
          "species": [
            { "name": "herbivoro", "sleep": {}, "burrows": { "count": 10, "capacity": 2, "dig": { "maxCount": 40 } } },
            { "name": "carnivoro", "sleep": { "places": [ "cave" ], "searchTiles": 100, "forceAt": 0 },
              "hibernation": { "season": "invierno", "wakeSeason": "primavera", "wakeDay": 1, "caves": 2, "capacity": 4 } } ] }
        """), seed);

    [Fact]
    public void Foxes_GoToSleepInTheirCaves()
    {
        var sim = Everything(1);
        RunUntilDay(sim, 0.99); // la primera noche, en verano
        var atCave = sim.Creatures.Where(c => c.Asleep && c.SleepPlace == SleepPlace.Cave).ToList();
        Assert.NotEmpty(atCave);
        Assert.All(atCave, c => Assert.True(sim.AtSleepPlace(c)));
        Assert.All(sim.Caves, cv => Assert.InRange(cv.NightClaims, 0, cv.Capacity));
        Assert.All(sim.Caves, cv => Assert.Equal(0, cv.Claims)); // nadie hiberna en verano
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    public void Claims_MatchWhoClaimed(ulong seed)
    {
        // Arbustos, madrigueras y cuevas: el cupo ocupado es siempre el de quienes los reclamaron, también al morir, al
        // derrumbarse una madriguera, al empezar a hibernar y al salir.
        var sim = Everything(seed);
        while (sim.Tick < 4 * sim.Config.World.TicksPerDay)
        {
            for (int i = 0; i < 150; i++) sim.Step();
            foreach (var b in sim.Bushes)
                Assert.Equal(sim.Creatures.Count(c => c.Bush == b), b.Claims);
            foreach (var b in sim.Burrows)
                Assert.Equal(sim.Creatures.Count(c => c.Burrow == b), b.Claims);
            foreach (var cv in sim.Caves)
            {
                Assert.Equal(sim.Creatures.Count(c => c.SleepCave == cv), cv.NightClaims);
                Assert.Equal(sim.Creatures.Count(c => c.Cave == cv) + cv.Sleepers.Count, cv.Claims);
            }
            foreach (var c in sim.Creatures)
            {
                Assert.Equal(c.SleepPlace == SleepPlace.Bush, c.Bush != null);
                Assert.Equal(c.SleepPlace == SleepPlace.Cave, c.SleepCave != null);
                if (c.SleepPlace == SleepPlace.Burrow) Assert.NotNull(c.Burrow);
            }
        }
    }

    [Fact]
    public void Capture_ReleasesItsBush()
    {
        var sim = Sleepers();
        RunUntilDay(sim, 0.95);
        var c = sim.Creatures.First(x => x.SleepPlace == SleepPlace.Bush);
        var bush = c.Bush!;
        int claims = bush.Claims;
        sim.Capture(c);
        Assert.Equal(claims - 1, bush.Claims);
        Assert.Null(c.Bush);
        Assert.Equal(SleepPlace.None, c.SleepPlace);
        Assert.False(c.Asleep);
    }

    // ------------------------------------------------------------------ semillas

    /// <summary>Distancia media (casillas) entre donde nace una semilla y donde cae, durante dos días.</summary>
    static double MeanSeedFlight(double rangeFactor)
    {
        var sim = new Simulation(OriginalWith($$"""{ "species": [ { "name": "planta", "plant": { "seedRangeFactor": {{rangeFactor.ToString(CultureInfo.InvariantCulture)}} } } ] }"""), 1);
        var flying = new List<(Creature C, double X, double Y)>();
        var distances = new List<double>();
        sim.EventRaised += e =>
        {
            if (e.Type == SimEventType.Born && e.Subject.IsPlant) flying.Add((e.Subject, e.Subject.X, e.Subject.Y));
        };
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                var (c, x, y) = flying[i];
                if (!c.Landed && !c.Dead) continue;
                if (c.Landed) distances.Add(sim.Map.LoopDistance(x, y, c.X, c.Y) / sim.Map.TileSize);
                flying.RemoveAt(i);
            }
        }
        Assert.True(distances.Count > 50, $"solo {distances.Count} semillas");
        return distances.Average();
    }

    [Fact]
    public void SeedRangeFactor_SeedsLandCloser()
    {
        double normal = MeanSeedFlight(1), half = MeanSeedFlight(0.5);
        Assert.InRange(half / normal, 0.35, 0.65);
    }

    // ------------------------------------------------------------------ validación

    [Theory]
    [InlineData("""{ "world": { "forest": { "fraction": 1.5 } } }""")]
    [InlineData("""{ "world": { "forest": { "bushCapacity": 0 } } }""")]
    [InlineData("""{ "world": { "forest": { "bushesPerForestTile": -1 } } }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "sleep": { "places": [] } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "sleep": { "places": [ "open" ] } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "sleep": { "forceAt": 2 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "sleep": { "drainFactor": -0.5 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "sleep": { "drainFactor": 1.5 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "sleep": {} } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "plant": { "seedRangeFactor": 0 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "burrows": { "forestSpacingTiles": -1 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "forestVisionTiles": -1 } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "forestVisionTiles": 3 } ] }""")]
    public void Forest_Validation(string patch)
    {
        Assert.Throws<ConfigException>(() => OriginalWith(patch));
    }
}
