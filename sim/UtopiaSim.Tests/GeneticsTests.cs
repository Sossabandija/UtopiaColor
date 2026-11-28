using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Genética diploide: dos alelos por gen, dominancia y polen.</summary>
public class GeneticsTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    [Fact]
    public void Express_DominantAlleleWins_TieGivesTheMidpoint()
    {
        var line = new PolygonSpace(2, BoundaryRule.Clamp);
        var low = new Allele(new Vec2(2 * 0.2 - 1, 0), 0.9);
        var high = new Allele(new Vec2(2 * 0.8 - 1, 0), 0.3);

        Assert.Equal(low.Value, Allele.Express(line, low, high));
        Assert.Equal(low.Value, Allele.Express(line, high, low));
        Assert.Equal(1, Allele.Hidden(low, high));
        Assert.Equal(0, Allele.Hidden(high, low));

        var tie = high with { Dominance = 0.9 };
        Assert.Equal(0.5, line.LinePosition(Allele.Express(line, low, tie)), 6);
        Assert.Equal(-1, Allele.Hidden(low, tie));
    }

    [Fact]
    public void Diploid_StartsWithTwoAlleles_AndTheSamePositions()
    {
        var haploid = new Simulation(Original(), seed: 4);
        var diploid = new Simulation(OriginalWith("""{ "species": [ { "name": "herbivoro", "diploid": {} } ] }"""), seed: 4);

        Assert.Equal(haploid.Creatures.Select(c => (c.X, c.Y)), diploid.Creatures.Select(c => (c.X, c.Y)));
        var color = diploid.Genes[0].Space;
        foreach (var (h, d) in haploid.Creatures.Zip(diploid.Creatures))
        {
            if (d.Def.Name != "herbivoro")
            {
                Assert.Null(d.Alleles);
                Assert.Equal(h.Genes[0], d.Genes[0]);
                continue;
            }
            Assert.Equal(2, d.Alleles!.Length);
            Assert.Equal(h.Genes[0], d.Alleles[0].Value); // el primer alelo es el sorteo de siempre
            Assert.Equal(Allele.Express(color, d.Alleles[0], d.Alleles[1]), d.Genes[0]);
        }
    }

    [Fact]
    public void InitialColors_SpreadAroundWhite_BothAllelesUseTheGeneJitter()
    {
        // Parten repartidos alrededor del blanco (centro del disco) hasta 0,5, uniformes por área (exponente 0,5).
        var sim = new Simulation(OriginalWith("""
            { "species": [
                { "name": "planta", "initialGenes": { "color": [0, 0] },
                  "initialJitterByGene": { "color": { "maxStep": 0.5, "exponent": 0.5 } } },
                { "name": "herbivoro", "initialGenes": { "color": [0, 0] }, "diploid": {},
                  "initialJitterByGene": { "color": { "maxStep": 0.5, "exponent": 0.5 } } } ] }
            """), seed: 4);

        foreach (var name in new[] { "planta", "herbivoro" })
        {
            var colors = sim.Creatures.Where(c => c.Def.Name == name).Select(c => c.Genes[0]).ToList();
            Assert.All(colors, p => Assert.True(p.Length <= 0.5 + 1e-9));
            Assert.Contains(colors, p => p.Length > 0.3); // con la variación de 0,1 ninguno pasaría de 0,1
            // De todos los tonos: hay colores en los cuatro cuadrantes de la rueda.
            Assert.Equal(4, colors.Select(p => (p.X > 0, p.Y > 0)).Distinct().Count());
        }
        var second = sim.Creatures.Where(c => c.Def.Name == "herbivoro").Select(c => c.Alleles![1].Value).ToList();
        Assert.All(second, p => Assert.True(p.Length <= 0.5 + 1e-9));
        Assert.Contains(second, p => p.Length > 0.3); // el segundo alelo también usa initialJitterByGene
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Epigenetics_BabyColorMovesTowardTheMothersLastMeal(bool heritable)
    {
        // Sin mutación de color, la cría (un solo padre) nace con el color que hereda de la madre corrido la mitad hacia lo
        // último que ella comió; si la madre aún no ha comido, igual a lo heredado. Lo heredado: sin heritable, el color de
        // la madre sin su propio corrimiento (EpigeneticBase); con heritable, su color tal cual (el corrimiento se acumula).
        var sim = new Simulation(OriginalWith($$"""
            { "species": [
                { "name": "herbivoro", "initialCount": 60, "mutation": { "color": null },
                  "epigenetics": { "strength": 0.5, "heritable": {{(heritable ? "true" : "false")}} } },
                { "name": "carnivoro", "epigenetics": {} } ] }
            """), seed: 2);
        int imprinted = 0, fromShiftedMother = 0, meals = 0;
        sim.EventRaised += e =>
        {
            if (e.Type == SimEventType.Ate)
            {
                Assert.Equal(e.Other!.Genes[0], e.Subject.LastMealGene);
                meals++;
            }
            if (e.Type != SimEventType.Born || e.Subject.Def.Name != "herbivoro") return;
            var mother = (Creature)e.Other!;
            var baby = e.Subject;
            if (heritable) Assert.Null(mother.EpigeneticBase);
            var inherited = mother.EpigeneticBase ?? mother.Genes[0];
            var expected = mother.LastMealGene is { } meal ? inherited + (meal - inherited) * 0.5 : inherited;
            Assert.Equal(expected.X, baby.Genes[0].X, 9);
            Assert.Equal(expected.Y, baby.Genes[0].Y, 9);
            if (mother.LastMealGene != null)
            {
                imprinted++;
                if (heritable) Assert.Null(baby.EpigeneticBase);
                else Assert.Equal(inherited, baby.EpigeneticBase); // lo que pasará a sus crías: sin correr
            }
            if (mother.EpigeneticBase != null && mother.EpigeneticBase != mother.Genes[0]) fromShiftedMother++;
        };
        for (int i = 0; i < 4 * sim.Config.World.TicksPerDay && (imprinted < 10 || (!heritable && fromShiftedMother < 1)); i++) sim.Step();
        Assert.True(imprinted >= 10, $"solo nacieron {imprinted} crías de madres que habían comido");
        if (!heritable) Assert.True(fromShiftedMother >= 1, $"solo {fromShiftedMother} nietas de madres corridas");
        Assert.True(meals > 0);
        Assert.Null(sim.Creatures.First(c => c.Def.IsPlant).LastMealGene);
    }

    [Fact]
    public void DrownInWater_PlantsStartOnLand_SeedsInWaterDrown_AnimalsStartTheSame()
    {
        var plain = new Simulation(Original(), seed: 3);
        var sim = new Simulation(OriginalWith("""{ "species": [ { "name": "planta", "plant": { "drownInWater": true } } ] }"""), seed: 3);

        // Sin la opción hay plantas iniciales en el agua; con ella, todas en tierra, y los animales parten igual.
        Assert.Contains(plain.Creatures, c => c.IsPlant && plain.UnderWater(c.X, c.Y));
        Assert.DoesNotContain(sim.Creatures, c => c.IsPlant && sim.UnderWater(c.X, c.Y));
        Assert.Equal(plain.Creatures.Where(c => !c.IsPlant).Select(c => (c.X, c.Y, c.Genes[0])),
                     sim.Creatures.Where(c => !c.IsPlant).Select(c => (c.X, c.Y, c.Genes[0])));

        for (int i = 0; i < sim.Config.World.TicksPerDay / 2; i++) sim.Step();
        Assert.True(sim.Stats.Deaths[0, (int)DeathCause.Drowned] > 0, "ninguna semilla cayó al agua");
        Assert.DoesNotContain(sim.Creatures, c => c.IsPlant && c.Landed && sim.UnderWater(c.X, c.Y));
        Assert.Equal(0, plain.Stats.Deaths[0, (int)DeathCause.Drowned]);
    }

    [Theory]
    [InlineData("""{ "name": "planta", "epigenetics": {} }""")]
    [InlineData("""{ "name": "herbivoro", "epigenetics": { "strength": 1.5 } }""")]
    [InlineData("""{ "name": "herbivoro", "epigenetics": { "gene": "nada" } }""")]
    public void Epigenetics_Validation(string species)
    {
        Assert.Throws<ConfigException>(() => OriginalWith($$"""{ "species": [ {{species}} ] }"""));
    }

    [Fact]
    public void Diploid_Baby_GetsOneAlleleFromEachParent()
    {
        // Sin mutación ni cambio de dominancia, cada alelo de la cría es exactamente uno de los de su padre o madre.
        var sim = new Simulation(OriginalWith("""
            { "species": [ { "name": "herbivoro", "initialCount": 60, "diploid": { "dominanceStep": 0 }, "mutation": { "color": null } } ] }
            """), seed: 2);
        int babies = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born || e.Subject.Def.Name != "herbivoro") return;
            var baby = e.Subject;
            var mother = sim.Creatures.Single(c => c.Id == baby.ParentA);
            var father = sim.Creatures.Single(c => c.Id == baby.ParentB);
            Assert.Contains(baby.Alleles![0], mother.Alleles!);
            Assert.Contains(baby.Alleles[1], father.Alleles!);
            Assert.Equal(Allele.Express(sim.Genes[0].Space, baby.Alleles[0], baby.Alleles[1]), baby.Genes[0]);
            babies++;
        };
        for (int i = 0; i < 2 * sim.Config.World.TicksPerDay && babies < 10; i++) sim.Step();
        Assert.True(babies >= 10, $"solo nacieron {babies} crías");
    }

    [Fact]
    public void DiploidPlants_TakePollenFromANeighbour()
    {
        var sim = new Simulation(OriginalWith("""
            { "species": [ { "name": "planta", "diploid": { "pollenTiles": 3 } },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 1);
        int seeds = 0, outcrossed = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Born) return;
            seeds++;
            var seed = e.Subject;
            Assert.NotNull(seed.ParentB);
            if (seed.ParentB != seed.ParentA) outcrossed++;
            Assert.Equal(2, seed.Alleles!.Length);
        };
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();

        Assert.True(seeds > 50, $"solo {seeds} semillas");
        Assert.Equal(seeds - outcrossed, sim.Stats.Selfed[0]); // las que no tuvieron vecina se autopolinizaron
        Assert.True(outcrossed > seeds / 2, $"solo {outcrossed} de {seeds} semillas con polen de otra planta");
    }

    [Fact]
    public void DiploidPlants_AloneSelfOrMakeNoSeeds()
    {
        static Simulation Lonely(bool selfing) => new(OriginalWith($$"""
            { "species": [ { "name": "planta", "initialCount": 1, "diploid": { "selfing": {{(selfing ? "true" : "false")}} } },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 3);

        var selfing = Lonely(true);
        var noSelfing = Lonely(false);
        Creature? first = null;
        selfing.EventRaised += e => { if (e.Type == SimEventType.Born) first ??= e.Subject; };
        for (int i = 0; i < selfing.Config.World.TicksPerDay; i++)
        {
            selfing.Step();
            noSelfing.Step();
        }
        // La primera semilla no tiene vecina: es hija de su madre dos veces. (Después sus hijas crecen y dan polen.)
        Assert.NotNull(first);
        Assert.Equal(first!.ParentA, first.ParentB);
        Assert.True(selfing.Stats.Selfed[0] > 0);
        Assert.Equal(0, noSelfing.Stats.Births[0]);
        Assert.True(noSelfing.Stats.Unpollinated[0] > 0);
    }
}
