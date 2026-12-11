using System.Text.Json.Nodes;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>
/// Día dilatado: conejos que se esconden en arbustos en su tiempo libre (species.dilatedHide) y zorros que pasean o revisan
/// arbustos (species.dilatedPatrol).
/// </summary>
public class DilatedHideTests
{
    static SimConfig OriginalWith(string patch) =>
        SimConfig.FromJson((JsonObject)JsonMerge.Apply(SimConfig.LoadJson(ConfigPath("original.json")),
            SimConfig.ParseObject(patch, "parche"))!, "parche");

    const string Forest = """{ "fraction": 0.3, "bushesPerForestTile": 0.3, "bushesPerOpenTile": 0.05, "bushCapacity": 4 }""";

    /// <summary>Conejos que descansan de 10 a 16 en arbustos, madrigueras o el bosque.</summary>
    const string MiddayRabbits = """{ "hours": [10, 16], "windDownHours": 1.5, "depth": 0.3, "forceAt": 0 }""";

    /// <summary>
    /// original.json con bosques y arbustos de sobra, conejos que duermen de día, más zorros y sin ganas de pareja (así cazan
    /// más), y lo que se pida.
    /// </summary>
    static SimConfig World(string rabbit = "", string fox = "") => OriginalWith($$"""
        { "world": { "forest": {{Forest}} },
          "species": [ { "name": "herbivoro", "sleep": {{MiddayRabbits}} {{rabbit}} },
                       { "name": "carnivoro", "initialCount": 12, "digestDays": 0.5, "needRates": [16.5, 5.0, 0, 0, 0, -60] {{fox}} } ] }
        """);

    const string Hide = """, "dilatedHide": {}""";
    const string Patrol = """, "dilatedPatrol": {}""";

    static int Rabbit(Simulation sim) => sim.FindSpecies("herbivoro")!.Index;
    static int Fox(Simulation sim) => sim.FindSpecies("carnivoro")!.Index;

    static void RunUntil(Simulation sim, double day, double hour = 0)
    {
        long end = (long)Math.Round((day + hour / 24) * sim.Config.World.TicksPerDay);
        while (sim.Tick < end) sim.Step();
    }

    /// <summary>El cupo reclamado de cada arbusto es el de los que duermen o se esconden en él (o van hacia él).</summary>
    static void AssertClaimsAddUp(Simulation sim)
    {
        var byBush = sim.Creatures.Where(c => !c.Dead && c.Bush != null).GroupBy(c => c.Bush!).ToDictionary(g => g.Key, g => g.Count());
        foreach (var b in sim.Bushes)
            Assert.True(b.Claims == byBush.GetValueOrDefault(b), $"el arbusto ({b.X:0}, {b.Y:0}) tiene {b.Claims} reclamos y {byBush.GetValueOrDefault(b)} animales, en el paso {sim.Steps}");
        foreach (var c in sim.Creatures.Where(c => !c.Dead))
        {
            if (c.HidingInBush) Assert.NotNull(c.Bush);
            if (c.HidingInBush) Assert.Equal(SleepPlace.None, c.SleepPlace);
            if (c.BushSince >= 0) Assert.True(c.HidingInBush || c.Asleep && c.SleepPlace == SleepPlace.Bush, $"{c.Name}: quieto en un arbusto sin esconderse ni dormir ahí");
        }
    }

    [Fact]
    public void Fading_IsEvenOrInStages()
    {
        Assert.Equal(1, Simulation.Fading(0, 300, 0));
        Assert.Equal(0.5, Simulation.Fading(150, 300, 0));
        Assert.Equal(0.25, Simulation.Fading(225, 300, 0));
        Assert.Equal(0, Simulation.Fading(300, 300, 0));
        Assert.Equal(0, Simulation.Fading(5000, 300, 0));
        Assert.Equal(1, Simulation.Fading(5000, null, 0)); // nunca baja
        Assert.Equal(0, Simulation.Fading(0, 0, 0));       // de inmediato
        // En 3 periodos: entero, dos tercios, un tercio, nada.
        Assert.Equal(1, Simulation.Fading(99, 300, 3));
        Assert.Equal(2.0 / 3, Simulation.Fading(100, 300, 3), 12);
        Assert.Equal(2.0 / 3, Simulation.Fading(199, 300, 3), 12);
        Assert.Equal(1.0 / 3, Simulation.Fading(200, 300, 3), 12);
        Assert.Equal(1.0 / 3, Simulation.Fading(299, 300, 3), 12);
        Assert.Equal(0, Simulation.Fading(300, 300, 3));
        // En un periodo: de golpe al final.
        Assert.Equal(1, Simulation.Fading(299, 300, 1));
        Assert.Equal(0, Simulation.Fading(300, 300, 1));
    }

