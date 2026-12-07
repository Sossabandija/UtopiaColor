using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Animales que le temen al jugador del juego (species.fearsPlayer, Simulation.SetPlayer).</summary>
public class PlayerFearTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    /// <summary>Un conejo solo, sin hambre ni sed, que mira hacia el este y revisa su entorno en el próximo tick.</summary>
    static (Simulation Sim, Creature Rabbit) OneRabbit(bool fears)
    {
        var sim = new Simulation(OriginalWith($$"""
            { "species": [ { "name": "planta", "initialCount": 0 },
                           { "name": "herbivoro", "initialCount": 1, "fearsPlayer": {{(fears ? "true" : "false")}} },
                           { "name": "carnivoro", "initialCount": 0 } ] }
            """), seed: 1);
        var rabbit = sim.Creatures.Single();
        double tile = sim.Map.TileSize;
        (rabbit.X, rabbit.Y, rabbit.Angle) = (10 * tile, 10 * tile, 0);
        Array.Fill(rabbit.Needs, 1.0);
        LookNextTick(sim, rabbit);
        return (sim, rabbit);
    }

    static void LookNextTick(Simulation sim, Creature c) =>
        c.TickBucket = (int)((sim.Tick + 1) % sim.Config.Movement.TickBucketCount);

    [Fact]
    public void FearsPlayer_RabbitFleesFromThePlayer()
    {
        var (sim, rabbit) = OneRabbit(fears: true);
        double tile = sim.Map.TileSize;
        sim.SetPlayer(rabbit.X + 2 * tile, rabbit.Y); // a 2 casillas, al este
        sim.Step();
        Assert.True(rabbit.ThreatIsPlayer);
        Assert.Equal(Need.Safety, rabbit.TopNeed);
        Assert.Equal(TargetKind.Player, rabbit.TargetKind);

        var player = sim.Player!.Value;
        double before = sim.Map.LoopDistance(rabbit.X, rabbit.Y, player.X, player.Y);
        for (int i = 0; i < 120; i++) sim.Step();
        double after = sim.Map.LoopDistance(rabbit.X, rabbit.Y, player.X, player.Y);
        Assert.True(after > before + tile, $"no se alejó: de {before:0} a {after:0} px");
    }

    [Fact]
    public void WithoutFearsPlayer_ThePlayerIsIgnored()
    {
        var (sim, rabbit) = OneRabbit(fears: false);
        sim.SetPlayer(rabbit.X + 2 * sim.Map.TileSize, rabbit.Y);
        sim.Step();
        Assert.False(rabbit.ThreatIsPlayer);
        Assert.Equal(1, rabbit.Needs[Need.Safety]);
        Assert.NotEqual(Need.Safety, rabbit.TopNeed);
    }

    [Fact]
    public void FarPlayer_OrNoPlayer_IsIgnored()
    {
        var (sim, rabbit) = OneRabbit(fears: true);
        sim.Step(); // sin jugador
        Assert.False(rabbit.ThreatIsPlayer);
        Assert.Equal(1, rabbit.Needs[Need.Safety]);

        LookNextTick(sim, rabbit);
        sim.SetPlayer(rabbit.X + 1.01 * sim.Config.Movement.VisionTiles * sim.Map.TileSize, rabbit.Y); // fuera de su vista
        sim.Step();
        Assert.False(rabbit.ThreatIsPlayer);

        LookNextTick(sim, rabbit);
        sim.SetPlayer(rabbit.X + sim.Map.TileSize, rabbit.Y);
        sim.ClearPlayer(); // se fue
        sim.Step();
        Assert.False(rabbit.ThreatIsPlayer);
        Assert.Null(sim.Player);
    }

    [Fact]
    public void NearItsBurrow_ARabbitHidesThereAndCannotBeCaught()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("juego.json")), seed: 1);
        double tile = sim.Map.TileSize;
        var burrow = sim.Burrows.First(b => b.HasRoom && b.Claims == 0);
        var rabbit = sim.Creatures.First(c => c.Species == burrow.Species);
        (rabbit.X, rabbit.Y, rabbit.Angle) = (burrow.X + tile, burrow.Y, 0);
        Array.Fill(rabbit.Needs, 1.0);
        LookNextTick(sim, rabbit);
        sim.SetPlayer(rabbit.X + 2 * tile, rabbit.Y); // del otro lado

        sim.Step();
        Assert.Equal(Need.Safety, rabbit.TopNeed);
        Assert.Same(burrow, rabbit.Burrow);
        Assert.Equal(TargetKind.Refuge, rabbit.TargetKind);
        for (int i = 0; i < 90 && !sim.InBurrow(rabbit); i++) sim.Step();
        Assert.True(sim.InBurrow(rabbit), "no llegó a su madriguera");
        Assert.False(sim.CanCapture(rabbit));
    }

    /// <summary>
    /// juego.json (sin el miedo ni el horario: juego_sin_horario.json) es la variante juego+etapa de
    /// experimentos/diploide_juego.json: ecosistema10 con los conejos de experimentos/manchas_blanco.json y la etapa promediada.
    /// </summary>
    [Fact]
    public void Juego_WithoutFear_IsTheConejosJuegoVariantOfItsExperiment()
    {
        var juego = SimConfig.Load(ConfigPath("juego_sin_horario.json")); // el horario: experimentos/horario.json
        juego.Species.Single(s => s.Name == "herbivoro").FearsPlayer = false;
        juego.Species.Single(s => s.Name == "planta").Plant!.Harvest = null; // solo lleva la cuenta (HarvestTests)
        juego.Shop = null; // los precios del granero no cambian la simulación
        juego.World.Furrows = null; // los surcos naturales: experimentos/surcos.json (abajo)
        var frutos = UtopiaSim.Headless.Experiment.Load(ConfigPath(Path.Combine("experimentos", "frutos.json")));
        Assert.Equal(frutos.Variants().Single(v => v.Name == "conejos+juego").Config.ToJson(), juego.ToJson());
        // Los conejos de "juego" en frutos.json son los de juego+etapa en diploide_juego.json.
        var exp = UtopiaSim.Headless.Experiment.Load(ConfigPath(Path.Combine("experimentos", "diploide_juego.json")));
        Assert.Equal(exp.Variants().Single(v => v.Name == "juego+etapa").Config.ToJson(),
            frutos.Variants().Single(v => v.Name == "juego").Config.ToJson());
        // Los conejos de "juego" son los de manchas_blanco.json.
        var manchas = UtopiaSim.Headless.Experiment.Load(ConfigPath(Path.Combine("experimentos", "manchas_blanco.json")));
        var json = SimConfig.LoadJson(ConfigPath("ecosistema10.json"));
        foreach (var (_, patch) in manchas.Mechanisms) json = (JsonObject)JsonMerge.Apply(json, (JsonObject)patch.DeepClone())!;
        Assert.Equal(SimConfig.FromJson(json, "esperado").ToJson(), exp.Variants().Single(v => v.Name == "juego").Config.ToJson());
        // juego_sin_horario.json (juego.json antes del horario) es la variante surcos de experimentos/surcos.json cuando se
        // midió (hoy su base), y sin surcos, la base de entonces (hoy sin_surcos): las mismas configuraciones.
        var surcos = UtopiaSim.Headless.Experiment.Load(ConfigPath(Path.Combine("experimentos", "surcos.json")));
        var conSurcos = SimConfig.Load(ConfigPath("juego_sin_horario.json"));
        Assert.Equal(conSurcos.ToJson(), surcos.Variants().Single(v => v.Name == "base").Config.ToJson());
        conSurcos.World.Furrows = null;
        Assert.Equal(conSurcos.ToJson(), surcos.Variants().Single(v => v.Name == "sin_surcos").Config.ToJson());
        Assert.NotNull(conSurcos.World.Fertility);
    }

    [Fact]
    public void Juego_WithoutPlayer_FearChangesNothing()
    {
        var fearless = SimConfig.Load(ConfigPath("juego.json"));
        fearless.Species.Single(s => s.Name == "herbivoro").FearsPlayer = false;
        var juego = new Simulation(SimConfig.Load(ConfigPath("juego.json")), seed: 2);
        var sinMiedo = new Simulation(fearless, seed: 2);
        for (int i = 0; i < 600; i++)
        {
            juego.Step();
            sinMiedo.Step();
        }
        Assert.Equal(sinMiedo.Creatures.Select(c => (c.X, c.Y)), juego.Creatures.Select(c => (c.X, c.Y)));
    }
}
