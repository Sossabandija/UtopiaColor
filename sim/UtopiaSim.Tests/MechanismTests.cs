using System.Text.Json.Nodes;
using UtopiaSim.Headless;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>Brotes frágiles, saciedad, pareja a distancia, "extends" y experimentos.</summary>
public class MechanismTests
{
    /// <summary>La configuración original con un parche JSON encima.</summary>
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    [Fact]
    public void JsonMerge_MergesObjectsAndNamedLists()
    {
        var target = SimConfig.ParseObject("""
            { "a": 1, "o": { "x": 1, "y": 2 }, "list": [1, 2],
              "species": [ { "name": "p", "v": 1, "w": 1 }, { "name": "q", "v": 2 } ] }
            """, "base");
        var patch = SimConfig.ParseObject("""
            { "a": null, "o": { "y": 3 }, "list": [9],
              "species": [ { "name": "q", "v": 5 }, { "name": "r", "v": 7 } ] }
            """, "parche");
        var r = (JsonObject)JsonMerge.Apply(target, patch)!;

        Assert.False(r.ContainsKey("a"));                       // null borra
        Assert.Equal(1, r["o"]!["x"]!.GetValue<int>());         // objetos: campo por campo
        Assert.Equal(3, r["o"]!["y"]!.GetValue<int>());
        Assert.Equal("[9]", r["list"]!.ToJsonString());         // listas de números: se reemplazan
        var species = r["species"]!.AsArray();
        Assert.Equal(new[] { "p", "q", "r" }, species.Select(s => s!["name"]!.GetValue<string>()));
        Assert.Equal(1, species[0]!["w"]!.GetValue<int>());     // "p" no se tocó
        Assert.Equal(5, species[1]!["v"]!.GetValue<int>());     // "q" se mezcló por nombre
        Assert.Equal(7, species[2]!["v"]!.GetValue<int>());     // "r" se agregó
        Assert.Equal(2, patch["species"]!.AsArray().Count);     // el parche no cambia
    }

