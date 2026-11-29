using System.Diagnostics;
using System.Globalization;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Prototipo del juego (escena Juego.tscn): un personaje recorre el mundo visto desde arriba, con la cámara siguiéndolo, y
/// atrapa conejos para llevarlos consigo. Los conejos le temen (fearsPlayer, en juego.json): al verlo cerca se meten en su
/// madriguera, donde no se los puede atrapar, o huyen. La simulación es la misma del visor (UtopiaSim.Core), a 1×: 30 ticks
/// por segundo, así que un día dura 2,5 minutos. Solo se dibuja lo que se ve.
///
/// El corral (C) es un cuadrado cercado con comedero y bebedero: los conejos que se sueltan adentro quedan domesticados (ya
/// no le temen) y comen del comedero (F lo llena hasta arriba). Adentro solo crían las parejas que elige el jugador (R junto a
/// uno y R junto al otro); las crías que nacen ahí también son del jugador, y nacen sin pareja.
///
/// Controles: WASD o flechas: caminar · E: atrapar el conejo más cercano · Q: soltar el último · C: construir el corral ·
/// F: llenar el comedero · R: elegir una pareja en el corral · P: pausa (se puede caminar y elegir) · rueda: zoom.
///
/// Opciones de línea de comandos (después de "--"), para pruebas y capturas:
///   --config &lt;archivo.json&gt; (por defecto juego.json)   --seed &lt;n&gt; (1)   --advance-days &lt;d&gt; (2,3: el día 3 a las 7 de
///   la mañana)   --at &lt;x&gt;,&lt;y&gt; (casilla donde parte; si no, en tierra cerca del centro)   --auto-catch &lt;n&gt; (lleva al jugador
///   junto a los n conejos más cercanos y los atrapa)   --auto-pen (construye el corral donde parte y suelta ahí los que
///   atrapó)   --auto-pair (con --auto-pen: empareja a dos y elige a un tercero)   --screenshot &lt;ruta.png&gt;
/// </summary>
public partial class Game : Node
{
    const double TicksPerSecond = 30;        // 1× del visor
    const double FrameBudgetSeconds = 0.010; // tiempo máximo por cuadro para simular (si no alcanza, el tiempo va más lento)
    const float PlayerSpeedPx = 260;         // px del mundo por segundo (un conejo camina ~90)
    const float CatchReachPx = 80;
    const int BagSize = 5;
    const string RabbitSpecies = "herbivoro";
    const float StartZoom = 0.9f;
    const double MessageSeconds = 2.5;

    Simulation sim = null!;
    WorldView world = null!;
    PlayerView player = null!;
    PenView penView = null!;
    GeneDef? colorGene;
    int rabbitSpecies;
    double px, py;   // dónde está el jugador (px del mundo, en [0, ancho))
    float facing;    // hacia dónde mira (radianes)
    readonly List<Creature> bag = [];
    Creature? target; // el conejo más cercano a su alcance
    Creature? chosen; // el primero de la pareja que está eligiendo (R)
    bool paused;
    double pendingTicks;
    string message = "";
    double messageLeft;

    Label clockLabel = null!;
    Label helpLabel = null!;
    Label promptLabel = null!;
    Label bagLabel = null!;
    Label penLabel = null!;
    HBoxContainer bagRow = null!;

    string configName = "juego.json";
    ulong seed = 1;
    double advanceDays = 2.3;
    (int X, int Y)? startTile;
    int autoCatch;
    bool autoPen;
    bool autoPair;
    string? screenshotPath;
    int screenshotCountdown = -1;

