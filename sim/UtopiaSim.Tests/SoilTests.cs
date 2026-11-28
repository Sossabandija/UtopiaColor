using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Malla de suelo (world.fertility): cuántas plantas caben según el suelo, con y sin estaciones.</summary>
public class SoilTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    const string Soil3 = """{ "world": { "fertility": { "fertile": 0.3, "sterile": 0.3 } } }""";

    static List<(int X, int Y)> Tiles(Simulation sim) =>
        Enumerable.Range(0, sim.Map.Size).SelectMany(x => Enumerable.Range(0, sim.Map.Size).Select(y => (x, y))).ToList();

    static bool Land(Simulation sim, (int X, int Y) t) => !sim.UnderWater((t.X + 0.5) * sim.Map.TileSize, (t.Y + 0.5) * sim.Map.TileSize);

    [Fact]
    public void TheFractionsOfLandAreExact_AndEachSoilHoldsItsPlants()
    {
        var sim = new Simulation(OriginalWith(Soil3), seed: 4);
        var land = Tiles(sim).Where(t => Land(sim, t)).ToList();
        int Count(Soil s) => land.Count(t => sim.SoilOf(t.X, t.Y) == s);

        Assert.InRange(Count(Soil.Fertile), (int)Math.Round(0.3 * land.Count) - 1, (int)Math.Round(0.3 * land.Count) + 1);
        Assert.InRange(Count(Soil.Sterile), (int)Math.Round(0.3 * land.Count) - 1, (int)Math.Round(0.3 * land.Count) + 1);
        foreach (var t in Tiles(sim))
        {
            int expected = sim.SoilOf(t.X, t.Y) switch { Soil.Fertile => 2, Soil.Cultivable => 1, _ => 0 };
            Assert.Equal(expected, sim.PlantCapacity(t.X, t.Y));
        }

        // La tierra revuelta se suma encima, también en las estériles.
        var sterile = land.First(t => sim.SoilOf(t.X, t.Y) == Soil.Sterile);
        sim.SetTilledSlots(sterile.X, sterile.Y, 1);
        Assert.Equal(1, sim.PlantCapacity(sterile.X, sterile.Y));

        Assert.Null(new Simulation(Original(), seed: 4).SoilOf(0, 0));
    }

    [Fact]
    public void InitialPlants_OnlyWhereSomePlantFits()
    {
        var sim = new Simulation(OriginalWith("""{ "world": { "fertility": { "fertile": 0.2, "sterile": 0.5 } } }"""), seed: 5);
        var plants = sim.Creatures.Where(c => c.IsPlant).ToList();
        Assert.NotEmpty(plants);
        Assert.All(plants, c =>
        {
            var (tx, ty) = sim.Map.TileOf(c.X, c.Y);
            Assert.NotEqual(Soil.Sterile, sim.SoilOf(tx, ty));
        });
    }

    [Fact]
    public void WithSeasons_TheSeasonCannotExceedTheSoil()
    {
        // Verano sin tope (el suelo), otoño 1 (2 en los cerros), invierno 0 (2 en los cerros): caben min(estación, suelo).
        var sim = new Simulation(OriginalWith("""
            { "world": { "ticksPerDay": 400, "fertility": { "fertile": 0.3, "sterile": 0.3 } },
              "species": [ { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ],
              "seasons": { "lengthDays": 0.25, "list": [
                { "name": "verano" },
                { "name": "otoño", "maxPlantsPerTile": 1, "hillMaxPlantsPerTile": 2 },
                { "name": "invierno", "maxPlantsPerTile": 0, "hillMaxPlantsPerTile": 2 } ] } }
            """), seed: 6);
        var tiles = Tiles(sim);
        long season = sim.Config.World.TicksPerDay / 4;
        int Soil(Simulation s, (int X, int Y) t) => s.SoilPlants(s.SoilOf(t.X, t.Y)!.Value);

        void Check(Func<(int X, int Y), int?> seasonal) => Assert.All(tiles, t =>
            Assert.Equal(seasonal(t) is int v ? Math.Min(v, Soil(sim, t)) : Soil(sim, t), sim.PlantCapacity(t.X, t.Y)));

        Check(_ => null);
        while (sim.Tick < season) sim.Step();
        Check(t => sim.IsHillTile(t.X, t.Y) ? 2 : 1);
        while (sim.Tick < 2 * season) sim.Step();
        Check(t => sim.IsHillTile(t.X, t.Y) ? 2 : 0);
        Assert.Contains(tiles, t => sim.IsHillTile(t.X, t.Y) && sim.SoilOf(t.X, t.Y) == UtopiaSim.Soil.Cultivable && sim.PlantCapacity(t.X, t.Y) == 1);
    }

    [Fact]
    public void SameSeed_SameSoil_AndTheTerrainDoesNotChange()
    {
        var a = new Simulation(OriginalWith(Soil3), seed: 7);
        var b = new Simulation(OriginalWith(Soil3), seed: 7);
        var plain = new Simulation(Original(), seed: 7);
        Assert.All(Tiles(a), t =>
        {
            Assert.Equal(a.SoilOf(t.X, t.Y), b.SoilOf(t.X, t.Y));
            Assert.Equal(plain.Map.Elevation(t.X, t.Y), a.Map.Elevation(t.X, t.Y)); // el suelo usa su propio azar
        });
    }

    [Theory]
    [InlineData("""{ "fertile": 0.7, "sterile": 0.4 }""")]
    [InlineData("""{ "fertile": -0.1 }""")]
    [InlineData("""{ "cultivablePlants": -1 }""")]
    [InlineData("""{ "noiseFrequency": 0 }""")]
    public void Fertility_Validation(string fertility)
    {
        Assert.Throws<ConfigException>(() => OriginalWith($$"""{ "world": { "fertility": {{fertility}} } }"""));
    }
}
