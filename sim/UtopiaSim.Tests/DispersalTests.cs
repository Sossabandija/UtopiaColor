using System.Globalization;
using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Gen triangular de dispersión: viento, fruto (con gen de dieta) y abrojo.</summary>
public class DispersalTests
{
    // Esquinas del triángulo: 0 fruto (arriba), 1 viento (abajo a la izquierda), 2 abrojo (abajo a la derecha).
    const string Fruit = "[0, 1]";
    const string Wind = "[-0.8660254, -0.5]";
    const string Burr = "[0.8660254, -0.5]";
    const string Center = "[0, 0]";

    static readonly string DispersalGene =
        """{ "name": "dispersion", "shape": "polygon", "sides": 3, "boundary": "clamp", "vertexNames": ["fruto", "viento", "abrojo"] }""";

    /// <summary>Original + gen de dispersión en las plantas (sin mutar), con los modos dados.</summary>
    static SimConfig WithDispersal(string start, string modes, int herbivores = 0, int carnivores = 0, string extra = "")
    {
        string json = $$"""
            { "genes": [ {{DispersalGene}} ],
              "species": [
                { "name": "planta", "initialGenes": { "dispersion": {{start}} },
                  "plant": { "dispersal": { "gene": "dispersion", {{modes}} } } },
                { "name": "herbivoro", "initialCount": {{herbivores}} },
                { "name": "carnivoro", "initialCount": {{carnivores}} } ]
              {{extra}} }
            """;
        var patched = JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")), SimConfig.ParseObject(json, "parche"));
        return SimConfig.FromJson((JsonObject)patched!, "parche");
    }

    /// <summary>Distancia promedio entre cada planta (ya plantada) y su madre, por cómo llegó.</summary>
    static Dictionary<SeedOrigin, double> MeanDistanceFromMother(Simulation sim, int ticks)
    {
        var mother = new Dictionary<int, (double X, double Y)>();
        sim.EventRaised += e =>
        {
            if (e.Type == SimEventType.Born && e.Subject.IsPlant) mother[e.Subject.Id] = (e.Other!.X, e.Other.Y);
        };
        for (int i = 0; i < ticks; i++) sim.Step();
        return sim.Creatures
            .Where(c => c.IsPlant && c.Landed && mother.ContainsKey(c.Id))
            .GroupBy(c => c.Origin)
            .ToDictionary(g => g.Key, g => g.Average(c => sim.Map.LoopDistance(c.X, c.Y, mother[c.Id].X, mother[c.Id].Y)));
    }

    [Fact]
    public void Wind_CarriesSeedsFarther()
    {
        var wind = new Simulation(WithDispersal(Wind, """ "wind": { "maxRangeFactor": 4 } """), seed: 3);
        // Sin bloque "wind": todas las semillas son normales.
        var normal = new Simulation(WithDispersal(Wind, """ "exponent": 2 """), seed: 3);

        var dw = MeanDistanceFromMother(wind, 1500);
        var dn = MeanDistanceFromMother(normal, 1500);

        Assert.True(dw.ContainsKey(SeedOrigin.Wind));
        Assert.False(dn.ContainsKey(SeedOrigin.Wind));
        double ratio = dw[SeedOrigin.Wind] / dn[SeedOrigin.Parent];
        Assert.InRange(ratio, 2.5, 5); // ~4 veces más lejos (un poco menos: el viento a veces da la vuelta al toro)
    }

    [Fact]
    public void Weights_DecideHowOftenEachModeIsUsed()
    {
        var sim = new Simulation(WithDispersal(Center, """ "wind": { "maxRangeFactor": 2 } """), seed: 5);
        for (int i = 0; i < 1500; i++) sim.Step();
        long wind = sim.Stats.Dispersal[0, (int)DispersalCounter.SeedsWind];
        long normal = sim.Stats.Dispersal[0, (int)DispersalCounter.SeedsParent];
        // En el centro cada esquina pesa 1/3: un tercio de las reproducciones es por viento.
        Assert.InRange((double)wind / (wind + normal), 0.28, 0.39);
        Assert.Equal(sim.Stats.Births[0], wind + normal);
    }

