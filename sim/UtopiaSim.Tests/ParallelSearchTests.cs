using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Simulation.ParallelSearches: los ayudantes adelantan búsquedas sin cambiar nada.</summary>
public class ParallelSearchTests
{
    /// <summary>Todo lo que importa de cada ser, en orden: si algo cambió, cambia.</summary>
    static string Digest(Simulation sim) => string.Join(";", sim.Creatures.Select(c =>
        $"{c.Id}:{c.X:R},{c.Y:R},{c.Z:R},{string.Join(",", c.Needs.Select(n => n.ToString("R")))},{c.Dead},{c.Predator?.Id},{c.TargetCreature?.Id}"));

    [Theory]
    [InlineData("juego.json", 1UL)]            // conejos que comen plantas; los zorros llegan después
    [InlineData("juego_sin_llegada.json", 2UL)] // con zorros desde el comienzo: depredadores que se mueren en el tick
    public void SameWorld_AsSearchingOneByOne(string config, ulong seed)
    {
        if (SearchHelpers.Shared == null) return; // con menos de 4 procesadores no hay ayudantes
        var cfg = SimConfig.Load(ConfigPath(config));
        var serial = new Simulation(cfg, seed);
        var parallel = new Simulation(cfg, seed) { ParallelSearches = true };
        long end = (long)(2.5 * cfg.World.TicksPerDay);
        while (serial.Tick < end)
        {
            serial.Step();
            parallel.Step();
            if (serial.Tick % 500 == 0) Assert.True(Digest(serial) == Digest(parallel), $"distintos en el tick {serial.Tick}");
        }
        Assert.Equal(Digest(serial), Digest(parallel));
        Assert.True(parallel.ParallelSearchTicks > 1000, $"los ayudantes buscaron en {parallel.ParallelSearchTicks} de {end} ticks");
        Assert.Equal(0, serial.ParallelSearchTicks);
    }

    /// <summary>Un depredador que se muere de hambre en la fase de decisiones ya no cuenta: se busca otro, como de a uno.</summary>
    [Fact]
    public void PredatorsThatDieInTheTick_AreSearchedAgain()
    {
        if (SearchHelpers.Shared == null) return;
        var cfg = SimConfig.Load(ConfigPath("juego_sin_llegada.json"));
        var serial = new Simulation(cfg, 2);
        var parallel = new Simulation(cfg, 2) { ParallelSearches = true };
        long start = (long)((1 + 20.0 / 24) * cfg.World.TicksPerDay), used = 0; // el día 2 a las 20, con los zorros despiertos
        while (serial.Tick < start || parallel.ParallelSearchTicks == used) // hasta un tick en que buscaron los ayudantes
        {
            used = parallel.ParallelSearchTicks;
            serial.Step();
            parallel.Step();
        }
        int fox = serial.FindSpecies("carnivoro")!.Index, foxes = serial.Population(fox);
        foreach (var sim in new[] { serial, parallel })
            foreach (var c in sim.Creatures.Where(c => c.Species == fox && !c.Dead))
                c.Needs[Need.Food] = 1e-12; // los que no duermen se mueren de hambre en su turno del próximo tick
        long before = parallel.ParallelSearchTicks;
        serial.Step();
        parallel.Step();
        Assert.Equal(before + 1, parallel.ParallelSearchTicks);
        Assert.InRange(parallel.Population(fox), 0, foxes - 5);
        Assert.Equal(Digest(serial), Digest(parallel));
    }
}
