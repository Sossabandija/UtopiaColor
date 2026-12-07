using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Surcos (world.furrows): lugares comunes (al menos minPlants, en todas las estaciones), el lugar de cruza y la cruza.</summary>
public class FurrowTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    const string NoAnimals = """[ { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ]""";

    /// <summary>Original con suelo fértil (2), cultivable (1) y estéril (0), sin animales.</summary>
    static SimConfig Soil(string furrows = "null") => OriginalWith($$"""
        { "world": { "fertility": { "fertile": 0.3, "sterile": 0.3 }, "furrows": {{furrows}} }, "species": {{NoAnimals}} }
        """);

    static List<(int X, int Y)> Tiles(Simulation sim) =>
        Enumerable.Range(0, sim.Map.Size).SelectMany(x => Enumerable.Range(0, sim.Map.Size).Select(y => (x, y))).ToList();

    /// <summary>Cinco puntos de la casilla: el centro (0) y uno en cada cuarto (1-4).</summary>
    static (double X, double Y) Spot(Simulation sim, (int X, int Y) t, int k)
    {
        double[] dx = [0.5, 0.25, 0.75, 0.25, 0.75], dy = [0.5, 0.25, 0.25, 0.75, 0.75];
        return ((t.X + dx[k]) * sim.Map.TileSize, (t.Y + dy[k]) * sim.Map.TileSize);
    }

    /// <summary>Una casilla que cumple <paramref name="where"/>, sin agua en sus cinco puntos y sin plantas.</summary>
    static (int X, int Y) DryEmptyTile(Simulation sim, Func<(int X, int Y), bool> where) => Tiles(sim).First(t =>
        where(t) && sim.PlantsOnTile(t.X, t.Y) == 0 && sim.CrossPlantsOnTile(t.X, t.Y) == 0 &&
        Enumerable.Range(0, 5).All(k => Spot(sim, t, k) is var (x, y) && !sim.UnderWater(x, y)));

    static (int Common, int Cross) Room(Simulation sim, (int X, int Y) t) => (sim.PlantCapacity(t.X, t.Y), sim.CrossSlots(t.X, t.Y));

    static Creature Sow(Simulation sim, Genome genome, (int X, int Y) t, int k)
    {
        var (x, y) = Spot(sim, t, k);
        return sim.Sow(genome, x, y);
    }

    static Creature SowCross(Simulation sim, Genome genome, (int X, int Y) t, int k)
    {
        var (x, y) = Spot(sim, t, k);
        return sim.SowInCrossSlot(genome, x, y);
    }

    static Genome AnyGenome(Simulation sim) => Genome.Of(sim.Creatures.First(c => c.IsPlant));

    [Fact]
    public void AFurrow_HoldsAtLeastTwo_PlusOneCrossSlot()
    {
        var sim = new Simulation(Soil(), seed: 4);
        (int X, int Y) Of(Soil s, (int X, int Y)? not = null) =>
            DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == s && t != not);
        var sterile = Of(UtopiaSim.Soil.Sterile);
        var cultivable = Of(UtopiaSim.Soil.Cultivable);
        var fertile = Of(UtopiaSim.Soil.Fertile);
        var rich = Of(UtopiaSim.Soil.Fertile, not: fertile);
        sim.SetTilledSlots(rich.X, rich.Y, 1); // 2 + 1 de tierra revuelta
        Assert.Equal(new[] { (0, 0), (1, 0), (2, 0), (3, 0) }, new[] { sterile, cultivable, fertile, rich }.Select(t => Room(sim, t)));

        foreach (var t in new[] { sterile, cultivable, fertile, rich }) sim.MakeFurrow(t.X, t.Y);
        Assert.Equal(new[] { (2, 1), (2, 1), (2, 1), (3, 1) }, new[] { sterile, cultivable, fertile, rich }.Select(t => Room(sim, t)));
        Assert.Equal(4, sim.FurrowCount);
        Assert.Equal(new[] { sterile, cultivable, fertile, rich }.Order(), sim.Furrows().Order());
        Assert.All(Tiles(sim).Where(t => !sim.IsFurrow(t.X, t.Y)), t => Assert.Equal(0, sim.CrossSlots(t.X, t.Y)));

        // Con otros valores en world.furrows.
        var other = new Simulation(Soil("""{ "minPlants": 3, "crossSlots": 2 }"""), seed: 4);
        other.MakeFurrow(sterile.X, sterile.Y);
        Assert.Equal((3, 2), Room(other, sterile));
    }

    [Fact]
    public void AFurrow_KeepsItsTwo_InEverySeason()
    {
        // Verano: lo del suelo; otoño 1 (2 en los cerros); invierno 0 (2 en los cerros). El surco asegura 2 + 1 siempre.
        var sim = new Simulation(OriginalWith($$"""
            { "world": { "ticksPerDay": 400, "fertility": { "fertile": 0.3, "sterile": 0.3 } }, "species": {{NoAnimals}},
              "seasons": { "lengthDays": 0.25, "list": [
                { "name": "verano" },
                { "name": "otoño", "maxPlantsPerTile": 1, "hillMaxPlantsPerTile": 2 },
                { "name": "invierno", "maxPlantsPerTile": 0, "hillMaxPlantsPerTile": 2 } ] } }
            """), seed: 6);
        var t = DryEmptyTile(sim, t => !sim.IsHillTile(t.X, t.Y) && sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Cultivable);
        var plain = DryEmptyTile(sim, u => u != t && !sim.IsHillTile(u.X, u.Y) && sim.SoilOf(u.X, u.Y) == UtopiaSim.Soil.Fertile);
        sim.MakeFurrow(t.X, t.Y);
        long season = sim.Config.World.TicksPerDay / 4;
        var seen = new List<((int, int), (int, int))>();
        for (int s = 0; s < 3; s++)
        {
            while (sim.Tick < s * season + 1) sim.Step();
            seen.Add((Room(sim, t), Room(sim, plain)));
        }
        Assert.Equal(new[] { ((2, 1), (2, 0)), ((2, 1), (1, 0)), ((2, 1), (0, 0)) }, seen);
    }

    [Fact]
    public void Sowing_FillsTheCommonSlots_NeverTheCrossSlot()
    {
        var sim = new Simulation(Soil(), seed: 4);
        var genome = AnyGenome(sim);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        Assert.Throws<InvalidOperationException>(() => SowCross(sim, genome, t, 0)); // sin surco no hay lugar de cruza
        Assert.Throws<InvalidOperationException>(() => Sow(sim, genome, t, 0));

        sim.MakeFurrow(t.X, t.Y);
        var a = Sow(sim, genome, t, 1);
        var b = Sow(sim, genome, t, 2);
        Assert.Equal(2, sim.PlantsOnTile(t.X, t.Y));
        var (x3, y3) = Spot(sim, t, 3);
        Assert.Contains("cruza", sim.PlantProblem(x3, y3));
        Assert.Throws<InvalidOperationException>(() => Sow(sim, genome, t, 3));
        Assert.True(sim.CrossSlotFree(t.X, t.Y));

        var cross = SowCross(sim, genome, t, 3);
        Assert.True(cross.InCrossSlot);
        Assert.False(a.InCrossSlot || b.InCrossSlot);
        Assert.Equal((2, 1), (sim.PlantsOnTile(t.X, t.Y), sim.CrossPlantsOnTile(t.X, t.Y)));
        Assert.False(sim.CrossSlotFree(t.X, t.Y));
        Assert.Throws<InvalidOperationException>(() => SowCross(sim, genome, t, 4));
        Assert.True(genome.IsCloneOf(cross));

        // Sacada, deja libre su lugar; plantada en otro lado, ocupa un lugar común.
        sim.Uproot(cross);
        Assert.False(cross.InCrossSlot);
        Assert.Equal((2, 0), (sim.PlantsOnTile(t.X, t.Y), sim.CrossPlantsOnTile(t.X, t.Y)));
        Assert.True(sim.CrossSlotFree(t.X, t.Y));
        var other = DryEmptyTile(sim, u => u != t && sim.SoilOf(u.X, u.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(other.X, other.Y);
        var (ox, oy) = Spot(sim, other, 0);
        sim.Replant(cross, ox, oy);
        Assert.False(cross.InCrossSlot);
        Assert.Equal((1, 0), (sim.PlantsOnTile(other.X, other.Y), sim.CrossPlantsOnTile(other.X, other.Y)));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    public void FallingSeeds_FillTheCommonSlots_OnlyCrossesTheCrossSlot(double crossChance)
    {
        // Surcos en todas las casillas estériles: ahí ahora caben 2 de las semillas que caen. El lugar de cruza solo lo
        // ocupa una hija de dos plantas de la casilla (con crossChance 0, nunca).
        var sim = new Simulation(Soil($$"""{ "crossChance": {{crossChance.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }"""), seed: 4);
        var furrows = Tiles(sim).Where(t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile && sim.FurrowProblem(t.X, t.Y) == null).ToList();
        foreach (var t in furrows) sim.MakeFurrow(t.X, t.Y);
        var crossed = new List<Creature>();
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born || !e.Subject.InCrossSlot) return;
            var c = e.Subject;
            var tile = sim.Map.TileOf(c.X, c.Y);
            Assert.True(sim.IsFurrow(tile.X, tile.Y));
            var parents = sim.Creatures.Where(p => p.Id == c.ParentA || p.Id == c.ParentB).ToList();
            Assert.Equal(2, parents.Count);
            Assert.All(parents, p => Assert.Equal(tile, sim.Map.TileOf(p.X, p.Y)));
            crossed.Add(c);
        };
        var common = new Dictionary<(int, int), int>();
        for (int i = 0; i < 3000; i++)
        {
            sim.Step();
            if (i % 100 != 99) continue;
            common.Clear();
            foreach (var c in sim.Creatures.Where(c => c.IsPlant && c.Landed && !c.InCrossSlot))
            {
                var key = sim.Map.TileOf(c.X, c.Y);
                common[key] = common.GetValueOrDefault(key) + 1;
            }
            Assert.All(furrows, t => Assert.InRange(common.GetValueOrDefault(t), 0, 2));
            Assert.All(furrows, t => Assert.InRange(sim.CrossPlantsOnTile(t.X, t.Y), 0, 1));
        }
        Assert.All(sim.Creatures.Where(c => c.InCrossSlot), c => Assert.Contains(c, crossed));
        Assert.True(furrows.Count(t => common.GetValueOrDefault(t) == 2) > 5,
            $"{furrows.Count(t => common.GetValueOrDefault(t) > 0)} de {furrows.Count} surcos con plantas");
        if (crossChance == 0) Assert.Empty(crossed);
        else Assert.NotEmpty(crossed); // hacen falta dos adultas en la misma casilla: al principio son pocas
    }

    [Fact]
    public void WhenTheSeasonAdmitsFewer_TheCrossPlantKeepsItsSlot()
    {
        // Verano: 2 + 1 de tierra revuelta = 3 comunes; otoño: 1 + 1 = 2, así que una de las tres se marchita.
        var sim = new Simulation(OriginalWith($$"""
            { "world": { "ticksPerDay": 400 }, "species": {{NoAnimals}},
              "seasons": { "lengthDays": 0.25, "list": [ { "name": "verano" }, { "name": "otoño", "maxPlantsPerTile": 1 } ] } }
            """), seed: 2);
        var genome = AnyGenome(sim);
        var t = DryEmptyTile(sim, t => !sim.IsHillTile(t.X, t.Y));
        sim.SetTilledSlots(t.X, t.Y, 1);
        sim.MakeFurrow(t.X, t.Y);
        Assert.Equal((3, 1), Room(sim, t));
        var common = Enumerable.Range(1, 3).Select(k => Sow(sim, genome, t, k)).ToList();
        var cross = SowCross(sim, genome, t, 4);

        while (sim.Tick < sim.Config.World.TicksPerDay / 4 + 1) sim.Step();
        Assert.Equal((2, 1), Room(sim, t));
        Assert.Equal(1, common.Count(p => p.Dead && p.CauseOfDeath == DeathCause.Withered));
        Assert.False(cross.Dead);
        Assert.Equal(1, sim.CrossPlantsOnTile(t.X, t.Y));
    }

    [Fact]
    public void TheCrossPlant_ShadesTheSeedlingsOfItsTile()
    {
        var sim = new Simulation(OriginalWith($$"""
            { "world": { "fertility": { "fertile": 0.3, "sterile": 0.3 } },
              "species": [ { "name": "planta", "plant": { "seedling": { "untilSize": 0.3, "shadeRiskPerDay": 0.5 } } },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 4);
        var genome = AnyGenome(sim);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(t.X, t.Y);
        var a = Sow(sim, genome, t, 1);
        Assert.Equal(0, sim.SeedlingRiskPerDay(a));
        var cross = SowCross(sim, genome, t, 2);
        Assert.Equal(0.5, sim.SeedlingRiskPerDay(a), 9);
        Assert.Equal(0.5, sim.SeedlingRiskPerDay(cross), 9);
    }

    [Fact]
    public void ADeadCrossPlant_FreesItsSlot()
    {
        // Brotes que se mueren enseguida.
        var sim = new Simulation(OriginalWith($$"""
            { "world": { "fertility": { "fertile": 0.3, "sterile": 0.3 } },
              "species": [ { "name": "planta", "plant": { "seedling": { "untilSize": 0.3, "riskPerDay": 100000 } } },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 4);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(t.X, t.Y);
        var cross = SowCross(sim, AnyGenome(sim), t, 0);
        for (int i = 0; i < 20 && !cross.Dead; i++) sim.Step();
        Assert.Equal(DeathCause.Seedling, cross.CauseOfDeath);
        Assert.Equal((0, 0), (sim.PlantsOnTile(t.X, t.Y), sim.CrossPlantsOnTile(t.X, t.Y)));
        Assert.True(sim.CrossSlotFree(t.X, t.Y));
    }

    [Fact]
    public void SoilFill_CountsTheCrossSlots()
    {
        var sim = new Simulation(Soil(), seed: 4);
        var genome = AnyGenome(sim);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        using var metrics = new SimMetrics(sim);
        Assert.True(double.IsNaN(metrics.Sample().SoilFill![(int)UtopiaSim.Soil.Sterile])); // en lo estéril no cabe nada
        sim.MakeFurrow(t.X, t.Y);
        Sow(sim, genome, t, 1);
        SowCross(sim, genome, t, 2);
        Assert.Equal(2.0 / 3, metrics.Sample().SoilFill![(int)UtopiaSim.Soil.Sterile], 9); // 2 plantas en 2 + 1 lugares
    }

    [Fact]
    public void Furrows_OnDryLandWithoutBuildings_AndUndoneOnlyWithoutPlants()
    {
        var sim = new Simulation(Soil(), seed: 4);
        var genome = AnyGenome(sim);
        var water = Tiles(sim).First(t => Spot(sim, t, 0) is var (x, y) && sim.UnderWater(x, y));
        Assert.Equal("En el agua no se puede hacer un surco.", sim.FurrowProblem(water.X, water.Y));
        Assert.Throws<InvalidOperationException>(() => sim.MakeFurrow(water.X, water.Y));

        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        Assert.Equal("Aquí no hay surco.", sim.RemoveFurrowProblem(t.X, t.Y));
        sim.MakeFurrow(t.X, t.Y);
        Assert.Equal("Ya hay un surco aquí.", sim.FurrowProblem(t.X, t.Y));
        // Del otro lado del borde del mapa es la misma casilla.
        Assert.Equal("Ya hay un surco aquí.", sim.FurrowProblem(t.X + sim.Map.Size, t.Y - sim.Map.Size));

        var a = Sow(sim, genome, t, 1);
        var cross = SowCross(sim, genome, t, 2);
        Assert.NotNull(sim.RemoveFurrowProblem(t.X, t.Y));
        sim.Uproot(a);
        Assert.NotNull(sim.RemoveFurrowProblem(t.X, t.Y)); // queda la del lugar de cruza
        sim.Uproot(cross);
        int version = sim.FarmVersion;
        sim.RemoveFurrow(t.X, t.Y);
        Assert.False(sim.IsFurrow(t.X, t.Y));
        Assert.Equal((0, 0), Room(sim, t));
        Assert.Equal(0, sim.FurrowCount);
        Assert.True(sim.FarmVersion > version);

        // Una construcción se lleva el surco, y encima no se puede hacer otro.
        var b = Tiles(sim).First(u => sim.BuildProblem(u.X, u.Y, 1, 1) == null && sim.SoilOf(u.X, u.Y) == UtopiaSim.Soil.Fertile);
        sim.MakeFurrow(b.X, b.Y);
        sim.Build(b.X, b.Y, 1, 1);
        Assert.False(sim.IsFurrow(b.X, b.Y));
        Assert.Equal(0, sim.FurrowCount);
        Assert.Equal((0, 0), Room(sim, b));
        Assert.Equal("Ahí hay una construcción.", sim.FurrowProblem(b.X, b.Y));
    }

    [Fact]
    public void WithoutFurrows_NothingChanges()
    {
        var with = new Simulation(Soil("""{ "minPlants": 3, "crossSlots": 2 }"""), seed: 7);
        var without = new Simulation(Soil(), seed: 7);
        for (int i = 0; i < 1500; i++)
        {
            with.Step();
            without.Step();
        }
        Assert.Equal(Fingerprint(without), Fingerprint(with));
        Assert.Equal(0, with.FurrowCount);
        Assert.Empty(with.Furrows());
    }

    // ------------------------------------------------------------------ la cruza

    /// <summary>Como <see cref="Soil"/>, con furrows.crossChance <paramref name="chance"/> y plantas que (sin <paramref name="mutation"/>) no mutan.</summary>
    static SimConfig CrossSoil(double chance = 1, bool mutation = false)
    {
        string c = chance.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string still = mutation ? "" : """, "mutation": { "color": { "maxStep": 0, "exponent": 1 } }""";
        return OriginalWith($$"""
            { "world": { "fertility": { "fertile": 0.3, "sterile": 0.3 }, "furrows": { "crossChance": {{c}} } },
              "species": [ { "name": "planta" {{still}} },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """);
    }

    /// <summary>Adulta y a punto de soltar una semilla.</summary>
    static void ReadyToSeed(Creature p)
    {
        p.FirstSeedTick = 0;
        p.PlantSize = 0.999;
    }

    /// <summary>Adulta, lejos de soltar otra semilla.</summary>
    static void Adult(Creature p)
    {
        p.FirstSeedTick = 0;
        p.PlantSize = 0.5;
    }

    /// <summary>Dos plantas silvestres de colores distintos.</summary>
    static (Genome A, Genome B) TwoWild(Simulation sim)
    {
        var plants = sim.Creatures.Where(c => c.IsPlant).ToList();
        var a = Genome.Of(plants[0]);
        var b = Genome.Of(plants.First(p => p.Genes[0] != plants[0].Genes[0]));
        return (a, b);
    }

    /// <summary>Corre hasta que nazcan <paramref name="count"/> hijas de cruza (o pasen <paramref name="maxTicks"/>) y las devuelve.</summary>
    static List<Creature> StepUntilCrosses(Simulation sim, int count, int maxTicks = 3000)
    {
        var born = new List<Creature>();
        void OnBorn(SimEvent e)
        {
            if (e.Type == SimEventType.Born && e.Subject.InCrossSlot) born.Add(e.Subject);
        }
        sim.EventRaised += OnBorn;
        for (int i = 0; i < maxTicks && born.Count < count; i++) sim.Step();
        sim.EventRaised -= OnBorn;
        return born;
    }

    [Fact]
    public void TwoAdultsInAFurrow_HaveADiploidDaughter_InTheCrossSlot()
    {
        var sim = new Simulation(CrossSoil(), seed: 4);
        var (ga, gb) = TwoWild(sim);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(t.X, t.Y);
        var mother = Sow(sim, ga, t, 1);
        var father = Sow(sim, gb, t, 2);
        ReadyToSeed(mother);
        Adult(father);
        int planta = mother.Species;
        long births = sim.Stats.Births[planta];
        int born = 0, fromMother = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born || !e.Subject.IsPlant) return;
            born++;
            if (e.Other == mother) fromMother++;
        };

        var child = Assert.Single(StepUntilCrosses(sim, 1));
        Assert.Equal(1, fromMother); // esa semilla fue la hija: no salió otra volando
        Assert.Equal(born, sim.Stats.Births[planta] - births); // y cuenta como nacimiento
        Assert.True(child.InCrossSlot && child.Landed);
        Assert.Equal(t, sim.Map.TileOf(child.X, child.Y));
        Assert.Equal((mother.Id, father.Id), (child.ParentA, child.ParentB));
        Assert.Equal(Expression.Incomplete, child.Expression);
        Assert.True(sim.IsHybrid(child) && sim.IsHybrid(Genome.Of(child)));
        Assert.False(sim.IsHybrid(mother) || sim.IsHybrid(ga));
        // Una copia de cada madre (sin mutación, idénticas), y se ve el promedio.
        var al = child.Alleles!;
        Assert.Equal(sim.Genes.Count * 2, al.Length);
        Assert.Equal(ga.Gene(0), al[0].Value);
        Assert.Equal(gb.Gene(0), al[1].Value);
        Assert.Equal(sim.Genes[0].Space.Blend(ga.Gene(0), gb.Gene(0)), child.Genes[0]);
        Assert.Equal((2, 1), (sim.PlantsOnTile(t.X, t.Y), sim.CrossPlantsOnTile(t.X, t.Y)));
        Assert.False(sim.CrossSlotFree(t.X, t.Y));
        Assert.Equal(1, sim.Stats.Crossed[planta]);

        // La cosecha recuerda las dos copias: su semilla da un clon exacto, también diploide.
        var genome = Genome.Of(child);
        var other = DryEmptyTile(sim, u => u != t && sim.SoilOf(u.X, u.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(other.X, other.Y);
        var clone = Sow(sim, genome, other, 0);
        Assert.True(genome.IsCloneOf(clone));
        Assert.Equal(al.Select(a => a.Value), clone.Alleles!.Select(a => a.Value));
        Assert.False(clone.InCrossSlot);
    }

    [Fact]
    public void NoCross_WithoutAnAdultPartner_AFreeSlot_OrAFurrow()
    {
        var sim = new Simulation(CrossSoil(), seed: 4);
        var (ga, gb) = TwoWild(sim);
        var sterile = Tiles(sim).Where(t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile && sim.PlantsOnTile(t.X, t.Y) == 0 &&
            Enumerable.Range(0, 5).All(k => Spot(sim, t, k) is var (x, y) && !sim.UnderWater(x, y))).Take(4).ToList();
        foreach (var t in sterile) sim.MakeFurrow(t.X, t.Y);
        var mothers = new List<Creature>();

        // Sola en su surco.
        mothers.Add(Sow(sim, ga, sterile[0], 1));
        // Con una pareja que todavía no es adulta.
        mothers.Add(Sow(sim, ga, sterile[1], 1));
        Sow(sim, gb, sterile[1], 2);
        // Con el lugar de cruza ocupado.
        mothers.Add(Sow(sim, ga, sterile[2], 1));
        Adult(Sow(sim, gb, sterile[2], 2));
        SowCross(sim, gb, sterile[2], 3);
        // Dos adultas sin surco (en tierra fértil).
        var fertile = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Fertile);
        mothers.Add(Sow(sim, ga, fertile, 1));
        Adult(Sow(sim, gb, fertile, 2));
        foreach (var m in mothers) ReadyToSeed(m);

        var crosses = StepUntilCrosses(sim, 1, maxTicks: 300);
        Assert.All(mothers, m => Assert.True(m.Children > 0, "no soltó semilla"));
        Assert.Empty(crosses);
        Assert.Equal(0, sim.Stats.Crossed[mothers[0].Species]);

        // Con crossChance 0, nunca.
        var never = new Simulation(CrossSoil(chance: 0), seed: 4);
        var u = DryEmptyTile(never, t => never.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        never.MakeFurrow(u.X, u.Y);
        var m0 = Sow(never, ga, u, 1);
        ReadyToSeed(m0);
        Adult(Sow(never, gb, u, 2));
        Assert.Empty(StepUntilCrosses(never, 1, maxTicks: 300));
        Assert.True(m0.Children > 0);
    }

    [Fact]
    public void TwoHybridSisters_GiveBackTheGrandparents_OneTwoOne()
    {
        // Primero una híbrida de A × B; después 40 surcos, cada uno con dos clones de ella.
        var sim = new Simulation(CrossSoil(), seed: 4);
        var (ga, gb) = TwoWild(sim);
        var free = Tiles(sim).Where(t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile && sim.PlantsOnTile(t.X, t.Y) == 0 &&
            Enumerable.Range(0, 5).All(k => Spot(sim, t, k) is var (x, y) && !sim.UnderWater(x, y))).Take(41).ToList();
        foreach (var t in free) sim.MakeFurrow(t.X, t.Y);
        var first = Sow(sim, ga, free[0], 1);
        ReadyToSeed(first);
        Adult(Sow(sim, gb, free[0], 2));
        var hybrid = Genome.Of(Assert.Single(StepUntilCrosses(sim, 1)));

        foreach (var t in free.Skip(1))
        {
            ReadyToSeed(Sow(sim, hybrid, t, 1));
            Adult(Sow(sim, hybrid, t, 2));
        }
        var children = StepUntilCrosses(sim, 40);
        Assert.Equal(40, children.Count);
        Vec2 a = ga.Gene(0), b = gb.Gene(0);
        int aa = 0, ab = 0, bb = 0;
        foreach (var c in children)
        {
            var (x, y) = (c.Alleles![0].Value, c.Alleles[1].Value);
            Assert.True((x == a || x == b) && (y == a || y == b), "una copia que no es de los abuelos");
            if (x == a && y == a) aa++;
            else if (x == b && y == b) bb++;
            else ab++;
            Assert.Equal(sim.Genes[0].Space.Blend(x, y), c.Genes[0]); // AA se ve como A; BB como B; AB al medio
        }
        Assert.True(aa >= 4 && bb >= 4 && ab is >= 12 and <= 28, $"AA {aa}, AB {ab}, BB {bb}");
    }

    [Fact]
    public void AHybridsOwnSeeds_StayDiploid()
    {
        var sim = new Simulation(CrossSoil(), seed: 4);
        var (ga, gb) = TwoWild(sim);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(t.X, t.Y);
        ReadyToSeed(Sow(sim, ga, t, 1));
        Adult(Sow(sim, gb, t, 2));
        var hybrid = Assert.Single(StepUntilCrosses(sim, 1));

        // Ya adulta en su lugar de cruza (ocupado: ella no se cruza), suelta semillas como siempre, pero diploides.
        ReadyToSeed(hybrid);
        var seeds = new List<Creature>();
        sim.EventRaised += e =>
        {
            if (e.Type == SimEventType.Born && e.Other == hybrid) seeds.Add(e.Subject);
        };
        for (int i = 0; i < 300 && seeds.Count == 0; i++) sim.Step();
        var seed = Assert.Single(seeds);
        Assert.False(seed.InCrossSlot);
        Assert.Equal(Expression.Incomplete, seed.Expression);
        Assert.Equal(hybrid.Alleles!.Select(a => a.Value), seed.Alleles!.Select(a => a.Value)); // sin mutación, las mismas
        Assert.Equal(hybrid.Genes[0], seed.Genes[0]);
        Assert.Equal(1, sim.Stats.Crossed[hybrid.Species]);

        // Con mutación, cada copia cambia un poco, cada una por su lado.
        var wild = new Simulation(CrossSoil(mutation: true), seed: 4);
        var (wa, wb) = TwoWild(wild);
        var u = DryEmptyTile(wild, t => wild.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        wild.MakeFurrow(u.X, u.Y);
        ReadyToSeed(Sow(wild, wa, u, 1));
        Adult(Sow(wild, wb, u, 2));
        var h = Assert.Single(StepUntilCrosses(wild, 1));
        Assert.NotEqual(wa.Gene(0), h.Alleles![0].Value);
        Assert.NotEqual(wb.Gene(0), h.Alleles[1].Value);
        Assert.True(Vec2.Distance(wa.Gene(0), h.Alleles[0].Value) < 0.3 && Vec2.Distance(wb.Gene(0), h.Alleles[1].Value) < 0.3);
        // Y sus semillas también.
        ReadyToSeed(h);
        Creature? hs = null;
        wild.EventRaised += e =>
        {
            if (e.Type == SimEventType.Born && e.Other == h) hs = e.Subject;
        };
        for (int i = 0; i < 300 && hs == null; i++) wild.Step();
        Assert.NotNull(hs);
        for (int k = 0; k < 2; k++)
        {
            Assert.NotEqual(h.Alleles[k].Value, hs.Alleles![k].Value);
            Assert.True(Vec2.Distance(h.Alleles[k].Value, hs.Alleles[k].Value) < 0.3);
        }
    }

    [Fact]
    public void TheMetrics_CountCrossesAndHybrids_OnlyWithFurrows()
    {
        var sim = new Simulation(CrossSoil(), seed: 4);
        var (ga, gb) = TwoWild(sim);
        using var metrics = new SimMetrics(sim);
        var t = DryEmptyTile(sim, t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Sterile);
        sim.MakeFurrow(t.X, t.Y);
        ReadyToSeed(Sow(sim, ga, t, 1));
        Adult(Sow(sim, gb, t, 2));
        StepUntilCrosses(sim, 1);
        var m = metrics.Sample();
        int planta = sim.FindSpecies("planta")!.Index;
        Assert.Equal((1, 1L, 1), (m.Furrows, m.Crossed![planta], m.Hybrids![planta]));

        string header = UtopiaSim.Headless.MetricsCsv.Header(sim);
        Assert.Contains("furrows,planta_crossed_per_day,planta_hybrids", header);
        Assert.Equal(header.Split(',').Length, UtopiaSim.Headless.MetricsCsv.Row(sim, m).Split(',').Length);
        Assert.DoesNotContain("crossed", UtopiaSim.Headless.MetricsCsv.Header(new Simulation(Original(), seed: 4)));
    }

    // ------------------------------------------------------------------ surcos naturales

    static string Natural(double perFertileTile, int min = 1, int max = 3) =>
        $$"""{ "natural": { "blobsPerFertileTile": {{perFertileTile.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "minTiles": {{min}}, "maxTiles": {{max}} } }""";

    /// <summary>Las manchas de surco: grupos de casillas con surco que se tocan, también en diagonal.</summary>
    static List<List<(int X, int Y)>> FurrowBlobs(Simulation sim)
    {
        int n = sim.Map.Size;
        var seen = new HashSet<(int, int)>();
        var blobs = new List<List<(int X, int Y)>>();
        foreach (var start in sim.Furrows())
        {
            if (!seen.Add(start)) continue;
            var blob = new List<(int X, int Y)> { start };
            for (int i = 0; i < blob.Count; i++)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var t = (((blob[i].X + dx) % n + n) % n, ((blob[i].Y + dy) % n + n) % n);
                        if (sim.IsFurrow(t.Item1, t.Item2) && seen.Add(t)) blob.Add(t);
                    }
            blobs.Add(blob);
        }
        return blobs;
    }

    /// <summary>¿Están pegadas por los lados (sin diagonales) todas las casillas de la mancha?</summary>
    static bool JoinedBySides(Simulation sim, List<(int X, int Y)> blob)
    {
        int n = sim.Map.Size;
        var inBlob = blob.ToHashSet();
        var reached = new List<(int X, int Y)> { blob[0] };
        var seen = new HashSet<(int, int)> { blob[0] };
        for (int i = 0; i < reached.Count; i++)
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var t = (((reached[i].X + dx) % n + n) % n, ((reached[i].Y + dy) % n + n) % n);
                if (inBlob.Contains(t) && seen.Add(t)) reached.Add(t);
            }
        return reached.Count == blob.Count;
    }

    [Fact]
    public void NaturalFurrows_AreApartBlobsOfOneToThreeFertileTiles()
    {
        var sim = new Simulation(Soil(Natural(0.1)), seed: 4);
        var fertileLand = Tiles(sim).Count(t => sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Fertile && Spot(sim, t, 0) is var (x, y) && !sim.UnderWater(x, y));
        Assert.All(sim.Furrows(), t =>
        {
            Assert.Equal(UtopiaSim.Soil.Fertile, sim.SoilOf(t.X, t.Y));
            var (x, y) = Spot(sim, t, 0);
            Assert.False(sim.UnderWater(x, y));
        });
        var blobs = FurrowBlobs(sim); // las que se tocan en diagonal quedan juntas: así se ve si dos manchas se tocan
        Assert.Equal((int)Math.Round(0.1 * fertileLand), blobs.Count);
        Assert.All(blobs, b => Assert.InRange(b.Count, 1, 3));
        Assert.All(blobs, b => Assert.True(JoinedBySides(sim, b), "una mancha que solo se toca en diagonal: son dos que se tocan"));
        Assert.Equal([1, 2, 3], blobs.Select(b => b.Count).Distinct().Order());
        Assert.Equal(sim.FurrowCount, blobs.Sum(b => b.Count));

        // Otros tamaños.
        var pairs = new Simulation(Soil(Natural(0.1, min: 2, max: 2)), seed: 4);
        Assert.All(FurrowBlobs(pairs), b => Assert.InRange(b.Count, 1, 2));
        Assert.True(FurrowBlobs(pairs).Count(b => b.Count == 2) > 10);
    }

    [Fact]
    public void NaturalFurrows_DependOnTheSeed_AndChangeNothingElse()
    {
        var with = new Simulation(Soil(Natural(0.1)), seed: 4);
        var again = new Simulation(Soil(Natural(0.1)), seed: 4);
        var other = new Simulation(Soil(Natural(0.1)), seed: 5);
        var without = new Simulation(Soil(), seed: 4);
        Assert.Equal(with.Furrows(), again.Furrows());
        Assert.NotEqual(with.Furrows(), other.Furrows());
        Assert.Equal(0, without.FurrowCount);
        // El terreno, el suelo y la población inicial son los mismos.
        Assert.Equal(Fingerprint(without), Fingerprint(with));
        Assert.All(Tiles(with), t => Assert.Equal(without.SoilOf(t.X, t.Y), with.SoilOf(t.X, t.Y)));
        Assert.All(Tiles(with), t => Assert.Equal(without.Map.GroundLevel((t.X + 0.5) * with.Map.TileSize, (t.Y + 0.5) * with.Map.TileSize),
            with.Map.GroundLevel((t.X + 0.5) * with.Map.TileSize, (t.Y + 0.5) * with.Map.TileSize)));
        // En los surcos caben las mismas plantas comunes (fértil: 2) y una de cruza.
        Assert.All(with.Furrows(), t => Assert.Equal((2, 1), Room(with, t)));
    }

    [Fact]
    public void NaturalFurrows_HaveCrossesInTheWild()
    {
        var sim = new Simulation(Soil(Natural(0.2)), seed: 4);
        int planta = sim.FindSpecies("planta")!.Index;
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();
        Assert.True(sim.Stats.Crossed[planta] > 0, "ninguna cruza en un día");
        Assert.Contains(sim.Creatures, c => c.IsPlant && c.Alleles != null);
        Assert.All(sim.Creatures.Where(c => c.InCrossSlot), c => Assert.True(sim.IsFurrow(c.TileX, c.TileY)));
    }
}