    /// <summary>Plantas en la esquina del fruto y 26 herbívoros con dieta fija (0 folívoro, 1 frugívoro), sin carnívoros.</summary>
    static SimConfig WithFruit(double diet, double fruitCalories = 0.5, string fruitExtra = "")
    {
        string x = (2 * diet - 1).ToString(CultureInfo.InvariantCulture);
        string cal = fruitCalories.ToString(CultureInfo.InvariantCulture);
        string json = $$"""
            { "genes": [ {{DispersalGene}}, { "name": "dieta", "shape": "polygon", "sides": 2, "boundary": "clamp" } ],
              "species": [
                { "name": "planta", "initialGenes": { "dispersion": {{Fruit}} },
                  "plant": { "dispersal": { "gene": "dispersion",
                    "fruit": { "maxSeeds": 4, "calories": {{cal}}, "maxColorDistance": 2, "transitDays": 0.05, "maxOnPlant": 3 {{fruitExtra}} } } } },
                { "name": "herbivoro", "dietGene": "dieta", "initialGenes": { "dieta": [{{x}}] }, "initialJitter": { "maxStep": 0 } },
                { "name": "carnivoro", "initialCount": 0 } ] }
            """;
        var patched = JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")), SimConfig.ParseObject(json, "parche"));
        return SimConfig.FromJson((JsonObject)patched!, "parche");
    }

    static long Count(Simulation sim, DispersalCounter counter) => sim.Stats.Dispersal[0, (int)counter];

    // ------------------------------------------------------------------ epigenética de la dieta (species.dietEpigenetics)

    /// <summary>Herbívoros generalistas (dieta 0,7: comen frutos y, si no hay, plantas enteras) con dietEpigenetics de fuerza 0,5.</summary>
    static Simulation DietImprinting(bool diploid)
    {
        var config = WithFruit(diet: 0.7);
        config.Species[1].InitialCount = 60;
        config.Species[1].DietEpigenetics = new DietEpigeneticsConfig { Strength = 0.5 };
        if (diploid) config.Species[1].Diploid = new DiploidConfig();
        return new Simulation(config, seed: 2);
    }

    static Vec2 DietTarget(Simulation sim, int g, bool fruit) => ((PolygonSpace)sim.Genes[g].Space).Vertices[fruit ? 1 : 0];

    [Fact]
    public void DietEpigenetics_BabyDietMovesTowardTheMothersLastMeal_ForOneGeneration()
    {
        // Un solo padre y sin mutación de dieta: la cría nace con la dieta que hereda corrida la mitad hacia 1 si su madre
        // comió fruto al último, o hacia 0 si comió una planta entera. Lo que hereda (y pasará a las suyas) es la dieta de la
        // madre sin su propio corrimiento (DietEpigeneticBase).
        var sim = DietImprinting(diploid: false);
        int g = sim.Creatures.First(c => !c.IsPlant).Def.DietGeneIndex;
        var space = (PolygonSpace)sim.Genes[g].Space;
        // Las iniciales, como si hubieran nacido corridas: muestran dieta 0,75 y heredan 0,7.
        foreach (var c in sim.Creatures.Where(c => !c.IsPlant))
        {
            c.DietEpigeneticBase = c.Genes[g];
            c.Genes[g] = new Vec2(0.5, 0);
        }
        int fruitMothers = 0, wholeMothers = 0, fromShiftedMother = 0;
        sim.EventRaised += e =>
        {
            if (e.Type is SimEventType.Ate or SimEventType.AteFruit && e.Subject.Def.Name == "herbivoro")
                Assert.Equal(e.Type == SimEventType.AteFruit, e.Subject.LastMealFruit);
            if (e.Type != SimEventType.Born || e.Subject.Def.Name != "herbivoro") return;
            var mother = (Creature)e.Other!;
            var baby = e.Subject;
            var inherited = mother.DietEpigeneticBase ?? mother.Genes[g];
            if (mother.LastMealFruit is bool fruit)
            {
                var expected = inherited + (DietTarget(sim, g, fruit) - inherited) * 0.5;
                Assert.Equal(expected.X, baby.Genes[g].X, 9);
                Assert.Equal(inherited, baby.DietEpigeneticBase);
                Assert.Equal(space.LinePosition(baby.Genes[g]) - space.LinePosition(inherited), baby.DietImprint, 9);
                Assert.Equal(fruit, baby.DietImprint > 0);
                if (fruit) fruitMothers++;
                else wholeMothers++;
            }
            else
            {
                Assert.Equal(inherited, baby.Genes[g]);
                Assert.Null(baby.DietEpigeneticBase);
            }
            if (mother.DietEpigeneticBase is { } b && b != mother.Genes[g]) fromShiftedMother++;
        };
        for (int i = 0; i < 4 * sim.Config.World.TicksPerDay && (fruitMothers < 3 || wholeMothers < 3 || fromShiftedMother < 1); i++)
            sim.Step();
        Assert.True(fruitMothers >= 3 && wholeMothers >= 3, $"crías de madres que comieron fruto {fruitMothers}, planta {wholeMothers}");
        Assert.True(fromShiftedMother >= 1, "ninguna cría de una madre corrida");
        Assert.Null(sim.Creatures.First(c => c.IsPlant).LastMealFruit);
    }