    /// <summary>Sin día dilatado no hacen nada: el mundo es exactamente el mismo.</summary>
    [Fact]
    public void WithoutDilation_TheWorldIsTheSame()
    {
        var plain = new Simulation(World(), 3);
        var with = new Simulation(World(Hide, Patrol), 3);
        RunUntil(plain, 1, 14); // pasa por las horas de dormir en los arbustos
        RunUntil(with, 1, 14);
        Assert.Equal(Fingerprint(plain), Fingerprint(with));
        Assert.Equal(0, with.Stats.BushChecks.Sum());
        Assert.DoesNotContain(with.Creatures, c => c.HidingInBush);
        Assert.Contains(with.Creatures, c => c.BushSince >= 0); // duermen en arbustos, pero sin relojes que corran
        Assert.All(with.Creatures.Where(c => !c.IsPlant), c => Assert.Equal(1, with.BushVisibility(c)));
    }

    /// <summary>
    /// Con tiempo libre se esconden; el cupo de los arbustos siempre cuadra (también al dormirse escondidos y al despertar),
    /// y al terminar el día dilatado salen todos.
    /// </summary>
    [Fact]
    public void Dilated_FreeRabbitsHideInBushes_TheClaimsAddUp_AndTheyComeOutWhenItEnds()
    {
        var sim = new Simulation(World(Hide, Patrol), 4);
        RunUntil(sim, 1, 6);
        sim.TimeDilation = 9.6;
        var h = sim.Config.Species[Rabbit(sim)].DilatedHide!;
        double enter = sim.Config.World.Forest!.BushEnterTiles * sim.Map.TileSize;
        int maxHiding = 0, hidToSleep = 0, wokeHidden = 0;
        var hungry = new List<Creature>();
        var before = new Dictionary<Creature, (bool Hiding, bool Asleep, Bush? Bush, long Since)>();
        while (sim.Tick < (long)(1.75 * sim.Config.World.TicksPerDay)) // de las 6 a las 18: pasa por las horas de dormir
        {
            sim.Step();
            foreach (var c in hungry)
                Assert.False(c.HidingInBush && !c.Dead && c.Needs[Need.Food] < h.MinFood, $"{c.Name} sigue escondido con hambre");
            hungry.Clear();
            var hiding = sim.Creatures.Where(c => c.HidingInBush && c.BushSince >= 0).ToList();
            maxHiding = Math.Max(maxHiding, hiding.Count);
            foreach (var c in hiding)
            {
                // Decide con la comida y el agua de antes de moverse; criar (en el mismo paso) le quita comida: se va en el próximo.
                if (c.Needs[Need.Food] < h.MinFood) hungry.Add(c);
                Assert.True(c.Needs[Need.Water] >= h.MinWater, $"{c.Name} se esconde con sed");
                Assert.True(sim.Map.LoopDistance(c.X, c.Y, c.Bush!.X, c.Bush.Y) <= enter + 1e-9, $"{c.Name} se esconde lejos de su arbusto");
            }
            foreach (var c in sim.Creatures)
            {
                if (!before.TryGetValue(c, out var b) || b.Bush == null || b.Bush != c.Bush || b.Since < 0) continue;
                // Se duerme escondido, o despierta y se queda escondido: el mismo arbusto y los mismos relojes.
                if (b.Hiding && c.Asleep && c.SleepPlace == SleepPlace.Bush) { hidToSleep++; Assert.Equal(b.Since, c.BushSince); }
                if (b.Asleep && c.HidingInBush) { wokeHidden++; Assert.Equal(b.Since, c.BushSince); }
            }
            before = sim.Creatures.ToDictionary(c => c, c => (c.HidingInBush, c.Asleep, c.Bush, c.BushSince));
            if (sim.Steps % 50 == 0) AssertClaimsAddUp(sim);
        }
        Assert.True(maxHiding >= 10, $"a lo más {maxHiding} escondidos a la vez");
        Assert.True(hidToSleep > 0, "nadie se durmió escondido");
        Assert.True(wokeHidden > 0, "nadie despertó y se quedó escondido");
        AssertClaimsAddUp(sim);
        sim.TimeDilation = 1;
        sim.Step();
        Assert.DoesNotContain(sim.Creatures, c => c.HidingInBush);
        AssertClaimsAddUp(sim);
    }

