using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>El jugador atrapa animales (Simulation.Capture) y los suelta (Release).</summary>
public class CaptureTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    static Simulation World(int plants, int herbivores, int carnivores) => new(OriginalWith($$"""
        { "species": [ { "name": "planta", "initialCount": {{plants}} }, { "name": "herbivoro", "initialCount": {{herbivores}} },
                       { "name": "carnivoro", "initialCount": {{carnivores}} } ] }
        """), seed: 1);

    static Creature First(Simulation sim, string species) => sim.Creatures.First(c => c.Def.Name == species);

    [Fact]
    public void Capture_TakesTheAnimalOutOfTheWorld()
    {
        var sim = World(plants: 60, herbivores: 10, carnivores: 0);
        var rabbit = First(sim, "herbivoro");
        int herbivores = sim.Population(rabbit.Species);
        sim.Step();
        var (x, y) = (rabbit.X, rabbit.Y);
        var needs = rabbit.Needs.ToArray();

        sim.Capture(rabbit);
        Assert.True(rabbit.Captured);
        Assert.DoesNotContain(rabbit, sim.Creatures);
        Assert.Equal(herbivores - 1, sim.Population(rabbit.Species));
        var near = new List<Creature>();
        sim.FindInRadius(x, y, 50, rabbit.Species, near);
        Assert.DoesNotContain(rabbit, near); // nadie lo ve

        for (int i = 0; i < 300; i++) sim.Step();
        Assert.False(rabbit.Dead);
        Assert.Equal((x, y), (rabbit.X, rabbit.Y)); // no se mueve
        Assert.Equal(needs, rabbit.Needs);            // ni gasta sus necesidades
    }

    [Fact]
    public void Release_PutsItBackAndItActsAgain()
    {
        var sim = World(plants: 60, herbivores: 10, carnivores: 0);
        var rabbit = First(sim, "herbivoro");
        int herbivores = sim.Population(rabbit.Species);
        sim.Capture(rabbit);
        double width = sim.Map.Width;

        sim.Release(rabbit, width + 300, -200); // fuera del mapa: queda en la copia del toro que corresponde
        Assert.False(rabbit.Captured);
        Assert.Contains(rabbit, sim.Creatures);
        Assert.Equal(herbivores, sim.Population(rabbit.Species));
        Assert.Equal(300, rabbit.X, 6);
        Assert.Equal(width - 200, rabbit.Y, 6);
        Assert.Equal(sim.Map.GroundLevel(rabbit.X, rabbit.Y), rabbit.Z, 6);

        var needs = rabbit.Needs.ToArray();
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.NotEqual(needs, rabbit.Needs); // vuelve a gastar
        Assert.True(rabbit.TopNeed >= 0);     // y decidió qué hacer
    }

    [Fact]
    public void ACarnivoreCannotEatACapturedRabbit()
    {
        var sim = World(plants: 0, herbivores: 1, carnivores: 1);
        var rabbit = First(sim, "herbivoro");
        var fox = First(sim, "carnivoro");
        double tile = sim.Map.TileSize;
        double reach = sim.Config.Movement.CollisionDistancePx;
        (rabbit.X, rabbit.Y) = (10 * tile, 10 * tile);
        (fox.X, fox.Y) = (10 * tile + reach + 15, 10 * tile); // cerca, pero todavía sin alcanzarlo
        fox.Angle = Math.PI;                                  // y mirándolo
        Array.Fill(rabbit.Needs, 1.0);
        rabbit.Needs[Need.Food] = 0.5; // en la ventana de presa del carnívoro
        Array.Fill(fox.Needs, 1.0);
        fox.Needs[Need.Food] = 0.3;    // con hambre: va por el conejo
        sim.Step();
        Assert.Same(rabbit, fox.TargetCreature);

        // Se lo lleva el jugador. El carnívoro sigue yendo a donde estaba (no vuelve a buscar hasta su próximo turno).
        sim.Capture(rabbit);
        fox.TickBucket = (int)(sim.Tick % sim.Config.Movement.TickBucketCount); // su próximo turno, en tickBucketCount ticks
        double closest = double.MaxValue;
        for (int i = 0; i < sim.Config.Movement.TickBucketCount - 1; i++)
        {
            sim.Step();
            closest = Math.Min(closest, sim.Map.LoopDistance(fox.X, fox.Y, rabbit.X, rabbit.Y));
        }
        Assert.True(closest < reach, $"el carnívoro no llegó a donde estaba el conejo ({closest:0} px)");
        Assert.False(rabbit.Dead); // llegó, pero el conejo ya no está
        Assert.Equal(0, sim.Stats.Deaths[rabbit.Species, (int)DeathCause.Eaten]);
    }

    [Fact]
    public void CannotCapturePlantsDeadOrCapturedAnimals()
    {
        var sim = World(plants: 20, herbivores: 2, carnivores: 0);
        var plant = First(sim, "planta");
        var rabbit = First(sim, "herbivoro");
        Assert.False(sim.CanCapture(plant));
        Assert.Throws<InvalidOperationException>(() => sim.Capture(plant));

        sim.Capture(rabbit);
        Assert.False(sim.CanCapture(rabbit));
        Assert.Throws<InvalidOperationException>(() => sim.Capture(rabbit));
        sim.Release(rabbit, rabbit.X, rabbit.Y);
        Assert.Throws<InvalidOperationException>(() => sim.Release(rabbit, 0, 0));
    }

    [Fact]
    public void CannotCaptureARabbitInsideItsBurrow()
    {
        var sim = new Simulation(SimConfig.Load(ConfigPath("ecosistema5.json")), seed: 1);
        var rabbit = First(sim, "herbivoro");
        var burrow = sim.Burrows.First(b => b.Species == rabbit.Species);
        Assert.True(sim.CanCapture(rabbit) || sim.InBurrow(rabbit));
        rabbit.Burrow = burrow;
        (rabbit.X, rabbit.Y) = (burrow.X, burrow.Y);
        Assert.True(sim.InBurrow(rabbit));
        Assert.False(sim.CanCapture(rabbit));
    }
}
