using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// La lógica del juego, sin dibujo: la simulación a 1× (30 ticks por segundo: un día dura 2,5 minutos), el jugador (dónde
/// está y hacia dónde mira), los conejos que lleva, el corral, las parejas y los avisos. La usan el juego 2D
/// (<see cref="Game"/>) y el 3D (<see cref="Game3D"/>): cada uno mueve al jugador con sus controles, le pasa las teclas
/// de acción (<see cref="HandleKey"/>) y lo dibuja a su manera; la pantalla es <see cref="GameHud"/>.
///
/// El jugador parte frente a un granero chico (<see cref="Barn"/>, 2 × 2 casillas donde no crece nada ni entran los
/// animales), en tierra pobre: frente a tierra cultivable, a unas 7 casillas de la fértil, donde se juntan los conejos
/// (<see cref="PlaceBarn"/>). Ahí (G) vende lo cosechado y compra cercas, comederos, bebederos y alimento (precios en
/// shop, en juego.json; parte con poco dinero: primero hay que cosechar) y la azada.
///
/// Horario (sleep.hours, en juego.json; sin él, juego_sin_horario.json): conejos y zorros descansan de día. El aviso del
/// comienzo dice cuándo descansan los conejos, y la línea del reloj, cuando van a esconderse y hasta qué hora descansan.
///
/// Surcos (world.furrows): con la azada en la mano, X hace un surco en la casilla de enfrente (cuesta shop.furrowPrice) o
/// deshace el que hay, si no tiene plantas (manteniendo X y caminando sigue). En un surco caben al menos 2 plantas en todas
/// las estaciones y una más en su lugar de cruza, donde nace sola la hija de dos plantas adultas de la casilla: una híbrida,
/// que se ve como el promedio de las dos. Sus semillas cosechadas dan clones híbridos ("(cruza)" en los sacos). También hay
/// manchas de surcos naturales en la tierra fértil.
///
/// Los conejos le temen al jugador (fearsPlayer, en juego.json): al verlo cerca se meten en su madriguera, donde no se los
/// puede atrapar, o huyen. Los corrales los hace el jugador: pone tramos de cerca en los bordes de las casillas (C: el
/// borde que tiene enfrente; manteniendo C y caminando sigue poniendo o sacando) y lo que queda encerrado por todos lados
/// es un corral, de la forma que quiera. Adentro pone un comedero (F) y un bebedero (B); sin bebedero, los de adentro no
/// beben. Los conejos que se sueltan adentro quedan domesticados (ya no le temen) y comen del comedero (F junto a él le
/// echa el alimento que lleva). Adentro solo crían las parejas que elige el jugador (R junto a uno y R junto al otro); las
/// crías que nacen ahí también son del jugador, y nacen sin pareja.
///
/// Granja (plant.harvest, en juego.json): un día después de soltar su primera semilla, una planta es cosechable y su cosecha
/// madura en unos días: frutillas (las de fruto, vuelven a madurar), trigo (las de abrojo) u hortalizas (las sin
/// especializar); los dientes de león (las de viento) no se cosechan. Se cosecha con la hoz (la herramienta del espacio 1
/// de la barra, que se elige con 1-3) desde que madura un poco (harvest.minRipeness): vale según lo madura que esté y da una
/// semilla con poca probabilidad (earlySeedChance); madura del todo da una semilla segura y a veces otra
/// (extraSeedChance). La cosecha y las semillas van a los sacos (<see cref="Items"/>), que solo juntan clones idénticos; si
/// no caben, no se puede cosechar. Una semilla plantada (V) da un clon exacto de su planta. Cualquier planta se puede sacar
/// (T) para plantarla en otro lado (V).
///
/// Teclas de acción: X: usar la herramienta en la mano (la hoz: cosechar la planta más cercana; la azada: hacer o deshacer
/// un surco) · 1-3: elegir la
/// herramienta · E: atrapar el conejo más cercano · Q: soltar el último · T: sacar la planta, el comedero o el bebedero
/// más cercano · V: plantar la última planta que sacó o, si no lleva, una semilla · G: el granero (junto a él; 1-6 compran
/// o venden) · C: poner o sacar cerca · F: poner el comedero o echarle alimento · B: poner el bebedero · R: elegir una
/// pareja en un corral o, junto a un arbusto, revisarlo · P: pausa (se puede caminar y elegir). El inventario (I) y los controles los muestra
/// <see cref="GameHud"/>; mientras el inventario está abierto, la simulación espera.
///
/// Desde el inicio anota lo que muestran los gráficos del visor (<see cref="History"/> y <see cref="Metrics"/>), para el menú
/// de desarrollador: medir cuesta ~2 ms cada 450 ticks (15 s de juego).
///
/// Jornada (opción del menú o --jornada; apagada, la simulación corre a 1× sin parar, como siempre): el jugador vive un día
/// y duerme tres. El día va de las 5:30 a las 23:00 a una hora por minuto (17,5 minutos). Es un día dilatado
/// (Simulation.TimeDilation, desde 2026-12-11): los animales y el jugador se mueven como a 1× (30 pasos por segundo), pero el
/// reloj, y con él el hambre, las plantas y todos los plazos, avanza ~10 veces más lento (un tick cada ~9,6 pasos). Como así
/// encuentran pareja y presa casi sin gastar tiempo del reloj, solo <see cref="JornadaBreedChance"/> de los apareamientos
/// fuera de los corrales da cría y solo <see cref="JornadaHuntChance"/> de las cazas resulta (ver
/// sim/configs/experimentos/dia_dilatado.json y caza_dilatada.json). En su tiempo libre, los conejos se esconden en arbustos y
/// se desvanecen hasta no verse, y los zorros pasean o revisan arbustos (<see cref="AddBushHiding"/>). Antes, todo, el jugador también, iba ~10 veces más
/// lento (<see cref="TimeScale"/>). A las 22:30 se le avisa
/// y a las 23:00 se desmaya y pierde lo que llevaba (<see cref="LoseWhatYouCarry"/>). Junto al granero puede dormir cuando quiera (Z, y Z otra vez para confirmar). Durmiendo (o
/// desmayado), la simulación corre de fondo lo más rápido que puede hasta las 5:30 del cuarto día: cada ronda son 4 días,
/// 1 vivido y 3 dormidos. Despierta frente a la puerta del granero. El ritmo y los días dormidos se cambian en el modo
/// avanzado del menú de inicio (<see cref="StartMenu"/>).
/// </summary>
public sealed class GameSession
{
    public const double TicksPerSecond = 30;  // 1× del visor
    const double FrameBudgetSeconds = 0.010;  // tiempo máximo por cuadro para simular (si no alcanza, el tiempo va más lento)
    /// <summary>Velocidad del jugador al caminar (px por segundo; un conejo camina ~90).</summary>
    public const float WalkPxPerSecond = 260;
    /// <summary>A qué distancia (px) alcanza a un conejo para atraparlo o elegirlo.</summary>
    public const float CatchReachPx = 80;
    public const int BagSize = 5;
    /// <summary>Cuántas plantas sacadas puede llevar.</summary>
    public const int PlantBagSize = 10;
    const string RabbitSpeciesName = "herbivoro";
    const double MessageSeconds = 2.5;
    /// <summary>Cuánto dura el aviso del comienzo (el horario de los conejos, si tienen).</summary>
    const double StartMessageSeconds = 7;
    const double ReleaseAheadPx = 45;
    /// <summary>Lado del granero, en casillas.</summary>
    public const int BarnTiles = 2;
    /// <summary>Casillas donde crecen plantas que pide el granero delante de su puerta (de 8 × 5).</summary>
    const int BarnFarmTiles = 12;
    /// <summary>Hasta qué distancia (casillas) de donde parte el jugador se busca tierra pobre para el granero.</summary>
    const int BarnSearchTiles = 20;
    /// <summary>Hasta qué distancia (casillas) del granero se cuenta la tierra rica al elegir dónde ponerlo.</summary>
    const int BarnPoorTiles = 6;
    /// <summary>Casillas fértiles que pide el granero a <see cref="BarnFertileReachTiles"/> de su puerta (donde andan los conejos).</summary>
    const int BarnFertileTiles = 10;
    /// <summary>Hasta qué distancia (casillas) de la puerta del granero se cuentan las casillas fértiles que pide.</summary>
    const int BarnFertileReachTiles = 12;
    /// <summary>A qué distancia (casillas) de la pared del granero se puede entrar a comprar y vender.</summary>
    const double BarnReachTiles = 0.8;
    /// <summary>Cuánto adelante del jugador (casillas) se busca el borde donde va la cerca.</summary>
    const double FenceAheadTiles = 0.35;
    /// <summary>Cuánto adelante del jugador (casillas) está el punto cuya casilla trabaja la azada.</summary>
    const double FurrowAheadTiles = 0.6;
    /// <summary>A qué distancia (px) alcanza un comedero o un bebedero para llenarlo o sacarlo.</summary>
    const double FeederReachPx = 90;
    /// <summary>A qué distancia (casillas) del centro de un arbusto lo puede revisar (R).</summary>
    const double BushReachTiles = 0.8;

    /// <summary>Jornada: a qué hora despierta, desde qué hora se le avisa que vaya a dormir y a qué hora se desmaya.</summary>
    public const double WakeHour = 5.5, LateHour = 22.5, FaintHour = 23;
    /// <summary>
    /// Jornada, por defecto: minutos reales por hora del día (de 5:30 a 23:00, 17,5 minutos) y días enteros que pasan
    /// durmiendo, además de la noche (por ronda, 1 vivido y 3 dormidos). Se cambian en el modo avanzado del menú de inicio
    /// (o con --minutes-per-hour y --sleep-days).
    /// </summary>
    public const double DefaultMinutesPerHour = 1;
    public const int DefaultSleepDays = 3;
    /// <summary>
    /// Jornada, en el día vivido (dilatado): qué fracción de los apareamientos de los animales sueltos da cría
    /// (Simulation.DilatedBreedChance). Con todos, coexisten 57 de 64 semillas contra 63 de 64 con el día normal; con 35%,
    /// 63 de 64, y los conejos nacen lo mismo que con el día normal (experimentos/dia_dilatado.json). En los corrales, todos.
    /// </summary>
    public const double JornadaBreedChance = 0.35;
    /// <summary>
    /// Jornada, en el día vivido (dilatado): qué fracción de las cazas resulta (Simulation.DilatedHuntChance; en las demás,
    /// la presa escapa y el cazador no busca comida por un rato). Con todas, en esas horas los zorros cazaban el doble por
    /// animal que con el día normal, casi no morían de hambre y en primavera llegaban a 1,5-1,6 veces; con 25%, cazan y mueren
    /// de hambre como con el día normal, y llegan a 1,2-1,3 veces (experimentos/caza_dilatada.json).
    /// </summary>
    public const double JornadaHuntChance = 0.25;

    /// <summary>
    /// Jornada, en el día vivido (dilatado): los conejos pasan su tiempo libre escondidos en arbustos, cada vez menos visibles
    /// (se dibujan desvaneciéndose hasta no verse), y los zorros satisfechos pasean y con hambre revisan arbustos
    /// (species.dilatedHide y dilatedPatrol con sus valores por defecto, si la configuración no los trae; necesitan
    /// world.forest). Fuera del día dilatado no hacen nada. Así los conejos pasan escondidos casi todo su tiempo libre, la
    /// caza cambia poco, los zorros nacen casi como con el día normal y coexisten 63 de 64 semillas, como con el día normal;
    /// en esas horas los conejos nacen 38% menos, y después de cada boom bajan más (experimentos/arbustos_dilatados.json).
    /// </summary>
    static void AddBushHiding(SimConfig config)
    {
        if (config.World.Forest == null) return;
        var rabbit = config.Species.FirstOrDefault(s => s.Name == RabbitSpeciesName) ??
                     config.Species.FirstOrDefault(s => s.Kind == SpeciesKind.Animal);
        if (rabbit == null) return;
        rabbit.DilatedHide ??= new DilatedHideConfig();
        foreach (var s in config.Species)
            if (s.Kind == SpeciesKind.Animal && s.Eats.Contains(rabbit.Name)) s.DilatedPatrol ??= new DilatedPatrolConfig();
    }
    /// <summary>Cuánto espera la segunda Z que confirma que se va a dormir.</summary>
    const double SleepConfirmSeconds = 3;

    readonly List<Creature> bag = [];
    readonly List<Creature> plantBag = [];
    readonly int[] harvested = new int[Enum.GetValues<HarvestKind>().Length]; // cuántas cosechó en total (para las estadísticas)
    readonly Random seedRng; // las semillas que da la cosecha (aparte de la simulación)
    readonly ShopConfig shop;
    int fences, feederItems, troughItems, feedPortions; // lo que compró y lleva
    bool? fenceMode;        // mientras mantiene C: true pone cercas, false las saca
    FenceEdge? lastFenceEdge;
    bool? furrowMode;       // mientras mantiene X con la azada: true hace surcos, false los deshace
    (int X, int Y)? lastFurrowTile;
    int furrowsMade;        // los que hizo (para las estadísticas)
    double pendingSteps;
    string message = "";
    double messageLeft;
    long sleepFromTick, sleepUntilTick = -1; // durmiendo: desde y hasta qué tick (-1: despierto)
    string wakeMessage = "";
    string lostOnFainting = "";            // lo que perdió al desmayarse ("" si nada), para la pantalla de dormir
    int pennedAtBedtime;                     // conejos en los corrales al dormirse (para contar al despertar)
    double sleepConfirmLeft;                 // dijo Z una vez: la segunda, antes de que se acabe, lo hace dormir
    bool lateWarned;                         // ya se le avisó a las 22:30 de hoy