    /// <summary>
    /// Un conejo (que le teme al jugador) recién quieto en su arbusto, en el bosque o fuera de él, y un zorro inmóvil en otra
    /// parte (para mover a mano).
    /// </summary>
    static (Simulation Sim, Creature Rabbit, Creature Fox) HiddenRabbit(string hide = "{}", bool inForest = false)
    {
        var sim = new Simulation(World($$""", "fearsPlayer": true, "dilatedHide": {{hide}}""", """, "speed": 0"""), 4) { TimeDilation = 9.6 };
        Creature? rabbit = null;
        while (rabbit == null)
        {
            sim.Step();
            if (sim.Steps > 1000)
                rabbit = sim.Creatures.FirstOrDefault(c => c.HidingInBush && c.BushSince == sim.Steps && sim.InForest(c.X, c.Y) == inForest);
        }
        // Lleno, sin sed, sin ganas de pareja y sin miedo: se queda escondido mientras dure la prueba.
        rabbit.Needs[Need.Food] = rabbit.Needs[Need.Water] = rabbit.Needs[Need.Mate] = 1;
        rabbit.Needs[Need.Safety] = rabbit.Needs[Need.Care] = 1;
        rabbit.Predator = null;
        var hunter = sim.Creatures.First(c => c.Species == Fox(sim) && !c.Dead);
        // Los demás zorros (inmóviles), al otro lado del mapa: solo cuenta el de la prueba.
        foreach (var other in sim.Creatures.Where(c => c.Species == Fox(sim) && c != hunter))
            Place(sim, other, rabbit, 0.5 * sim.Map.Width * Math.Sqrt(2), Math.PI / 4);
        Place(sim, hunter, rabbit, 0.5 * sim.Map.Width * Math.Sqrt(2), Math.PI / 4);
        return (sim, rabbit, hunter);
    }

    /// <summary>Pone al zorro a <paramref name="distance"/> px del conejo, en la dirección dada.</summary>
    static void Place(Simulation sim, Creature fox, Creature rabbit, double distance, double angle = 0.7)
    {
        fox.X = sim.Map.Wrap(rabbit.X + distance * Math.Cos(angle));
        fox.Y = sim.Map.Wrap(rabbit.Y + distance * Math.Sin(angle));
    }

    /// <summary>A lo que el zorro vería al conejo normalmente: su visión y, con el conejo en el bosque, su visión en el bosque.</summary>
    static double NormalSight(Simulation sim, Creature fox, Creature rabbit)
    {
        double sight = sim.VisionOf(fox);
        if (sim.InForest(rabbit.X, rabbit.Y)) sight = Math.Min(sight, sim.Config.World.Forest!.VisionTiles * sim.Map.TileSize);
        return sight;
    }