    [Fact]
    public void Extends_ReadsBaseAndAppliesChanges()
    {
        string dir = Path.Combine(Path.GetTempPath(), "utopia-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(ConfigPath("original.json"), Path.Combine(dir, "original.json"));
            File.WriteAllText(Path.Combine(dir, "hijo.json"), """
                // comentarios permitidos
                { "extends": "original.json", "species": [ { "name": "carnivoro", "digestDays": 0.5 } ] }
                """);
            File.WriteAllText(Path.Combine(dir, "nieto.json"), """{ "extends": "hijo.json", "world": { "size": 20 } }""");

            var cfg = SimConfig.Load(Path.Combine(dir, "nieto.json"));
            Assert.Equal(20, cfg.World.Size);
            Assert.Equal(0.5, cfg.Species.Single(s => s.Name == "carnivoro").DigestDays);
            Assert.Equal(0, cfg.Species.Single(s => s.Name == "herbivoro").DigestDays);
            Assert.Equal(77, cfg.Species.Single(s => s.Name == "planta").InitialCount);

            File.WriteAllText(Path.Combine(dir, "ciclo.json"), """{ "extends": "ciclo.json" }""");
            Assert.Throws<ConfigException>(() => SimConfig.Load(Path.Combine(dir, "ciclo.json")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Seedlings_DieOnlyWhileSmall()
    {
        var cfg = OriginalWith("""
            { "world": { "maxPlantsPerTile": 4 },
              "species": [
                { "name": "planta", "plant": { "seedling": { "untilSize": 0.3, "riskPerDay": 5, "shadeRiskPerDay": 25, "terrainRiskPerDay": 3 } } },
                { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """);
        var sim = new Simulation(cfg, seed: 2);
        int seedlingDeaths = 0;
        sim.EventRaised += e =>
        {
            if (e is not { Type: SimEventType.Died, Cause: DeathCause.Seedling }) return;
            seedlingDeaths++;
            Assert.True(e.Subject.Landed);
            Assert.True(e.Subject.PlantSize < 0.3, $"murió como brote con tamaño {e.Subject.PlantSize}");
        };
        for (int i = 0; i < 3000; i++) sim.Step();

        Assert.True(seedlingDeaths > 50, $"solo {seedlingDeaths} brotes murieron");
        Assert.Equal(seedlingDeaths, sim.Stats.Deaths[0, (int)DeathCause.Seedling]);
        Assert.All(sim.Creatures.Where(c => c.IsPlant && c.Landed && c.PlantSize >= 0.3),
            c => Assert.Equal(0, sim.SeedlingRiskPerDay(c)));
    }

    [Fact]
    public void Original_HasNoSeedlingDeaths()
    {
        var sim = new Simulation(Original(), seed: 2);
        for (int i = 0; i < 3000; i++) sim.Step();
        Assert.Equal(0, sim.Stats.Deaths[0, (int)DeathCause.Seedling]);
        Assert.True(sim.Stats.Deaths[0, (int)DeathCause.Crowded] > 0);
    }

    [Fact]
    public void Original_PlantsAreNotOldTrampledNorDisplaced()
    {
        var sim = new Simulation(Original(), seed: 2);
        for (int i = 0; i < 3000; i++) sim.Step();
        foreach (var cause in new[] { DeathCause.OldAge, DeathCause.Trampled, DeathCause.Displaced })
            Assert.Equal(0, sim.Stats.Deaths[0, (int)cause]);
    }

    [Fact]
    public void OldAge_PlantsDieOnlyAfterFromDays()
    {
        var cfg = OriginalWith("""
            { "species": [ { "name": "planta", "plant": { "oldAge": { "fromDays": 0.3, "riskPerDay": 20 } } },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """);
        var sim = new Simulation(cfg, seed: 2);
        int old = 0;
        sim.EventRaised += e =>
        {
            if (e is not { Type: SimEventType.Died, Cause: DeathCause.OldAge }) return;
            old++;
            Assert.True(sim.AgeDays(e.Subject) >= 0.3, $"murió de vieja con {sim.AgeDays(e.Subject)} días");
        };
        for (int i = 0; i < 1.5 * cfg.World.TicksPerDay; i++) sim.Step();

        Assert.True(old > 30, $"solo {old} murieron de viejas");
        Assert.Equal(old, sim.Stats.Deaths[0, (int)DeathCause.OldAge]);
        // Con 20 por día, pasado medio día más casi ninguna sigue viva (e^-10 cada una).
        Assert.All(sim.Creatures.Where(c => c.IsPlant), c => Assert.True(sim.AgeDays(c) < 0.8));
    }

    [Fact]
    public void Juego_PlantsGrowOldFrom12Days_AndJuegoSinVejezIsTheGameOfBefore()
    {
        var oldAge = SimConfig.Load(ConfigPath("juego.json")).Species.Single(s => s.Name == "planta").Plant!.OldAge!;
        Assert.Equal((12.0, 0.1), (oldAge.FromDays, oldAge.RiskPerDay));
        // juego_sin_vejez.json es juego.json de antes (en el mapa de 72 × 72, que se agrandó después: juego_mapa_72.json)
        // sin la vejez.
        var game = SimConfig.Load(ConfigPath("juego_mapa_72.json"));
        var plant = game.Species.Single(s => s.Name == "planta").Plant!;
        Assert.Equal((12.0, 0.1), (plant.OldAge!.FromDays, plant.OldAge.RiskPerDay));
        plant.OldAge = null;
        Assert.Equal(SimConfig.Load(ConfigPath("juego_sin_vejez.json")).ToJson(), game.ToJson());
    }

    [Fact]
    public void Juego_Is108Tiles_AndJuegoMapa72IsTheGameOfBefore()
    {
        Assert.Equal(108, SimConfig.Load(ConfigPath("juego.json")).World.Size);
        // juego_mapa_72.json es juego.json de antes (con la densidad de antes, que se bajó después: juego_denso.json) con
        // el mapa de antes: el de ecosistema10.json (que juego.json no cambiaba), con sus 20 conejos hibernando.
        var game = SimConfig.Load(ConfigPath("juego_denso.json"));
        Assert.Equal(108, game.World.Size);
        var eco = SimConfig.Load(ConfigPath("ecosistema10.json"));
        game.World.Size = eco.World.Size;
        game.World.WaterLevelTiles = eco.World.WaterLevelTiles;
        game.Seasons!.HillMinHeight = eco.Seasons!.HillMinHeight;
        foreach (var sp in game.Species)
        {
            var before = eco.Species.Single(s => s.Name == sp.Name);
            sp.InitialCount = before.InitialCount;
            if (sp.Burrows is { } b)
            {
                b.Count = before.Burrows!.Count;
                b.Dig!.MaxCount = before.Burrows.Dig!.MaxCount;
            }
            if (sp.Hibernation is { } h && before.Hibernation is { } hb) h.Caves = hb.Caves;
        }
        var rabbits = game.Species.Single(s => s.Name == "herbivoro").Hibernation!;
        Assert.Equal(45, rabbits.MaxHibernating);
        rabbits.MaxHibernating = 20;
        Assert.Equal(SimConfig.Load(ConfigPath("juego_mapa_72.json")).ToJson(), game.ToJson());
    }

    [Fact]
    public void Juego_HasHalfTheDensity_WithFoxesThatSpendAndBreedLess_AndJuegoDensoIsTheGameOfBefore()
    {
        var game = SimConfig.Load(ConfigPath("juego_plantas_cada_tick.json")); // juego.json, con las plantas de antes
        var soil = game.World.Fertility!;
        Assert.Equal((0.1, 0.775, 1, 1), (soil.Fertile, soil.Sterile, soil.FertilePlants, soil.CultivablePlants));
        var plants = game.Species.Single(s => s.Name == "planta");
        var rabbits = game.Species.Single(s => s.Name == "herbivoro");
        var foxes = game.Species.Single(s => s.Name == "carnivoro");
        Assert.Equal((347, 117, 27), (plants.InitialCount, rabbits.InitialCount, foxes.InitialCount));
        Assert.Equal((135, 1350, 23), (rabbits.Burrows!.Count, rabbits.Burrows.Dig!.MaxCount, rabbits.Hibernation!.MaxHibernating));
        Assert.Equal((9, 3), (foxes.Hibernation!.Caves, foxes.Hibernation.HibernateCapacity));
        Assert.Equal(13.2, foxes.NeedRates![0]);
        Assert.Equal(0.5, foxes.BreedCooldownDays);
        // juego_denso.json es juego.json de antes: el doble de plantas y animales, 65% de la tierra estéril, 2 plantas por
        // casilla fértil y los zorros gastando y criando como antes.
        soil.Sterile = 0.65;
        soil.FertilePlants = 2;
        plants.InitialCount = 693;
        rabbits.InitialCount = 234;
        rabbits.Burrows.Count = 270;
        rabbits.Burrows.Dig.MaxCount = 2700;
        rabbits.Hibernation.MaxHibernating = 45;
        foxes.InitialCount = 54;
        foxes.Hibernation.HibernateCapacity = 5;
        foxes.NeedRates[0] = 16.5;
        foxes.BreedCooldownDays = 0;
        Assert.Equal(SimConfig.Load(ConfigPath("juego_denso.json")).ToJson(), game.ToJson());
    }

    [Fact]
    public void Juego_UpdatesPlantsEvery10Ticks_AndJuegoPlantasCadaTickIsTheGameOfBefore()
    {
        Assert.Equal(10, SimConfig.Load(ConfigPath("juego.json")).World.PlantUpdateEvery);
        // juego_plantas_cada_tick.json es juego.json de antes (con los zorros saliendo de hibernar el día 4 de la
        // primavera, que se adelantó después: juego_zorros_dia4.json): las plantas establecidas crecen en cada tick.
        var game = SimConfig.Load(ConfigPath("juego_zorros_dia4.json"));
        Assert.Equal(10, game.World.PlantUpdateEvery);
        game.World.PlantUpdateEvery = 1;
        Assert.Equal(SimConfig.Load(ConfigPath("juego_plantas_cada_tick.json")).ToJson(), game.ToJson());
        // Lo de antes sigue siendo lo que se midió.
        foreach (var before in new[] { "juego_denso.json", "juego_mapa_72.json", "juego_sin_vejez.json", "juego_sin_horario.json" })
            Assert.Equal(1, SimConfig.Load(ConfigPath(before)).World.PlantUpdateEvery);
    }

    [Fact]
    public void Juego_FoxesWakeOnSpringDay2_AndJuegoZorrosDia4IsTheGameOfBefore()
    {
        var game = SimConfig.Load(ConfigPath("juego.json"));
        var wake = game.Species.Single(s => s.Name == "carnivoro").Hibernation!;
        Assert.Equal(("primavera", 2), (wake.WakeSeason, wake.WakeDay));
        // juego_zorros_dia4.json es juego.json de antes: los zorros salen el día 4 de la primavera.
        wake.WakeDay = 4;
        Assert.Equal(SimConfig.Load(ConfigPath("juego_zorros_dia4.json")).ToJson(), game.ToJson());
        // Lo de antes sigue siendo lo que se midió; los conejos siguen saliendo el día 10 del invierno.
        foreach (var before in new[] { "juego_plantas_cada_tick.json", "juego_denso.json", "juego_mapa_72.json", "juego_sin_vejez.json", "juego_sin_horario.json" })
            Assert.Equal(4, SimConfig.Load(ConfigPath(before)).Species.Single(s => s.Name == "carnivoro").Hibernation!.WakeDay);
        var rabbits = game.Species.Single(s => s.Name == "herbivoro").Hibernation!;
        Assert.Equal(("invierno", 10), (rabbits.WakeSeason, rabbits.WakeDay));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplaceSprouts_ASeedTakesTheSpotOfASprout_OnlyAPalerOneWithStrongerGene(bool byColor)
    {
        string stronger = byColor ? """, "strongerGene": "color" """ : "";
        var cfg = OriginalWith($$"""
            { "species": [ { "name": "planta", "mutation": { "color": { "maxStep": 0.3, "exponent": 1 } },
                             "plant": { "replaceSprouts": { "untilSize": 0.75{{stronger}} } } },
                           { "name": "herbivoro", "initialCount": 0 }, { "name": "carnivoro", "initialCount": 0 } ] }
            """);
        var sim = new Simulation(cfg, seed: 2);
        int color = sim.Genes.Single(g => g.Name == "color").Index, displaced = 0;
        sim.EventRaised += e =>
        {
            if (e is not { Type: SimEventType.Died, Cause: DeathCause.Displaced }) return;
            displaced++;
            Creature sprout = e.Subject, seed = e.Other!;
            Assert.True(sprout.Landed && sprout.PlantSize < 0.75, $"desplazó a una de tamaño {sprout.PlantSize}");
            Assert.True(seed.Landed && !seed.Dead);
            Assert.Equal((seed.TileX, seed.TileY), (sprout.TileX, sprout.TileY));
            if (byColor) Assert.True(DiskSpace.Saturation(seed.Genes[color]) > DiskSpace.Saturation(sprout.Genes[color]));
        };
        for (int i = 0; i < 3000; i++) sim.Step();

        Assert.True(displaced > 20, $"solo {displaced} brotes desplazados");
        Assert.Equal(displaced, sim.Stats.Deaths[0, (int)DeathCause.Displaced]);
        Assert.True(sim.Stats.Deaths[0, (int)DeathCause.Crowded] > 0); // si no hay brote que desplazar, muere como siempre
    }

    [Fact]
    public void Trample_AnimalsWalkingKillTheSmallPlantsUnderThem()
    {
        var cfg = OriginalWith("""
            { "species": [ { "name": "planta", "plant": { "trample": { "maxSize": 0.5, "chancePerPass": 1, "radiusPx": 20 } } } ] }
            """);
        var sim = new Simulation(cfg, seed: 2);
        int trampled = 0;
        sim.EventRaised += e =>
        {
            if (e is not { Type: SimEventType.Died, Cause: DeathCause.Trampled }) return;
            trampled++;
            Assert.True(e.Subject.Landed && e.Subject.PlantSize < 0.5, $"pisó una de tamaño {e.Subject.PlantSize}");
            Assert.False(e.Other!.IsPlant);
            Assert.True(sim.Map.LoopDistance(e.Other.X, e.Other.Y, e.Subject.X, e.Subject.Y) < 20);
        };
        for (int i = 0; i < 3000; i++) sim.Step();

        Assert.True(trampled > 10, $"solo {trampled} plantas pisadas");
        Assert.Equal(trampled, sim.Stats.Deaths[0, (int)DeathCause.Trampled]);
    }

    [Theory]
    [InlineData("""{ "oldAge": { "riskPerDay": 0 } }""")]
    [InlineData("""{ "oldAge": { "fromDays": -1 } }""")]
    [InlineData("""{ "replaceSprouts": { "untilSize": 0 } }""")]
    [InlineData("""{ "replaceSprouts": { "strongerGene": "tamaño" } }""")]
    [InlineData("""{ "replaceSprouts": { "seasons": [ "primavera" ] } }""")] // original.json no tiene estaciones
    [InlineData("""{ "trample": { "chancePerPass": 1.5 } }""")]
    [InlineData("""{ "trample": { "radiusPx": 0 } }""")]
    public void PlantRenewal_InvalidConfigIsRejected(string plant) =>
        Assert.Throws<ConfigException>(() => OriginalWith($$"""{ "species": [ { "name": "planta", "plant": {{plant}} } ] }"""));

    [Fact]
    public void Digesting_PredatorWaitsBeforeEatingAgain()
    {
        var sim = new Simulation(OriginalWith("""{ "species": [ { "name": "carnivoro", "digestDays": 0.5 } ] }"""), seed: 1);
        var digestUntil = new Dictionary<int, long>();
        int meals = 0;
        sim.EventRaised += e =>
        {
            if (e.Type != SimEventType.Ate || e.Subject.Def.Name != "carnivoro") return;
            meals++;
            if (digestUntil.TryGetValue(e.Subject.Id, out long until))
                Assert.True(sim.Tick >= until, $"#{e.Subject.Id} comió en el tick {sim.Tick}, digería hasta {until}");
            Assert.True(e.Subject.DigestUntil > sim.Tick);
            digestUntil[e.Subject.Id] = e.Subject.DigestUntil;
        };
        for (int i = 0; i < sim.Config.World.TicksPerDay; i++) sim.Step();
        Assert.True(meals > 5, $"los carnívoros comieron solo {meals} veces");
    }

    [Theory]
    [InlineData(null, false)] // visión normal: 8.6 casillas
    [InlineData(18.0, true)]
    public void MateRange_FindsDistantPartner(double? range, bool expectFound)
    {
        string mate = range is double r ? $", \"mateRangeTiles\": {r.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "";
        var sim = new Simulation(OriginalWith($$"""
            { "species": [ { "name": "planta", "initialCount": 0 }, { "name": "herbivoro", "initialCount": 0 },
                           { "name": "carnivoro", "initialCount": 2 {{mate}} } ] }
            """), seed: 1);
        var a = sim.Creatures[0];
        var b = sim.Creatures[1];
        double tile = sim.Map.TileSize;
        a.X = 5 * tile;
        a.Y = 5 * tile;
        b.X = 17 * tile; // a 12 casillas
        b.Y = 5 * tile;
        foreach (var c in new[] { a, b })
        {
            Array.Fill(c.Needs, 1.0);
            c.Needs[Need.Mate] = 0.6; // lo más urgente: buscar pareja
        }

        sim.Step();
        Assert.Equal(Need.Mate, a.TopNeed);
        Assert.Equal(expectFound ? b : null, a.TargetCreature);
    }

    [Theory]
    [InlineData("coexistencia.json", "original.json")]
    [InlineData("refugio_adultas.json", "original.json")]
    [InlineData("refugio_etapa.json", "etapa.json")]
    [InlineData("dispersion.json", "etapa_refugio.json")]
    [InlineData("depredadores.json", "dispersion.json")]
    [InlineData("madrigueras.json", "dispersion.json")]
    [InlineData("cobertura.json", "dispersion.json")]
    [InlineData("diploide.json", "agua_madrigueras.json")]
    [InlineData("cavar.json", "agua_madrigueras.json")]
    [InlineData("arranque.json", "madrigueras_cavadas.json")]
    [InlineData("cavar_huyendo.json", "madrigueras_cavadas.json")]
    [InlineData("derrumbe.json", "madrigueras_cavadas.json")]
    [InlineData("hambre.json", "madrigueras_derrumbe.json")]
    [InlineData("dispersion_basica.json", "arranque_comidos.json")]
    [InlineData("salir_de_la_zona.json", "zona_basica.json")]
    [InlineData("semillas_fruto.json", "arranque_comidos.json")]
    [InlineData("fruto_planta_comida.json", "frutos_tragados.json")]
    [InlineData("criar_llenos.json", "arranque_comidos.json")]
    [InlineData("partir_del_blanco.json", "arranque_comidos.json")]
    [InlineData("ajustes.json", "colores_blanco.json")]
    [InlineData("refugio_ventana.json", "ventana_carnivoros.json")]
    [InlineData("veda.json", "ventana_carnivoros.json")]
    [InlineData("madrigueras_color.json", "madrigueras_color.json")]
    [InlineData("una_generacion.json", "madrigueras_color.json")]
    [InlineData("plantas_tierra.json", "madrigueras_color.json")]
    [InlineData("estaciones.json", "ecosistema.json")]
    [InlineData("invierno_cerros.json", "ecosistema2.json")]
    [InlineData("marchitar_gradual.json", "invierno_cerros.json")]
    [InlineData("defensa_plantas.json", "ecosistema.json")]
    [InlineData("defensa_plantas_invierno.json", "marchitar_gradual.json")]
    [InlineData("color_especializadas.json", "marchitar_gradual.json")]
    [InlineData("suelo.json", "ecosistema3.json")]
    [InlineData("plantas_rapidas.json", "ecosistema4.json")]
    [InlineData("suelo_pobre.json", "ecosistema4.json")]
    [InlineData("expresion.json", "ecosistema5.json")]
    [InlineData("manchas_blanco.json", "ecosistema5.json")]
    [InlineData("mundo_grande.json", "ecosistema5.json")]
    [InlineData("hibernacion.json", "ecosistema6.json")]
    [InlineData("bosques.json", "ecosistema7.json")]
    public void ShippedExperiments_BuildAllCombinations(string file, string baseFile)
    {
        var exp = Experiment.Load(ConfigPath(Path.Combine("experimentos", file)));
        var variants = exp.Variants();
        int n = exp.Mechanisms.Count;

        Assert.Equal(1 << n, variants.Count);
        Assert.Equal("base", variants[0].Name);
        Assert.Equal(string.Join('+', exp.Mechanisms.Select(m => m.Name)), variants[^1].Name);
        Assert.Equal(variants.Count, variants.Select(v => v.Name).Distinct().Count());
        // La variante base es exactamente la configuración de la que parte.
        Assert.Equal(SimConfig.Load(ConfigPath(baseFile)).ToJson(), variants[0].Config.ToJson());
        // Cada mecanismo cambia algo.
        Assert.All(variants.Skip(1), v => Assert.NotEqual(variants[0].Config.ToJson(), v.Config.ToJson()));
    }
}