    public override void _Ready()
    {
        ParseArgs();
        string configDir = Main.FindConfigDir();
        string path = File.Exists(configName) ? configName : Path.Combine(configDir, configName);
        sim = new Simulation(SimConfig.Load(path), seed);
        colorGene = Palette.ColorGene(sim);
        rabbitSpecies = (sim.FindSpecies(RabbitSpecies) ?? sim.Species.First(sp => !sp.IsPlant)).Index;
        long start = (long)(advanceDays * sim.Config.World.TicksPerDay);
        while (sim.Tick < start) sim.Step(); // que el mundo ya tenga vida al empezar

        world = new WorldView { GameMode = true };
        AddChild(world);
        world.SetSimulation(sim);
        world.Camera.Zoom = new Vector2(StartZoom, StartZoom);
        penView = new PenView { Sim = sim, View = world };
        world.AddChild(penView); // el corral, encima de los seres
        player = new PlayerView();
        world.AddChild(player); // y encima de todo, el jugador

        (px, py) = startTile is { } t ? ((t.X + 0.5) * sim.Map.TileSize, (t.Y + 0.5) * sim.Map.TileSize) : StartPosition();
        if (autoPen) AutoBuildPen();
        for (int i = 0; i < autoCatch; i++) AutoCatch();
        if (autoPen && sim.Pen is { } pen) AutoReleaseInPen(pen);
        if (autoPair) AutoPair();
        sim.SetPlayer(px, py);
        BuildHud();
        RefreshBag();
        if (screenshotPath != null) screenshotCountdown = 150; // ~2,5 s: alcanza a medir los cuadros por segundo
    }