    /// <summary>En el bosque, a lo más a la visión en el bosque (3 casillas, contra las 8,6 del zorro).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Visibility_FadesWithTimeInTheBush_ThenNobodySeesIt(bool inForest)
    {
        var (sim, rabbit, fox) = HiddenRabbit("""{ "invisibleSteps": 300 }""", inForest);
        Assert.Equal(inForest, sim.InForest(rabbit.X, rabbit.Y));
        double t = sim.Map.TileSize;
        int capped = 0; // el zorro fuera del bosque y el conejo adentro: lo ve solo hasta la visión en el bosque
        foreach (var (elapsed, visible) in new[] { (0L, 1.0), (150L, 0.5), (240L, 0.2) })
        {
            rabbit.BushSince = sim.Steps - elapsed;
            Assert.Equal(visible, sim.BushVisibility(rabbit), 12);
            foreach (double d in new[] { 0.5, 2.0, 3.0, 4.0, 5.0 })
                for (int k = 0; k < 8; k++)
                {
                    Place(sim, fox, rabbit, d * t, k * Math.PI / 4);
                    double sight = NormalSight(sim, fox, rabbit), distance = sim.Map.LoopDistance(fox.X, fox.Y, rabbit.X, rabbit.Y);
                    Assert.Equal(visible >= 1 || distance <= visible * sight, sim.CanSpot(fox, rabbit));
                    if (visible < 1 && !sim.InForest(fox.X, fox.Y) && distance > visible * sight && distance <= visible * sim.VisionOf(fox)) capped++;
                }
        }
        Assert.Equal(inForest, capped > 0);
        rabbit.BushSince = sim.Steps - 300;
        Assert.Equal(0, sim.BushVisibility(rabbit));
        Place(sim, fox, rabbit, 5);
        Assert.False(sim.CanSpot(fox, rabbit)); // ni pegado a él
        sim.TimeDilation = 1;
        Assert.Equal(1, sim.BushVisibility(rabbit)); // sin día dilatado, como siempre
        Assert.True(sim.CanSpot(fox, rabbit));
    }

    /// <summary>Si lo atrapa el jugador o se muere escondido, suelta su arbusto: el cupo cuadra.</summary>
    [Fact]
    public void Exits_CaptureAndDeath_ReleaseTheBush()
    {
        var (sim, rabbit, _) = HiddenRabbit();
        var bush = rabbit.Bush!;
        int claims = bush.Claims;
        sim.Capture(rabbit);
        Assert.False(rabbit.HidingInBush);
        Assert.Null(rabbit.Bush);
        Assert.Equal(-1, rabbit.BushSince);
        Assert.Equal(claims - 1, bush.Claims);
        AssertClaimsAddUp(sim);

        (sim, rabbit, _) = HiddenRabbit();
        rabbit.Needs[Need.Food] = 1e-12; // se muere de hambre en el próximo paso, antes de decidir: escondido
        sim.Step();
        Assert.Equal(DeathCause.Starved, rabbit.CauseOfDeath);
        Assert.Null(rabbit.Bush);
        AssertClaimsAddUp(sim);
    }

    /// <summary>Al empezar el invierno, los escondidos que se van a hibernar sueltan su arbusto.</summary>
    [Fact]
    public void Exits_GoingToHibernate_ReleasesTheBush()
    {
        var sim = new Simulation(OriginalWith($$"""
            { "seasons": { "lengthDays": 1, "list": [ { "name": "verano" }, { "name": "invierno" }, { "name": "primavera" } ] },
              "world": { "forest": {{Forest}} },
              "species": [ { "name": "herbivoro", "sleep": {{MiddayRabbits}}, "dilatedHide": {},
                             "hibernation": { "season": "invierno", "wakeSeason": "primavera", "wakeDay": 1, "caves": 4, "capacity": 100 } } ] }
            """), 4);
        RunUntil(sim, 0, 20);
        sim.TimeDilation = 9.6;
        int left = 0;
        while (sim.Tick < (long)(1.1 * sim.Config.World.TicksPerDay))
        {
            var hiding = sim.Creatures.Where(c => c.HidingInBush).ToList();
            sim.Step();
            foreach (var c in hiding.Where(c => c.Cave != null))
            {
                left++;
                Assert.False(c.HidingInBush);
                Assert.Null(c.Bush);
            }
            if (sim.Steps % 50 == 0) AssertClaimsAddUp(sim);
        }
        Assert.True(left > 0, "ningún escondido se fue a hibernar");
        AssertClaimsAddUp(sim);
    }