    public GameSession(GameOptions options)
    {
        string path = File.Exists(options.ConfigName) ? options.ConfigName : Path.Combine(Main.FindConfigDir(), options.ConfigName);
        CrashTrail.Note($"juego: {options.ConfigName}{(options.EditedConfig != null ? " (con ajustes cambiados)" : "")}, " +
                        $"semilla {options.Seed}, avanza {options.AdvanceDays} días");
        // Las búsquedas y la física adelantadas en otros hilos dan lo mismo y aceleran el arranque y las noches (ver
        // Simulation.UseHelperThreads).
        // Las fracciones de crías y de cazas, y el escondite en arbustos, solo cuentan con el día dilatado, que se prende en
        // el día vivido de la jornada (RunSteps).
        var config = options.EditedConfig ?? SimConfig.Load(path);
        AddBushHiding(config);
        Sim = new Simulation(config, options.Seed)
        {
            UseHelperThreads = true,
            DilatedBreedChance = JornadaBreedChance,
            DilatedHuntChance = JornadaHuntChance,
        };
        MinutesPerHour = options.MinutesPerHour;
        SleepDays = options.SleepDays;
        ColorGene = Palette.ColorGene(Sim);
        RabbitSpecies = (Sim.FindSpecies(RabbitSpeciesName) ?? Sim.Species.First(sp => !sp.IsPlant)).Index;
        History.Reset(Sim);
        Metrics.Reset(Sim);
        long start = (long)Math.Round(options.AdvanceDays * Sim.Config.World.TicksPerDay);
        while (Sim.Tick < start) Step(); // que el mundo ya tenga vida al empezar

        seedRng = new Random(unchecked((int)options.Seed * 7919 + 17));
        shop = Sim.Config.Shop ?? new ShopConfig();
        Money = options.Money ?? shop.StartMoney;
        fences = options.Fences;
        double tile = Sim.Map.TileSize;
        (X, Y) = options.StartTile is { } t ? ((t.X + 0.5) * tile, (t.Y + 0.5) * tile) : StartPosition();
        Barn = PlaceBarn(X, Y);
        if (options.StartTile == null) (X, Y) = BarnDoor;
        ShopOpen = options.OpenShop;
        var autoPen = options.AutoPen ? AutoBuildPen() : null;
        for (int i = 0; i < options.AutoCatch; i++) AutoCatch();
        if (options.AutoFarm > 0) AutoFarm(options.AutoFarm);
        if (autoPen is var (penX, penY)) AutoReleaseInPen(penX, penY);
        if (options.AutoPair) AutoPair();
        if (options.Move is { } move)
            (X, Y) = (Sim.Map.Wrap(X + move.X * Sim.Map.TileSize), Sim.Map.Wrap(Y + move.Y * Sim.Map.TileSize));
        if (RabbitHours is { } rest) Say($"Los conejos descansan escondidos {rest}: búscalos el resto del día.", StartMessageSeconds);
        if (options.Jornada) SetJornada(true);
        if (options.Script != null) RunScript(options.Script);
        if (!Sleeping) Sim.SetPlayer(X, Y);
    }

    public Simulation Sim { get; }
    /// <summary>La casilla de arriba a la izquierda del granero (ocupa <see cref="BarnTiles"/> × <see cref="BarnTiles"/>; la puerta mira al sur).</summary>
    public (int X, int Y) Barn { get; }
    /// <summary>¿Está abierta la tienda del granero? (La simulación espera mientras tanto.)</summary>
    public bool ShopOpen { get; private set; }
    /// <summary>¿Está abierto el inventario? (Lo abre la pantalla; la simulación espera mientras tanto.)</summary>
    public bool InventoryOpen { get; set; }
    /// <summary>La barra de herramientas y los sacos.</summary>
    public Inventory Items { get; } = new();
    /// <summary>El saco de semillas que se planta con V (elegido en el inventario; -1: el primero que tenga).</summary>
    public int SeedToPlant { get; set; } = -1;
    public int Money { get; private set; }
    /// <summary>El gen que da el color de los seres (null si no hay).</summary>
    public GeneDef? ColorGene { get; }
    /// <summary>La especie que se atrapa: los conejos.</summary>
    public int RabbitSpecies { get; }
    /// <summary>Dónde está el jugador (px de la simulación, en [0, ancho)).</summary>
    public double X { get; private set; }
    public double Y { get; private set; }
    /// <summary>Hacia dónde mira el jugador (radianes, como Creature.Angle): ahí suelta a los conejos.</summary>
    public float Facing { get; private set; }
    /// <summary>Los conejos que lleva, el último es el que suelta primero.</summary>
    public IReadOnlyList<Creature> Bag => bag;
    /// <summary>El conejo más cercano a su alcance (aunque esté en su madriguera), o null.</summary>
    public Creature? Target { get; private set; }
    /// <summary>La planta (plantada) más cercana a su alcance, o null: la que cosecha (X) o saca (T).</summary>
    public Creature? PlantTarget { get; private set; }
    /// <summary>Las plantas que sacó, la última es la que planta primero.</summary>
    public IReadOnlyList<Creature> PlantBag => plantBag;
    /// <summary>Cuánto ha cosechado de cada cosa, en total.</summary>
    public int Harvested(HarvestKind kind) => harvested[(int)kind];
    /// <summary>El primero de la pareja que está eligiendo (R), o null.</summary>
    public Creature? Chosen { get; private set; }
    public bool Paused { get; private set; }
    /// <summary>
    /// Cuánto avanzó el paso siguiente de la simulación (0-1), para mover a los seres con fluidez entre pasos. Sin el día
    /// dilatado, cada paso es un tick.
    /// </summary>
    public double TickFraction => Math.Clamp(pendingSteps, 0, 1);
    /// <summary>Cambió lo que lleva (atrapó o soltó a alguno).</summary>
    public event Action? BagChanged;
    /// <summary>Las poblaciones en el tiempo, desde el día 1 (para los gráficos).</summary>
    internal PopulationHistory History { get; } = new();
    /// <summary>Las mediciones de los demás gráficos, desde el día 1.</summary>
    internal MetricsHistory Metrics { get; } = new();

    // ------------------------------------------------------------------ jugador

    /// <summary>
    /// Camina <paramref name="distancePx"/> en la dirección (<paramref name="dirX"/>, <paramref name="dirY"/>) (normalizada)
    /// y mira hacia allá. No entra al agua: si un paso cae en el agua, se desliza por la orilla.
    /// </summary>
    public void Walk(double dirX, double dirY, double distancePx)
    {
        if (Sleeping) return;
        Facing = (float)Math.Atan2(dirY, dirX);
        double nx = Sim.Map.Wrap(X + dirX * distancePx);
        if (!Underwater(nx, Y) && !Sim.IsBuilt(nx, Y)) X = nx;
        double ny = Sim.Map.Wrap(Y + dirY * distancePx);
        if (!Underwater(X, ny) && !Sim.IsBuilt(X, ny)) Y = ny;
    }

    /// <summary>Mira hacia <paramref name="angle"/> (radianes) sin moverse.</summary>
    public void Face(float angle) => Facing = angle;

    public bool Underwater(double x, double y) => Sim.Map.GroundLevel(x, y) < Sim.Map.WaterLevelPx;

    /// <summary>
    /// Una vez por cuadro, después de mover al jugador: los conejos lo ven donde está, corre la simulación (si no está en
    /// pausa), busca el conejo a su alcance y descuenta el tiempo del aviso.
    /// </summary>
    public void Update(double delta)
    {
        if (Sleeping)
        {
            SleepSome();
            return;
        }
        Sim.SetPlayer(X, Y);
        if (ShopOpen && !NearBarn) ShopOpen = false; // se alejó del granero
        if (!Paused && !ShopOpen && !InventoryOpen) RunSteps(delta);
        if (Jornada && CheckJornadaClock()) return; // se desmayó: empieza a dormir
        if (sleepConfirmLeft > 0) sleepConfirmLeft -= delta;
        if (fenceMode != null)
        {
            if (Input.IsPhysicalKeyPressed(Key.C)) PaintFence(FenceTarget, verbose: false); // mantiene C y camina
            else fenceMode = null;
        }
        if (furrowMode != null)
        {
            if (Input.IsPhysicalKeyPressed(Key.X) && Items.InHand == Tool.Hoe) PaintFurrow(FurrowTarget, verbose: false); // mantiene X y camina
            else furrowMode = null;
        }
        FindTarget();
        if (Chosen != null && (Chosen.Dead || Chosen.Captured || !Sim.InPen(Chosen.X, Chosen.Y))) Chosen = null;
        if (messageLeft > 0) messageLeft -= delta;
    }

    /// <summary>
    /// Las teclas de acción (E, Q, X, T, V, G, C, F, B, R, P; con la tienda abierta, 1-6). Devuelve false si la tecla no es
    /// de acción.
    /// </summary>
    public bool HandleKey(Key key)
    {
        if (Sleeping) return true; // durmiendo no hace nada
        if (key != Key.Z) sleepConfirmLeft = 0; // otra tecla: ya no era para dormir
        if (ShopOpen && key >= Key.Key1 && key <= Key.Key9)
        {
            Buy((int)(key - Key.Key1));
            return true;
        }
        if (key >= Key.Key1 && key < Key.Key1 + Inventory.ToolSlots)
        {
            Items.SelectedTool = (int)(key - Key.Key1);
            Say(Items.InHand switch
            {
                Tool.Sickle => "En la mano: la hoz (X: cosechar).",
                Tool.Hoe => "En la mano: la azada (X: hacer o deshacer un surco; mantén X y camina para seguir).",
                _ => Items.Has(Tool.Hoe) ? "No tienes nada en ese espacio." : "No tienes nada en ese espacio (la azada se compra en el granero).",
            });
            return true;
        }
        switch (key)
        {
            case Key.E: TryCatch(); break;
            case Key.Q: ReleaseLast(); break;
            case Key.X: UseTool(); break;
            case Key.T: TryTake(); break;
            case Key.V: PlantLast(); break;
            case Key.G: ToggleShop(); break;
            case Key.C: StartFence(); break;
            case Key.F: FeederKey(); break;
            case Key.B: PlaceTroughAhead(); break;
            case Key.R: RKey(); break;
            case Key.Z: SleepKey(); break;
            case Key.P: Paused = !Paused; break;
            default: return false;
        }
        return true;
    }

    /// <summary>Las teclas de acción y para qué sirven (las mismas en 2D y en 3D), para la pantalla de controles.</summary>
    public static readonly (string Key, string What)[] ActionControls =
    [
        ("X", "Usar lo que tienes en la mano. Con la hoz: cosechar la planta más cercana, desde que madura un 20%. Vale según lo madura que esté; madura del todo da una semilla segura"),
        ("X (azada)", "Hacer un surco en la casilla de enfrente, o deshacerlo si no tiene plantas; manteniéndola y caminando, sigue. Caben 2 plantas todo el año y una cruza de ellas"),
        ("1, 2, 3", "Elegir la herramienta de la barra (la hoz está en el 1; la azada, que se compra en el granero, va al 2)"),
        ("I", "Inventario: herramientas, sacos y todo lo que llevas"),
        ("E", "Atrapar el conejo más cercano (el anillo blanco lo marca)"),
        ("Q", "Soltar el último conejo que atrapaste, un poco adelante"),
        ("T", "Sacar lo más cercano: una planta (para plantarla en otro lado), un comedero o un bebedero"),
        ("V", "Plantar adelante la última planta que sacaste o, si no llevas, una semilla (la que elijas en el inventario)"),
        ("G", "Junto al granero: abrir la tienda (vender la cosecha y comprar)"),
        ("C", "Poner o sacar la cerca del borde de casilla de enfrente. Manteniéndola y caminando, sigue"),
        ("F", "Poner el comedero que llevas o, junto a uno, echarle alimento"),
        ("B", "Poner el bebedero que llevas"),
        ("R", "En un corral: R junto a un conejo lo elige y R junto a otro los empareja. Junto a un arbusto: revisarlo (los conejos escondidos ahí salen huyendo)"),
        ("Z", "Con la jornada (en el menú): junto al granero, dormir (Z otra vez para confirmar). Pasan la noche y 3 días más (o los que elijas en el menú de inicio) y despiertas a las 5:30"),
        ("P", "Pausa (se puede seguir caminando)"),
        ("M", "Mapa"),
        ("Esc", "Menú, o cerrar lo que esté abierto"),
    ];

    /// <summary>Cierra la tienda (Esc).</summary>
    public void CloseShop() => ShopOpen = false;

    /// <summary>Un punto un poco adelante del jugador (donde suelta, planta o pone algo).</summary>
    (double X, double Y) Ahead() => (X + Math.Cos(Facing) * ReleaseAheadPx, Y + Math.Sin(Facing) * ReleaseAheadPx);