    public override void _Process(double delta)
    {
        Walk(delta);
        sim.SetPlayer(px, py); // los que le temen lo ven donde está
        if (!paused) RunTicks(delta);

        world.Camera.Position = new Vector2((float)px, (float)py);
        world.Sync();
        FindTarget();
        if (chosen != null && (chosen.Dead || chosen.Captured || !sim.InPen(chosen.X, chosen.Y))) chosen = null;
        penView.Chosen = chosen;

        player.Position = world.Camera.Position;
        player.Facing = facing;
        player.PixelSize = 1 / world.Camera.Zoom.X;
        player.Target = target != null ? world.NearCamera(target.X, target.Y) - player.Position : null;
        player.TargetCatchable = target != null && sim.CanCapture(target);
        player.QueueRedraw();

        UpdateHud(delta);
        if (screenshotCountdown > 0 && --screenshotCountdown == 0) SaveScreenshotAndQuit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.PhysicalKeycode)
        {
            case Key.E: TryCatch(); break;
            case Key.Q: ReleaseLast(); break;
            case Key.C: BuildPenHere(); break;
            case Key.F: Refill(); break;
            case Key.R: PairUp(); break;
            case Key.P: paused = !paused; break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    // ------------------------------------------------------------------ jugador

    /// <summary>Camina con WASD o las flechas. No entra al agua: si un paso cae en el agua, se desliza por la orilla.</summary>
    void Walk(double delta)
    {
        var dir = Vector2.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) dir.Y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) dir.Y += 1;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) dir.X -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) dir.X += 1;
        if (dir == Vector2.Zero) return;
        dir = dir.Normalized();
        facing = dir.Angle();
        double step = PlayerSpeedPx * delta;
        double nx = sim.Map.Wrap(px + dir.X * step);
        if (!Underwater(nx, py)) px = nx;
        double ny = sim.Map.Wrap(py + dir.Y * step);
        if (!Underwater(px, ny)) py = ny;
    }

    bool Underwater(double x, double y) => sim.Map.GroundLevel(x, y) < sim.Map.WaterLevelPx;

    /// <summary>En tierra, lo más cerca posible del centro del mapa.</summary>
    (double X, double Y) StartPosition()
    {
        var map = sim.Map;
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

    /// <summary>El conejo más cercano a menos de CatchReachPx (aunque esté en su madriguera: el anillo dice si se puede).</summary>
    void FindTarget()
    {
        target = null;
        double best = CatchReachPx;
        foreach (var c in sim.Creatures)
        {
            if (c.Species != rabbitSpecies || c.Dead) continue;
            double d = sim.Map.LoopDistance(px, py, c.X, c.Y);
            if (d < best)
            {
                best = d;
                target = c;
            }
        }
    }

    void TryCatch()
    {
        FindTarget();
        if (target == null) Say("No hay ningún conejo al alcance.");
        else if (bag.Count >= BagSize) Say($"Ya llevas {BagSize}: suelta uno (Q).");
        else if (!sim.CanCapture(target)) Say("Está dentro de su madriguera.");
        else
        {
            sim.Capture(target);
            bag.Add(target);
            target = null;
            RefreshBag();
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
        double rx = px + Math.Cos(facing) * 45, ry = py + Math.Sin(facing) * 45;
        if (Underwater(rx, ry) || (sim.InPen(px, py) && !sim.InPen(rx, ry))) (rx, ry) = (px, py); // dentro del corral, adentro
        sim.Release(rabbit, rx, ry);
        RefreshBag();
        Say(rabbit.Domesticated && sim.InPen(rabbit.X, rabbit.Y) ? "Lo dejaste en el corral: ahora es tuyo." : "Lo soltaste.");
    }

    /// <summary>Construye el corral alrededor del jugador (centrado en su casilla).</summary>
    void BuildPenHere()
    {
        var (tx, ty) = sim.Map.TileOf(px, py);
        if (sim.PenProblem(tx, ty) is { } problem)
        {
            Say(problem);
            return;
        }
        sim.BuildPen(tx, ty);
        Say("Construiste un corral: suelta conejos adentro (Q) y llena el comedero (F).");
    }

    /// <summary>Llena el comedero hasta arriba, si está en el corral o junto a él.</summary>
    void Refill()
    {
        if (sim.Pen is not { } pen)
        {
            Say("Primero construye un corral (C).");
            return;
        }
        double reach = pen.HalfSide + sim.Map.TileSize;
        if (Math.Abs(sim.Map.Delta(px - pen.CenterX)) > reach || Math.Abs(sim.Map.Delta(py - pen.CenterY)) > reach)
            Say("Acércate al corral para llenar el comedero.");
        else if (pen.Feed >= pen.Config.MaxFeed) Say("El comedero está lleno.");
        else
        {
            sim.AddFeed(pen.Config.MaxFeed);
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
        if (sim.Pen == null) Say("Primero construye un corral (C).");
        else if (target == null || !sim.InPen(target.X, target.Y)) Say("Acércate a un conejo del corral.");
        else if (chosen == null)
        {
            chosen = target;
            Say(target.Partner != null
                ? "Ya tiene pareja: R junto a otro para cambiarla, o R junto a él para separarlos."
                : "Elegiste uno: ahora R junto a su pareja.");
        }
        else if (target == chosen)
        {
            if (chosen.Partner != null)
            {
                sim.Unpair(chosen);
                Say("Separaste la pareja: ya no crían.");
            }
            else Say("Ya no está elegido.");
            chosen = null;
        }
        else if (target.Partner == chosen)
        {
            Say("Ya son pareja.");
            chosen = null;
        }
        else
        {
            bool broke = chosen.Partner != null || target.Partner != null;
            sim.Pair(chosen, target);
            Say(broke ? "Formaste una pareja nueva (las que tenían se separaron)." : "Formaste una pareja: criarán cuando estén bien comidos.");
            chosen = null;
        }
    }

    /// <summary>Parejas que formó (contando las que tienen a uno en la bolsa).</summary>
    int PairCount() => (sim.Creatures.Count(c => c.Partner != null) + bag.Count(c => c.Partner != null)) / 2;

    /// <summary>Para pruebas: empareja a los dos primeros del corral y elige a un tercero.</summary>
    void AutoPair()
    {
        var penned = sim.Creatures.Where(c => !c.IsPlant && sim.InPen(c.X, c.Y)).ToList();
        if (penned.Count >= 2) sim.Pair(penned[0], penned[1]);
        if (penned.Count >= 3) chosen = penned[2];
    }

    /// <summary>Para pruebas: construye el corral donde parte el jugador o, si ahí no se puede, en el lugar más cercano.</summary>
    void AutoBuildPen()
    {
        var (tx, ty) = sim.Map.TileOf(px, py);
        int n = sim.Map.Size;
        for (int r = 0; r < n; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && sim.PenProblem(tx + dx, ty + dy) == null)
                    {
                        var pen = sim.BuildPen(tx + dx, ty + dy);
                        (px, py) = (pen.CenterX, pen.CenterY);
                        return;
                    }
    }

    /// <summary>Para pruebas: vuelve al corral y suelta ahí todos los que lleva.</summary>
    void AutoReleaseInPen(Pen pen)
    {
        (px, py) = (pen.CenterX, pen.CenterY + 0.5 * sim.Map.TileSize);
        for (int i = 0; bag.Count > 0; i++)
        {
            var rabbit = bag[^1];
            bag.RemoveAt(bag.Count - 1);
            double a = i * 1.3;
            sim.Release(rabbit, pen.CenterX + 0.6 * pen.HalfSide * Math.Cos(a), pen.CenterY + 0.6 * pen.HalfSide * Math.Sin(a));
        }
    }

    /// <summary>Para pruebas: lleva al jugador junto al conejo más cercano que se pueda atrapar y lo atrapa.</summary>
    void AutoCatch()
    {
        var rabbit = sim.Creatures.Where(c => c.Species == rabbitSpecies && sim.CanCapture(c))
            .MinBy(c => sim.Map.LoopDistance(px, py, c.X, c.Y));
        if (rabbit == null || bag.Count >= BagSize) return;
        (px, py) = (rabbit.X, rabbit.Y);
        sim.Capture(rabbit);
        bag.Add(rabbit);
    }

    void RunTicks(double delta)
    {
        pendingTicks += TicksPerSecond * delta;
        var clock = Stopwatch.StartNew();
        while (pendingTicks >= 1)
        {
            sim.Step();
            pendingTicks -= 1;
            if (clock.Elapsed.TotalSeconds > FrameBudgetSeconds)
            {
                pendingTicks = 0;
                break;
            }
        }
    }

    // ------------------------------------------------------------------ pantalla

    void BuildHud()
    {
        var hud = new CanvasLayer();
        AddChild(hud);

        var top = Panel(hud, new Vector2(16, 16));
        var topColumn = new VBoxContainer();
        top.AddChild(topColumn);
        clockLabel = MakeLabel("", 17, Colors.White);
        topColumn.AddChild(clockLabel);
        helpLabel = MakeLabel("", 13, Palette.TextDim);
        topColumn.AddChild(helpLabel);

        var bottom = Panel(hud, new Vector2(16, 0));
        bottom.AnchorTop = bottom.AnchorBottom = 1;
        bottom.GrowVertical = Control.GrowDirection.Begin;
        bottom.OffsetTop = bottom.OffsetBottom = -16;
        var bagColumn = new VBoxContainer();
        bottom.AddChild(bagColumn);
        penLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(penLabel);
        bagLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(bagLabel);
        bagRow = new HBoxContainer();
        bagRow.AddThemeConstantOverride("separation", 6);
        bagColumn.AddChild(bagRow);

        promptLabel = MakeLabel("", 18, Colors.White);
        promptLabel.AddThemeConstantOverride("outline_size", 6);
        promptLabel.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        promptLabel.HorizontalAlignment = HorizontalAlignment.Center;
        promptLabel.AnchorLeft = 0;
        promptLabel.AnchorRight = 1;
        promptLabel.AnchorTop = promptLabel.AnchorBottom = 1;
        promptLabel.OffsetTop = promptLabel.OffsetBottom = -110;
        hud.AddChild(promptLabel);
    }

    static PanelContainer Panel(Node parent, Vector2 at)
    {
        var panel = new PanelContainer { Position = at };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Palette.PanelBg,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8,
        });
        parent.AddChild(panel);
        return panel;
    }

    static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    /// <summary>La bolsa: cuántos lleva y un cuadrado del color de cada uno.</summary>
    void RefreshBag()
    {
        foreach (var child in bagRow.GetChildren()) child.QueueFree();
        player.Carried.Clear();
        foreach (var rabbit in bag)
        {
            var color = Palette.ForCreature(rabbit, colorGene);
            player.Carried.Add(color);
            var swatch = new Panel { CustomMinimumSize = new Vector2(30, 30) };
            swatch.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = color,
                BorderColor = new Color(0, 0, 0, 0.8f),
                BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
                CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
            });
            bagRow.AddChild(swatch);
        }
        bagLabel.Text = bag.Count == 0 ? "No llevas conejos" : $"Llevas {bag.Count} de {BagSize} conejos";
    }

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    void Say(string text)
    {
        message = text;
        messageLeft = MessageSeconds;
    }

    void UpdateHud(double delta)
    {
        double day = sim.Day, hours = day % 1 * 24;
        string season = sim.Season is { } se ? $"  ·  {se.Name} {(int)sim.SeasonDay + 1}/{Math.Ceiling(sim.Config.Seasons!.LengthDays):0}" : "";
        helpLabel.Text = $"WASD: caminar · E: atrapar · Q: soltar · C: corral · F: comedero · R: pareja · P: pausa · Rueda: zoom  ·  {Engine.GetFramesPerSecond():0} fps";
        penLabel.Text = sim.Pen is { } pen
            ? $"Corral: {sim.PenPopulation()} de {pen.Config.Capacity} conejos  ·  {Plural(PairCount(), "pareja")}  ·  " +
              (pen.Feed > 0 ? $"comedero {pen.Feed} de {pen.Config.MaxFeed}" : "¡comedero vacío! (F)")
            : "Sin corral (C: construir uno aquí)";
        clockLabel.Text = $"Día {(int)day + 1}, {(int)hours:00}:{(int)(hours % 1 * 60):00}{season}{(paused ? "  ·  EN PAUSA" : "")}";

        if (messageLeft > 0) messageLeft -= delta;
        promptLabel.Text = messageLeft > 0 ? message
            : target == null ? (chosen != null ? "Elegiste uno: acércate a su pareja y presiona R" : "")
            : !sim.CanCapture(target) ? "Está dentro de su madriguera"
            : !sim.InPen(target.X, target.Y) ? "E: atrapar"
            : chosen == null ? "E: atrapar  ·  R: elegir para una pareja"
            : target == chosen ? (chosen.Partner != null ? "R: separar la pareja" : "R: dejar de elegirlo")
            : "R: emparejarlo con el elegido";
    }

    // ------------------------------------------------------------------ línea de comandos

    void ParseArgs()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--config": configName = value; i++; break;
                case "--seed": seed = ulong.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--advance-days": advanceDays = double.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--at":
                    var xy = value.Split(',');
                    startTile = (int.Parse(xy[0], CultureInfo.InvariantCulture), int.Parse(xy[1], CultureInfo.InvariantCulture));
                    i++;
                    break;
                case "--auto-catch": autoCatch = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--auto-pen": autoPen = true; break;
                case "--auto-pair": autoPair = true; break;
                case "--screenshot": screenshotPath = value; i++; break;
            }
        }
    }

    void SaveScreenshotAndQuit()
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(screenshotPath!);
        GD.Print(error == Error.Ok ? $"Captura guardada en {screenshotPath}" : $"No pude guardar la captura: {error}");
        int scared = sim.Creatures.Count(c => c.ThreatIsPlayer), hidden = sim.Creatures.Count(c => c.ThreatIsPlayer && sim.InBurrow(c));
        GD.Print($"Conejos que ven al jugador: {scared} (en su madriguera: {hidden})");
        if (sim.Pen is { } pen)
            GD.Print($"Corral: {sim.PenPopulation()} animales, {sim.Creatures.Count(c => c.Domesticated)} domesticados, {PairCount()} parejas, comedero {pen.Feed}/{pen.Config.MaxFeed}");
        GetTree().Quit();
    }
}