    /// <summary>Si el jugador hace un corral sobre su arbusto, el arbusto desaparece y el escondido lo suelta.</summary>
    [Fact]
    public void Exits_APenOverTheBush_ReleasesIt()
    {
        var sim = new Simulation(World(Hide, Patrol), 4);
        RunUntil(sim, 1, 6);
        sim.TimeDilation = 9.6;
        double t = sim.Map.TileSize;
        for (int i = 0; i < 5000; i++)
        {
            sim.Step();
            var rabbit = sim.Creatures.FirstOrDefault(c => !c.Dead && c.HidingInBush && c.BushSince >= 0 &&
                                                           sim.PenProblem((int)(c.Bush!.X / t), (int)(c.Bush.Y / t)) == null);
            if (rabbit == null) continue;
            var bush = rabbit.Bush!;
            sim.BuildPen((int)(bush.X / t), (int)(bush.Y / t));
            Assert.DoesNotContain(bush, sim.Bushes);
            Assert.False(rabbit.HidingInBush);
            Assert.Null(rabbit.Bush);
            Assert.DoesNotContain(sim.Creatures, c => c.PatrolBush == bush);
            AssertClaimsAddUp(sim);
            return;
        }
        Assert.Fail("nadie se escondió en un arbusto donde se pueda hacer un corral");
    }

    [Fact]
    public void Visibility_FadesInStages()
    {
        var (sim, rabbit, _) = HiddenRabbit("""{ "invisibleSteps": 300, "stages": 3 }""");
        rabbit.BushSince = sim.Steps - 150;
        Assert.Equal(2.0 / 3, sim.BushVisibility(rabbit), 12);
    }

    /// <summary>BushClocksRun (el juego dibuja así a los que se desvanecen): solo quieto en el arbusto y en el día dilatado.</summary>
    [Fact]
    public void ClocksRun_OnlyStillInTheBush_InTheDilatedDay()
    {
        var (sim, rabbit, _) = HiddenRabbit();
        Assert.True(sim.BushClocksRun(rabbit));
        sim.TimeDilation = 1;
        Assert.False(sim.BushClocksRun(rabbit));
        sim.TimeDilation = 9.6;
        rabbit.BushSince = -1; // como si todavía fuera hacia el arbusto
        Assert.False(sim.BushClocksRun(rabbit));
    }

    [Fact]
    public void Sleepers_UseTheClocks_OnlyWithAsleep()
    {
        foreach (bool asleep in new[] { true, false })
        {
            var (sim, rabbit, _) = HiddenRabbit($$"""{ "invisibleSteps": 300, "calmSteps": 300, "asleep": {{(asleep ? "true" : "false")}} }""");
            // Como si se hubiera dormido ahí hace 300 pasos.
            rabbit.HidingInBush = false;
            rabbit.SleepPlace = SleepPlace.Bush;
            rabbit.Asleep = true;
            rabbit.BushSince = sim.Steps - 300;
            Assert.Equal(asleep ? 0 : 1, sim.BushVisibility(rabbit));
            Assert.Equal(asleep ? 0 : 1, sim.BushAlertness(rabbit));
            Assert.Equal(asleep, sim.BushClocksRun(rabbit));
        }
    }

    /// <summary>
    /// Tranquilo (calmSteps cumplidos), no ve al zorro que tiene al lado ni al jugador y se queda; atento, lo ve y huye.
    /// </summary>
    [Fact]
    public void Calm_RabbitsDoNotSeeFoxesNorThePlayer_AlertOnesFlee()
    {
        var (sim, rabbit, fox) = HiddenRabbit("""{ "invisibleSteps": null, "calmSteps": 300 }""");
        int buckets = sim.Config.Movement.TickBucketCount;
        Place(sim, fox, rabbit, sim.Map.TileSize); // a una casilla: lo bastante cerca para huir
        rabbit.BushSince = sim.Steps - 300;
        for (int i = 0; i < buckets; i++) sim.Step();
        Assert.Null(rabbit.Predator);
        Assert.True(rabbit.HidingInBush, "dejó su arbusto sin ver al zorro");
        Assert.Equal(0, sim.BushAlertness(rabbit));

        sim.SetPlayer(rabbit.X + 50, rabbit.Y);
        for (int i = 0; i < buckets; i++) sim.Step();
        Assert.False(rabbit.ThreatIsPlayer);
        Assert.True(rabbit.HidingInBush, "dejó su arbusto sin ver al jugador");
        sim.ClearPlayer();

        rabbit.BushSince = sim.Steps; // como si recién llegara: atento
        Place(sim, fox, rabbit, sim.Map.TileSize);
        for (int i = 0; i < buckets && rabbit.HidingInBush; i++) sim.Step();
        Assert.Same(fox, rabbit.Predator);
        Assert.False(rabbit.HidingInBush, "vio al zorro a una casilla y se quedó");
        AssertClaimsAddUp(sim);

        // Al jugador, lo mismo: atento, lo ve.
        (sim, rabbit, _) = HiddenRabbit("""{ "invisibleSteps": null, "calmSteps": 300 }""");
        sim.SetPlayer(rabbit.X + 50, rabbit.Y);
        for (int i = 0; i < buckets && !rabbit.ThreatIsPlayer; i++) sim.Step();
        Assert.True(rabbit.ThreatIsPlayer);
    }

