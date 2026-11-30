using System.Text.Json.Nodes;
using UtopiaSim.Headless;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Estaciones: plantas por casilla según la estación y el cerro, plantas que se marchitan, tierra revuelta que se pierde.</summary>
public class SeasonsTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    /// <summary>Las cuatro estaciones de estaciones.json, de <paramref name="days"/> días; solo plantas si no hay animales.</summary>
    static SimConfig FourSeasons(double days, bool animals = true, int ticksPerDay = 4500) => OriginalWith($$"""
        { "world": { "ticksPerDay": {{ticksPerDay}} },
          "species": [ { "name": "herbivoro", "initialCount": {{(animals ? 30 : 0)}} },
                       { "name": "carnivoro", "initialCount": {{(animals ? 4 : 0)}} } ],
          "seasons": { "lengthDays": {{days.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "list": [
            { "name": "verano" },
            { "name": "otoño", "maxPlantsPerTile": 1, "hillMaxPlantsPerTile": 2 },
            { "name": "invierno", "maxPlantsPerTile": 1, "tilledLoss": { "fraction": 0.667, "allAbove": 2 } },
            { "name": "primavera" } ] } }
        """);

    static void StepUntil(Simulation sim, long tick)
    {
        while (sim.Tick < tick) sim.Step();
    }

    /// <summary>Plantas ya caídas por casilla.</summary>
    static Dictionary<(int, int), int> LandedPerTile(Simulation sim) => sim.Creatures
        .Where(c => c.IsPlant && c.Landed)
        .GroupBy(c => sim.Map.TileOf(c.X, c.Y))
        .ToDictionary(g => g.Key, g => g.Count());

    [Fact]
    public void Capacity_FollowsTheSeason_HillsKeepTwoInAutumn()
    {
        var sim = new Simulation(FourSeasons(0.25, animals: false), seed: 1);
        var tiles = Enumerable.Range(0, sim.Map.Size).SelectMany(x => Enumerable.Range(0, sim.Map.Size).Select(y => (x, y))).ToList();
        var hill = tiles.First(t => sim.IsHillTile(t.x, t.y));
        var low = tiles.First(t => !sim.IsHillTile(t.x, t.y));
        long season = sim.Config.World.TicksPerDay / 4;

        (string, int, int) Now() => (sim.Season!.Name, sim.PlantCapacity(hill.x, hill.y), sim.PlantCapacity(low.x, low.y));
        Assert.Equal(("verano", 2, 2), Now());
        StepUntil(sim, season);
        Assert.Equal(("otoño", 2, 1), Now());
        StepUntil(sim, 2 * season);
        Assert.Equal(("invierno", 1, 1), Now());
        StepUntil(sim, 3 * season);
        Assert.Equal(("primavera", 2, 2), Now());
        StepUntil(sim, 4 * season);
        Assert.Equal(("verano", 2, 2), Now()); // vuelve a empezar
        Assert.Equal(0, sim.SeasonIndex);

        // La tierra revuelta se suma en cualquier estación.
        sim.SetTilledSlots(low.x, low.y, 2);
        Assert.Equal(4, sim.PlantCapacity(low.x, low.y));

        var plain = new Simulation(Original(), seed: 1);
        Assert.Equal(-1, plain.SeasonIndex);
        Assert.Null(plain.Season);
        Assert.False(plain.IsHillTile(hill.x, hill.y));
    }

    [Fact]
    public void WhenASeasonAdmitsFewer_TheExcessWithersAtItsStart()
    {
        var sim = new Simulation(FourSeasons(0.5), seed: 2);
        long season = sim.Config.World.TicksPerDay / 2;
        int planta = sim.FindSpecies("planta")!.Index;
        int Withered() => (int)sim.Stats.Deaths[planta, (int)DeathCause.Withered];

        var witheredOn = new List<(int, int)>();
        sim.EventRaised += e =>
        {
            if (e.Type == SimEventType.Died && e.Cause == DeathCause.Withered) witheredOn.Add(sim.Map.TileOf(e.Subject.X, e.Subject.Y));
        };
        // Al empezar una estación se marchitan exactamente las que sobran en cada casilla con lo que ahora cabe.
        int StartSeason()
        {
            var before = LandedPerTile(sim);
            int withered = Withered();
            sim.Step();
            int excess = before.Sum(kv => Math.Max(0, kv.Value - sim.PlantCapacity(kv.Key.Item1, kv.Key.Item2)));
            Assert.Equal(excess, Withered() - withered);
            Assert.All(LandedPerTile(sim), kv => Assert.True(kv.Value <= sim.PlantCapacity(kv.Key.Item1, kv.Key.Item2)));
            return excess;
        }

        StepUntil(sim, season - 1);
        Assert.Equal(0, Withered());
        Assert.True(StartSeason() > 0, "no se marchitó ninguna planta al empezar el otoño");
        Assert.DoesNotContain(witheredOn, t => sim.IsHillTile(t.Item1, t.Item2)); // en los cerros siguen cabiendo 2

        int atStart = Withered();
        StepUntil(sim, 2 * season - 1);
        Assert.Equal(atStart, Withered()); // solo al comenzar la estación
        Assert.All(LandedPerTile(sim), kv => Assert.True(kv.Value <= sim.PlantCapacity(kv.Key.Item1, kv.Key.Item2)));

        StartSeason(); // invierno: 1 por casilla también en los cerros
        Assert.All(LandedPerTile(sim), kv => Assert.Equal(1, kv.Value));

        var plain = new Simulation(Original(), seed: 2);
        StepUntil(plain, 2 * season);
        Assert.Equal(0, plain.Stats.Deaths[planta, (int)DeathCause.Withered]);
    }

    [Fact]
    public void WitherHalfLife_TheExcessWithersLittleByLittle()
    {
        var cfg = FourSeasons(0.5, animals: false);
        cfg.Seasons!.WitherHalfLifeDays = 0.1; // la estación dura 0,5 días: cinco vidas medias
        cfg.Species.Single(s => s.Name == "planta").InitialCount = 1500; // muchas casillas con 2 al llegar el otoño
        var sim = new Simulation(cfg, seed: 2);
        int day = sim.Config.World.TicksPerDay;
        long season = day / 2;
        int Excess() => LandedPerTile(sim).Sum(kv => Math.Max(0, kv.Value - sim.PlantCapacity(kv.Key.Item1, kv.Key.Item2)));

        StepUntil(sim, season); // empieza el otoño: no se marchitan todas de una vez
        int start = Excess();
        Assert.True(start >= 100, $"solo sobraban {start} plantas al empezar el otoño");
        StepUntil(sim, season + day / 10); // una vida media (dos revisiones de 1/24 de día): queda ~56%
        Assert.InRange((double)Excess() / start, 0.35, 0.8);
        StepUntil(sim, 2 * season - 1); // fin del otoño (12 revisiones): queda ~3%
        Assert.True(Excess() <= 0.15 * start, $"quedan {Excess()} de {start}");
        Assert.True(sim.Stats.Deaths[sim.FindSpecies("planta")!.Index, (int)DeathCause.Withered] >= start * 0.85);
    }

    [Fact]
    public void Winter_LosesTilledSoilLittleByLittle_AllOfTheThrees()
    {
        // Estaciones de 3 días (días cortos, solo plantas): el invierno revisa 3 veces.
        var sim = new Simulation(FourSeasons(3, animals: false, ticksPerDay: 300), seed: 3);
        long day = 300, season = 3 * day;
        var ones = new List<(int, int)>();
        var threes = new List<(int, int)>();
        for (int i = 0; i < 400; i++) // 300 casillas con +1 y 100 con +3
        {
            var t = (i % sim.Map.Size, i / sim.Map.Size);
            (i % 4 == 0 ? threes : ones).Add(t);
            sim.SetTilledSlots(t.Item1, t.Item2, i % 4 == 0 ? 3 : 1);
        }
        double Kept(List<(int, int)> list) => (double)list.Count(t => sim.TilledSlots(t.Item1, t.Item2) > 0) / list.Count;

        StepUntil(sim, 2 * season - 1); // verano y otoño: no se pierde nada
        Assert.Equal(1.0, Kept(ones));
        Assert.Equal(1.0, Kept(threes));

        sim.Step(); // primera revisión del invierno: se pierde una parte, no todo
        Assert.InRange(Kept(ones), 0.5, 0.85);
        Assert.InRange(Kept(threes), 0.45, 0.85);
        // Las casillas que la perdieron admiten menos: no les sobra ninguna planta.
        Assert.All(LandedPerTile(sim), kv => Assert.True(kv.Value <= sim.PlantCapacity(kv.Key.Item1, kv.Key.Item2)));

        StepUntil(sim, 3 * season - 1); // fin del invierno
        Assert.InRange(1 - Kept(ones), 0.55, 0.78); // ~2/3 de las casillas la perdieron
        Assert.Equal(0.0, Kept(threes));            // todas las de 3

        double onesAfterWinter = Kept(ones);
        StepUntil(sim, 4 * season);
        Assert.Equal(onesAfterWinter, Kept(ones)); // en primavera ya no se pierde
    }

    [Theory]
    [InlineData("""{ "lengthDays": 0, "list": [ { "name": "a" } ] }""")]
    [InlineData("""{ "list": [] }""")]
    [InlineData("""{ "list": [ { "name": "a" }, { "name": "a" } ] }""")]
    [InlineData("""{ "list": [ { "name": "" } ] }""")]
    [InlineData("""{ "list": [ { "name": "a", "maxPlantsPerTile": -1 } ] }""")]
    [InlineData("""{ "list": [ { "name": "a", "tilledLoss": { "fraction": 1.5 } } ] }""")]
    [InlineData("""{ "hillMinHeight": 2, "list": [ { "name": "a" } ] }""")]
    [InlineData("""{ "witherHalfLifeDays": 0, "list": [ { "name": "a" } ] }""")]
    public void Seasons_Validation(string seasons)
    {
        Assert.Throws<ConfigException>(() => OriginalWith($$"""{ "seasons": {{seasons}} }"""));
    }

    [Theory]
    [InlineData("estaciones.json", "estaciones", "ecosistema2.json")]
    [InlineData("marchitar_gradual.json", "gradual", "marchitar_gradual.json")]
    [InlineData("color_especializadas.json", "frutos", "ecosistema3.json")]
    [InlineData("suelo.json", "grande+suelo", "ecosistema4.json")]
    [InlineData("suelo_pobre.json", "suelo_pobre", "ecosistema5.json")]
    [InlineData("mundo_grande.json", "grande+suave+esteril", "ecosistema6.json")]
    [InlineData("hibernacion.json", "primavera", "ecosistema7.json")]
    [InlineData("bosques.json", "semillas+bosque+madrigueras+zorros+sueno", "ecosistema8.json")]
    [InlineData("hambre_refugios.json", "cueva70", "ecosistema9.json")]
    [InlineData("dispersion_densidad.json", "dispersion+verano+fuerte", "ecosistema10.json")]
    public void EachEcosystem_IsTheVariantOfItsExperiment(string experiment, string variantName, string ecosystem)
    {
        var exp = Experiment.Load(ConfigPath(Path.Combine("experimentos", experiment)));
        var variant = exp.Variants().Single(v => v.Name == variantName);
        Assert.Equal(SimConfig.Load(ConfigPath(ecosystem)).ToJson(), variant.Config.ToJson());
    }

    [Fact]
    public void Ecosistema3_InWinterOnlyHillsKeepPlants()
    {
        var winter = SimConfig.Load(ConfigPath("ecosistema3.json")).Seasons!.List.Single(s => s.Name == "invierno");
        Assert.Equal(0, winter.MaxPlantsPerTile);
        Assert.Equal(2, winter.HillMaxPlantsPerTile);
        Assert.NotNull(winter.TilledLoss); // la pérdida de tierra revuelta de estaciones.json sigue
        Assert.Equal(4, SimConfig.Load(ConfigPath("ecosistema3.json")).Seasons!.WitherHalfLifeDays); // de a poco
        var dispersal = SimConfig.Load(ConfigPath("ecosistema3.json")).Species.Single(s => s.Name == "planta").Plant!.Dispersal!;
        Assert.Equal(1, dispersal.SpecializedFruitColorNarrowing); // color_frutos.json
        Assert.Equal(0, dispersal.SpecializedColorNarrowing);      // la planta entera, como antes
    }
}