    [Fact]
    public void DietEpigenetics_Diploid_ShiftsWhatShows_NotTheAlleles()
    {
        // Con dos padres, hacia el promedio de lo que comieron; se corre la dieta que se expresa y los alelos quedan iguales.
        var sim = DietImprinting(diploid: true);
        int g = sim.Creatures.First(c => !c.IsPlant).Def.DietGeneIndex;
        var space = sim.Genes[g].Space;
        int imprinted = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born || e.Subject.Def.Name != "herbivoro") return;
            var baby = e.Subject;
            var mother = (Creature)e.Other!;
            var father = sim.Creatures.Single(c => c.Id == (baby.ParentA == mother.Id ? baby.ParentB : baby.ParentA));
            Allele a = baby.Alleles![2 * g], b = baby.Alleles[2 * g + 1];
            var shown = Allele.Express(space, a, b, Expression.Dominance);
            var targets = new[] { mother.LastMealFruit, father.LastMealFruit }
                .Where(f => f != null).Select(f => DietTarget(sim, g, f!.Value)).ToList();
            var expected = targets.Count == 0 ? shown
                : shown + ((targets.Count == 2 ? space.Blend(targets[0], targets[1]) : targets[0]) - shown) * 0.5;
            Assert.Equal(expected.X, baby.Genes[g].X, 9);
            Assert.Null(baby.DietEpigeneticBase);
            // Los alelos son los de los padres, sin correr (dieta sin mutación).
            Assert.Contains(a.Value, mother.Alleles!.Select(x => x.Value).Concat(father.Alleles!.Select(x => x.Value)));
            Assert.Contains(b.Value, mother.Alleles!.Select(x => x.Value).Concat(father.Alleles!.Select(x => x.Value)));
            if (targets.Count > 0 && baby.DietImprint != 0) imprinted++;
        };
        for (int i = 0; i < 4 * sim.Config.World.TicksPerDay && imprinted < 5; i++) sim.Step();
        Assert.True(imprinted >= 5, $"solo {imprinted} crías corridas");
    }

    // ------------------------------------------------------------------ qué comer (species.foodChoice)

    /// <summary>
    /// Un herbívoro con hambre y dieta 0,04 (un fruto le da 0,02 calorías); a <paramref name="fruitTiles"/> casillas, una
    /// planta con frutos que no puede comerse entera (fuera de su etapa) y, si hay <paramref name="wholeTiles"/>, otra sin
    /// frutos que sí, al otro lado. Devuelve a cuál va (null si a ninguna en tres turnos de re-buscar).
    /// </summary>
    static (Creature? Target, Creature Fruiting, Creature? Whole, Simulation Sim) FoodTarget(
        FoodChoice choice, double fruitTiles, double? wholeTiles)
    {
        var config = WithFruit(diet: 0.04);
        config.Species[0].InitialCount = wholeTiles == null ? 1 : 2;
        config.Species[1].InitialCount = 1;
        config.Species[1].FoodChoice = choice;
        var sim = new Simulation(config, seed: 2);
        var plants = sim.Creatures.Where(c => c.IsPlant).ToList();
        var herb = sim.Creatures.Single(c => !c.IsPlant);
        double tile = sim.Map.TileSize, halfWidth = sim.Config.Predation.HalfWidth, stage = sim.PreferredStage(herb);
        int color = sim.MatchGene!.Index;
        foreach (var p in plants) p.Genes[color] = herb.Genes[color];
        var fruiting = plants[0];
        fruiting.PlantSize = stage > 0.5 ? stage - 2.2 * halfWidth : stage + 2.2 * halfWidth; // fuera de su ventana
        fruiting.Fruits = 3;
        (fruiting.X, fruiting.Y) = (sim.Map.Wrap(herb.X + fruitTiles * tile), herb.Y);
        Assert.False(sim.CanEat(herb, fruiting));
        Assert.True(sim.CanEatFruit(herb, fruiting));
        Creature? whole = null;
        if (wholeTiles is double w)
        {
            whole = plants[1];
            whole.PlantSize = stage;
            whole.Fruits = 0;
            (whole.X, whole.Y) = (sim.Map.Wrap(herb.X - w * tile), herb.Y);
            Assert.True(sim.CanEat(herb, whole));
        }
        for (int i = 0; i < 3 * sim.Config.Movement.TickBucketCount; i++)
        {
            Array.Fill(herb.Needs, 1.0);
            herb.Needs[Need.Food] = 0.3;
            sim.Step();
            if (herb.TargetCreature != null) break;
        }
        return (herb.TargetCreature, fruiting, whole, sim);
    }

    [Fact]
    public void FoodChoice_BestValue_GoesForTheWholePlant_NotTheTinyFruitNextToIt()
    {
        var nearest = FoodTarget(FoodChoice.Nearest, fruitTiles: 1, wholeTiles: 4);
        Assert.Same(nearest.Fruiting, nearest.Target); // lo más cercano, aunque le dé 0,02
        var best = FoodTarget(FoodChoice.BestValue, fruitTiles: 1, wholeTiles: 4);
        Assert.Same(best.Whole, best.Target);
    }

    [Theory]
    [InlineData(0.5, true)]  // a la mitad de la distancia en que el fruto paga el camino: va
    [InlineData(2.0, false)] // al doble: gastaría más de lo que le da
    public void FoodChoice_BestValue_OnlyGoesIfTheMealPaysTheWalk(double timesBreakEven, bool goes)
    {
        // La comida que pierde por px caminando: needRates de comida × rateScale por tick, a su velocidad con comida 0,3.
        var probe = FoodTarget(FoodChoice.Nearest, fruitTiles: 1, wholeTiles: null);
        var cfg = probe.Sim.Config;
        var herb = cfg.Species[1];
        var m = cfg.Movement;
        double speed = m.Accel * herb.Speed * (1 - m.HungerSpeedPenalty * 0.3) * m.Friction / (1 - m.Friction);
        double costPerPx = herb.NeedRates![Need.Food] * cfg.Needs.RateScale / speed;
        double breakEvenTiles = 0.5 * 0.04 / costPerPx / probe.Sim.Map.TileSize;
        Assert.InRange(2 * breakEvenTiles, 0.5, m.VisionTiles - 1); // lo ve en los dos casos

        var nearest = FoodTarget(FoodChoice.Nearest, timesBreakEven * breakEvenTiles, wholeTiles: null);
        Assert.Same(nearest.Fruiting, nearest.Target); // nearest va igual
        var best = FoodTarget(FoodChoice.BestValue, timesBreakEven * breakEvenTiles, wholeTiles: null);
        Assert.Equal(goes, best.Target == best.Fruiting);
        if (!goes) Assert.Null(best.Target);
    }

    [Fact]
    public void Frugivore_EatsFruitWithoutKilling_AndCarriesTheSeeds()
    {
        var sim = new Simulation(WithFruit(diet: 1), seed: 2);
        int fruitMeals = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.AteFruit) return;
            fruitMeals++;
            Assert.False(e.Other!.Dead); // la planta sigue viva
        };
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();

        Assert.True(fruitMeals > 20, $"solo {fruitMeals} frutos comidos");
        Assert.Equal(fruitMeals, Count(sim, DispersalCounter.FruitsEaten));
        Assert.Equal(0, sim.Stats.Deaths[0, (int)DeathCause.Eaten]); // un frugívoro puro no come plantas enteras
        Assert.Equal(0, Count(sim, DispersalCounter.SeedsDigested));  // y no destruye semillas
        Assert.True(Count(sim, DispersalCounter.SeedsGut) > 0);
        Assert.Contains(sim.Creatures, c => c.IsPlant && c.Origin == SeedOrigin.Gut);
    }

    [Fact]
    public void Folivore_NeverEatsFruit()
    {
        var sim = new Simulation(WithFruit(diet: 0), seed: 2);
        for (int i = 0; i < sim.Config.World.TicksPerDay / 2; i++) sim.Step();
        Assert.Equal(0, Count(sim, DispersalCounter.FruitsEaten));
        Assert.True(sim.Stats.Deaths[0, (int)DeathCause.Eaten] > 0);
    }

    [Fact]
    public void PlantEatenWhole_ItsFruitsAreLost()
    {
        var sim = new Simulation(WithFruit(diet: 0), seed: 2);
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();
        Assert.True(Count(sim, DispersalCounter.FruitsLostWithPlant) > 0);
        Assert.Equal(0, Count(sim, DispersalCounter.SeedsGut));
        Assert.All(sim.Creatures.Where(c => !c.IsPlant), c => Assert.Equal(0, c.SeedsInGut));
    }

    [Fact]
    public void SwallowedWithPlant_EvenAFolivoreCarriesSeeds_WithMinSeedSurvival()
    {
        var sim = new Simulation(WithFruit(diet: 0, fruitExtra: """, "onPlantEaten": "swallowed", "minSeedSurvival": 0.5"""), seed: 2);
        for (int i = 0; i < 2 * sim.Config.World.TicksPerDay; i++) sim.Step();
        Assert.Equal(0, Count(sim, DispersalCounter.FruitsLostWithPlant));
        Assert.True(Count(sim, DispersalCounter.FruitsEaten) > 0); // se los tragó con la planta
        long digested = Count(sim, DispersalCounter.SeedsDigested);
        long passed = sim.Creatures.Where(c => !c.IsPlant).Sum(c => (long)c.SeedsInGut) + Count(sim, DispersalCounter.SeedsGut);
        Assert.True(digested + passed > 50, $"muy pocas semillas tragadas: {digested + passed}");
        Assert.InRange((double)digested / (digested + passed), 0.35, 0.65); // dieta 0: sobrevive minSeedSurvival
    }

    /// <summary>
    /// Una planta en la esquina del fruto (tamaño 0,5, comestible) con 3 frutos y, al lado, un herbívoro folívoro con hambre.
    /// Avanza hasta que se la come entera.
    /// </summary>
    static (Simulation Sim, Creature Plant, Creature Herb) FolivoreEatsAFruitingPlant(string fruitExtra)
    {
        var config = WithFruit(diet: 0, fruitExtra: fruitExtra);
        config.Species[0].InitialCount = 1;
        config.Species[1].InitialCount = 1;
        var sim = new Simulation(config, seed: 2);
        var plant = sim.Creatures.Single(c => c.IsPlant);
        var herb = sim.Creatures.Single(c => !c.IsPlant);
        plant.Genes[plant.Def.DispersalGeneIndex] = new Vec2(0, 1); // justo en la esquina del fruto
        plant.PlantSize = 0.5;
        plant.Fruits = 3;
        herb.Genes[sim.MatchGene!.Index] = plant.Genes[sim.MatchGene.Index];
        (herb.X, herb.Y) = (plant.X + 0.3 * sim.Map.TileSize, plant.Y);
        for (int i = 0; i < 600 && !plant.Dead; i++)
        {
            Array.Fill(herb.Needs, 1.0);
            herb.Needs[Need.Food] = 0.3;
            sim.Step();
        }
        Assert.True(plant.Dead, "no se la comió");
        return (sim, plant, herb);
    }

    [Theory]
    [InlineData(0.0, true, true, true)]   // sin defensa: se come entera en cualquier parte del gen
    [InlineData(1.0, true, true, false)]  // con defensa 1: la ventana se angosta en la especialización
    public void SpecializedDefense_SpecializedPlantsAreHarderToEatWhole(double defense, bool center, bool s04, bool s055)
    {
        var config = WithFruit(diet: 0.5);
        config.Species[0].Plant!.Dispersal!.SpecializedDefense = defense;
        config.Species[0].InitialCount = 1;
        config.Species[1].InitialCount = 1;
        var sim = new Simulation(config, seed: 2);
        var plant = sim.Creatures.Single(c => c.IsPlant);
        var herb = sim.Creatures.Single(c => !c.IsPlant);
        herb.Genes[sim.MatchGene!.Index] = plant.Genes[sim.MatchGene.Index]; // mismo color: ventana completa
        double halfWidth = sim.Config.Predation.HalfWidth;
        plant.PlantSize = sim.PreferredStage(herb) + 0.5 * halfWidth; // a media ventana del centro
        plant.Fruits = 1;
        var v = ((PolygonSpace)sim.Genes[plant.Def.DispersalGeneIndex].Space).Vertices;

        bool EdibleAt(Vec2 dispersal, double expectedSpecialization)
        {
            plant.Genes[plant.Def.DispersalGeneIndex] = dispersal;
            Assert.Equal(expectedSpecialization, sim.Specialization(plant), 6);
            Assert.True(sim.CanEatFruit(herb, plant)); // el fruto se come igual
            return sim.CanEat(herb, plant);
        }
        Assert.Equal(center, EdibleAt((v[0] + v[1] + v[2]) * (1.0 / 3), 0));
        Assert.Equal(s04, EdibleAt(v[0] * 0.6 + v[1] * 0.2 + v[2] * 0.2, 0.4)); // ventana × 0,6: alcanza
        Assert.Equal(s055, EdibleAt(v[2] * 0.7 + v[0] * 0.15 + v[1] * 0.15, 0.55)); // ventana × 0,45: no alcanza
    }

    [Theory]
    [InlineData(0.0, 0.0, true, true)]   // apagado: la especializada se come igual que la del centro
    [InlineData(1.0, 0.0, false, true)]  // solo entera: su rango de color se angosta, el de sus frutos no
    [InlineData(0.0, 1.0, true, false)]  // solo frutos
    [InlineData(1.0, 1.0, false, false)]
    public void SpecializedColorNarrowing_SpecializedPlantsNeedACloserColor(double whole, double fruit, bool wholeOk, bool fruitOk)
    {
        var config = WithFruit(diet: 0.5);
        var d = config.Species[0].Plant!.Dispersal!;
        d.SpecializedColorNarrowing = whole;
        d.SpecializedFruitColorNarrowing = fruit;
        d.Fruit!.MaxColorDistance = 0.5;
        config.Species[0].InitialCount = 1;
        config.Species[1].InitialCount = 1;
        var sim = new Simulation(config, seed: 2);
        var plant = sim.Creatures.Single(c => c.IsPlant);
        var herb = sim.Creatures.Single(c => !c.IsPlant);
        int color = sim.MatchGene!.Index;
        plant.Genes[color] = new Vec2(0, 0);
        herb.Genes[color] = new Vec2(0.4, 0); // a 0,4 de color: ventana × (1 − 0,4 × 0,5)^4 ≈ 0,41
        Assert.Equal(0.4, sim.MatchGene.Space.Distance(plant.Genes[color], herb.Genes[color]), 9);
        plant.PlantSize = sim.PreferredStage(herb) + 0.3 * sim.Config.Predation.HalfWidth;
        plant.Fruits = 1;
        var v = ((PolygonSpace)sim.Genes[plant.Def.DispersalGeneIndex].Space).Vertices;

        // Sin especializar, se come entera y su fruto también.
        plant.Genes[plant.Def.DispersalGeneIndex] = (v[0] + v[1] + v[2]) * (1.0 / 3);
        Assert.True(sim.CanEat(herb, plant));
        Assert.True(sim.CanEatFruit(herb, plant));

        // Especialización 0,55: con narrowing 1 la distancia cuenta como 0,62 (ventana × 0,23 < 0,3; fruto: 0,62 > 0,5).
        plant.Genes[plant.Def.DispersalGeneIndex] = v[0] * 0.7 + v[1] * 0.15 + v[2] * 0.15;
        Assert.Equal(wholeOk, sim.CanEat(herb, plant));
        Assert.Equal(fruitOk, sim.CanEatFruit(herb, plant));
    }

    [Fact]
    public void SpecializedDefense_MustBeBetweenZeroAndOne()
    {
        var config = WithFruit(diet: 0.5);
        config.Species[0].Plant!.Dispersal!.SpecializedDefense = 1.5;
        Assert.Throws<ConfigException>(() => config.Validate());
    }

    [Fact]
    public void OnPlantEaten_Lost_Fall_Swallowed()
    {
        var (lost, _, _) = FolivoreEatsAFruitingPlant("");
        Assert.Equal(3, Count(lost, DispersalCounter.FruitsLostWithPlant));

        // Fall: cada fruto queda como una semilla normal donde estaba la planta.
        var (fall, plant, _) = FolivoreEatsAFruitingPlant(""", "onPlantEaten": "fall" """);
        Assert.Equal(0, Count(fall, DispersalCounter.FruitsLostWithPlant));
        var seeds = fall.Creatures.Where(c => c.IsPlant && c.ParentA == plant.Id).ToList();
        Assert.Equal(3, seeds.Count);
        Assert.All(seeds, c => Assert.Equal(SeedOrigin.Parent, c.Origin));

        // Swallowed: un folívoro (dieta 0) destruye todas las semillas...
        var (soft, _, softHerb) = FolivoreEatsAFruitingPlant(""", "onPlantEaten": "swallowed" """);
        Assert.Equal(3, Count(soft, DispersalCounter.FruitsEaten));
        Assert.Equal(12, Count(soft, DispersalCounter.SeedsDigested)); // 3 frutos × 4 semillas
        Assert.Equal(0, softHerb.SeedsInGut);
        // ...salvo que sean duras: una planta 100% fruto con seedToughness 1 las pasa todas.
        var (hard, _, hardHerb) = FolivoreEatsAFruitingPlant(""", "onPlantEaten": "swallowed", "seedToughness": 1""");
        Assert.Equal(0, Count(hard, DispersalCounter.SeedsDigested));
        Assert.Equal(12, hardHerb.SeedsInGut + Count(hard, DispersalCounter.SeedsGut));
    }

    [Fact]
    public void SeedSurvival_ToughnessGrowsWithFruitSpecialization_PlusTheDiet()
    {
        var sim = new Simulation(WithFruit(diet: 0, fruitExtra: """, "seedToughness": 0.6"""), seed: 2);
        var plant = sim.Creatures.First(c => c.IsPlant);
        var herb = sim.Creatures.First(c => !c.IsPlant);
        int g = plant.Def.DispersalGeneIndex, diet = herb.Def.DietGeneIndex;

        plant.Genes[g] = new Vec2(0, 1); // esquina del fruto: intensidad 1
        Assert.Equal(0.6, sim.SeedToughness(plant), 9);
        Assert.Equal(0.6, sim.SeedSurvival(herb, plant), 9);       // folívoro: solo la dureza
        herb.Genes[diet] = new Vec2(0, 0);                          // dieta 0,5
        Assert.Equal(0.8, sim.SeedSurvival(herb, plant), 9);       // 0,6 + 0,4 × 0,5

        plant.Genes[g] = Vec2.Zero; // centro: peso del fruto 1/3, intensidad (1/3)² = 1/9
        Assert.Equal(0.6 / 9, sim.SeedToughness(plant), 9);
    }

    [Fact]
    public void HalfDiet_DigestsAboutHalfTheSeeds()
    {
        // Fruto bien calórico, para que a una dieta 0.5 le convenga más que la planta entera.
        var sim = new Simulation(WithFruit(diet: 0.5, fruitCalories: 1.5), seed: 2);
        for (int i = 0; i < 2 * sim.Config.World.TicksPerDay; i++) sim.Step();
        long digested = Count(sim, DispersalCounter.SeedsDigested);
        long passed = sim.Creatures.Where(c => !c.IsPlant).Sum(c => (long)c.SeedsInGut) + Count(sim, DispersalCounter.SeedsGut);
        Assert.True(digested + passed > 100, $"muy pocas semillas comidas: {digested + passed}");
        Assert.InRange((double)digested / (digested + passed), 0.4, 0.6);
    }

    [Fact]
    public void UneatenFruit_FallsUnderTheMother()
    {
        var sim = new Simulation(WithDispersal(Fruit, """ "fruit": { "maxOnPlant": 2 } """), seed: 4);
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step(); // el tick 0 es medianoche: de noche casi no crecen
        Assert.True(Count(sim, DispersalCounter.FruitsFallen) > 0);
        Assert.Equal(sim.Stats.Births[0], Count(sim, DispersalCounter.SeedsParent));
        Assert.All(sim.Creatures.Where(c => c.IsPlant), c => Assert.InRange(c.Fruits, 0, 2));
    }

    const string BurrMode = """ "burr": { "maxSeeds": 4, "dropEveryDays": 0.03, "maxOnPlant": 2 } """;

    [Fact]
    public void Burrs_TravelWithAnimals_AndSowAwayFromTheMother()
    {
        var sim = new Simulation(WithDispersal(Burr, BurrMode, herbivores: 26), seed: 6);
        int burrSeeds = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born || e.Subject.Origin != SeedOrigin.Burr) return;
            burrSeeds++;
            // La semilla nace justo donde está el animal que lleva el abrojo.
            Assert.Contains(sim.Creatures, a => !a.IsPlant && a.X == e.Subject.X && a.Y == e.Subject.Y && a.BurrsCarried > 0);
        };
        var d = MeanDistanceFromMother(sim, sim.Config.World.TicksPerDay);

        Assert.True(Count(sim, DispersalCounter.BurrsAttached) > 10, $"solo {Count(sim, DispersalCounter.BurrsAttached)} abrojos pegados");
        Assert.Equal(burrSeeds, Count(sim, DispersalCounter.SeedsBurr));
        Assert.True(burrSeeds > 10);
        Assert.True(d[SeedOrigin.Burr] > 1.2 * d[SeedOrigin.Parent],
            $"abrojo {d[SeedOrigin.Burr]:0} px contra semilla normal {d[SeedOrigin.Parent]:0} px");
        Assert.All(sim.Creatures.Where(c => c.IsPlant), c => Assert.InRange(c.Burrs, 0, 2));
    }

    [Fact]
    public void Burrs_StickToCarnivoresToo()
    {
        var sim = new Simulation(WithDispersal(Burr, BurrMode, herbivores: 0, carnivores: 20), seed: 6);
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();
        Assert.True(Count(sim, DispersalCounter.BurrsAttached) > 0);
    }

    [Fact]
    public void Burrs_WithoutAnimals_Fall()
    {
        var sim = new Simulation(WithDispersal(Burr, BurrMode), seed: 6);
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();
        Assert.Equal(0, Count(sim, DispersalCounter.BurrsAttached));
        Assert.True(Count(sim, DispersalCounter.BurrsFallen) > 0);
    }

    [Fact]
    public void Dispersal_GeneNeedsThreeSides()
    {
        string json = """
            { "genes": [ { "name": "color", "shape": "disk" }, { "name": "linea", "shape": "polygon", "sides": 2 } ],
              "species": [ { "name": "p", "kind": "plant", "plant": { "dispersal": { "gene": "linea" } } } ] }
            """;
        var e = Assert.Throws<ConfigException>(() => SimConfig.Parse(json));
        Assert.Contains("3 lados", e.Message);
    }

    // ------------------------------------------------------------------ zona básica (specializeAt)

    [Fact]
    public void SpecializeAt_CenterIsBasic_CornersSpecializeMoreTowardTheCorner()
    {
        var sim = new Simulation(WithDispersal(Center, """ "specializeAt": 0.5, "wind": {}, "fruit": {}, "burr": {} """), seed: 1);
        var plant = sim.Creatures.First(c => c.IsPlant);
        int g = plant.Def.DispersalGeneIndex;
        var v = ((PolygonSpace)sim.Genes[g].Space).Vertices;
        (int Mode, double Strength) At(Vec2 p)
        {
            plant.Genes[g] = p;
            return sim.DispersalMode(plant);
        }

        Assert.Equal(-1, At(Vec2.Zero).Mode);
        Assert.Equal(-1, At((v[0] + v[1]) * 0.5).Mode); // punto medio de un lado: las dos esquinas pesan 0,5
        var corner = At(v[1]);
        Assert.Equal(1, corner.Mode);
        Assert.Equal(1, corner.Strength, 6);
        // Peso 0,75 en el fruto: a medio camino entre el borde de la zona básica (0,5) y la esquina.
        var half = At(v[0] * 0.75 + (v[1] + v[2]) * 0.125);
        Assert.Equal(0, half.Mode);
        Assert.Equal(0.5, half.Strength, 6);
    }

    [Fact]
    public void SpecializeAt_BasicPlantsDropNormalSeeds_SpecializedOnesAlwaysUseTheirCorner()
    {
        // En el centro siempre semilla normal (sin specializeAt, un tercio sería por viento).
        var basic = new Simulation(WithDispersal(Center, """ "specializeAt": 0.5, "wind": { "maxRangeFactor": 2 } """), seed: 5);
        for (int i = 0; i < 1500; i++) basic.Step();
        Assert.True(basic.Stats.Births[0] > 0);
        Assert.Equal(0, basic.Stats.Dispersal[0, (int)DispersalCounter.SeedsWind]);
        Assert.Equal(basic.Stats.Births[0], basic.Stats.Dispersal[0, (int)DispersalCounter.SeedsParent]);

        // Con peso 0,8 en el viento: siempre viento (sin specializeAt, 20% serían normales).
        var windy = new Simulation(WithDispersal("[-0.6062, -0.35]", """ "specializeAt": 0.5, "wind": { "maxRangeFactor": 2 } """), seed: 5);
        for (int i = 0; i < 1500; i++) windy.Step();
        Assert.True(windy.Stats.Births[0] > 0);
        Assert.Equal(windy.Stats.Births[0], windy.Stats.Dispersal[0, (int)DispersalCounter.SeedsWind]);
    }
}
