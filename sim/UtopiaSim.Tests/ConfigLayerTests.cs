using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

public class ConfigLayerTests
{
    static readonly DateTime When = new(2026, 11, 28, 12, 0, 0);

    /// <summary>Escribe la configuración en una carpeta temporal dentro de configs (como guardadas/) y la vuelve a leer.</summary>
    static (ConfigLayer.SavedConfig Saved, SimConfig Read) SaveAndLoad(SimConfig edited, string? baseName)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "configs", "guardadas_test", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, "mia.json");
        var saved = ConfigLayer.Write(edited, target, baseName == null ? null : ConfigPath(baseName), "una nota", When);
        File.WriteAllText(target, saved.Text);
        var read = SimConfig.Load(target);
        Directory.Delete(dir, recursive: true);
        return (saved, read);
    }

    [Fact]
    public void Layer_HasOnlyTheChanges_AndReadsBackTheSame()
    {
        var edited = SimConfig.Load(ConfigPath("ecosistema3.json"));
        edited.World.MaxPlantsPerTile = 3;
        var plant = edited.Species.Single(s => s.Name == "planta");
        plant.Plant!.SeedAtSize = 1.2;
        var herbivore = edited.Species.Single(s => s.Name == "herbivoro");
        herbivore.Mutation["color"].MaxStep *= 2;
        var carnivore = edited.Species.Single(s => s.Name == "carnivoro");
        Assert.Null(carnivore.Refuge);
        carnivore.Refuge = new RefugeConfig { MinHeight = 0.7 };
        edited.Seasons!.List.Single(s => s.Name == "invierno").HillMaxPlantsPerTile = 3;

        var (saved, read) = SaveAndLoad(edited, "ecosistema3.json");

        Assert.True(saved.IsLayer);
        Assert.Equal(edited.ToJson(), read.ToJson());
        var body = SimConfig.ParseObject(saved.Text, "guardada");
        Assert.Equal("../../ecosistema3.json", body["extends"]!.GetValue<string>());
        Assert.Equal(["extends", "world", "species", "seasons"], body.Select(kv => kv.Key));
        Assert.True(5 == saved.Changes.Count, string.Join(" | ", saved.Changes)); // refuge se activa entero: es un cambio
        Assert.Contains("// una nota", saved.Text);
        Assert.Contains("world.maxPlantsPerTile: 2 → 3", saved.Text);
        Assert.Contains("species[carnivoro].refuge: activado", saved.Text);
        Assert.Contains("seasons.list[invierno].hillMaxPlantsPerTile: 2 → 3", saved.Text);
    }

    [Fact]
    public void WithoutChanges_TheLayerIsJustTheExtends()
    {
        var (saved, read) = SaveAndLoad(SimConfig.Load(ConfigPath("original.json")), "original.json");

        Assert.True(saved.IsLayer);
        Assert.Empty(saved.Changes);
        Assert.Equal(["extends"], SimConfig.ParseObject(saved.Text, "guardada").Select(kv => kv.Key));
        Assert.Equal(SimConfig.Load(ConfigPath("original.json")).ToJson(), read.ToJson());
    }

    [Fact]
    public void RemovingASeason_CannotBeALayer_SoItSavesTheWholeConfig()
    {
        var edited = SimConfig.Load(ConfigPath("ecosistema3.json"));
        edited.Seasons!.List.RemoveAll(s => s.Name == "otoño");

        var (saved, read) = SaveAndLoad(edited, "ecosistema3.json");

        Assert.False(saved.IsLayer);
        Assert.Equal(edited.ToJson(), read.ToJson());
        Assert.False(SimConfig.ParseObject(saved.Text, "guardada").ContainsKey("extends"));
        Assert.Contains(saved.Changes, c => c.ToString() == "seasons.list[otoño]: quitado");
    }

    [Fact]
    public void ANullThatIsNotTheDefault_IsKeptBySavingTheWholeConfig()
    {
        // En una capa, null borra el campo y vuelve su valor por defecto (abandonDays = 3), no null.
        var edited = SimConfig.Load(ConfigPath("madrigueras_cavadas.json"));
        edited.Species.Single(s => s.Name == "herbivoro").Burrows!.Dig!.AbandonDays = null;

        var (saved, read) = SaveAndLoad(edited, "madrigueras_cavadas.json");

        Assert.False(saved.IsLayer);
        Assert.Null(read.Species.Single(s => s.Name == "herbivoro").Burrows!.Dig!.AbandonDays);
    }

    [Fact]
    public void AddingASeason_IsALayer()
    {
        var edited = SimConfig.Load(ConfigPath("ecosistema3.json"));
        edited.Seasons!.List.Add(new SeasonConfig { Name = "monzón", MaxPlantsPerTile = 3 });

        var (saved, read) = SaveAndLoad(edited, "ecosistema3.json");

        Assert.True(saved.IsLayer);
        Assert.Equal(edited.ToJson(), read.ToJson());
        Assert.Contains("\"monzón\"", saved.Text); // sin escapar los acentos
    }

    [Fact]
    public void Diff_IsEmptyForTheSameConfig_AndChangesFollowNamedLists()
    {
        var a = SimConfig.Load(ConfigPath("ecosistema3.json"));
        var b = a.Clone();
        Assert.Empty(ConfigLayer.Diff(a.ToJsonObject(), b.ToJsonObject())!);

        b.Species.Single(s => s.Name == "planta").Plant!.Dispersal!.SpecializedFruitColorNarrowing = 0;
        var change = Assert.Single(ConfigLayer.Changes(a.ToJsonObject(), b.ToJsonObject()));
        Assert.Equal("species[planta].plant.dispersal.specializedFruitColorNarrowing", change.Path);
        Assert.Equal(("1", "0"), (change.Old, change.New));
        // Clone es una copia: cambiarla no cambia el original.
        Assert.Equal(1, a.Species.Single(s => s.Name == "planta").Plant!.Dispersal!.SpecializedFruitColorNarrowing);
    }

    [Fact]
    public void Chain_FollowsTheExtends()
    {
        var chain = ConfigLayer.Chain(ConfigPath("ecosistema3.json")).Select(Path.GetFileName).ToList();
        Assert.Equal("ecosistema3.json", chain[0]);
        Assert.Equal("color_frutos.json", chain[1]);
        Assert.Null(ConfigLayer.ExtendsOf(ConfigPath(chain[^1]!))); // el último no extiende a nadie
    }

    [Fact]
    public void LongChains_Load_AndChainReachesTheEnd()
    {
        // juego_sin_horario.json está a 31 "extends" de etapa.json, y una configuración guardada sobre él, a 32.
        Assert.Equal(32, ConfigLayer.Chain(ConfigPath("juego_sin_horario.json")).Count);
        var edited = SimConfig.Load(ConfigPath("juego_sin_horario.json"));
        edited.World.MaxPlantsPerTile = 3;
        string dir = Path.Combine(AppContext.BaseDirectory, "configs", "guardadas_test", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string target = Path.Combine(dir, "mia.json");
            var saved = ConfigLayer.Write(edited, target, ConfigPath("juego_sin_horario.json"), "una nota", When);
            Assert.True(saved.IsLayer);
            File.WriteAllText(target, saved.Text);
            Assert.Equal(edited.ToJson(), SimConfig.Load(target).ToJson());
            var chain = ConfigLayer.Chain(target);
            Assert.Equal(33, chain.Count);
            Assert.Null(ConfigLayer.ExtendsOf(chain[^1])); // llega hasta el final
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AnExtendsCycle_IsAnError_AndChainStopsBeforeRepeating()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "configs", "guardadas_test", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.json"), """{ "extends": "b.json" }""");
            File.WriteAllText(Path.Combine(dir, "b.json"), """{ "extends": "a.json" }""");
            var e = Assert.Throws<ConfigException>(() => SimConfig.Load(Path.Combine(dir, "a.json")));
            Assert.Contains("ciclo", e.Message);
            Assert.Equal(["a.json", "b.json"], ConfigLayer.Chain(Path.Combine(dir, "a.json")).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