    /// <summary>En tierra, lo más cerca posible del centro del mapa.</summary>
    (double X, double Y) StartPosition()
    {
        var map = Sim.Map;
        double center = map.Width / 2, best = double.MaxValue;
        var result = (center, center);
        for (int tx = 0; tx < map.Size; tx++)
        {
            for (int ty = 0; ty < map.Size; ty++)
            {
                double x = (tx + 0.5) * map.TileSize, y = (ty + 0.5) * map.TileSize;
                double d = map.LoopDistance(x, y, center, center);
                if (d < best && !Underwater(x, y))
                {
                    best = d;
                    result = (x, y);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Ticks del reloj por segundo real: 1× (30), o en la jornada los de una hora del día por minuto (~3,1; ver
    /// <see cref="MinutesPerHour"/>).
    /// </summary>
    double TicksPerRealSecond => Jornada ? Sim.Config.World.TicksPerDay / 24.0 / (60 * MinutesPerHour) : TicksPerSecond;

    /// <summary>
    /// Pasos de la simulación por segundo real: los animales se mueven a este ritmo. A 1× (30), también en la jornada: su
    /// día es dilatado (<see cref="JornadaDilation"/>). Solo si una hora del día durara menos de ~6 segundos, más.
    /// </summary>
    double StepsPerRealSecond => Math.Max(TicksPerRealSecond, TicksPerSecond);

    /// <summary>
    /// El día dilatado de la jornada (Simulation.TimeDilation): pasos por tick del reloj en el día vivido (~9,6, por 30 pasos
    /// por segundo y ~3,1 ticks; 1 sin la jornada).
    /// </summary>
    public double JornadaDilation => StepsPerRealSecond / TicksPerRealSecond;

    /// <summary>
    /// Qué tan rápido se mueven los animales comparado con 1×: 1 (también en la jornada, por el día dilatado). Lo del jugador
    /// va a este ritmo: caminar (<see cref="WalkSpeed"/>) y, en el 3D, el paso y el salto.
    /// </summary>
    public double TimeScale => StepsPerRealSecond / TicksPerSecond;

    /// <summary>
    /// Velocidad del jugador ahora (px por segundo real): <see cref="WalkPxPerSecond"/>, como los animales a 1×. (Antes del
    /// día dilatado, en la jornada caminaba ~10 veces más lento, como todo.)
    /// </summary>
    public float WalkSpeed => (float)(WalkPxPerSecond * TimeScale);

    void RunSteps(double delta)
    {
        Sim.TimeDilation = JornadaDilation; // despierto en la jornada, el día dilatado; si no, 1
        pendingSteps += StepsPerRealSecond * delta;
        var clock = Stopwatch.StartNew();
        while (pendingSteps >= 1)
        {
            Step();
            pendingSteps -= 1;
            if (clock.Elapsed.TotalSeconds > FrameBudgetSeconds)
            {
                pendingSteps = 0;
                break;
            }
        }
    }

    void Step()
    {
        Sim.Step();
        History.Observe(Sim);
        Metrics.Observe(Sim);
    }

    // ------------------------------------------------------------------ jornada: vivir un día, dormir tres

    /// <summary>¿Está prendida la jornada? (Ver la descripción de la clase.)</summary>
    public bool Jornada { get; private set; }
    /// <summary>Jornada: minutos reales por hora del día (por defecto 1: el día, 17,5 minutos).</summary>
    public double MinutesPerHour { get; }
    /// <summary>Jornada: días enteros que pasan durmiendo, además de la noche (por defecto 3).</summary>
    public int SleepDays { get; }
    /// <summary>El ritmo de esta jornada, para los avisos: "una hora por minuto (17,5 minutos)".</summary>
    public string PaceText => JornadaPace(MinutesPerHour);

    /// <summary>El ritmo de una jornada: "una hora por minuto (17,5 minutos)", "una hora cada 2 minutos (35 minutos)"...</summary>
    public static string JornadaPace(double minutesPerHour)
    {
        string hour = minutesPerHour == 1 ? "una hora por minuto"
            : minutesPerHour < 1 ? $"una hora cada {Decimal(minutesPerHour * 60)} segundos"
            : $"una hora cada {Decimal(minutesPerHour)} minutos";
        return $"{hour} ({Decimal((FaintHour - WakeHour) * minutesPerHour)} minutos)";
    }

    /// <summary>Lo que pasa al dormir: "pasan la noche y 3 días más", "pasan la noche y 1 día más" o "solo pasa la noche".</summary>
    public static string SleepDaysText(int days) => days switch
    {
        0 => "solo pasa la noche",
        1 => "pasan la noche y 1 día más",
        _ => $"pasan la noche y {days} días más",
    };

    /// <summary>Un número con coma decimal y hasta dos decimales (17,5).</summary>
    public static string Decimal(double x) => x.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
    /// <summary>¿Está durmiendo (o desmayado), mientras la simulación corre de fondo hasta las 5:30?</summary>
    public bool Sleeping => sleepUntilTick >= 0;
    /// <summary>¿Se desmayó (en vez de irse a dormir)?</summary>
    public bool Fainted { get; private set; }
    /// <summary>Durmiendo: cuánto de la noche ya pasó (0-1).</summary>
    public double SleepProgress => Sleeping ? Math.Clamp((double)(Sim.Tick - sleepFromTick) / Math.Max(1, sleepUntilTick - sleepFromTick), 0, 1) : 0;
    /// <summary>Durmiendo: si se desmayó (y qué perdió), qué día y hora va en la simulación, y hasta cuándo duerme.</summary>
    public string SleepText => (!Fainted ? "Durmiendo en el granero…\n"
                                : lostOnFainting.Length > 0 ? $"Te desmayaste y perdiste {lostOnFainting}.\n" : "Te desmayaste.\n") +
                               $"Día {(int)Sim.Day + 1}, {ClockHour(Sim.Hour)}  ·  " +
                               $"despiertas el día {sleepUntilTick / Sim.Config.World.TicksPerDay + 1} a las {HourText(WakeHour)}";
    /// <summary>Frente a la puerta del granero (donde parte el juego y donde despierta).</summary>
    public (double X, double Y) BarnDoor =>
        (Sim.Map.Wrap((Barn.X + 0.5 * BarnTiles) * Sim.Map.TileSize), Sim.Map.Wrap((Barn.Y + BarnTiles + 0.4) * Sim.Map.TileSize));

    bool AwakeHours(double hour) => hour >= WakeHour && hour < FaintHour;

    /// <summary>
    /// Prende o apaga la jornada. Si se prende de noche (de las 23:00 a las 5:30), amanece: la simulación corre de fondo hasta
    /// las 5:30, sin los días extra de dormir.
    /// </summary>
    public void SetJornada(bool on)
    {
        if (on == Jornada) return;
        Jornada = on;
        sleepConfirmLeft = 0;
        lateWarned = Sim.Hour >= LateHour;
        if (!on)
        {
            if (!Sleeping) Say("Jornada apagada: el tiempo corre a 1×, sin desmayos.");
            return;
        }
        if (!AwakeHours(Sim.Hour))
        {
            GoToSleep(NextWakeTick(extraDays: 0), fainted: false, "Amanece: empieza tu jornada.");
            return;
        }
        Say($"Jornada: de 5:30 a 23:00, {PaceText}. Duerme en el granero (Z): {SleepDaysText(SleepDays)}.", StartMessageSeconds);
        GD.Print($"jornada: día dilatado ×{JornadaDilation:0.##} (un tick cada {JornadaDilation:0.##} pasos), " +
                 $"crías {JornadaBreedChance * 100:0}% de los apareamientos fuera de los corrales, " +
                 $"cazas {JornadaHuntChance * 100:0}%, conejos escondidos en arbustos: " +
                 (Sim.Species[RabbitSpecies].Config.DilatedHide != null ? "sí" : "no (sin world.forest)"));
    }

    /// <summary>El tick de las próximas 5:30, más <paramref name="extraDays"/> días.</summary>
    long NextWakeTick(int extraDays)
    {
        long perDay = Sim.Config.World.TicksPerDay;
        // Hacia arriba: a esa hora ya son las 5:30 (y no las 5:29,9, que todavía sería de noche).
        long wake = Sim.Tick / perDay * perDay + (long)Math.Ceiling(WakeHour / 24 * perDay);
        if (wake <= Sim.Tick) wake += perDay;
        return wake + extraDays * perDay;
    }

    /// <summary>Después de correr la simulación: el aviso de las 22:30 y el desmayo de las 23:00. True si se desmayó.</summary>
    bool CheckJornadaClock()
    {
        double hour = Sim.Hour;
        if (!AwakeHours(hour))
        {
            lostOnFainting = LoseWhatYouCarry();
            GoToSleep(NextWakeTick(SleepDays), fainted: true, lostOnFainting.Length > 0
                ? $"Te desmayaste a las {HourText(FaintHour)} y perdiste {lostOnFainting}."
                : $"Te desmayaste de cansancio a las {HourText(FaintHour)}. Despiertas en el granero.");
            return true;
        }
        if (hour < LateHour) lateWarned = false;
        else if (!lateWarned)
        {
            lateWarned = true;
            Say($"Ya son las {HourText(LateHour)}: ve a dormir al granero (Z) antes de las {HourText(FaintHour)}, o te desmayas y pierdes lo que llevas.", 15);
        }
        return false;
    }

    /// <summary>
    /// El castigo por desmayarse: pierde lo que llevaba. Los conejos se le escapan donde cayó (vuelven al mundo; si cayó en un
    /// corral, quedan en el corral), y pierde las plantas que había sacado, lo de los sacos (cosechas y semillas) y las
    /// cercas, comederos, bebederos y alimento que llevaba. Conserva las herramientas (la hoz no se vende) y las monedas.
    /// Devuelve qué perdió, para los avisos ("" si no llevaba nada).
    /// </summary>
    string LoseWhatYouCarry()
    {
        var lost = new List<string>();
        if (bag.Count > 0)
        {
            lost.Add(bag.Count == 1 ? "1 conejo (se escapó)" : $"{bag.Count} conejos (se escaparon)");
            foreach (var rabbit in bag) Sim.Release(rabbit, X, Y);
            bag.Clear();
            BagChanged?.Invoke();
        }
        if (plantBag.Count > 0)
        {
            lost.Add(plantBag.Count == 1 ? "1 planta sacada" : $"{plantBag.Count} plantas sacadas");
            plantBag.Clear();
        }
        int sacks = 0, things = 0;
        for (int i = 0; i < Inventory.Slots; i++)
        {
            if (Items[i] is not { } stack) continue;
            sacks++;
            things += stack.Count;
            Items.Discard(i);
        }
        if (sacks > 0) lost.Add($"lo de {(sacks == 1 ? "1 saco" : $"{sacks} sacos")} ({Plural(things, "cosa")})");
        if (fences > 0) lost.Add(fences == 1 ? "1 tramo de cerca" : $"{fences} tramos de cerca");
        if (feederItems > 0) lost.Add(Plural(feederItems, "comedero"));
        if (troughItems > 0) lost.Add(Plural(troughItems, "bebedero"));
        if (feedPortions > 0) lost.Add(feedPortions == 1 ? "1 porción de alimento" : $"{feedPortions} porciones de alimento");
        fences = feederItems = troughItems = feedPortions = 0;
        Chosen = null;
        return lost.Count switch
        {
            0 => "",
            1 => lost[0],
            _ => string.Join(", ", lost.Take(lost.Count - 1)) + " y " + lost[^1],
        };
    }

    /// <summary>Z: junto al granero, dormir (la segunda Z lo confirma).</summary>
    void SleepKey()
    {
        if (!Jornada)
        {
            Say("Dormir es parte de la jornada: préndela en el menú (Esc).");
            return;
        }
        if (!NearBarn)
        {
            Say("Para dormir, ve al granero.");
            return;
        }
        long wake = NextWakeTick(SleepDays);
        long wakeDay = wake / Sim.Config.World.TicksPerDay + 1;
        if (sleepConfirmLeft <= 0)
        {
            sleepConfirmLeft = SleepConfirmSeconds;
            Say($"Z otra vez: dormir hasta el día {wakeDay} a las {HourText(WakeHour)} ({SleepDaysText(SleepDays)}).", SleepConfirmSeconds);
            return;
        }
        GoToSleep(wake, fainted: false, SleepDays switch
        {
            0 => "Buenos días.",
            1 => "Buenos días: pasó 1 día mientras dormías.",
            _ => $"Buenos días: pasaron {SleepDays} días mientras dormías.",
        });
    }

    /// <summary>Se duerme (o se desmaya): desde ahora la simulación corre de fondo hasta <paramref name="untilTick"/>.</summary>
    void GoToSleep(long untilTick, bool fainted, string onWake)
    {
        sleepFromTick = Sim.Tick;
        sleepUntilTick = untilTick;
        Fainted = fainted;
        if (!fainted) lostOnFainting = "";
        wakeMessage = onWake;
        sleepConfirmLeft = 0;
        ShopOpen = false;
        Paused = false;
        fenceMode = furrowMode = null;
        messageLeft = 0;
        pennedAtBedtime = Sim.PenPopulation();
        Sim.ClearPlayer(); // está adentro del granero: nadie lo ve
        Sim.TimeDilation = 1; // la noche y los días dormidos, como siempre (al despertar, RunSteps vuelve a dilatar)
        GD.Print($"jornada: {(fainted ? "se desmaya" : "se duerme")} el día {(int)Sim.Day + 1} a las {ClockHour(Sim.Hour)}; " +
                 $"despierta en el tick {untilTick} ({untilTick - Sim.Tick} ticks)" +
                 (fainted && lostOnFainting.Length > 0 ? $"; pierde {lostOnFainting}" : ""));
        sleepClock.Restart();
    }

    readonly Stopwatch sleepClock = new();
    Thread? night;                          // durmiendo: el hilo que simula la noche
    volatile bool nightDone, stopNight;
    ExceptionDispatchInfo? nightError;

    /// <summary>
    /// Durmiendo, una vez por cuadro: la noche se simula en otro hilo, lo más rápido que puede, mientras la pantalla de
    /// dormir sigue a su ritmo. Con juego.json, cada noche tarda ~2,5 s (con la densidad de antes, juego_denso.json, la
    /// primera, días 3-7, ~5,5 s y las siguientes ~4-5; en el mapa de 72 × 72, juego_mapa_72.json, ~2,6 y ~2-2,5).
    /// Mientras tanto nada más puede leer la simulación: el mundo
    /// y el HUD se esconden bajo la pantalla de dormir (Game y GameHud), que solo lee el tick (SleepText y
    /// SleepProgress). Antes se simulaba de a 50 ms por cuadro, y la pantalla le quitaba tiempo: con vsync, ~28 ms por
    /// cuadro (~5,9 s en vez de ~3,8). Al llegar a las 5:30, despierta.
    /// </summary>
    void SleepSome()
    {
        if (night == null)
        {
            // Game ya escondió el mundo, y GameHud esconde lo suyo en este mismo cuadro, antes de que se dibuje nada.
            nightDone = false;
            long until = sleepUntilTick;
            night = new Thread(() =>
            {
                try
                {
                    while (Sim.Tick < until && !stopNight) Step();
                }
                catch (Exception e)
                {
                    nightError = ExceptionDispatchInfo.Capture(e);
                }
                finally
                {
                    nightDone = true;
                }
            }) { IsBackground = true, Name = "UtopiaColor: noche" };
            night.Start();
            return;
        }
        if (!nightDone) return;
        night.Join();
        night = null;
        if (nightError is { } error)
        {
            nightError = null;
            error.Throw(); // como antes, el error sale de este cuadro (y en el siguiente, otro hilo sigue la noche)
        }
        if (Sim.Tick < sleepUntilTick) return;

        sleepUntilTick = -1;
        pendingSteps = 0;
        lateWarned = false;
        (X, Y) = BarnDoor;
        Sim.SetPlayer(X, Y);
        string pens = Sim.Enclosures.Count > 0 ? $" En tus corrales hay {Sim.PenPopulation()} conejos (al dormirte, {pennedAtBedtime})." : "";
        Say($"Día {(int)Sim.Day + 1}, {ClockHour(Sim.Hour)}. {wakeMessage}{pens}", StartMessageSeconds + 3);
        GD.Print($"jornada: despierta el día {(int)Sim.Day + 1} a las {ClockHour(Sim.Hour)} (la noche tomó {sleepClock.Elapsed.TotalSeconds:0.0} s)");
    }

    /// <summary>Si la escena se cierra durmiendo: detiene el hilo de la noche y lo espera (la partida se pierde igual).</summary>
    public void StopNight()
    {
        if (night == null) return;
        stopNight = true;
        night.Join();
        night = null;
        stopNight = false;
    }

    // ------------------------------------------------------------------ atrapar y soltar

    /// <summary>
    /// El conejo más cercano a menos de CatchReachPx (aunque esté en su madriguera: el anillo dice si se puede) y la planta
    /// plantada más cercana a menos de esa distancia.
    /// </summary>
    void FindTarget()
    {
        Target = PlantTarget = null;
        double best = CatchReachPx, bestPlant = CatchReachPx;
        foreach (var c in Sim.Creatures)
        {
            if (c.Dead) continue;
            if (c.Species == RabbitSpecies)
            {
                double d = Sim.Map.LoopDistance(X, Y, c.X, c.Y);
                if (d < best) (best, Target) = (d, c);
            }
            else if (c.IsPlant && c.Landed)
            {
                double d = Sim.Map.LoopDistance(X, Y, c.X, c.Y);
                if (d < bestPlant) (bestPlant, PlantTarget) = (d, c);
            }
        }
    }

    void TryCatch()
    {
        FindTarget();
        if (Target == null) Say("No hay ningún conejo al alcance.");
        else if (bag.Count >= BagSize) Say($"Ya llevas {BagSize}: suelta uno (Q).");
        else if (!Sim.CanCapture(Target)) Say("Está dentro de su madriguera.");
        else
        {
            Sim.Capture(Target);
            bag.Add(Target);
            Target = null;
            BagChanged?.Invoke();
            Say($"¡Atrapaste un conejo! ({bag.Count}/{BagSize})");
        }
    }

    /// <summary>Suelta el último que atrapó, un poco adelante (o donde está, si adelante hay agua).</summary>
    void ReleaseLast()
    {
        if (bag.Count == 0)
        {
            Say("No llevas ningún conejo.");
            return;
        }
        var rabbit = bag[^1];
        bag.RemoveAt(bag.Count - 1);
        double rx = X + Math.Cos(Facing) * ReleaseAheadPx, ry = Y + Math.Sin(Facing) * ReleaseAheadPx;
        if (Underwater(rx, ry) || Sim.IsBuilt(rx, ry) || Sim.EnclosureId(X, Y) != Sim.EnclosureId(rx, ry))
            (rx, ry) = (X, Y); // dentro del corral, adentro (y no del otro lado de una cerca)
        Sim.Release(rabbit, rx, ry);
        BagChanged?.Invoke();
        Say(rabbit.Domesticated && Sim.InPen(rabbit.X, rabbit.Y) ? "Lo dejaste en el corral: ahora es tuyo." : "Lo soltaste.");
        if (rabbit.Domesticated && Sim.EnclosureAt(rabbit.X, rabbit.Y) is { } pen && !Sim.Troughs.Any(t => Sim.EnclosureId(t.X, t.Y) == pen.Id))
            Say("Lo dejaste en el corral, pero no tiene bebedero (B): ¡sin agua no aguanta!");
    }

    // ------------------------------------------------------------------ granja: cosechar, sacar y plantar

    /// <summary>X: usa la herramienta que tiene en la mano.</summary>
    void UseTool()
    {
        if (Items.InHand == Tool.Sickle) TryHarvest();
        else if (Items.InHand == Tool.Hoe) StartFurrow();
        else Say("No tienes nada en la mano: la hoz está en el 1.");
    }

    /// <summary>Cosecha con la hoz la planta más cercana, si ya tiene algo que cosechar y le cabe en los sacos.</summary>
    void TryHarvest()
    {
        FindTarget();
        if (PlantTarget is not { } plant) Say("No hay ninguna planta al alcance.");
        else if (Sim.HarvestKindOf(plant) == HarvestKind.None)
            Say(plant.Def.Plant.Harvest == null ? "Esta planta no da cosecha." : "Es un diente de león: no se cosecha.");
        else if (!Sim.IsHarvestable(plant)) Say(plant.FirstSeedTick == long.MinValue
            ? "Todavía es joven: da cosecha después de florecer."
            : $"Todavía no da cosecha: le falta {Wait(HarvestableInDays(plant))}.");
        else if (!Sim.CanHarvest(plant))
            Say($"{Capitalized(CropName(Sim.HarvestKindOf(plant)))}: todavía no hay nada que cosechar (en {Wait(DaysToHarvest(plant))}).");
        else if (Items.SlotFor(ItemOf(Sim.HarvestKindOf(plant)), Genome.Of(plant)) < 0)
            Say("Los sacos están llenos: vende la cosecha en el granero (G) o tira algo (I).");
        else
        {
            Say(HarvestInto(plant));
            PlantTarget = null;
        }
    }

    /// <summary>
    /// Cosecha <paramref name="plant"/> (que ya se puede cosechar y le cabe) y guarda en los sacos la cosecha (vale según lo
    /// madura que estaba) y las semillas que da; devuelve el aviso.
    /// </summary>
    string HarvestInto(Creature plant)
    {
        var kind = Sim.HarvestKindOf(plant);
        var harvest = plant.Def.Plant.Harvest!;
        double ripeness = Sim.Ripeness(plant), value = PriceOf(kind) * ripeness;
        var genome = Genome.Of(plant);
        bool hybrid = Sim.IsHybrid(plant);
        Sim.Harvest(plant);
        harvested[(int)kind]++;
        Items.Add(ItemOf(kind), kind, genome, value, hybrid);
        int seeds = ripeness >= 1 ? 1 + (seedRng.NextDouble() < harvest.ExtraSeedChance ? 1 : 0)
                                  : seedRng.NextDouble() < harvest.EarlySeedChance ? 1 : 0;
        int kept = 0;
        for (int i = 0; i < seeds; i++)
            if (Items.Add(ItemKind.Seeds, kind, genome, hybrid: hybrid)) kept++;
        string what = kind switch
        {
            HarvestKind.Strawberries => "frutillas",
            HarvestKind.Wheat => "trigo",
            _ => "una hortaliza",
        };
        string ripe = ripeness >= 1 ? "maduras" : $"al {ripeness:P0}";
        if (kind == HarvestKind.Vegetable) ripe = ripeness >= 1 ? "madura" : ripe;
        string seedText = seeds == 0 ? "" : kept == seeds ? (seeds == 1 ? " y una semilla" : " y dos semillas") : " (las semillas no cupieron)";
        return $"Cosechaste {what}{(hybrid ? " híbrid" + (kind == HarvestKind.Strawberries ? "as" : "a") : "")} {ripe} (vale {value:0.#}){seedText}." +
               (kind == HarvestKind.Strawberries ? " Vuelven a madurar." : "");
    }

    static ItemKind ItemOf(HarvestKind kind) => kind switch
    {
        HarvestKind.Strawberries => ItemKind.Strawberries,
        HarvestKind.Wheat => ItemKind.Wheat,
        _ => ItemKind.Vegetable,
    };

    /// <summary>Lo que paga el granero por una cosecha madura del todo.</summary>
    double PriceOf(HarvestKind kind) => kind switch
    {
        HarvestKind.Strawberries => shop.StrawberriesPrice,
        HarvestKind.Wheat => shop.WheatPrice,
        _ => shop.VegetablePrice,
    };

    /// <summary>Días hasta que tenga algo que cosechar (harvest.minRipeness).</summary>
    double DaysToHarvest(Creature plant) =>
        (plant.Def.Plant.Harvest!.MinRipeness - Sim.Ripeness(plant)) * plant.Def.Plant.Harvest.RipenDays;

    /// <summary>Saca lo más cercano al alcance: un comedero (con lo que le quedaba), un bebedero o una planta.</summary>
    void TryTake()
    {
        FindTarget();
        var feeder = NearFeeder();
        var trough = Sim.Troughs.Where(t => Sim.Map.LoopDistance(X, Y, t.X, t.Y) <= FeederReachPx)
            .MinBy(t => Sim.Map.LoopDistance(X, Y, t.X, t.Y));
        double dPlant = PlantTarget is { } p ? Sim.Map.LoopDistance(X, Y, p.X, p.Y) : double.MaxValue;
        double dFeeder = feeder != null ? Sim.Map.LoopDistance(X, Y, feeder.X, feeder.Y) : double.MaxValue;
        double dTrough = trough != null ? Sim.Map.LoopDistance(X, Y, trough.X, trough.Y) : double.MaxValue;
        if (feeder != null && dFeeder <= dTrough && dFeeder <= dPlant)
        {
            Sim.RemoveFeeder(feeder);
            feederItems++;
            feedPortions += feeder.Feed;
            Say(feeder.Feed > 0 ? $"Sacaste el comedero (y las {feeder.Feed} porciones que le quedaban)." : "Sacaste el comedero.");
        }
        else if (trough != null && dTrough <= dPlant)
        {
            Sim.RemoveTrough(trough);
            troughItems++;
            Say("Sacaste el bebedero.");
        }
        else TryUproot();
    }

    /// <summary>Saca la planta más cercana para plantarla en otro lado.</summary>
    void TryUproot()
    {
        if (PlantTarget is not { } plant) Say("No hay nada al alcance para sacar.");
        else if (plantBag.Count >= PlantBagSize) Say($"Ya llevas {PlantBagSize} plantas: planta una (V).");
        else
        {
            Sim.Uproot(plant);
            plantBag.Add(plant);
            PlantTarget = null;
            Say($"Sacaste una planta ({plantBag.Count}/{PlantBagSize}). V: plantarla.");
        }
    }

    /// <summary>Planta, un poco adelante, la última planta que sacó o, si no lleva, una semilla.</summary>
    void PlantLast()
    {
        if (plantBag.Count == 0)
        {
            SowSeed();
            return;
        }
        var (px, py) = Ahead();
        if (Sim.PlantProblem(px, py) is { } problem)
        {
            Say(problem);
            return;
        }
        var plant = plantBag[^1];
        plantBag.RemoveAt(plantBag.Count - 1);
        Sim.Replant(plant, px, py);
        Say(plantBag.Count == 0 ? "La plantaste." : $"La plantaste (llevas {plantBag.Count} más).");
    }

    /// <summary>Planta adelante una semilla del saco elegido (<see cref="SeedToPlant"/>, o el primero con semillas): nace un clon exacto de su planta.</summary>
    void SowSeed()
    {
        int slot = Items.SeedSlotToPlant(SeedToPlant);
        if (slot < 0)
        {
            Say("No llevas plantas ni semillas (T saca una planta; al cosechar a veces salen semillas).");
            return;
        }
        var (px, py) = Ahead();
        if (Sim.PlantProblem(px, py) is { } problem)
        {
            Say(problem);
            return;
        }
        string name = Items[slot]!.Name;
        lastSown = Sim.Sow(Items.TakeSeed(slot), px, py);
        Say(Items[slot] is { } left ? $"Plantaste {SingularSeed(name)} (te quedan {left.Count})." : $"Plantaste {SingularSeed(name)}.");
    }

    static string SingularSeed(string name) => name.Replace("semillas", "una semilla");

    /// <summary>Días hasta que <paramref name="plant"/> (adulta) pase a ser cosechable.</summary>
    double HarvestableInDays(Creature plant) =>
        plant.Def.Plant.Harvest!.AfterAdultDays - (Sim.Tick - plant.FirstSeedTick) / Sim.Config.World.TicksPerDay;

    /// <summary>Un plazo en días de juego, en días o, si es menos de uno, en horas.</summary>
    static string Wait(double days) => days >= 1 ? $"{days:0.0} días" : $"{Math.Max(1, Math.Ceiling(days * 24)):0} h";

    static string CropName(HarvestKind kind) => kind switch
    {
        HarvestKind.Strawberries => "frutillas",
        HarvestKind.Wheat => "trigo",
        HarvestKind.Vegetable => "hortaliza",
        _ => "",
    };

    static string Capitalized(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Qué es la planta al alcance y cómo va su cosecha (para el aviso del centro).</summary>
    string PlantPrompt(Creature plant)
    {
        var kind = Sim.HarvestKindOf(plant);
        string name = Capitalized(CropName(kind));
        string use = Items.InHand == Tool.Sickle ? "X" : "1: toma la hoz y X";
        string what = kind == HarvestKind.None
            ? plant.Def.Plant.Harvest != null ? "Diente de león (no se cosecha)" : "Planta"
            : !Sim.IsHarvestable(plant) ? $"{name}: aún no da cosecha"
            : !Sim.CanHarvest(plant) ? $"{name}: recién empieza a madurar"
            : Sim.IsRipe(plant) ? $"{name} madura  ·  {use}: cosechar (vale {PriceOf(kind):0}, con semilla)"
            : $"{name} al {Sim.Ripeness(plant):P0}  ·  {use}: cosechar ya (vale {PriceOf(kind) * Sim.Ripeness(plant):0.#}) o esperar " +
              $"{Wait(Sim.DaysToRipe(plant))}";
        string lineage = plant.InCrossSlot ? "  ·  hija de cruza" : Sim.IsHybrid(plant) ? "  ·  híbrida" : "";
        return $"{what}{lineage}  ·  T: sacar{(plantBag.Count > 0 ? "  ·  V: plantar" : "")}";
    }

    // ------------------------------------------------------------------ surcos

    FurrowConfig Furrows => Sim.Config.World.Furrows ?? new FurrowConfig();

    /// <summary>La casilla de enfrente: donde la azada hace o deshace un surco.</summary>
    public (int X, int Y) FurrowTarget => Sim.Map.TileOf(
        Sim.Map.Wrap(X + Math.Cos(Facing) * FurrowAheadTiles * Sim.Map.TileSize),
        Sim.Map.Wrap(Y + Math.Sin(Facing) * FurrowAheadTiles * Sim.Map.TileSize));

    /// <summary>¿Se marca la casilla de enfrente? Mientras tiene la azada en la mano.</summary>
    public bool ShowFurrowTarget => Items.InHand == Tool.Hoe;

    /// <summary>¿X deshace el surco marcado (en vez de hacer uno)?</summary>
    public bool FurrowTargetRemoves => furrowMode is bool making ? !making : Sim.IsFurrow(FurrowTarget.X, FurrowTarget.Y);

    /// <summary>X con la azada: hace un surco en la casilla de enfrente o, si ya hay uno, lo deshace; mientras la mantiene, sigue igual al caminar.</summary>
    void StartFurrow()
    {
        var tile = FurrowTarget;
        bool make = !Sim.IsFurrow(tile.X, tile.Y);
        if (make && Money < shop.FurrowPrice)
        {
            Say($"No te alcanza: un surco cuesta {shop.FurrowPrice} monedas.");
            return;
        }
        furrowMode = make;
        lastFurrowTile = null;
        PaintFurrow(tile, verbose: true);
    }

    /// <summary>Hace o deshace (según furrowMode) el surco de la casilla <paramref name="tile"/>, si es una nueva.</summary>
    void PaintFurrow((int X, int Y) tile, bool verbose)
    {
        if (lastFurrowTile == tile) return;
        lastFurrowTile = tile;
        if (furrowMode == true)
        {
            if (Sim.IsFurrow(tile.X, tile.Y)) return;
            if (Money < shop.FurrowPrice)
            {
                Say("Se acabaron las monedas para surcos: vende cosecha en el granero (G).");
                furrowMode = null;
                return;
            }
            if (Sim.FurrowProblem(tile.X, tile.Y) is { } problem)
            {
                if (verbose) Say(problem);
                return;
            }
            Sim.MakeFurrow(tile.X, tile.Y);
            Money -= shop.FurrowPrice;
            furrowsMade++;
            Say($"Hiciste un surco (-{shop.FurrowPrice}): caben {Plural(Sim.PlantCapacity(tile.X, tile.Y), "planta")} y una cruza de ellas.");
        }
        else if (furrowMode == false && Sim.IsFurrow(tile.X, tile.Y))
        {
            if (Sim.RemoveFurrowProblem(tile.X, tile.Y) is { } problem)
            {
                if (verbose) Say(problem);
                return;
            }
            Sim.RemoveFurrow(tile.X, tile.Y);
            Say("Deshiciste el surco.");
        }
    }

    /// <summary>El aviso con la azada en la mano: cómo está la casilla de enfrente y qué hace X.</summary>
    string FurrowPrompt
    {
        get
        {
            var (tx, ty) = FurrowTarget;
            int capacity = Sim.PlantCapacity(tx, ty), plants = Sim.PlantsOnTile(tx, ty);
            if (Sim.IsFurrow(tx, ty))
            {
                string cross = Sim.CrossPlantsOnTile(tx, ty) > 0 ? "con su cruza" : "lugar de cruza libre";
                string undo = plants + Sim.CrossPlantsOnTile(tx, ty) == 0 ? "  ·  X: deshacerlo" : "";
                return $"Surco: {plants} de {Plural(capacity, "planta")}, {cross}{undo}";
            }
            if (Sim.FurrowProblem(tx, ty) is { } problem) return problem;
            int after = Math.Max(capacity, Furrows.MinPlants);
            return $"X: hacer un surco ({shop.FurrowPrice} monedas): {(capacity == 0 ? "aquí no crece nada" : $"caben {capacity}")}, " +
                   $"con surco {after} y una cruza  ·  mantén X y camina para seguir";
        }
    }

    // ------------------------------------------------------------------ el granero

    /// <summary>
    /// Pone el granero en tierra pobre cerca de (x, y), para que no parta rodeado de conejos (se juntan donde hay plantas),
    /// pero con tierra fértil a pocos pasos, donde andan los conejos a sus horas y hay plantas silvestres que cosechar: de
    /// los lugares a menos de <see cref="BarnSearchTiles"/> casillas que sirven (<see cref="BarnFits"/>), tienen tierra seca,
    /// sin bosque, donde crecen plantas cerca de la puerta (al menos <see cref="BarnFarmTiles"/> casillas en las 8 × 5 de
    /// delante, para poder sembrar sin ir lejos) y al menos <see cref="BarnFertileTiles"/> casillas fértiles a
    /// <see cref="BarnFertileReachTiles"/> de la puerta, el que tiene menos tierra rica a <see cref="BarnPoorTiles"/> casillas
    /// (<see cref="Richness"/>); en empate, el más cercano. Así queda frente a tierra cultivable, a unas 7 casillas de la
    /// fértil. Si ninguno tiene esa tierra fértil cerca (o el mundo no tiene world.fertility), el de menos tierra rica sin
    /// pedirla; si no hay ninguno a esa distancia, el más cercano con dónde sembrar, en todo el mapa; y si tampoco, el más
    /// cercano que sirva.
    /// </summary>
    (int X, int Y) PlaceBarn(double x, double y)
    {
        var spot = PoorBarnSpot(x, y) ?? NearestBarnSpot(x, y) ?? throw new InvalidOperationException("No hay dónde poner el granero.");
        Sim.Build(spot.X, spot.Y, BarnTiles, BarnTiles);
        return spot;
    }

    /// <summary>El lugar de tierra pobre para el granero (ver <see cref="PlaceBarn"/>), o null si no hay a esa distancia.</summary>
    (int X, int Y)? PoorBarnSpot(double x, double y)
    {
        var map = Sim.Map;
        var (cx, cy) = map.TileOf(x, y);
        int n = map.Size, reach = Math.Min(BarnSearchTiles, n / 2);
        var rich = new int[n, n];
        var fertile = new bool[n, n];
        for (int tx = 0; tx < n; tx++)
        {
            for (int ty = 0; ty < n; ty++)
            {
                rich[tx, ty] = Richness(tx, ty);
                fertile[tx, ty] = Sim.SoilOf(tx, ty) == Soil.Fertile &&
                                  !Underwater((tx + 0.5) * map.TileSize, (ty + 0.5) * map.TileSize);
            }
        }
        (int X, int Y)? best = null, bestWithout = null; // con y sin tierra fértil cerca
        double bestScore = double.MaxValue, bestWithoutScore = double.MaxValue;
        for (int dx = -reach; dx <= reach; dx++)
        {
            for (int dy = -reach; dy <= reach; dy++)
            {
                int bx = (cx + dx - BarnTiles / 2 + n) % n, by = (cy + dy - BarnTiles + n) % n;
                if (!BarnFits(bx, by) || FarmableBeforeBarn(bx, by) < BarnFarmTiles) continue;
                int sum = 0;
                for (int i = -BarnPoorTiles; i < BarnTiles + BarnPoorTiles; i++)
                    for (int j = -BarnPoorTiles; j < BarnTiles + BarnPoorTiles; j++)
                        sum += rich[(bx + i + n) % n, (by + j + n) % n];
                double score = sum + 0.01 * Math.Sqrt(dx * dx + dy * dy); // la distancia solo desempata (es < 1)
                if (score < bestWithoutScore) (bestWithoutScore, bestWithout) = (score, (bx, by));
                if (score < bestScore && FertileNearDoor(fertile, bx, by) >= BarnFertileTiles) (bestScore, best) = (score, (bx, by));
            }
        }
        return best ?? bestWithout;
    }

    /// <summary>Casillas fértiles a <see cref="BarnFertileReachTiles"/> o menos de la casilla frente a la puerta del granero en (bx, by).</summary>
    static int FertileNearDoor(bool[,] fertile, int bx, int by)
    {
        int n = fertile.GetLength(0), r = BarnFertileReachTiles, count = 0;
        for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
                if (dx * dx + dy * dy <= r * r && fertile[(bx + BarnTiles / 2 + dx + n) % n, (by + BarnTiles + dy + n) % n])
                    count++;
        return count;
    }

    /// <summary>
    /// Qué tan rica es una casilla para elegir dónde va el granero: fértil 4, cultivable 1, estéril o bajo el agua 0. Sin
    /// world.fertility, las plantas que caben, al cuadrado (2 plantas cuentan 4).
    /// </summary>
    int Richness(int tx, int ty)
    {
        double t = Sim.Map.TileSize;
        if (Underwater((tx + 0.5) * t, (ty + 0.5) * t)) return 0;
        return Sim.SoilOf(tx, ty) switch
        {
            Soil.Fertile => 4,
            Soil.Cultivable => 1,
            Soil.Sterile => 0,
            _ => Sim.PlantCapacity(tx, ty) * Sim.PlantCapacity(tx, ty),
        };
    }

    /// <summary>
    /// El lugar más cercano a (x, y) donde sirve el granero y tiene dónde sembrar delante; si no hay, el más cercano donde
    /// sirve; null si no sirve en ninguna parte.
    /// </summary>
    (int X, int Y)? NearestBarnSpot(double x, double y)
    {
        var (cx, cy) = Sim.Map.TileOf(x, y);
        int n = Sim.Map.Size;
        (int, int)? fallback = null;
        for (int r = 0; r < n; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    int bx = (cx + dx - BarnTiles / 2 + n) % n, by = (cy + dy - BarnTiles + n) % n;
                    if (!BarnFits(bx, by)) continue;
                    fallback ??= (bx, by);
                    if (FarmableBeforeBarn(bx, by) >= BarnFarmTiles) return (bx, by);
                }
            }
        }
        return fallback;
    }

    /// <summary>
    /// ¿Sirve para el granero, con su esquina de arriba a la izquierda en (bx, by)? En tierra, fuera del bosque y con tierra
    /// delante de su puerta (al sur), donde parte el jugador.
    /// </summary>
    bool BarnFits(int bx, int by)
    {
        var map = Sim.Map;
        int n = map.Size;
        if (Sim.BuildProblem(bx, by, BarnTiles, BarnTiles) != null) return false;
        double doorX = (bx + 0.5 * BarnTiles) * map.TileSize, doorY = (by + BarnTiles + 0.5) * map.TileSize;
        if (Underwater(map.Wrap(doorX), map.Wrap(doorY))) return false;
        for (int i = 0; i < BarnTiles; i++)
            for (int j = 0; j <= BarnTiles; j++)
                if (Sim.IsForestTile((bx + i) % n, (by + j) % n)) return false;
        return true;
    }

    /// <summary>Casillas de tierra seca, sin bosque, donde crecen plantas, en las 8 × 5 delante de la puerta del granero.</summary>
    int FarmableBeforeBarn(int bx, int by)
    {
        var map = Sim.Map;
        int n = map.Size, farmable = 0;
        for (int i = -3; i < BarnTiles + 3; i++)
        {
            for (int j = BarnTiles; j < BarnTiles + 5; j++)
            {
                int tx = (bx + i + n) % n, ty = (by + j) % n;
                if (Sim.PlantCapacity(tx, ty) > 0 && !Sim.IsForestTile(tx, ty) &&
                    !Underwater((tx + 0.5) * map.TileSize, (ty + 0.5) * map.TileSize)) farmable++;
            }
        }
        return farmable;
    }

    /// <summary>¿Está junto al granero (a menos de BarnReachTiles de su pared)?</summary>
    public bool NearBarn
    {
        get
        {
            double t = Sim.Map.TileSize, half = 0.5 * BarnTiles * t;
            double dx = Math.Max(0, Math.Abs(Sim.Map.Delta(X - (Barn.X * t + half))) - half);
            double dy = Math.Max(0, Math.Abs(Sim.Map.Delta(Y - (Barn.Y * t + half))) - half);
            return Math.Sqrt(dx * dx + dy * dy) <= BarnReachTiles * t;
        }
    }

    void ToggleShop()
    {
        if (ShopOpen) ShopOpen = false;
        else if (!NearBarn) Say("El granero está lejos: ve hasta él para comprar o vender.");
        else ShopOpen = true;
    }

    /// <summary>Algo que se compra o se vende en el granero: su precio (lo que gana, al vender) y por qué no se puede (null = sí).</summary>
    public sealed record ShopItem(string Name, int Price, bool Sells, string? Problem);

    /// <summary>Lo que hay en el granero, en el orden de sus teclas (1, 2, ...).</summary>
    public IReadOnlyList<ShopItem> ShopItems
    {
        get
        {
            ShopItem Purchase(string name, int price) =>
                new(name, price, false, Money < price ? $"te faltan {price - Money}" : null);
            return
            [
                new("Vender la cosecha", CropValue, true, Items.HasCrops ? null : "no llevas cosecha"),
                Purchase("1 tramo de cerca", shop.FencePrice),
                Purchase("10 tramos de cerca", 10 * shop.FencePrice),
                Purchase("Comedero", shop.FeederPrice),
                Purchase("Bebedero", shop.TroughPrice),
                Purchase($"Saco de alimento ({shop.FeedPortions} porciones)", shop.FeedPrice),
                Items.Has(Tool.Hoe) ? new("Azada (para hacer surcos)", shop.HoePrice, false, "ya la tienes")
                                    : Purchase("Azada (para hacer surcos)", shop.HoePrice),
            ];
        }
    }

    /// <summary>Lo que paga el granero por todo lo cosechado que lleva.</summary>
    int CropValue => (int)Math.Round(Items.CropValue);

    /// <summary>Compra o vende lo número <paramref name="index"/> del granero (tecla index + 1).</summary>
    void Buy(int index)
    {
        var items = ShopItems;
        if (index < 0 || index >= items.Count) return;
        var item = items[index];
        if (item.Problem != null)
        {
            Say($"{item.Name}: {item.Problem}.");
            return;
        }
        if (item.Sells)
        {
            Money += item.Price;
            Items.TakeCrops();
            Say($"Vendiste la cosecha: +{item.Price} monedas.");
            return;
        }
        Money -= item.Price;
        switch (index)
        {
            case 1: fences += 1; break;
            case 2: fences += 10; break;
            case 3: feederItems++; break;
            case 4: troughItems++; break;
            case 5: feedPortions += shop.FeedPortions; break;
            case 6:
                int slot = Items.AddTool(Tool.Hoe);
                Say($"Compraste la azada (-{item.Price}): está en el {slot + 1} de la barra. Con ella en la mano, X hace un surco " +
                    $"({shop.FurrowPrice} monedas cada uno).");
                return;
        }
        Say($"Compraste: {item.Name.ToLowerInvariant()} (-{item.Price}).");
    }

    // ------------------------------------------------------------------ cercas, comederos y bebederos

    /// <summary>El borde de casilla que tiene enfrente: donde pone (o saca) la cerca.</summary>
    public FenceEdge FenceTarget =>
        Sim.NearestEdge(X + Math.Cos(Facing) * FenceAheadTiles * Sim.Map.TileSize, Y + Math.Sin(Facing) * FenceAheadTiles * Sim.Map.TileSize);

    /// <summary>¿Se marca dónde iría la cerca? Mientras lleva tramos o mantiene C.</summary>
    public bool ShowFenceTarget => fences > 0 || fenceMode != null;

    /// <summary>¿C sacaría la cerca marcada (en vez de poner una)?</summary>
    public bool FenceTargetRemoves => fenceMode is bool placing ? !placing : Sim.HasFence(FenceTarget);

    /// <summary>C: pone un tramo en el borde de enfrente o, si ya hay uno, lo saca; mientras la mantiene, sigue igual al caminar.</summary>
    void StartFence()
    {
        var edge = FenceTarget;
        bool place = !Sim.HasFence(edge);
        if (place && fences == 0)
        {
            Say("No tienes cercas: cómpralas en el granero (G).");
            return;
        }
        fenceMode = place;
        lastFenceEdge = null;
        PaintFence(edge, verbose: true);
    }

    /// <summary>Pone o saca (según fenceMode) el tramo de <paramref name="edge"/>, si es uno nuevo.</summary>
    void PaintFence(FenceEdge edge, bool verbose)
    {
        if (lastFenceEdge == edge) return;
        lastFenceEdge = edge;
        if (fenceMode == true)
        {
            if (Sim.HasFence(edge)) return;
            if (fences == 0)
            {
                Say("Se acabaron las cercas: compra más en el granero (G).");
                fenceMode = null;
                return;
            }
            if (Sim.FenceProblem(edge) is { } problem)
            {
                if (verbose) Say(problem);
                return;
            }
            int pens = Sim.Enclosures.Count;
            Sim.AddFence(edge);
            fences--;
            if (Sim.Enclosures.Count > pens) Say(ClosedPenMessage());
            else Say(fences > 0 ? $"Pusiste un tramo de cerca (te quedan {fences})." : "Pusiste tu último tramo de cerca.");
        }
        else if (fenceMode == false && Sim.HasFence(edge))
        {
            Sim.RemoveFence(edge);
            fences++;
            Say($"Sacaste un tramo de cerca (llevas {fences}).");
        }
    }

    /// <summary>Qué le falta al corral que se acaba de cerrar (el más nuevo que no tiene comedero o bebedero).</summary>
    string ClosedPenMessage()
    {
        foreach (var pen in Sim.Enclosures)
        {
            bool feeder = Sim.Feeders.Any(f => Sim.EnclosureId(f.X, f.Y) == pen.Id);
            bool trough = Sim.Troughs.Any(t => Sim.EnclosureId(t.X, t.Y) == pen.Id);
            if (!feeder && !trough)
                return "¡Cerraste un corral! Sirve de huerto (los conejos de afuera no entran) o, con comedero (F) y bebedero (B), para animales.";
            if (!feeder) return "¡Cerraste un corral! Le falta un comedero (F).";
            if (!trough) return "¡Cerraste un corral! Le falta un bebedero (B).";
        }
        return "Cerraste el corral.";
    }

    /// <summary>El comedero puesto más cercano al alcance (null si no hay).</summary>
    Feeder? NearFeeder() => Sim.Feeders.Where(f => Sim.Map.LoopDistance(X, Y, f.X, f.Y) <= FeederReachPx)
        .MinBy(f => Sim.Map.LoopDistance(X, Y, f.X, f.Y));

    /// <summary>F: junto a un comedero, le echa el alimento que lleva; si no, pone el comedero que lleva adelante.</summary>
    void FeederKey()
    {
        if (NearFeeder() is { } feeder)
        {
            if (feedPortions == 0) Say("No llevas alimento: cómpralo en el granero (G).");
            else if (feeder.Feed >= Sim.MaxFeed) Say("El comedero está lleno.");
            else
            {
                int put = Math.Min(feedPortions, Sim.MaxFeed - feeder.Feed);
                Sim.AddFeed(feeder, put);
                feedPortions -= put;
                Say($"Echaste {put} porciones al comedero ({feeder.Feed} de {Sim.MaxFeed}).");
            }
            return;
        }
        if (feederItems == 0)
        {
            Say(Sim.Feeders.Count == 0 ? "No tienes comedero: cómpralo en el granero (G)." : "No hay ningún comedero al alcance.");
            return;
        }
        var (px, py) = Ahead();
        if (Sim.FeederProblem(px, py) is { } problem)
        {
            Say(problem);
            return;
        }
        Sim.PlaceFeeder(px, py);
        feederItems--;
        Say(feedPortions > 0 ? "Pusiste el comedero: F junto a él para echarle alimento." : "Pusiste el comedero: compra alimento en el granero (G).");
    }

    /// <summary>B: pone el bebedero que lleva adelante (dentro de un corral).</summary>
    void PlaceTroughAhead()
    {
        if (troughItems == 0)
        {
            Say("No tienes bebedero: cómpralo en el granero (G).");
            return;
        }
        var (px, py) = Ahead();
        if (Sim.FeederProblem(px, py) is { } problem)
        {
            Say(problem);
            return;
        }
        Sim.PlaceTrough(px, py);
        troughItems--;
        Say("Pusiste el bebedero: siempre tiene agua.");
    }

    // ------------------------------------------------------------------ parejas

    /// <summary>
    /// Elige la pareja que cría en el corral: R junto a un conejo del corral lo elige y R junto a otro los empareja (las parejas
    /// que tenían se deshacen). R otra vez junto al elegido lo deja de elegir o, si tenía pareja, la deshace.
    /// </summary>
    /// <summary>R: junto a un conejo de un corral, las parejas (<see cref="PairUp"/>); si no, junto a un arbusto, lo revisa.</summary>
    void RKey()
    {
        FindTarget();
        if (!(Target != null && Sim.InPen(Target.X, Target.Y)) && NearBush() is { } bush) CheckBush(bush);
        else PairUp();
    }

    /// <summary>El arbusto más cercano a menos de <see cref="BushReachTiles"/> de su centro (null si no hay).</summary>
    Bush? NearBush()
    {
        double reach = BushReachTiles * Sim.Map.TileSize;
        return Sim.Bushes.Where(b => Sim.Map.LoopDistance(X, Y, b.X, b.Y) <= reach).MinBy(b => Sim.Map.LoopDistance(X, Y, b.X, b.Y));
    }

    /// <summary>
    /// R junto a un arbusto: lo revisa de cerca (Simulation.PlayerChecksBush). Los conejos escondidos o dormidos ahí vuelven a
    /// verse y, como lo ven, salen huyendo.
    /// </summary>
    void CheckBush(Bush bush)
    {
        Sim.SetPlayer(X, Y);
        int found = Sim.PlayerChecksBush(bush);
        Say(found switch
        {
            0 => "Revisaste el arbusto: no había nadie.",
            1 => "Revisaste el arbusto: había un conejo.",
            _ => $"Revisaste el arbusto: había {found} conejos.",
        });
    }

    void PairUp()
    {
        FindTarget();
        if (Sim.Enclosures.Count == 0) Say("Primero haz un corral: cerca un lugar por todos lados (C).");
        else if (Target == null || !Sim.InPen(Target.X, Target.Y)) Say("Acércate a un conejo de un corral.");
        else if (Chosen == null)
        {
            Chosen = Target;
            Say(Target.Partner != null
                ? "Ya tiene pareja: R junto a otro para cambiarla, o R junto a él para separarlos."
                : "Elegiste uno: ahora R junto a su pareja.");
        }
        else if (Target == Chosen)
        {
            if (Chosen.Partner != null)
            {
                Sim.Unpair(Chosen);
                Say("Separaste la pareja: ya no crían.");
            }
            else Say("Ya no está elegido.");
            Chosen = null;
        }
        else if (Target.Partner == Chosen)
        {
            Say("Ya son pareja.");
            Chosen = null;
        }
        else if (Sim.PairProblem(Chosen, Target) is { } problem)
        {
            Say(problem);
            Chosen = null;
        }
        else
        {
            bool broke = Chosen.Partner != null || Target.Partner != null;
            Sim.Pair(Chosen, Target);
            Say(broke ? "Formaste una pareja nueva (las que tenían se separaron)." : "Formaste una pareja: criarán cuando estén bien comidos.");
            Chosen = null;
        }
    }

    /// <summary>Parejas que formó (contando las que tienen a uno en la bolsa).</summary>
    public int PairCount() => (Sim.Creatures.Count(c => c.Partner != null) + bag.Count(c => c.Partner != null)) / 2;

    // ------------------------------------------------------------------ textos de la pantalla

    void Say(string text, double seconds = MessageSeconds)
    {
        message = text;
        messageLeft = seconds;
        if (echo) GD.Print($"  aviso: {text}");
    }

    bool echo; // --script: escribe los avisos en la consola
    Creature? lastSown; // --script: la última planta sembrada, para seguirla

    public string ClockText
    {
        get
        {
            double day = Sim.Day, hours = day % 1 * 24;
            string season = Sim.Season is { } se ? $"  ·  {se.Name} {(int)Sim.SeasonDay + 1}/{Math.Ceiling(Sim.Config.Seasons!.LengthDays):0}" : "";
            return $"Día {(int)day + 1}, {ClockHour(hours)}{season}{RabbitRestText}{JornadaText}{(Paused ? "  ·  EN PAUSA" : "")}";
        }
    }

    /// <summary>Con horario de sueño (sleep.hours de los conejos): que se van a sus madrigueras, o que descansan y hasta cuándo.</summary>
    string RabbitRestText => Sim.Species[RabbitSpecies].Config.Sleep is { Hours: not null } s
        ? s.WindowAt(Sim.Hour) is { } w ? $"  ·  conejos descansando hasta las {HourText(w.To)}"
          : s.WindingDownTo(Sim.Hour) != null ? "  ·  los conejos van a esconderse"
          : ""
        : "";

    /// <summary>Con horario de sueño: cuándo descansan los conejos ("de 10:00 a 16:00"), o null sin horario.</summary>
    string? RabbitHours => Sim.Species[RabbitSpecies].Config.Sleep?.Hours is { } h
        ? string.Join(" y ", Enumerable.Range(0, h.Length / 2).Select(i => $"de {HourText(h[2 * i])} a {HourText(h[2 * i + 1])}"))
        : null;

    static string HourText(double hour) => $"{(int)(hour % 24):00}:{(int)Math.Round(hour % 1 * 60):00}";

    /// <summary>La hora del reloj (sin redondear los minutos hacia arriba: las 22:59,9 son las 22:59).</summary>
    static string ClockHour(double hour) => $"{(int)hour:00}:{(int)(hour % 1 * 60):00}";

    /// <summary>En la jornada: que está prendida o, desde las 22:30, que se vaya a dormir.</summary>
    string JornadaText => !Jornada ? "" : Sim.Hour >= LateHour ? $"  ·  ¡a dormir antes de las {HourText(FaintHour)}! (Z en el granero)" : "  ·  jornada";

    /// <summary>El corral donde está el jugador (cuántos, parejas, comedero y bebedero), o cuántos corrales tiene.</summary>
    public string PenText
    {
        get
        {
            if (Sim.EnclosureAt(X, Y) is { } pen)
            {
                var inPen = Sim.Creatures.Where(c => !c.IsPlant && Sim.EnclosureId(c.X, c.Y) == pen.Id).ToList();
                int pairs = inPen.Count(c => c.Partner != null && Sim.EnclosureId(c.Partner.X, c.Partner.Y) == pen.Id) / 2;
                var feeders = Sim.Feeders.Where(f => Sim.EnclosureId(f.X, f.Y) == pen.Id).ToList();
                bool trough = Sim.Troughs.Any(t => Sim.EnclosureId(t.X, t.Y) == pen.Id);
                int feed = feeders.Sum(f => f.Feed);
                if (inPen.Count == 0 && feeders.Count == 0 && !trough)
                {
                    int plants = Sim.Creatures.Count(c => c.IsPlant && c.Landed && Sim.EnclosureId(c.X, c.Y) == pen.Id);
                    return $"Huerto cercado: {Plural(plants, "planta")}, y los conejos de afuera no entran\n" +
                           "Para animales: comedero (F) y bebedero (B)";
                }
                string food = feeders.Count == 0 ? "sin comedero (F)" : feed > 0 ? $"comedero {feed} de {feeders.Count * Sim.MaxFeed}" : "¡comedero vacío! (F)";
                return $"Corral: {inPen.Count} de {pen.Capacity} conejos  ·  {Plural(pairs, "pareja")}\n" +
                       $"{Capitalized(food)}  ·  {(trough ? "bebedero" : "¡sin bebedero! (B)")}";
            }
            if (Sim.Enclosures.Count > 0)
                return $"{Plural(Sim.Enclosures.Count, "corral")}: {Sim.PenPopulation()} conejos  ·  {Plural(PairCount(), "pareja")}";
            return "Sin corral: cerca un lugar por todos lados (C)";
        }
    }

    public string MoneyText => Money == 1 ? "1 moneda" : $"{Money} monedas";

    /// <summary>Lo que lleva aparte de los sacos y las herramientas, una cosa por línea (para el inventario).</summary>
    public string OtherItemsText
    {
        get
        {
            var lines = new List<string>();
            if (bag.Count > 0) lines.Add($"{Plural(bag.Count, "conejo")} (de {BagSize})");
            if (plantBag.Count > 0) lines.Add($"{Plural(plantBag.Count, "planta")} sacada{(plantBag.Count == 1 ? "" : "s")}, para plantar con V (de {PlantBagSize})");
            if (fences > 0) lines.Add(fences == 1 ? "1 tramo de cerca" : $"{fences} tramos de cerca");
            if (feederItems > 0) lines.Add(Plural(feederItems, "comedero"));
            if (troughItems > 0) lines.Add(Plural(troughItems, "bebedero"));
            if (feedPortions > 0) lines.Add(feedPortions == 1 ? "1 porción de alimento" : $"{feedPortions} porciones de alimento");
            return lines.Count > 0 ? string.Join("\n", lines) : "Nada más.";
        }
    }

    public string BagText => bag.Count == 0 ? "No llevas conejos" : $"Llevas {bag.Count} de {BagSize} conejos";

    /// <summary>Las plantas que lleva y lo cosechado ("" si nada).</summary>
    public string FarmText
    {
        get
        {
            var parts = new List<string>();
            if (plantBag.Count > 0) parts.Add($"{Plural(plantBag.Count, "planta")} para plantar (V)");
            if (Items.Summary is { Length: > 0 } sacks) parts.Add(sacks);
            var items = new List<string>();
            if (fences > 0) items.Add(fences == 1 ? "1 tramo de cerca" : $"{fences} tramos de cerca");
            if (feederItems > 0) items.Add(Plural(feederItems, "comedero"));
            if (troughItems > 0) items.Add(Plural(troughItems, "bebedero"));
            if (feedPortions > 0) items.Add(feedPortions == 1 ? "1 porción de alimento" : $"{feedPortions} porciones de alimento");
            if (items.Count > 0) parts.Add("Llevas " + string.Join(", ", items));
            return string.Join("\n", parts);
        }
    }

    /// <summary>
    /// El aviso del centro: el último mensaje mientras dura o, si no, qué se puede hacer: con el conejo al alcance, la planta,
    /// el comedero, el granero o la cerca de enfrente.
    /// </summary>
    public string Prompt
    {
        get
        {
            if (messageLeft > 0) return message;
            if (ShopOpen) return $"1-{ShopItems.Count}: comprar o vender  ·  G o Esc: cerrar";
            if (Target != null)
                return !Sim.CanCapture(Target) ? "Está dentro de su madriguera"
                    : !Sim.InPen(Target.X, Target.Y) ? (Target.Asleep ? "E: atrapar (está durmiendo)"
                        : Sim.BushClocksRun(Target) ? "E: atrapar (está escondido)" : "E: atrapar") +
                      (NearBush() != null ? "  ·  R: revisar el arbusto" : "")
                    : Chosen == null ? "E: atrapar  ·  R: elegir para una pareja"
                    : Target == Chosen ? (Chosen.Partner != null ? "R: separar la pareja" : "R: dejar de elegirlo")
                    : "R: emparejarlo con el elegido";
            if (NearBush() != null) return "R: revisar el arbusto";
            if (Chosen != null) return "Elegiste uno: acércate a su pareja y presiona R";
            if (NearFeeder() is { } feeder)
                return $"Comedero: {feeder.Feed} de {Sim.MaxFeed}" + (feedPortions > 0 ? "  ·  F: echarle alimento" : "") + "  ·  T: sacarlo";
            if (ShowFurrowTarget) return FurrowPrompt;
            if (PlantTarget != null) return PlantPrompt(PlantTarget);
            if (NearBarn) return "G: granero (vender la cosecha y comprar)" + (Jornada ? "  ·  Z: dormir" : "");
            if (ShowFenceTarget)
            {
                var edge = FenceTarget;
                return Sim.HasFence(edge) ? "C: sacar la cerca" : Sim.FenceProblem(edge) ?? $"C: poner cerca (llevas {fences}; mantén C y camina)";
            }
            if (feederItems > 0 && Sim.InPen(X, Y)) return "F: poner el comedero aquí";
            if (troughItems > 0 && Sim.InPen(X, Y)) return "B: poner el bebedero aquí";
            return plantBag.Count > 0 ? "V: plantar" : "";
        }
    }

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>Para las capturas: cuántos conejos ven al jugador, cuántos están metidos en un arbusto y cómo está el corral.</summary>
    public void PrintStats()
    {
        int scared = Sim.Creatures.Count(c => c.ThreatIsPlayer), hidden = Sim.Creatures.Count(c => c.ThreatIsPlayer && Sim.InBurrow(c));
        GD.Print($"Reloj: tick {Sim.Tick}, paso {Sim.Steps}, día dilatado ×{Sim.TimeDilation:0.##} (crías {Sim.DilatedBreedChance:0.##}, cazas {Sim.DilatedHuntChance:0.##})");
        GD.Print($"Conejos que ven al jugador: {scared} (en su madriguera: {hidden})");
        var fading = Sim.Creatures.Where(c => !c.Dead && Sim.BushClocksRun(c)).ToList();
        GD.Print($"Durmiendo en un arbusto (no se dibujan): {Sim.Creatures.Count(c => c.Bush != null && Sim.InBush(c) && !Sim.BushClocksRun(c))} · " +
                 $"escondidos en uno en el día dilatado: {fading.Count} (ya no se ven: {fading.Count(c => Sim.BushVisibility(c) <= 0)})");
        var plants = Sim.Creatures.Where(c => c.IsPlant && c.Landed).ToList();
        GD.Print($"Plantas: {plants.Count}, cosechables {plants.Count(Sim.IsHarvestable)}, maduras {plants.Count(Sim.IsRipe)} · " +
                 $"llevas {plantBag.Count} · cosechaste {Harvested(HarvestKind.Strawberries)} frutillas, " +
                 $"{Harvested(HarvestKind.Wheat)} trigo, {Harvested(HarvestKind.Vegetable)} hortalizas");
        GD.Print(Items.Summary.Length > 0 ? $"{Items.Summary} (valen {Items.CropValue:0.#})" : "Sacos vacíos");
        GD.Print($"Surcos: {Sim.FurrowCount} ({furrowsMade} hechos por el jugador) · cruzas {Sim.Stats.Crossed.Sum()} · " +
                 $"híbridas vivas {Sim.Creatures.Count(c => c.IsPlant && Sim.IsHybrid(c))} · azada: {(Items.Has(Tool.Hoe) ? "sí" : "no")}");
        GD.Print($"Granero en ({Barn.X}, {Barn.Y}) · {MoneyText} · cercas: {Sim.FenceCount} puestas, {fences} en la mano · " +
                 $"comederos {Sim.Feeders.Count} (+{feederItems}), bebederos {Sim.Troughs.Count} (+{troughItems}), alimento {feedPortions}");
        if (Sim.Enclosures.Count > 0)
            GD.Print($"Corrales: {string.Join(", ", Sim.Enclosures.Select(e => $"{e.Tiles} casillas"))} · {Sim.PenPopulation()} animales, " +
                     $"{Sim.Creatures.Count(c => c.Domesticated)} domesticados, {PairCount()} parejas, " +
                     $"comida {Sim.Feeders.Sum(f => f.Feed)}");
    }

    // ------------------------------------------------------------------ para pruebas (línea de comandos)

    /// <summary>
    /// Construye un corral cuadrado (gratis, con comedero y bebedero) donde parte el jugador o, si ahí no se puede, en el
    /// lugar más cercano (sin tocar el granero ni sus cercas); devuelve su centro (px).
    /// </summary>
    (double X, double Y)? AutoBuildPen()
    {
        var (tx, ty) = Sim.Map.TileOf(X, Y);
        int n = Sim.Map.Size, side = (Sim.Config.Pen ?? new PenConfig()).SizeTiles;
        double t = Sim.Map.TileSize;
        for (int r = 2; r < n; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    int x = tx + dx, y = ty + dy;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || Sim.PenProblem(x, y) != null) continue;
                    if (Sim.BuildProblem(x - side / 2 - 1, y - side / 2 - 1, side + 2, side + 2) != null) continue; // lejos del granero
                    Sim.BuildPen(x, y);
                    (X, Y) = ((x + 0.5) * t, (y + 0.5) * t);
                    return (X, Y);
                }
        return null;
    }

    /// <summary>Lleva al jugador junto al conejo más cercano que se pueda atrapar y lo atrapa.</summary>
    void AutoCatch()
    {
        var rabbit = Sim.Creatures.Where(c => c.Species == RabbitSpecies && Sim.CanCapture(c))
            .MinBy(c => Sim.Map.LoopDistance(X, Y, c.X, c.Y));
        if (rabbit == null || bag.Count >= BagSize) return;
        (X, Y) = (rabbit.X, rabbit.Y);
        Sim.Capture(rabbit);
        bag.Add(rabbit);
    }

    /// <summary>
    /// Lleva al jugador junto a las <paramref name="n"/> plantas maduras más cercanas y las cosecha; después saca la planta más
    /// cercana y la planta adelante (o donde quepa).
    /// </summary>
    void AutoFarm(int n)
    {
        for (int i = 0; i < n; i++)
        {
            var ripe = Sim.Creatures.Where(c => c.IsPlant && Sim.IsRipe(c)).MinBy(c => Sim.Map.LoopDistance(X, Y, c.X, c.Y));
            if (ripe == null) break;
            (X, Y) = (ripe.X, ripe.Y - 0.3 * Sim.Map.TileSize);
            if (Items.SlotFor(ItemOf(Sim.HarvestKindOf(ripe)), Genome.Of(ripe)) < 0) break; // sacos llenos
            HarvestInto(ripe);
        }
        var plant = Sim.Creatures.Where(c => Sim.CanUproot(c)).MinBy(c => Sim.Map.LoopDistance(X, Y, c.X, c.Y));
        if (plant == null) return;
        Sim.Uproot(plant);
        plantBag.Add(plant);
        for (int k = 0; k < 16 && plantBag.Count > 0; k++)
        {
            double a = k * Math.PI / 8, px = X + Math.Cos(a) * ReleaseAheadPx, py = Y + Math.Sin(a) * ReleaseAheadPx;
            if (Sim.PlantProblem(px, py) != null) continue;
            Sim.Replant(plant, px, py);
            plantBag.Clear();
        }
    }

    /// <summary>Vuelve al corral con centro en (cx, cy) y suelta ahí todos los que lleva.</summary>
    void AutoReleaseInPen(double cx, double cy)
    {
        double t = Sim.Map.TileSize;
        (X, Y) = (cx, cy + 0.5 * t);
        for (int i = 0; bag.Count > 0; i++)
        {
            var rabbit = bag[^1];
            bag.RemoveAt(bag.Count - 1);
            double a = i * 1.3;
            Sim.Release(rabbit, cx + 0.9 * t * Math.Cos(a), cy + 0.9 * t * Math.Sin(a));
        }
    }

    /// <summary>
    /// --script: pasos separados por ";", al empezar (después de lo demás), escribiendo los avisos en la consola. Cada paso es
    /// una tecla de acción (E, Q, X, T, V, G, C, F, B, R, P o 1-9), "at dx,dy" (el jugador al centro de la casilla dx, dy
    /// desde la que está frente a la puerta del granero, a su izquierda), "face grados" (hacia dónde mira: 0 = este,
    /// 90 = sur), "walk casillas" (camina hacia adelante), "days d" (la simulación corre d días), "steps n" (corre n pasos
    /// como en el juego: en el día vivido de la jornada, dilatado), "cruza" (el jugador va junto a la hija de cruza más
    /// cercana, mirándola) o "escondido [casillas]" (el jugador va a esas casillas, 1,5 si no se dice, al este del conejo
    /// escondido en un arbusto que más se ve de los que no lo verían ahí, o si no del más cercano, mirándolo).
    /// </summary>
    void RunScript(string script)
    {
        echo = true;
        double t = Sim.Map.TileSize;
        foreach (var raw in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(' ', 2, StringSplitOptions.TrimEntries);
            GD.Print($"paso: {raw}");
            switch (parts[0].ToLowerInvariant())
            {
                case "at":
                    var xy = parts[1].Split(',');
                    int dx = int.Parse(xy[0], CultureInfo.InvariantCulture), dy = int.Parse(xy[1], CultureInfo.InvariantCulture);
                    (X, Y) = (Sim.Map.Wrap((Barn.X + dx + 0.5) * t), Sim.Map.Wrap((Barn.Y + BarnTiles + dy + 0.5) * t));
                    break;
                case "face":
                    Facing = (float)(double.Parse(parts[1], CultureInfo.InvariantCulture) * Math.PI / 180);
                    break;
                case "cruza":
                    var cross = Sim.Creatures.Where(c => c.InCrossSlot).MinBy(c => Sim.Map.LoopDistance(X, Y, c.X, c.Y));
                    if (cross == null)
                    {
                        GD.Print("  (no hay ninguna hija de cruza)");
                        break;
                    }
                    (X, Y) = (Sim.Map.Wrap(cross.X), Sim.Map.Wrap(cross.Y + 0.4 * t));
                    Facing = (float)(-Math.PI / 2);
                    GD.Print($"  (junto a una hija de cruza en la casilla {Sim.Map.TileOf(cross.X, cross.Y)}; tamaño {cross.PlantSize:0.00})");
                    break;
                case "walk":
                    Walk(Math.Cos(Facing), Math.Sin(Facing), double.Parse(parts[1], CultureInfo.InvariantCulture) * t);
                    break;
                case "steps":
                    Sim.TimeDilation = JornadaDilation; // como en RunSteps
                    for (int n = int.Parse(parts[1], CultureInfo.InvariantCulture); n > 0; n--) Step();
                    break;
                case "escondido":
                    double away = parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 1.5;
                    var hiding = Sim.Creatures.Where(c => !c.Dead && c.Species == RabbitSpecies && Sim.BushClocksRun(c)).ToList();
                    var hidden = hiding.Where(c => Sim.VisionOf(c) * Sim.BushAlertness(c) < away * t).MaxBy(c => Sim.BushVisibility(c)) ??
                                 hiding.MinBy(c => Sim.Map.LoopDistance(X, Y, c.X, c.Y));
                    if (hidden == null)
                    {
                        GD.Print("  (no hay ningún conejo escondido en un arbusto)");
                        break;
                    }
                    (X, Y) = (Sim.Map.Wrap(hidden.X + away * t), Sim.Map.Wrap(hidden.Y));
                    Facing = (float)Math.PI;
                    GD.Print($"  (junto a un conejo escondido en la casilla {Sim.Map.TileOf(hidden.X, hidden.Y)}: se lo ve a " +
                             $"{Sim.BushVisibility(hidden):P0} y vigila a {Sim.BushAlertness(hidden):P0}; escondidos: {hiding.Count})");
                    break;
                case "days":
                    long until = Sim.Tick + (long)(double.Parse(parts[1], CultureInfo.InvariantCulture) * Sim.Config.World.TicksPerDay);
                    while (Sim.Tick < until) Step();
                    if (lastSown is { } sown)
                        GD.Print(sown.Dead || !Sim.Creatures.Contains(sown)
                            ? "  (la sembrada ya no está)"
                            : $"  (la sembrada: tamaño {sown.PlantSize:0.00}, " +
                              (Sim.IsHarvestable(sown) ? $"cosechable al {Sim.Ripeness(sown):P0}" : "aún no cosechable") +
                              $", a {Sim.Map.LoopDistance(X, Y, sown.X, sown.Y):0} px)");
                    break;
                default:
                    var key = parts[0].Length == 1 && char.IsDigit(parts[0][0]) ? Key.Key0 + (parts[0][0] - '0') : Enum.Parse<Key>(parts[0], true);
                    FindTarget();
                    if (!HandleKey(key)) GD.Print($"  (no es una tecla de acción: {raw})");
                    fenceMode = furrowMode = null; // como soltar la tecla
                    break;
            }
        }
        echo = false;
        GD.Print($"  {MoneyText} · {PenText.Replace("\n", " · ")} · {FarmText.Replace("\n", " · ")}");
    }

    /// <summary>Empareja a los dos primeros del corral y elige a un tercero.</summary>
    void AutoPair()
    {
        var penned = Sim.Creatures.Where(c => !c.IsPlant && Sim.InPen(c.X, c.Y)).ToList();
        if (penned.Count >= 2) Sim.Pair(penned[0], penned[1]);
        if (penned.Count >= 3) Chosen = penned[2];
    }
}

/// <summary>
/// Opciones de línea de comandos del juego (después de "--"), para pruebas y capturas; las mismas en 2D y en 3D:
///   --config &lt;archivo.json&gt; (por defecto juego.json)   --seed &lt;n&gt; (1)   --advance-days &lt;d&gt; (2,708: el día 3 a las 17,
///   al atardecer)   --at &lt;x&gt;,&lt;y&gt; (casilla donde parte; si no, en tierra cerca del centro; el granero va en la tierra más pobre a 20 casillas)   --auto-catch &lt;n&gt; (lleva al jugador
///   junto a los n conejos más cercanos y los atrapa)   --auto-farm &lt;n&gt; (cosecha las n plantas maduras más cercanas y
///   trasplanta una)   --auto-pen (construye un corral cuadrado con comedero y bebedero, gratis, cerca de donde parte, y
///   suelta ahí los que atrapó)   --money &lt;n&gt; (monedas al empezar)   --fences &lt;n&gt; (tramos de cerca al empezar)
///   --shop (abre la tienda del granero)   --inventory (abre el inventario)   --controls (abre los controles)   --script "&lt;pasos&gt;" (teclas y movimientos al empezar; ver RunScript)   --auto-pair (con --auto-pen: empareja a dos y elige a un tercero)   --screenshot &lt;ruta.png&gt; (guarda una
///   captura a los ~2,5 s, escribe cómo está el juego y cierra)   --map (abre el mapa grande)   --menu (abre el menú)
///   --dev-map (opción de desarrollador: ver todo el mapa)   --dev-charts (opción de desarrollador: gráficos)
///   --jornada (prende la jornada: vivir un día y dormir tres; sin --advance-days, parte el día 3 a las 5:30)
///   --minutes-per-hour &lt;m&gt; (jornada: minutos reales por hora del día, 1)   --sleep-days &lt;n&gt; (jornada: días que pasan
///   durmiendo, además de la noche, 3)
///   --chart &lt;n&gt; (con --dev-charts: el gráfico número n, desde 0)   --gene &lt;nombre&gt; (con --dev-charts: el gen que se
///   muestra, o "madrigueras")   --move &lt;dx&gt;,&lt;dy&gt; (después de lo demás, mueve al
///   jugador dx, dy casillas: para probar el mapa lejos del corral)
/// </summary>
public sealed class GameOptions
{
    public string ConfigName { get; private set; } = "juego.json";
    public ulong Seed { get; private set; } = 1;
    /// <summary>El día 3 a las 17, al atardecer: los conejos ya salieron de su descanso (en juego.json, de 10 a 16).</summary>
    public double AdvanceDays { get; private set; } = 2 + 17.0 / 24;
    public (int X, int Y)? StartTile { get; private set; }
    public int AutoCatch { get; private set; }
    public int AutoFarm { get; private set; }
    public bool AutoPen { get; private set; }
    public int? Money { get; private set; }
    public int Fences { get; private set; }
    public string? Script { get; private set; }
    public bool OpenShop { get; private set; }
    public bool OpenInventory { get; private set; }
    public bool OpenControls { get; private set; }
    public bool AutoPair { get; private set; }
    public string? ScreenshotPath { get; private set; }
    public bool OpenMap { get; private set; }
    public bool OpenMenu { get; private set; }
    public bool DevMap { get; private set; }
    public bool DevCharts { get; private set; }
    public int Chart { get; private set; } = -1;
    public string? Gene { get; private set; }
    public (int X, int Y)? Move { get; private set; }
    /// <summary>Partir con la jornada prendida (vivir un día y dormir tres).</summary>
    public bool Jornada { get; private set; }
    /// <summary>Jornada: minutos reales por hora del día (de 0,25 a 10).</summary>
    public double MinutesPerHour { get; private set; } = GameSession.DefaultMinutesPerHour;
    /// <summary>Jornada: días enteros que pasan durmiendo, además de la noche (de 0 a 30).</summary>
    public int SleepDays { get; private set; } = GameSession.DefaultSleepDays;
    /// <summary>La configuración cambiada en los ajustes del menú de inicio, sin guardar (si no, null: la de <see cref="ConfigName"/>).</summary>
    public SimConfig? EditedConfig { get; set; }

    /// <summary>
    /// Lee las opciones comunes de <paramref name="args"/>. Las demás (las de cada vista) se las pasa a
    /// <paramref name="other"/> junto con el argumento siguiente, y esta devuelve true si lo usó como su valor.
    /// </summary>
    public static GameOptions Parse(string[] args, Func<string, string, bool>? other = null)
    {
        var o = new GameOptions();
        bool advanced = false;
        for (int i = 0; i < args.Length; i++)
        {
            string value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--config": o.ConfigName = value; i++; break;
                case "--seed": o.Seed = ulong.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--advance-days": o.AdvanceDays = double.Parse(value, CultureInfo.InvariantCulture); advanced = true; i++; break;
                case "--at": o.StartTile = Pair(value); i++; break;
                case "--auto-catch": o.AutoCatch = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--auto-farm": o.AutoFarm = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--auto-pen": o.AutoPen = true; break;
                case "--money": o.Money = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--shop": o.OpenShop = true; break;
                case "--inventory": o.OpenInventory = true; break;
                case "--controls": o.OpenControls = true; break;
                case "--fences": o.Fences = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--script": o.Script = value; i++; break;
                case "--auto-pair": o.AutoPair = true; break;
                case "--screenshot": o.ScreenshotPath = value; i++; break;
                case "--map": o.OpenMap = true; break;
                case "--menu": o.OpenMenu = true; break;
                case "--dev-map": o.DevMap = true; break;
                case "--jornada": o.Jornada = true; break;
                case "--minutes-per-hour": o.MinutesPerHour = Math.Clamp(double.Parse(value, CultureInfo.InvariantCulture), 0.25, 10); i++; break;
                case "--sleep-days": o.SleepDays = Math.Clamp(int.Parse(value, CultureInfo.InvariantCulture), 0, 30); i++; break;
                case "--dev-charts": o.DevCharts = true; break;
                case "--chart": o.Chart = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--gene": o.Gene = value; i++; break;
                case "--move": o.Move = Pair(value); i++; break;
                default:
                    if (other?.Invoke(args[i], value) == true) i++;
                    break;
            }
        }
        if (o.Jornada && !advanced) o.AdvanceDays = 2 + (GameSession.WakeHour + 0.01) / 24; // la jornada parte al amanecer (5:30 y algo)
        return o;
    }

    static (int X, int Y) Pair(string value)
    {
        var xy = value.Split(',');
        return (int.Parse(xy[0], CultureInfo.InvariantCulture), int.Parse(xy[1], CultureInfo.InvariantCulture));
    }
}