    /// <summary>
    /// El jugador revisa de cerca el arbusto de un conejo tranquilo e invisible: se le reinician los relojes, lo ve en el acto
    /// (sin esperar su turno de mirar) y en el paso siguiente sale huyendo de él. Al escondido en otro arbusto, aunque esté al
    /// lado, no le pasa nada, y para los zorros el arbusto no queda revisado.
    /// </summary>
    [Fact]
    public void PlayerCheck_ResetsTheClocks_AndTheHiddenFleeAtOnce()
    {
        var (sim, rabbit, _) = HiddenRabbit();
        var bush = rabbit.Bush!;
        double t = sim.Map.TileSize;
        // Otro escondido, de otro arbusto, junto a este (un paso para que la grilla lo tenga ahí).
        var other = sim.Creatures.First(c => c != rabbit && !c.Dead && c.HidingInBush && c.BushSince >= 0 && c.Bush != bush);
        other.X = sim.Map.Wrap(bush.X + 0.3 * t);
        other.Y = bush.Y;
        sim.Step();
        Assert.True(other.BushSince >= 0 && other.Bush != bush);
        long otherSince = other.BushSince, checkedStep = bush.CheckedStep;
        rabbit.BushSince = sim.Steps - 600; // tranquilo e invisible
        Assert.Equal(0, sim.BushVisibility(rabbit));
        int inBush = sim.Creatures.Count(c => !c.Dead && c.Bush == bush && c.BushSince >= 0);

        sim.SetPlayer(bush.X, bush.Y + 0.8 * t);
        Assert.False(rabbit.ThreatIsPlayer);
        Assert.Equal(inBush, sim.PlayerChecksBush(bush));
        Assert.Equal(sim.Steps, rabbit.BushSince);
        Assert.Equal(1, sim.BushVisibility(rabbit));
        Assert.True(rabbit.ThreatIsPlayer, "no vio al jugador en el acto");
        Assert.True(rabbit.Needs[Need.Safety] < 1);
        Assert.Equal(otherSince, other.BushSince);
        Assert.Equal(checkedStep, bush.CheckedStep);

        sim.Step();
        Assert.False(rabbit.HidingInBush, "se quedó en el arbusto");
        Assert.Equal(TargetKind.Player, rabbit.TargetKind); // huye del jugador
        AssertClaimsAddUp(sim);
    }

    /// <summary>Sin jugador puesto, o con un conejo domesticado, revisar solo reinicia los relojes: nadie huye.</summary>
    [Fact]
    public void PlayerCheck_WithoutPlayerOrTamed_OnlyResetsTheClocks()
    {
        foreach (bool tamed in new[] { false, true })
        {
            var (sim, rabbit, _) = HiddenRabbit();
            rabbit.BushSince = sim.Steps - 600;
            sim.SetPlayer(rabbit.Bush!.X, rabbit.Bush.Y + 0.8 * sim.Map.TileSize);
            if (tamed) rabbit.Domesticated = true;
            else sim.ClearPlayer(); // estuvo ahí, pero ya no hay jugador
            Assert.True(sim.PlayerChecksBush(rabbit.Bush!) >= 1);
            Assert.Equal(sim.Steps, rabbit.BushSince);
            Assert.False(rabbit.ThreatIsPlayer);
            Assert.Equal(1, rabbit.Needs[Need.Safety]);
        }
    }

