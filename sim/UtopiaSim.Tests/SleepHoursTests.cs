using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Horario de sueño (species.sleep.hours) y el hambre al dormir fuera de su lugar (sleep.otherDrainFactor).</summary>
public class SleepHoursTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    static void RunUntilHour(Simulation sim, double day, double hour)
    {
        long end = (long)Math.Round((day + hour / 24) * sim.Config.World.TicksPerDay);
        while (sim.Tick < end) sim.Step();
    }

    /// <summary>original.json con bosques y arbustos de sobra, y conejos que duermen en un lugar con este sleep.</summary>
    static Simulation Sleepers(string sleep, ulong seed = 1) => new(OriginalWith($$"""
        { "world": { "forest": { "fraction": 0.3, "bushesPerForestTile": 0.3, "bushesPerOpenTile": 0.05, "bushCapacity": 4 } },
          "species": [ { "name": "herbivoro", "sleep": {{sleep}} } ] }
        """), seed);

    /// <summary>Conejos que descansan de 10 a 16, con un sueño que gana a las ganas de pareja y sin dormirse en el camino.</summary>
    const string MiddayRabbits = """{ "hours": [10, 16], "windDownHours": 1.5, "depth": 0.3, "forceAt": 0 }""";

    List<Creature> Rabbits(Simulation sim) =>
        sim.Creatures.Where(c => c.Species == sim.FindSpecies("herbivoro")!.Index).ToList();

    [Fact]
    public void RestAt_IsDepthInItsHours_GoesDownBefore_AndIsOneTheRestOfTheDay()
    {
        var s = new SleepConfig { Hours = [10, 16, 23, 3], WindDownHours = 2, Depth = 0.4 };
        Assert.Equal(0.4, s.RestAt(10, 0.6));
        Assert.Equal(0.4, s.RestAt(15.99, 0.6));
        Assert.Equal(1, s.RestAt(16, 0.6));      // termina el tramo: despierta
        Assert.Equal(1, s.RestAt(20, 0.6));
        Assert.Equal(0.7, s.RestAt(9, 0.6), 12);  // a 1 hora de las 10, a mitad de camino entre 1 y 0,4
        Assert.Equal(0.55, s.RestAt(9.5, 0.6), 12); // a media hora, a un cuarto del camino
        Assert.Equal(1, s.RestAt(8, 0.6));        // a 2 horas: todavía nada
        // El tramo de 23 a 3 cruza la medianoche.
        Assert.Equal(0.7, s.RestAt(22, 0.6), 12);
        Assert.Equal(0.4, s.RestAt(23.5, 0.6));
        Assert.Equal(0.4, s.RestAt(0, 0.6));
        Assert.Equal(0.4, s.RestAt(2.99, 0.6));
        Assert.Equal(1, s.RestAt(3, 0.6));
        // Sin depth, el de needs.caps; sin windDownHours, el sueño llega de golpe.
        var plain = new SleepConfig { Hours = [10, 16], WindDownHours = 0 };
        Assert.Equal(0.6, plain.RestAt(12, 0.6));
        Assert.Equal(1, plain.RestAt(9.99, 0.6));
        // Un tramo que termina a las 24 es hasta medianoche.
        var evening = new SleepConfig { Hours = [20, 24], WindDownHours = 1, Depth = 0.2 };
        Assert.Equal(0.2, evening.RestAt(23.9, 0.6));
        Assert.Equal(1, evening.RestAt(0, 0.6));
    }

    [Fact]
    public void WindowAt_AndWindingDownTo_TellWhichStretch()
    {
        var s = new SleepConfig { Hours = [10, 16, 23, 3], WindDownHours = 2 };
        Assert.Equal((10.0, 16.0), s.WindowAt(12));
        Assert.Equal((23.0, 3.0), s.WindowAt(1));
        Assert.Null(s.WindowAt(16));
        Assert.Null(s.WindowAt(9));
        Assert.Equal((10.0, 16.0), s.WindingDownTo(9));
        Assert.Equal((23.0, 3.0), s.WindingDownTo(21.5));
        Assert.Null(s.WindingDownTo(7.9)); // todavía no le da sueño
        Assert.Null(s.WindingDownTo(12));  // ya está descansando
    }

    [Fact]
    public void Juego_HasTheSchedule_AndJuegoSinHorarioIsTheGameOfBefore()
    {
        var game = SimConfig.Load(ConfigPath("juego.json"));
        var without = SimConfig.Load(ConfigPath("juego_sin_horario.json"));
        var before = SimConfig.Load(ConfigPath("ecosistema10.json")); // juego.json no cambiaba sleep ni predationHalfWidth
        Assert.Equal([10.0, 16.0], game.Species.First(s => s.Name == "herbivoro").Sleep!.Hours!);
        Assert.Equal([8.0, 17.0], game.Species.First(s => s.Name == "carnivoro").Sleep!.Hours!);
        foreach (var sp in without.Species.Where(s => s.Kind == SpeciesKind.Animal))
        {
            var old = before.Species.First(s => s.Name == sp.Name);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(old.Sleep), System.Text.Json.JsonSerializer.Serialize(sp.Sleep));
            Assert.Null(sp.PredationHalfWidth);
        }
        // Sin el horario y sus ajustes (sleep y predationHalfWidth), juego.json de antes (sin la caída en otoño, que se
        // adoptó después: juego_sin_otono.json) es juego_sin_horario.json.
        var gameBefore = SimConfig.Load(ConfigPath("juego_sin_otono.json"));
        foreach (var sp in gameBefore.Species)
        {
            var same = without.Species.First(s => s.Name == sp.Name);
            (sp.Sleep, sp.PredationHalfWidth) = (same.Sleep, same.PredationHalfWidth);
        }
        Assert.Equal(without.ToJson(), gameBefore.ToJson());
    }

    [Fact]
    public void TheScheduleExperiment_IsTheGameBeforeTheAutumnFall_AndJuegoSinHorario()
    {
        var exp = UtopiaSim.Headless.Experiment.Load(ConfigPath(Path.Combine("experimentos", "horario.json")));
        var variants = exp.Variants();
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_otono.json")).ToJson(), variants.Single(v => v.Name == "base").Config.ToJson());
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_horario.json")).ToJson(),
            variants.Single(v => v.Name == "sin_horario").Config.ToJson());
    }

    [Fact]
    public void Hour_GoesFromMidnightToMidnight()
    {
        var sim = new Simulation(Original(), 1);
        Assert.Equal(0, sim.Hour);
        RunUntilHour(sim, 0, 12);
        Assert.Equal(12, sim.Hour, 9);
        RunUntilHour(sim, 1, 0);
        Assert.Equal(0, sim.Hour);
    }

    [Fact]
    public void WithHours_RabbitsRestInTheirHours_AndAreAwakeAtNight()
    {
        var sim = Sleepers(MiddayRabbits);
        double cap = sim.Config.Needs.Caps[Need.Rest];
        var fox = sim.FindSpecies("carnivoro")!.Index;

        RunUntilHour(sim, 0, 13);
        var rabbits = Rabbits(sim);
        Assert.All(rabbits, c => Assert.Equal(0.3, c.Needs[Need.Rest]));
        int asleepAtNoon = rabbits.Count(c => c.Asleep);
        Assert.True(asleepAtNoon > rabbits.Count / 2, $"a las 13 duermen {asleepAtNoon} de {rabbits.Count}");
        Assert.All(rabbits.Where(c => c.Asleep), c => Assert.True(sim.AtSleepPlace(c)));
        // Los zorros, sin horario, siguen la luz como siempre.
        Assert.All(sim.Creatures.Where(c => c.Species == fox),
            c => Assert.Equal(cap + (1 - cap) * sim.Daylight, c.Needs[Need.Rest]));

        RunUntilHour(sim, 0, 23);
        rabbits = Rabbits(sim);
        Assert.All(rabbits, c => Assert.Equal(1, c.Needs[Need.Rest]));
        Assert.DoesNotContain(rabbits, c => c.Asleep || c.SleepPlace != SleepPlace.None);
    }

    [Fact]
    public void BeforeTheirHours_TheyGetSleepy_AndGoToTheirPlace()
    {
        var sim = Sleepers(MiddayRabbits);
        var cfg = sim.FindSpecies("herbivoro")!.Config.Sleep!;
        double cap = sim.Config.Needs.Caps[Need.Rest];

        RunUntilHour(sim, 0, 8);
        Assert.DoesNotContain(Rabbits(sim), c => c.Asleep || c.SleepPlace != SleepPlace.None); // todavía no les da sueño

        bool walkedToAPlace = false;
        while (sim.Hour < 10)
        {
            for (int i = 0; i < 20; i++) sim.Step();
            var rabbits = Rabbits(sim);
            Assert.All(rabbits, c => Assert.Equal(cfg.RestAt(sim.Hour, cap), c.Needs[Need.Rest]));
            walkedToAPlace |= rabbits.Any(c => !c.Asleep && c.SleepPlace is SleepPlace.Bush or SleepPlace.Burrow or SleepPlace.Forest);
            // Con forceAt 0 nadie se duerme en el camino: quien duerme, duerme en su lugar.
            Assert.All(rabbits.Where(c => c.Asleep), c => Assert.True(sim.AtSleepPlace(c)));
        }
        Assert.True(walkedToAPlace, "antes de las 10 alguno va caminando a su arbusto, madriguera o bosque");
        Assert.Contains(Rabbits(sim), c => c.Asleep && c.SleepPlace != SleepPlace.Open);
    }

    [Fact]
    public void Foxes_WithHours_SleepInTheirCavesByDay()
    {
        var sim = new Simulation(OriginalWith("""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "world": { "forest": { "fraction": 0.3 } },
              "species": [ { "name": "carnivoro",
                "sleep": { "places": [ "cave" ], "searchTiles": 100, "forceAt": 0, "hours": [8, 17], "depth": 0.3 },
                "hibernation": { "season": "invierno", "wakeSeason": "primavera", "wakeDay": 1, "caves": 2, "capacity": 20 } } ] }
            """), 1);
        int fox = sim.FindSpecies("carnivoro")!.Index;
        RunUntilHour(sim, 0, 14);
        var foxes = sim.Creatures.Where(c => c.Species == fox).ToList();
        var atCave = foxes.Where(c => c.Asleep && c.SleepPlace == SleepPlace.Cave).ToList();
        Assert.NotEmpty(atCave);
        Assert.All(atCave, c => Assert.True(sim.AtSleepPlace(c)));
        RunUntilHour(sim, 0, 23);
        Assert.DoesNotContain(sim.Creatures, c => c.Species == fox && (c.Asleep || c.SleepPlace != SleepPlace.None));
    }

    [Fact]
    public void OtherDrainFactor_SleepingOutsideItsPlaces_FoodAndWaterDropSlower()
    {
        var sim = Sleepers("""{ "otherDrainFactor": 0.25 }""");
        RunUntilHour(sim, 0, 23);
        var rates = sim.FindSpecies("herbivoro")!.Config.NeedRates!;
        var nc = sim.Config.Needs;
        var before = sim.Creatures.ToDictionary(c => c, c => (Food: c.Needs[Need.Food], Water: c.Needs[Need.Water]));
        bool Outside(Creature c) => c.Asleep && c.SleepPlace is SleepPlace.Open or SleepPlace.Forest;
        var stayed = sim.Creatures.Where(Outside).ToHashSet();
        var inBush = sim.Creatures.Where(c => c.Asleep && c.SleepPlace == SleepPlace.Bush).ToHashSet();
        const int ticks = 20;
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
            stayed.RemoveWhere(c => !Outside(c));
            inBush.RemoveWhere(c => !c.Asleep || c.SleepPlace != SleepPlace.Bush);
        }
        Assert.NotEmpty(stayed);
        Assert.Contains(stayed, c => c.SleepPlace == SleepPlace.Open);
        // Dormidos no hacen esfuerzo: el hambre ya corre a idleHungerFactor, y afuera además a otherDrainFactor.
        double food = ticks * 0.25 * rates[Need.Food] * nc.RateScale * nc.IdleHungerFactor;
        double water = ticks * 0.25 * rates[Need.Water] * nc.RateScale;
        foreach (var c in stayed)
        {
            Assert.Equal(food, before[c].Food - c.Needs[Need.Food], 9);
            Assert.Equal(water, before[c].Water - c.Needs[Need.Water], 9);
        }
        Assert.NotEmpty(inBush);
        Assert.All(inBush, c => Assert.Equal(before[c], (c.Needs[Need.Food], c.Needs[Need.Water]))); // en el arbusto, nada
    }

    [Fact]
    public void WithoutHours_DepthAndWindDown_ChangeNothing()
    {
        var plain = Sleepers("{}");
        var tuned = Sleepers("""{ "windDownHours": 4, "depth": 0.1, "otherDrainFactor": 1 }""");
        RunUntilHour(plain, 1, 6);
        RunUntilHour(tuned, 1, 6);
        Assert.Equal(plain.Creatures.Select(c => (c.Id, c.X, c.Y, c.Asleep, c.SleepPlace, c.Needs[Need.Food], c.Needs[Need.Rest])),
                     tuned.Creatures.Select(c => (c.Id, c.X, c.Y, c.Asleep, c.SleepPlace, c.Needs[Need.Food], c.Needs[Need.Rest])));
    }

    [Theory]
    [InlineData("""{ "hours": [10] }""")]
    [InlineData("""{ "hours": [10, 16, 20] }""")]
    [InlineData("""{ "hours": [] }""")]
    [InlineData("""{ "hours": [10, 25] }""")]
    [InlineData("""{ "hours": [-1, 5] }""")]
    [InlineData("""{ "hours": [5, 5] }""")]
    [InlineData("""{ "hours": [0, 24] }""")]
    [InlineData("""{ "hours": [10, 16], "windDownHours": -1 }""")]
    [InlineData("""{ "hours": [10, 16], "windDownHours": 24 }""")]
    [InlineData("""{ "hours": [10, 16], "depth": 1.5 }""")]
    [InlineData("""{ "hours": [10, 16], "depth": -0.1 }""")]
    [InlineData("""{ "otherDrainFactor": 2 }""")]
    [InlineData("""{ "otherDrainFactor": -0.1 }""")]
    public void Validation(string sleep)
    {
        Assert.Throws<ConfigException>(() => OriginalWith($$"""{ "species": [ { "name": "herbivoro", "sleep": {{sleep}} } ] }"""));
    }
}
