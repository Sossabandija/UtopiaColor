using System.Diagnostics;
using System.Globalization;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// La lógica del juego, sin dibujo: la simulación a 1× (30 ticks por segundo: un día dura 2,5 minutos), el jugador (dónde
/// está y hacia dónde mira), los conejos que lleva, el corral, las parejas y los avisos. La usan el juego 2D
/// (<see cref="Game"/>) y el 3D (<see cref="Game3D"/>): cada uno mueve al jugador con sus controles, le pasa las teclas
/// de acción (<see cref="HandleKey"/>) y lo dibuja a su manera; la pantalla es <see cref="GameHud"/>.
///
/// Los conejos le temen al jugador (fearsPlayer, en juego.json): al verlo cerca se meten en su madriguera, donde no se los
/// puede atrapar, o huyen. El corral (C) es un cuadrado cercado con comedero y bebedero: los conejos que se sueltan adentro
/// quedan domesticados (ya no le temen) y comen del comedero (F lo llena hasta arriba). Adentro solo crían las parejas que
/// elige el jugador (R junto a uno y R junto al otro); las crías que nacen ahí también son del jugador, y nacen sin pareja.
///
/// Teclas de acción: E: atrapar el conejo más cercano · Q: soltar el último · C: construir el corral · F: llenar el comedero ·
/// R: elegir una pareja en el corral · P: pausa (se puede caminar y elegir).
///
/// Desde el inicio anota lo que muestran los gráficos del visor (<see cref="History"/> y <see cref="Metrics"/>), para el menú
/// de desarrollador: medir cuesta ~2 ms cada 450 ticks (15 s de juego).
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
    const string RabbitSpeciesName = "herbivoro";
    const double MessageSeconds = 2.5;
    const double ReleaseAheadPx = 45;

    readonly List<Creature> bag = [];
    double pendingTicks;
    string message = "";
    double messageLeft;

    public GameSession(GameOptions options)
    {
        string path = File.Exists(options.ConfigName) ? options.ConfigName : Path.Combine(Main.FindConfigDir(), options.ConfigName);
        Sim = new Simulation(SimConfig.Load(path), options.Seed);
        ColorGene = Palette.ColorGene(Sim);
        RabbitSpecies = (Sim.FindSpecies(RabbitSpeciesName) ?? Sim.Species.First(sp => !sp.IsPlant)).Index;
        History.Reset(Sim);
        Metrics.Reset(Sim);
        long start = (long)(options.AdvanceDays * Sim.Config.World.TicksPerDay);
        while (Sim.Tick < start) Step(); // que el mundo ya tenga vida al empezar

        (X, Y) = options.StartTile is { } t ? ((t.X + 0.5) * Sim.Map.TileSize, (t.Y + 0.5) * Sim.Map.TileSize) : StartPosition();
        if (options.AutoPen) AutoBuildPen();
        for (int i = 0; i < options.AutoCatch; i++) AutoCatch();
        if (options.AutoPen && Sim.Pen is { } pen) AutoReleaseInPen(pen);
        if (options.AutoPair) AutoPair();
        if (options.Move is { } move)
            (X, Y) = (Sim.Map.Wrap(X + move.X * Sim.Map.TileSize), Sim.Map.Wrap(Y + move.Y * Sim.Map.TileSize));
        Sim.SetPlayer(X, Y);
    }

    public Simulation Sim { get; }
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
    /// <summary>El primero de la pareja que está eligiendo (R), o null.</summary>
    public Creature? Chosen { get; private set; }
    public bool Paused { get; private set; }
    /// <summary>Cuánto avanzó el tick siguiente (0-1), para mover a los seres con fluidez entre ticks.</summary>
    public double TickFraction => Math.Clamp(pendingTicks, 0, 1);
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
        Facing = (float)Math.Atan2(dirY, dirX);
        double nx = Sim.Map.Wrap(X + dirX * distancePx);
        if (!Underwater(nx, Y)) X = nx;
        double ny = Sim.Map.Wrap(Y + dirY * distancePx);
        if (!Underwater(X, ny)) Y = ny;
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
        Sim.SetPlayer(X, Y);
        if (!Paused) RunTicks(delta);
        FindTarget();
        if (Chosen != null && (Chosen.Dead || Chosen.Captured || !Sim.InPen(Chosen.X, Chosen.Y))) Chosen = null;
        if (messageLeft > 0) messageLeft -= delta;
    }

    /// <summary>Las teclas de acción (E, Q, C, F, R, P). Devuelve false si la tecla no es de acción.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.E: TryCatch(); break;
            case Key.Q: ReleaseLast(); break;
            case Key.C: BuildPenHere(); break;
            case Key.F: Refill(); break;
            case Key.R: PairUp(); break;
            case Key.P: Paused = !Paused; break;
            default: return false;
        }
        return true;
    }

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

    void RunTicks(double delta)
    {
        pendingTicks += TicksPerSecond * delta;
        var clock = Stopwatch.StartNew();
        while (pendingTicks >= 1)
        {
            Step();
            pendingTicks -= 1;
            if (clock.Elapsed.TotalSeconds > FrameBudgetSeconds)
            {
                pendingTicks = 0;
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

    // ------------------------------------------------------------------ atrapar y soltar

    /// <summary>El conejo más cercano a menos de CatchReachPx (aunque esté en su madriguera: el anillo dice si se puede).</summary>
    void FindTarget()
    {
        Target = null;
        double best = CatchReachPx;
        foreach (var c in Sim.Creatures)
        {
            if (c.Species != RabbitSpecies || c.Dead) continue;
            double d = Sim.Map.LoopDistance(X, Y, c.X, c.Y);
            if (d < best)
            {
                best = d;
                Target = c;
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
        if (Underwater(rx, ry) || (Sim.InPen(X, Y) && !Sim.InPen(rx, ry))) (rx, ry) = (X, Y); // dentro del corral, adentro
        Sim.Release(rabbit, rx, ry);
        BagChanged?.Invoke();
        Say(rabbit.Domesticated && Sim.InPen(rabbit.X, rabbit.Y) ? "Lo dejaste en el corral: ahora es tuyo." : "Lo soltaste.");
    }

    // ------------------------------------------------------------------ corral y parejas

    /// <summary>Construye el corral alrededor del jugador (centrado en su casilla).</summary>
    void BuildPenHere()
    {
        var (tx, ty) = Sim.Map.TileOf(X, Y);
        if (Sim.PenProblem(tx, ty) is { } problem)
        {
            Say(problem);
            return;
        }
        Sim.BuildPen(tx, ty);
        Say("Construiste un corral: suelta conejos adentro (Q) y llena el comedero (F).");
    }

    /// <summary>Llena el comedero hasta arriba, si está en el corral o junto a él.</summary>
    void Refill()
    {
        if (Sim.Pen is not { } pen)
        {
            Say("Primero construye un corral (C).");
            return;
        }
        double reach = pen.HalfSide + Sim.Map.TileSize;
        if (Math.Abs(Sim.Map.Delta(X - pen.CenterX)) > reach || Math.Abs(Sim.Map.Delta(Y - pen.CenterY)) > reach)
            Say("Acércate al corral para llenar el comedero.");
        else if (pen.Feed >= pen.Config.MaxFeed) Say("El comedero está lleno.");
        else
        {
            Sim.AddFeed(pen.Config.MaxFeed);
            Say($"Llenaste el comedero ({pen.Config.MaxFeed} porciones).");
        }
    }

    /// <summary>
    /// Elige la pareja que cría en el corral: R junto a un conejo del corral lo elige y R junto a otro los empareja (las parejas
    /// que tenían se deshacen). R otra vez junto al elegido lo deja de elegir o, si tenía pareja, la deshace.
    /// </summary>
    void PairUp()
    {
        FindTarget();
        if (Sim.Pen == null) Say("Primero construye un corral (C).");
        else if (Target == null || !Sim.InPen(Target.X, Target.Y)) Say("Acércate a un conejo del corral.");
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

    void Say(string text)
    {
        message = text;
        messageLeft = MessageSeconds;
    }

    public string ClockText
    {
        get
        {
            double day = Sim.Day, hours = day % 1 * 24;
            string season = Sim.Season is { } se ? $"  ·  {se.Name} {(int)Sim.SeasonDay + 1}/{Math.Ceiling(Sim.Config.Seasons!.LengthDays):0}" : "";
            return $"Día {(int)day + 1}, {(int)hours:00}:{(int)(hours % 1 * 60):00}{season}{(Paused ? "  ·  EN PAUSA" : "")}";
        }
    }

    public string PenText => Sim.Pen is { } pen
        ? $"Corral: {Sim.PenPopulation()} de {pen.Config.Capacity} conejos  ·  {Plural(PairCount(), "pareja")}  ·  " +
          (pen.Feed > 0 ? $"comedero {pen.Feed} de {pen.Config.MaxFeed}" : "¡comedero vacío! (F)")
        : "Sin corral (C: construir uno aquí)";

    public string BagText => bag.Count == 0 ? "No llevas conejos" : $"Llevas {bag.Count} de {BagSize} conejos";

    /// <summary>El aviso del centro: el último mensaje mientras dura o, si no, qué se puede hacer con el conejo al alcance.</summary>
    public string Prompt =>
        messageLeft > 0 ? message
        : Target == null ? (Chosen != null ? "Elegiste uno: acércate a su pareja y presiona R" : "")
        : !Sim.CanCapture(Target) ? "Está dentro de su madriguera"
        : !Sim.InPen(Target.X, Target.Y) ? "E: atrapar"
        : Chosen == null ? "E: atrapar  ·  R: elegir para una pareja"
        : Target == Chosen ? (Chosen.Partner != null ? "R: separar la pareja" : "R: dejar de elegirlo")
        : "R: emparejarlo con el elegido";

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>Para las capturas: cuántos conejos ven al jugador y cómo está el corral.</summary>
    public void PrintStats()
    {
        int scared = Sim.Creatures.Count(c => c.ThreatIsPlayer), hidden = Sim.Creatures.Count(c => c.ThreatIsPlayer && Sim.InBurrow(c));
        GD.Print($"Conejos que ven al jugador: {scared} (en su madriguera: {hidden})");
        if (Sim.Pen is { } pen)
            GD.Print($"Corral: {Sim.PenPopulation()} animales, {Sim.Creatures.Count(c => c.Domesticated)} domesticados, " +
                     $"{PairCount()} parejas, comedero {pen.Feed}/{pen.Config.MaxFeed}");
    }

    // ------------------------------------------------------------------ para pruebas (línea de comandos)

    /// <summary>Construye el corral donde parte el jugador o, si ahí no se puede, en el lugar más cercano.</summary>
    void AutoBuildPen()
    {
        var (tx, ty) = Sim.Map.TileOf(X, Y);
        int n = Sim.Map.Size;
        for (int r = 0; r < n; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && Sim.PenProblem(tx + dx, ty + dy) == null)
                    {
                        var pen = Sim.BuildPen(tx + dx, ty + dy);
                        (X, Y) = (pen.CenterX, pen.CenterY);
                        return;
                    }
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

    /// <summary>Vuelve al corral y suelta ahí todos los que lleva.</summary>
    void AutoReleaseInPen(Pen pen)
    {
        (X, Y) = (pen.CenterX, pen.CenterY + 0.5 * Sim.Map.TileSize);
        for (int i = 0; bag.Count > 0; i++)
        {
            var rabbit = bag[^1];
            bag.RemoveAt(bag.Count - 1);
            double a = i * 1.3;
            Sim.Release(rabbit, pen.CenterX + 0.6 * pen.HalfSide * Math.Cos(a), pen.CenterY + 0.6 * pen.HalfSide * Math.Sin(a));
        }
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
///   --config &lt;archivo.json&gt; (por defecto juego.json)   --seed &lt;n&gt; (1)   --advance-days &lt;d&gt; (2,3: el día 3 a las 7 de
///   la mañana)   --at &lt;x&gt;,&lt;y&gt; (casilla donde parte; si no, en tierra cerca del centro)   --auto-catch &lt;n&gt; (lleva al jugador
///   junto a los n conejos más cercanos y los atrapa)   --auto-pen (construye el corral donde parte y suelta ahí los que
///   atrapó)   --auto-pair (con --auto-pen: empareja a dos y elige a un tercero)   --screenshot &lt;ruta.png&gt; (guarda una
///   captura a los ~2,5 s, escribe cómo está el juego y cierra)   --map (abre el mapa grande)   --menu (abre el menú)
///   --dev-map (opción de desarrollador: ver todo el mapa)   --dev-charts (opción de desarrollador: gráficos)
///   --chart &lt;n&gt; (con --dev-charts: el gráfico número n, desde 0)   --gene &lt;nombre&gt; (con --dev-charts: el gen que se
///   muestra, o "madrigueras")   --move &lt;dx&gt;,&lt;dy&gt; (después de lo demás, mueve al
///   jugador dx, dy casillas: para probar el mapa lejos del corral)
/// </summary>
public sealed class GameOptions
{
    public string ConfigName { get; private set; } = "juego.json";
    public ulong Seed { get; private set; } = 1;
    public double AdvanceDays { get; private set; } = 2.3;
    public (int X, int Y)? StartTile { get; private set; }
    public int AutoCatch { get; private set; }
    public bool AutoPen { get; private set; }
    public bool AutoPair { get; private set; }
    public string? ScreenshotPath { get; private set; }
    public bool OpenMap { get; private set; }
    public bool OpenMenu { get; private set; }
    public bool DevMap { get; private set; }
    public bool DevCharts { get; private set; }
    public int Chart { get; private set; } = -1;
    public string? Gene { get; private set; }
    public (int X, int Y)? Move { get; private set; }

    /// <summary>
    /// Lee las opciones comunes de <paramref name="args"/>. Las demás (las de cada vista) se las pasa a
    /// <paramref name="other"/> junto con el argumento siguiente, y esta devuelve true si lo usó como su valor.
    /// </summary>
    public static GameOptions Parse(string[] args, Func<string, string, bool>? other = null)
    {
        var o = new GameOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--config": o.ConfigName = value; i++; break;
                case "--seed": o.Seed = ulong.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--advance-days": o.AdvanceDays = double.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--at": o.StartTile = Pair(value); i++; break;
                case "--auto-catch": o.AutoCatch = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--auto-pen": o.AutoPen = true; break;
                case "--auto-pair": o.AutoPair = true; break;
                case "--screenshot": o.ScreenshotPath = value; i++; break;
                case "--map": o.OpenMap = true; break;
                case "--menu": o.OpenMenu = true; break;
                case "--dev-map": o.DevMap = true; break;
                case "--dev-charts": o.DevCharts = true; break;
                case "--chart": o.Chart = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--gene": o.Gene = value; i++; break;
                case "--move": o.Move = Pair(value); i++; break;
                default:
                    if (other?.Invoke(args[i], value) == true) i++;
                    break;
            }
        }
        return o;
    }

    static (int X, int Y) Pair(string value)
    {
        var xy = value.Split(',');
        return (int.Parse(xy[0], CultureInfo.InvariantCulture), int.Parse(xy[1], CultureInfo.InvariantCulture));
    }
}