    [Fact]
    public void Calm_FadesHalfway_SeesOnlyCloser()
    {
        foreach (var (factor, sees) in new[] { (0.8, true), (1.1, false) })
        {
            var (sim, rabbit, fox) = HiddenRabbit("""{ "invisibleSteps": null, "calmSteps": 400 }""");
            rabbit.BushSince = sim.Steps - 200; // ve a la mitad de lo normal (en los pasos que siguen, un poco menos)
            Assert.Equal(0.5, sim.BushAlertness(rabbit));
            Place(sim, fox, rabbit, factor * 0.5 * sim.VisionOf(rabbit));
            int buckets = sim.Config.Movement.TickBucketCount;
            for (int i = 0; i < buckets && rabbit.Predator == null; i++) sim.Step();
            if (sees) Assert.Same(fox, rabbit.Predator); // a 0,8 de la mitad: lo ve
            else Assert.Null(rabbit.Predator);           // a 1,1 de la mitad, no
        }
    }

    /// <summary>
    /// Los zorros con hambre revisan arbustos: al revisar uno, a los que estaban quietos en él se les reinician los relojes;
    /// un arbusto no se vuelve a revisar antes de recheckSteps.
    /// </summary>
    [Fact]
    public void Patrol_HungryFoxesCheckBushes_AndFlushTheHidden()
    {
        var sim = new Simulation(World(Hide, Patrol), 5);
        RunUntil(sim, 1, 5.5);
        sim.TimeDilation = 9.6;
        var p = sim.Config.Species[Fox(sim)].DilatedPatrol!;
        var lastCheck = new Dictionary<Bush, long>();
        long checks = 0;
        for (int i = 0; i < 15000; i++)
        {
            sim.Step();
            foreach (var b in sim.Bushes.Where(b => b.CheckedStep == sim.Steps))
            {
                checks++;
                if (lastCheck.TryGetValue(b, out long last))
                    Assert.True(sim.Steps - last > p.RecheckSteps, $"revisado de nuevo a los {sim.Steps - last} pasos");
                lastCheck[b] = sim.Steps;
                Assert.Contains(sim.Creatures, f => f.Species == Fox(sim) &&
                    sim.Map.LoopDistance(f.X, f.Y, b.X, b.Y) <= p.InspectTiles * sim.Map.TileSize + 20);
                foreach (var c in sim.Creatures.Where(c => c.Bush == b && c.BushSince >= 0 && !c.Dead))
                    Assert.Equal(sim.Steps, c.BushSince);
            }
        }
        Assert.Equal(checks, sim.Stats.BushChecks[Fox(sim)]);
        Assert.True(checks > 20, $"solo {checks} arbustos revisados");
        Assert.True(sim.Stats.BushFlushed[Rabbit(sim)] > 0, "nunca sorprendieron a nadie en un arbusto");
        AssertClaimsAddUp(sim);

        var noChecks = new Simulation(World(Hide, """, "dilatedPatrol": { "checkBushes": false }"""), 5);
        RunUntil(noChecks, 1, 5.5);
        noChecks.TimeDilation = 9.6;
        for (int i = 0; i < 3000; i++) noChecks.Step();
        Assert.Equal(0, noChecks.Stats.BushChecks.Sum());
    }

    /// <summary>Si otro revisa el arbusto al que va un zorro, ese zorro lo deja y no lo revisa de nuevo.</summary>
    [Fact]
    public void Patrol_ABushCheckedByAnother_IsDropped()
    {
        var sim = new Simulation(World(Hide, Patrol), 5);
        RunUntil(sim, 1, 5.5);
        sim.TimeDilation = 9.6;
        double inspect = sim.Config.Species[Fox(sim)].DilatedPatrol!.InspectTiles * sim.Map.TileSize;
        int tried = 0;
        for (int i = 0; i < 20000 && tried < 10; i++)
        {
            sim.Step();
            var fox = sim.Creatures.FirstOrDefault(c => !c.Dead && c.PatrolBush is { } pb && c.TargetKind == TargetKind.Bush &&
                                                        sim.Map.LoopDistance(c.X, c.Y, pb.X, pb.Y) < 3 * inspect);
            if (fox == null) continue;
            var b = fox.PatrolBush!;
            b.CheckedStep = sim.Steps; // otro zorro lo acaba de revisar
            sim.Step();
            Assert.Equal(sim.Steps - 1, b.CheckedStep); // no lo revisó de nuevo
            Assert.False(fox.TargetKind == TargetKind.Bush && fox.PatrolBush == b, "sigue yendo a un arbusto recién revisado");
            tried++;
        }
        Assert.Equal(10, tried);
    }

