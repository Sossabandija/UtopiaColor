using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Deambular: memoria de comida (species.foodMemory) y gen de rumbo (species.wanderGene).</summary>
public class WanderTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    static bool WandersForFood(Creature c) =>
        !c.IsPlant && c.TopNeed == Need.Food && c.TargetKind == TargetKind.None && (c.Intent & Intent.Wander) != 0;

    [Fact]
    public void FoodMemory_TheyRememberWhereTheySawFood_AndGoBackThere()
    {
        var sim = new Simulation(OriginalWith("""
            { "species": [ { "name": "herbivoro", "foodMemory": { "days": 1, "bias": 1, "forgetTiles": 1 } },
                           { "name": "carnivoro", "foodMemory": { "days": 1, "bias": 1, "forgetTiles": 1 } } ] }
            """), 1);
        int buckets = sim.Config.Movement.TickBucketCount;
        double approach = 0;
        int steering = 0, sawFood = 0;
        var before = new Dictionary<Creature, double>();
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            foreach (var c in sim.Creatures)
            {
                if (c.IsPlant) continue;
                if (c.TopNeed == Need.Food && c.TargetKind == TargetKind.Creature)
                {
                    Assert.True(c.FoodMemoryTick >= 0, "vio comida y no la recuerda");
                    sawFood++;
                }
                if (!WandersForFood(c)) continue;
                // Recién en su turno: con bias 1, si recuerda algo (y no llegó ni se le olvidó), va hacia allá.
                if (sim.Tick % buckets == c.TickBucket)
                    Assert.True(c.WanderAction == 4 || c.FoodMemoryTick < 0 || c.WanderAction == 0, $"{c}: acción {c.WanderAction}");
                if (c.WanderAction == 4)
                {
                    double d = sim.Map.LoopDistance(c.X, c.Y, c.FoodMemory.X, c.FoodMemory.Y);
                    if (before.TryGetValue(c, out double prev))
                    {
                        approach += prev - d;
                        steering++;
                    }
                    before[c] = d;
                }
                else before.Remove(c);
            }
        }
        Assert.True(sawFood > 100);
        Assert.True(steering > 500, $"solo {steering} ticks yendo hacia lo recordado");
        Assert.True(approach / steering > 0.5, $"se acerca {approach / steering:0.00} px por tick"); // se acerca, no da vueltas
    }

    [Fact]
    public void WanderGene_TheyWanderTowardsTheirHeading()
    {
        // Todos con el gen en el borde del disco hacia +x (fuerza 1): al deambular siguen ese rumbo.
        var sim = new Simulation(OriginalWith("""
            { "genes": [ { "name": "rumbo", "shape": "disk", "boundary": "clamp" } ],
              "species": [
                { "name": "herbivoro", "wanderGene": "rumbo", "initialGenes": { "rumbo": [1, 0] },
                  "initialJitterByGene": { "rumbo": { "maxStep": 0 } } },
                { "name": "carnivoro", "wanderGene": "rumbo", "initialGenes": { "rumbo": [1, 0] },
                  "initialJitterByGene": { "rumbo": { "maxStep": 0 } } } ] }
            """), 1);
        double vx = 0, vy = 0;
        int n = 0;
        while (sim.Tick < sim.Config.World.TicksPerDay)
        {
            sim.Step();
            foreach (var c in sim.Creatures)
            {
                if (c.IsPlant || c.TargetKind != TargetKind.None || (c.Intent & Intent.Wander) == 0 || c.WanderAction != 5) continue;
                vx += c.Vx;
                vy += c.Vy;
                n++;
            }
        }
        Assert.True(n > 500, $"solo {n} ticks siguiendo su rumbo");
        Assert.True(vx / n > 1, $"velocidad media hacia +x {vx / n:0.00} px/tick");
        Assert.True(Math.Abs(vy / n) < 0.3 * vx / n, $"velocidad media en y {vy / n:0.00}");
    }

    [Fact]
    public void WanderGene_AtTheCenter_TheyWanderAtRandom()
    {
        // Fuerza 0 (el centro del disco): nunca siguen el rumbo.
        var sim = new Simulation(OriginalWith("""
            { "genes": [ { "name": "rumbo", "shape": "disk", "boundary": "clamp" } ],
              "species": [ { "name": "herbivoro", "wanderGene": "rumbo", "initialGenes": { "rumbo": [0, 0] },
                             "initialJitterByGene": { "rumbo": { "maxStep": 0 } } } ] }
            """), 1);
        for (int i = 0; i < 2000; i++)
        {
            sim.Step();
            Assert.DoesNotContain(sim.Creatures, c => !c.IsPlant && c.WanderAction == 5);
        }
    }

    [Fact]
    public void BreedCooldown_ParentsDoNotBreedAgainTooSoon()
    {
        var sim = new Simulation(OriginalWith("""
            { "species": [ { "name": "herbivoro", "breedCooldownDays": 0.5 }, { "name": "carnivoro", "breedCooldownDays": 0.5 } ] }
            """), 1);
        long cooldown = sim.Config.World.TicksPerDay / 2;
        var last = new Dictionary<Creature, long>();
        int births = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Mated) return;
            births++;
            foreach (var parent in new[] { e.Subject, e.Other! })
            {
                if (last.TryGetValue(parent, out long t)) Assert.True(sim.Tick - t >= cooldown, $"{parent} crió de nuevo a los {sim.Tick - t} ticks");
                last[parent] = sim.Tick;
                Assert.Equal(sim.Tick + cooldown, parent.BreedReadyTick);
            }
        };
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay) sim.Step();
        Assert.True(births > 20, $"solo {births} crías");
    }

    [Fact]
    public void IdleWander_ByDayWithNothingUrgent_TheyWander_AndRememberFood()
    {
        // Saciados mucho tiempo y sin poder criar: de día lo más urgente suele ser descansar. Con idleWander deambulan.
        var sim = new Simulation(OriginalWith("""
            { "species": [
                { "name": "herbivoro", "digestDays": 2, "breedCooldownDays": 5, "idleWander": {}, "sleep": {},
                  "foodMemory": { "days": 1 } },
                { "name": "carnivoro", "digestDays": 2, "breedCooldownDays": 5, "idleWander": {} } ],
              "world": { "forest": {} } }
            """), 1);
        int idle = 0, remembered = 0;
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            foreach (var c in sim.Creatures)
            {
                if (c.IsPlant || c.TopNeed != Need.Rest) continue;
                if (c.Needs[Need.Rest] >= 0.9)
                {
                    Assert.Equal(Intent.Wander, c.Intent);
                    Assert.False(c.Asleep);
                    Assert.Equal(TargetKind.None, c.TargetKind);
                    idle++;
                    if (c.FoodMemoryTick == sim.Tick) remembered++;
                }
                else Assert.NotEqual(Intent.Wander, c.Intent); // al atardecer y de noche, descansa o duerme como siempre
            }
        }
        Assert.True(idle > 1000, $"solo {idle} ticks deambulando sin nada que hacer");
        Assert.True(remembered > 10, $"solo {remembered} veces recordó comida deambulando");
    }

    [Fact]
    public void IdleWander_OnlyInItsSeasons()
    {
        // Estaciones de 1 día: invierno, verano. Deambulan sin nada que hacer solo en invierno (el día 1).
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "invierno" }, { "name": "verano" } ] },
              "species": [ { "name": "herbivoro", "digestDays": 0.5, "breedCooldownDays": 5, "idleWander": { "seasons": [ "invierno" ] } },
                           { "name": "carnivoro", "digestDays": 0.5, "breedCooldownDays": 5, "idleWander": { "seasons": [ "invierno" ] } } ] }
            """), 1);
        int summer = 0, winter = 0, summerIdle = 0;
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            int n = sim.Creatures.Count(c => !c.IsPlant && c.TopNeed == Need.Rest && c.Intent == Intent.Wander);
            if (sim.Day < 1) winter += n;
            else
            {
                summer += n;
                summerIdle += sim.Creatures.Count(c => !c.IsPlant && c.TopNeed == Need.Rest && c.Needs[Need.Rest] >= 0.9);
            }
        }
        Assert.True(winter > 100, $"solo {winter} en invierno");
        Assert.True(summerIdle > 100, $"solo {summerIdle} sin nada que hacer en verano"); // los había, pero no deambulan
        Assert.Equal(0, summer);
    }

    [Fact]
    public void Explore_TheyWalkToAFarPoint_OnlyByDay_AndFed()
    {
        var sim = new Simulation(OriginalWith("""
            { "species": [ { "name": "herbivoro", "explore": { "perDay": 40, "distanceTiles": 5, "minFood": 0.3 } },
                           { "name": "carnivoro", "explore": { "perDay": 40, "distanceTiles": 5, "minFood": 0.3 } } ] }
            """), 1);
        var start = new Dictionary<Creature, (double X, double Y)>();
        int exploring = 0, arrived = 0;
        double approach = 0;
        var before = new Dictionary<Creature, double>();
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            foreach (var c in sim.Creatures)
            {
                if (c.IsPlant) continue;
                if (c.TargetKind != TargetKind.Explore)
                {
                    if (start.Remove(c) && before.TryGetValue(c, out double last) && last <= 1.5 * sim.Map.TileSize) arrived++;
                    before.Remove(c);
                    continue;
                }
                exploring++;
                Assert.True(c.Needs[Need.Rest] >= 0.9, "de excursión de noche");
                // Comida 0,2: si otro cría con él, pierde 1/3 de su comida en ese tick y deja la excursión en el siguiente.
                Assert.True(c.Needs[Need.Food] >= 0.2 && c.Needs[Need.Water] >= 0.3, "de excursión con hambre o sed");
                Assert.NotEqual(Need.Safety, c.TopNeed);
                Assert.False(sim.UnderWater(c.TargetPoint.X, c.TargetPoint.Y));
                if (!start.ContainsKey(c))
                {
                    start[c] = (c.X, c.Y);
                    Assert.InRange(sim.Map.LoopDistance(c.X, c.Y, c.TargetPoint.X, c.TargetPoint.Y) / sim.Map.TileSize, 4.9, 5.1); // ya se movió un tick
                }
                double d = sim.Map.LoopDistance(c.X, c.Y, c.TargetPoint.X, c.TargetPoint.Y);
                if (before.TryGetValue(c, out double prev)) approach += prev - d;
                before[c] = d;
            }
        }
        Assert.True(exploring > 2000, $"solo {exploring} ticks de excursión");
        Assert.True(arrived > 10, $"solo {arrived} llegaron");
        Assert.True(approach / exploring > 1, $"se acercan {approach / exploring:0.00} px por tick");
    }

    static int Neighbors(Simulation sim, Creature c, double x, double y, double radiusTiles) =>
        sim.Creatures.Count(o => o != c && o.Species == c.Species && sim.Map.LoopDistance(x, y, o.X, o.Y) < radiusTiles * sim.Map.TileSize);

    [Fact]
    public void Explore_CrowdMin_OnlyTheCrowdedLeave_TowardFewerNeighbors()
    {
        var sim = new Simulation(OriginalWith("""
            { "species": [ { "name": "herbivoro", "explore": { "perDay": 40, "distanceTiles": 6, "minFood": 0.3, "crowdMin": 4,
                                                               "crowdRadiusTiles": 3, "towardEmpty": true } } ] }
            """), 1);
        var exploring = new HashSet<Creature>();
        int starts = 0, emptier = 0;
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            foreach (var c in sim.Creatures)
            {
                if (c.IsPlant) continue;
                if (c.TargetKind != TargetKind.Explore)
                {
                    exploring.Remove(c);
                    continue;
                }
                if (!exploring.Add(c)) continue;
                // Recién salió (un tick después de decidir): estaba amontonado, y va a donde hay menos de los suyos.
                starts++;
                Assert.True(Neighbors(sim, c, c.X, c.Y, 3.2) > 2, $"{c} salió con pocos cerca");
                if (Neighbors(sim, c, c.TargetPoint.X, c.TargetPoint.Y, 3) < Neighbors(sim, c, c.X, c.Y, 3)) emptier++;
            }
        }
        Assert.True(starts > 30, $"solo {starts} salidas");
        Assert.True(emptier > 0.8 * starts, $"solo {emptier} de {starts} van a donde hay menos");

        // Con un umbral imposible, nadie sale.
        var none = new Simulation(OriginalWith("""
            { "species": [ { "name": "herbivoro", "explore": { "perDay": 40, "minFood": 0.3, "crowdMin": 1000 } } ] }
            """), 1);
        for (int i = 0; i < 3000; i++)
        {
            none.Step();
            Assert.DoesNotContain(none.Creatures, c => c.TargetKind == TargetKind.Explore);
        }
    }

    [Fact]
    public void Explore_OnlyInItsSeasons()
    {
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "invierno" }, { "name": "verano" } ] },
              "species": [ { "name": "herbivoro", "explore": { "seasons": [ "verano" ], "perDay": 40, "minFood": 0.3 } } ] }
            """), 1);
        int winter = 0, summer = 0;
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            int n = sim.Creatures.Count(c => c.TargetKind == TargetKind.Explore);
            if (sim.Day < 1) winter += n;
            else summer += n;
        }
        Assert.Equal(0, winter);
        Assert.True(summer > 100, $"solo {summer} en verano");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    public void DigestMinFood_SatietyEndsWhenHungry(double minFood)
    {
        // Saciedad larga: sin tope, muchos mueren de hambre saciados; con tope 0,5, nadie está saciado con menos de 0,5.
        var sim = new Simulation(OriginalWith($$"""
            { "species": [ { "name": "carnivoro", "digestDays": 3, "digestMinFood": {{minFood.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } ] }
            """), 1);
        int starvedSated = 0, satedHungry = 0;
        sim.EventRaised += e =>
        {
            if (e.Type == SimEventType.Died && e.Cause == DeathCause.Starved && !e.Subject.IsPlant && sim.IsDigesting(e.Subject)) starvedSated++;
        };
        while (sim.Tick < 2 * sim.Config.World.TicksPerDay)
        {
            sim.Step();
            satedHungry += sim.Creatures.Count(c => !c.IsPlant && sim.IsDigesting(c) && c.Needs[Need.Food] < 0.5);
        }
        if (minFood == 0)
        {
            Assert.True(starvedSated > 0, "sin tope, ninguno murió de hambre saciado");
            Assert.True(satedHungry > 0);
        }
        else
        {
            Assert.Equal(0, starvedSated);
            Assert.Equal(0, satedHungry);
        }
    }

    [Theory]
    [InlineData("""{ "species": [ { "name": "herbivoro", "explore": { "distanceTiles": 0 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "explore": { "crowdMin": -1 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "explore": { "crowdRadiusTiles": 0 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "explore": { "perDay": -1 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "explore": { "seasons": [ "verano" ] } } ] }""")] // sin estaciones
    [InlineData("""{ "species": [ { "name": "planta", "explore": {} } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "digestMinFood": 1.5 } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "digestMinFood": 0.5 } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "breedCooldownDays": -1 } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "breedCooldownDays": 1 } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "idleWander": { "minRest": 1.5 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "idleWander": { "seasons": [ "verano" ] } } ] }""")] // sin estaciones
    [InlineData("""{ "species": [ { "name": "planta", "idleWander": {} } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "foodMemory": { "days": 0 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "foodMemory": { "bias": 1.5 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "foodMemory": { "forgetTiles": -1 } } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "foodMemory": {} } ] }""")]
    [InlineData("""{ "species": [ { "name": "herbivoro", "wanderGene": "no_existe" } ] }""")]
    [InlineData("""{ "genes": [ { "name": "rumbo", "shape": "polygon", "sides": 2 } ], "species": [ { "name": "herbivoro", "wanderGene": "rumbo" } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "wanderGene": "color" } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "foodChoice": "bestValue" } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "plant": { "harvest": { "ripenDays": 0 } } } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "plant": { "harvest": { "minRipeness": 1.5 } } } ] }""")]
    [InlineData("""{ "species": [ { "name": "planta", "plant": { "harvest": { "extraSeedChance": -0.1 } } } ] }""")]
    [InlineData("""{ "shop": { "fencePrice": -1 } }""")]
    [InlineData("""{ "shop": { "furrowPrice": -1 } }""")]
    [InlineData("""{ "shop": { "feedPortions": 0 } }""")]
    [InlineData("""{ "pen": { "capacityPerTile": -1 } }""")]
    [InlineData("""{ "world": { "furrows": { "minPlants": -1 } } }""")]
    [InlineData("""{ "world": { "furrows": { "crossSlots": -1 } } }""")]
    [InlineData("""{ "world": { "furrows": { "crossChance": 1.5 } } }""")]
    [InlineData("""{ "world": { "furrows": { "natural": { } } } }""")]
    [InlineData("""{ "world": { "fertility": { }, "furrows": { "natural": { "minTiles": 0 } } } }""")]
    [InlineData("""{ "world": { "fertility": { }, "furrows": { "natural": { "minTiles": 3, "maxTiles": 2 } } } }""")]
    [InlineData("""{ "world": { "fertility": { }, "furrows": { "natural": { "blobsPerFertileTile": -0.1 } } } }""")]
    public void Wander_Validation(string patch)
    {
        Assert.Throws<ConfigException>(() => OriginalWith(patch));
    }
}
