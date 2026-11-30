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

    // ------------------------------------------------------------------ modos de expresión (diploid.expression)

    [Fact]
    public void Express_ByMode()
    {
        var line = new PolygonSpace(2, BoundaryRule.Clamp);
        var a = new Allele(new Vec2(2 * 0.2 - 1, 0), 0.9);
        var b = new Allele(new Vec2(2 * 0.8 - 1, 0), 0.3);
        Assert.Equal(a.Value, Allele.Express(line, a, b, Expression.Dominance));
        Assert.Equal(a.Value, Allele.Express(line, a, b, Expression.Codominance)); // de fondo, el dominante
        Assert.Equal(0.5, line.LinePosition(Allele.Express(line, a, b, Expression.Incomplete)), 6);
        Assert.Equal(0.5, line.LinePosition(Allele.Express(line, b, a, Expression.Incomplete)), 6);
    }

    /// <summary>Conejos diploides sin mutación (cada alelo de una cría es uno de sus padres) con <paramref name="diploid"/>.</summary>
    static Simulation Rabbits(string diploid, string extra = "", string genes = "", ulong seed = 2) => new(OriginalWith($$"""
        { {{genes}} "species": [ { "name": "herbivoro", "initialCount": 60, "diploid": {{diploid}}, "mutation": { "color": null } {{extra}} } ] }
        """), seed);

    /// <summary>Corre hasta que nacen <paramref name="count"/> conejos (o dos días) y devuelve las crías.</summary>
    static List<Creature> Babies(Simulation sim, int count = 15)
    {
        var babies = new List<Creature>();
        sim.EventRaised += e => { if (e.Type == SimEventType.Born && e.Subject.Def.Name == "herbivoro") babies.Add(e.Subject); };
        for (int i = 0; i < 2 * sim.Config.World.TicksPerDay && babies.Count < count; i++) sim.Step();
        Assert.True(babies.Count >= count, $"solo nacieron {babies.Count} crías");
        return babies;
    }

    [Fact]
    public void Incomplete_ShowsTheAverage_NothingHidden()
    {
        var sim = Rabbits("""{ "dominanceStep": 0, "expression": "incomplete" }""");
        var color = sim.Genes[0].Space;
        foreach (var c in sim.Creatures.Where(c => c.Def.Name == "herbivoro").Concat(Babies(sim)))
        {
            Assert.Equal(Expression.Incomplete, c.Expression);
            Assert.Equal(color.Blend(c.Alleles![0].Value, c.Alleles[1].Value), c.Genes[0]);
            Assert.Equal(-1, c.HiddenAllele(0));
            Assert.Null(c.PatchValue(0));
        }
    }

    [Fact]
    public void Codominance_SameWorldAsDominance_PatchesAreTheOtherAllele()
    {
        var dominance = Rabbits("{}");
        var codominance = Rabbits("""{ "expression": "codominance" }""");
        for (int i = 0; i < dominance.Config.World.TicksPerDay; i++)
        {
            dominance.Step();
            codominance.Step();
        }
        // Para comer y ser comido cuenta el fondo: el mundo es el mismo.
        Assert.Equal(dominance.Creatures.Select(c => (c.X, c.Y, c.Genes[0])), codominance.Creatures.Select(c => (c.X, c.Y, c.Genes[0])));
        var rabbits = codominance.Creatures.Where(c => !c.IsPlant && c.Alleles != null).ToList();
        Assert.NotEmpty(rabbits);
        foreach (var c in rabbits)
        {
            Assert.Equal(Expression.Codominance, c.Expression);
            int h = c.HiddenAllele(0);
            Assert.True(h >= 0);
            Assert.Equal(c.Alleles![h].Value, c.PatchValue(0));
            Assert.Equal(c.Alleles[1 - h].Value, c.Genes[0]);
        }
    }

    const string DietLikeGene = """ "genes": [ { "name": "dieta", "shape": "polygon", "sides": 2, "boundary": "clamp" } ], """;
    const string DietLikeSpread =
        """, "initialGenes": { "dieta": [0, 0] }, "initialJitterByGene": { "dieta": { "maxStep": 1, "exponent": 0.5 } } """;

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void Codominance_WhitestBackground_ColorOnly(double swap)
    {
        var sim = Rabbits($$"""{ "expression": "codominance", "codominanceBackground": "whitest", "codominanceSwap": {{swap}} }""",
            DietLikeSpread, DietLikeGene);
        int color = sim.FindGene("color")!.Index, diet = sim.FindGene("dieta")!.Index;
        var rabbits = sim.Creatures.Where(c => c.Def.Name == "herbivoro").Concat(Babies(sim)).ToList();
        foreach (var c in rabbits)
        {
            Allele a = c.Alleles![2 * color], b = c.Alleles[2 * color + 1];
            // De fondo, el más cercano al blanco (el centro de la rueda); con codominanceSwap 1, siempre el otro.
            var (whiter, other) = a.Value.Length <= b.Value.Length ? (a, b) : (b, a);
            Assert.Equal(swap == 0 ? whiter.Value : other.Value, c.Genes[color]);
            Assert.Equal(swap == 0 ? other.Value : whiter.Value, c.PatchValue(color));
            Assert.Equal(c.PatchValue(color), c.Alleles[2 * color + c.HiddenAllele(color)].Value);
            // La dieta (una línea) sigue la dominancia.
            Assert.Equal(Allele.Express(sim.Genes[diet].Space, c.Alleles[2 * diet], c.Alleles[2 * diet + 1]), c.Genes[diet]);
        }
        // Que no sea lo mismo que la dominancia: en varios el fondo es el menos dominante.
        Assert.Contains(rabbits, c => c.HiddenAllele(color) != Allele.Hidden(c.Alleles![2 * color], c.Alleles[2 * color + 1]));
    }

    const string ModeGene =
        """ "genes": [ { "name": "expresion", "shape": "polygon", "sides": 3, "boundary": "clamp" } ], """;
    const string ModeGeneSpread =
        """, "initialGenes": { "expresion": [0, 0] }, "initialJitterByGene": { "expresion": { "maxStep": 1, "exponent": 0.5 } } """;

    [Fact]
    public void ExpressionGene_DecidesEachOnesMode()
    {
        var sim = Rabbits("""{ "dominanceStep": 0, "expressionGene": "expresion" }""", ModeGeneSpread, ModeGene);
        var modeGene = sim.FindGene("expresion")!;
        var triangle = (PolygonSpace)modeGene.Space;
        var color = sim.FindGene("color")!;
        var seen = new HashSet<Expression>();
        foreach (var c in sim.Creatures.Where(c => c.Def.Name == "herbivoro").Concat(Babies(sim, 20)))
        {
            // El gen de expresión se expresa con dominancia completa, y su esquina más pesada decide el modo.
            int eg = modeGene.Index, g = color.Index;
            Assert.Equal(Allele.Express(triangle, c.Alleles![2 * eg], c.Alleles[2 * eg + 1]), c.Genes[eg]);
            var w = triangle.VertexWeights(c.Genes[eg]);
            int corner = Array.IndexOf(w, w.Max());
            Assert.Equal((Expression)corner, c.Expression);
            Assert.Equal(Allele.Express(color.Space, c.Alleles[2 * g], c.Alleles[2 * g + 1], c.Expression), c.Genes[g]);
            seen.Add(c.Expression);
        }
        Assert.Equal(3, seen.Count); // con la variación inicial amplia hay de los tres
    }

    [Fact]
    public void ExpressionGene_TwoCorners_PlainOrSpotted()
    {
        const string spotsGene = """ "genes": [ { "name": "manchas", "shape": "polygon", "sides": 2, "boundary": "clamp" } ], """;
        const string spread =
            """, "initialGenes": { "manchas": [0, 0] }, "initialJitterByGene": { "manchas": { "maxStep": 1, "exponent": 0.5 } } """;
        var sim = Rabbits("""{ "dominanceStep": 0, "expressionGene": "manchas" }""", spread, spotsGene);
        var line = (PolygonSpace)sim.FindGene("manchas")!.Space;
        int eg = sim.FindGene("manchas")!.Index, g = sim.FindGene("color")!.Index;
        var seen = new HashSet<Expression>();
        foreach (var c in sim.Creatures.Where(c => c.Def.Name == "herbivoro").Concat(Babies(sim, 20)))
        {
            // Pasado el medio de la línea, manchado (codominancia); si no, liso (dominancia completa). Nunca promedio.
            Assert.Equal(line.LinePosition(c.Genes[eg]) > 0.5 ? Expression.Codominance : Expression.Dominance, c.Expression);
            Assert.Equal(Allele.Express(sim.Genes[g].Space, c.Alleles![2 * g], c.Alleles[2 * g + 1]), c.Genes[g]);
            if (c.Expression == Expression.Dominance) Assert.Null(c.PatchValue(g));
            seen.Add(c.Expression);
        }
        Assert.Equal([Expression.Dominance, Expression.Codominance], seen.Order());
    }

    [Fact]
    public void IncompleteGenes_AlwaysTheAverage_TheRestFollowTheMode()
    {
        const string genes = """
            "genes": [ { "name": "manchas", "shape": "polygon", "sides": 2, "boundary": "clamp" },
                       { "name": "dieta", "shape": "polygon", "sides": 2, "boundary": "clamp" } ],
            """;
        const string spread = """
            , "initialGenes": { "manchas": [0, 0], "dieta": [0, 0] },
              "initialJitterByGene": { "manchas": { "maxStep": 1, "exponent": 0.5 }, "dieta": { "maxStep": 1, "exponent": 0.5 } }
            """;
        var sim = Rabbits("""{ "dominanceStep": 0, "expressionGene": "manchas", "incompleteGenes": [ "dieta" ] }""", spread, genes);
        int g = sim.FindGene("color")!.Index, diet = sim.FindGene("dieta")!.Index;
        var dietSpace = sim.Genes[diet].Space;
        var rabbits = sim.Creatures.Where(c => c.Def.Name == "herbivoro").Concat(Babies(sim, 20)).ToList();
        foreach (var c in rabbits)
        {
            // La dieta: el promedio de los dos alelos, sea liso o manchado; nada oculto.
            Assert.Equal(dietSpace.Blend(c.Alleles![2 * diet].Value, c.Alleles[2 * diet + 1].Value), c.Genes[diet]);
            Assert.True(c.Averaged(diet));
            Assert.Equal(-1, c.HiddenAllele(diet));
            Assert.Null(c.PatchValue(diet));
            // El color sigue el modo de cada uno (liso: el dominante; manchado: el dominante de fondo).
            Assert.Equal(Allele.Express(sim.Genes[g].Space, c.Alleles[2 * g], c.Alleles[2 * g + 1]), c.Genes[g]);
            Assert.False(c.Averaged(g));
        }
        Assert.Equal([Expression.Dominance, Expression.Codominance], rabbits.Select(c => c.Expression).Distinct().Order());
        Assert.Contains(rabbits, c => c.Genes[diet] != Allele.Express(dietSpace, c.Alleles![2 * diet], c.Alleles[2 * diet + 1]));
    }

    [Fact]
    public void Juego_RabbitsStartWithHiddenColors_AFewSpotted()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("juego.json")), seed: 1);
        int g = sim.FindGene("color")!.Index;
        var rabbits = sim.Creatures.Where(c => c.Def.Name == "herbivoro").ToList();
        Assert.All(rabbits, c => Assert.NotNull(c.Alleles));
        Assert.DoesNotContain(rabbits, c => c.Expression == Expression.Incomplete);
        double spotted = rabbits.Count(c => c.Expression == Expression.Codominance) / (double)rabbits.Count;
        Assert.InRange(spotted, 0.07, 0.25); // ~15%
        double carriers = rabbits.Count(c => c.Alleles!.Skip(2 * g).Take(2).Any(a => Vec2.Distance(a.Value, c.Genes[g]) > 0.3))
            / (double)rabbits.Count;
        Assert.True(carriers > 0.5, $"solo {carriers:P0} llevan otro color");
        // Los manchados: de fondo el color más cercano al blanco, salvo ~1 de cada 100.
        var spots = rabbits.Where(c => c.Expression == Expression.Codominance).ToList();
        int whiter = spots.Count(c => c.Genes[g].Length <= c.PatchValue(g)!.Value.Length);
        Assert.InRange(spots.Count - whiter, 0, Math.Max(2, spots.Count / 10));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void ExpressionGene_Needs2Or3Corners(int sides, bool ok)
    {
        string json = $$"""
            { "genes": [ { "name": "modo", "shape": "polygon", "sides": {{sides}}, "boundary": "clamp" } ],
              "species": [ { "name": "herbivoro", "diploid": { "expressionGene": "modo" } } ] }
            """;
        if (ok) Assert.NotNull(OriginalWith(json));
        else Assert.Throws<ConfigException>(() => OriginalWith(json));
    }

    [Fact]
    public void InitialHidden_SecondAlleleIsRecessiveAndMoreVaried()
    {
        var sim = Rabbits("""{ "initialHiddenDominance": 0.3, "initialHidden": { "color": { "maxStep": 0.8, "exponent": 0.5 } } }""");
        var rabbits = sim.Creatures.Where(c => !c.IsPlant && c.Def.Name == "herbivoro").ToList();
        var start = rabbits[0].Def.InitialGenes[0];
        Assert.All(rabbits, c => Assert.InRange(c.Alleles![1].Dominance, 0, 0.3));
        double first = rabbits.Average(c => Vec2.Distance(c.Alleles![0].Value, start));
        double second = rabbits.Average(c => Vec2.Distance(c.Alleles![1].Value, start));
        Assert.True(second > 3 * first, $"el segundo alelo varía {second:0.00} y el primero {first:0.00}");
        // Casi todos muestran el primero (el segundo es recesivo); unos pocos, el segundo.
        int showSecond = rabbits.Count(c => c.HiddenAllele(0) == 0);
        Assert.InRange(showSecond, 1, rabbits.Count / 3);
    }

    [Theory]
    [InlineData("""{ "expressionGene": "color" }""")]       // no es un gen de 2 o 3 esquinas (es un disco)
    [InlineData("""{ "expressionGene": "nada" }""")]
    [InlineData("""{ "initialHiddenDominance": 1.5 }""")]
    [InlineData("""{ "codominanceSwap": 1.5 }""")]
    [InlineData("""{ "initialHidden": { "nada": { "maxStep": 0.5 } } }""")]
    [InlineData("""{ "incompleteGenes": [ "nada" ] }""")]
    public void Expression_Validation(string diploid)
    {
        Assert.Throws<ConfigException>(() => OriginalWith($$"""{ "species": [ { "name": "herbivoro", "diploid": {{diploid}} } ] }"""));
    }
}