    /// <summary>Satisfechos y con agua, los zorros pasean en vez de ir a tomar agua (con wander; sin él, van).</summary>
    [Fact]
    public void Patrol_SatedFoxesStrollInsteadOfDrinking()
    {
        foreach (bool wander in new[] { true, false })
        {
            var sim = new Simulation(World(fox: $$""", "dilatedPatrol": { "wander": {{(wander ? "true" : "false")}}, "checkBushes": false }"""), 6);
            RunUntil(sim, 1, 5.5);
            sim.TimeDilation = 9.6;
            int sated = 0, drinking = 0;
            for (int i = 0; i < 10000; i++)
            {
                // Satisfechos al decidir: digiriendo o esperando tras una caza (la comida no cuenta) y con agua.
                var full = sim.Creatures.Where(c => c.Species == Fox(sim) && !c.Dead && (sim.IsDigesting(c) || sim.IsHuntCooldown(c)) &&
                                                    c.Needs[Need.Water] >= 0.7).ToList();
                sim.Step();
                foreach (var f in full.Where(c => !c.Dead && c.TopNeed == Need.Water))
                {
                    sated++;
                    if (f.TargetKind == TargetKind.Water) drinking++;
                }
            }
            Assert.True(sated > 100, $"solo {sated} veces satisfechos con agua");
            if (wander) Assert.Equal(0, drinking);
            else Assert.True(drinking > sated / 2, $"sin pasear, fueron al agua {drinking} de {sated} veces");
        }
    }

    [Fact]
    public void Config_IsChecked()
    {
        var noForest = Assert.Throws<ConfigException>(() =>
            OriginalWith("""{ "species": [ { "name": "herbivoro", "dilatedHide": {} } ] }"""));
        Assert.Contains("world.forest", noForest.Message);
        Assert.Contains("world.forest", Assert.Throws<ConfigException>(() =>
            OriginalWith("""{ "species": [ { "name": "carnivoro", "dilatedPatrol": {} } ] }""")).Message);
        foreach (string bad in new[]
        {
            """, "dilatedHide": { "minFood": 1.5 }""",
            """, "dilatedHide": { "searchTiles": 0 }""",
            """, "dilatedHide": { "invisibleSteps": -1 }""",
            """, "dilatedHide": { "calmSteps": -1 }""",
            """, "dilatedHide": { "stages": -1 }""",
            """, "dilatedPatrol": { "minWater": -0.1 }""",
            """, "dilatedPatrol": { "recheckSteps": -1 }""",
            """, "dilatedPatrol": { "inspectTiles": 0 }""",
        })
            Assert.Throws<ConfigException>(() => World(bad));
        Assert.Throws<ConfigException>(() => OriginalWith($$"""
            { "world": { "forest": {{Forest}} }, "species": [ { "name": "planta", "dilatedHide": {} } ] }
            """));
        var defaults = new DilatedHideConfig();
        Assert.Equal((0.7, 0.7, 8.0, 300, 600, 0, true),
            (defaults.MinFood, defaults.MinWater, defaults.SearchTiles, defaults.InvisibleSteps, defaults.CalmSteps, defaults.Stages, defaults.Asleep));
        var patrol = new DilatedPatrolConfig();
        Assert.Equal((true, 0.7, true, 8.0, 900, 0.5),
            (patrol.Wander, patrol.MinWater, patrol.CheckBushes, patrol.SearchTiles, patrol.RecheckSteps, patrol.InspectTiles));
    }
}
