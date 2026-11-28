using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Modo rápido de plantas (world.plantUpdateEvery): crecen lo mismo en promedio, actualizándose menos veces.</summary>
public class PlantUpdateTests
{
    static SimConfig PlantsOnly(int every) => SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
        SimConfig.ParseObject($$"""
            { "world": { "plantUpdateEvery": {{every}} },
              "species": [ { "name": "planta", "initialCount": 600 },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """, "parche"))!, "parche");

    /// <summary>Semillas que soltaron las plantas en 0,4 días, sumando 4 semillas.</summary>
    static long Births(int every)
    {
        long births = 0;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var sim = new Simulation(PlantsOnly(every), seed);
            long ticks = (long)(0.4 * sim.Config.World.TicksPerDay);
            while (sim.Tick < ticks) sim.Step();
            births += sim.Stats.Births[sim.FindSpecies("planta")!.Index];
        }
        return births;
    }

    [Fact]
    public void EveryTenTicks_PlantsGrowAndSeedAsMuchOnAverage()
    {
        long every1 = Births(1), every10 = Births(10);
        Assert.True(every1 > 1000, $"pocas semillas para comparar: {every1}");
        Assert.InRange(every10, every1 * 0.93, every1 * 1.07);
    }

    [Fact]
    public void PlantUpdateEvery_MustBeAtLeastOne()
    {
        Assert.Throws<ConfigException>(() => PlantsOnly(0));
    }
}
