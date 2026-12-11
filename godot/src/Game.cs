using Godot;

namespace UtopiaViewer;

/// <summary>
/// El juego visto desde arriba (escena Juego.tscn): un personaje parte frente a su granero, cosecha y vende, recorre el
/// mundo con la cámara siguiéndolo, atrapa conejos, cerca corrales y elige qué parejas crían. La lógica es
/// <see cref="GameSession"/> (la misma del juego en 3D) y la pantalla, <see cref="GameHud"/>; aquí solo se camina con el
/// teclado y se dibuja: el mundo (WorldView en modo juego, que dibuja solo lo que se ve), la granja (PenView: granero,
/// cercas, comederos y bebederos) y el jugador (PlayerView).
///
/// Controles: WASD o flechas: caminar · E: atrapar el conejo más cercano · Q: soltar el último · X: cosechar · T: sacar
/// (planta, comedero o bebedero) · V: plantar · G: granero · C: poner o sacar cerca (mantener y caminar: sigue) ·
/// F: comedero · B: bebedero · R: elegir una pareja en un corral o revisar un arbusto · P: pausa (se puede caminar y elegir) · rueda: zoom ·
/// M: mapa · Esc: menú (con las opciones de desarrollador).
/// Normalmente se llega desde el menú de inicio (<see cref="StartMenu"/>). Opciones de línea de comandos (abriendo la escena
/// directo): ver <see cref="GameOptions"/>.
/// </summary>
public partial class Game : Node
{
    const float StartZoom = 0.9f;
    const string Help = "WASD: caminar · Rueda: zoom · X: usar la herramienta (la hoz cosecha, la azada hace surcos) · 1-3: elegir herramienta";
    static readonly (string, string)[] ViewControls =
    [
        ("WASD o flechas", "Caminar (no entra al agua ni al granero)"),
        ("Rueda", "Zoom"),
    ];

    GameSession session = null!;
    WorldView world = null!;
    PlayerView player = null!;
    PenView penView = null!;

    public override void _Ready()
    {
        var options = GameStart.TakeOptions(); // las del menú de inicio o, si se abrió directo, las de la línea de comandos
        session = new GameSession(options);

        world = new WorldView { GameMode = true };
        AddChild(world);
        world.SetSimulation(session.Sim);
        world.Camera.Zoom = new Vector2(StartZoom, StartZoom);
        world.AddGroundLayer(new FurrowView { Session = session, View = world }); // los surcos, debajo de los seres
        penView = new PenView { Session = session, View = world };
        world.AddChild(penView); // la granja, encima de los seres
        player = new PlayerView();
        world.AddChild(player); // y encima de todo, el jugador
        AddChild(new GameHud { Session = session, Options = options, Help = Help, ViewControls = ViewControls });
    }

    public override void _Process(double delta)
    {
        // Durmiendo, la noche se simula en otro hilo: el mundo, que la lee al dibujarse, se esconde bajo la pantalla de dormir.
        world.Visible = !session.Sleeping;
        if (session.Sleeping)
        {
            session.Update(delta);
            return;
        }
        var dir = Vector2.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) dir.Y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) dir.Y += 1;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) dir.X -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) dir.X += 1;
        if (dir != Vector2.Zero)
        {
            dir = dir.Normalized();
            session.Walk(dir.X, dir.Y, session.WalkSpeed * delta);
        }
        session.Update(delta);

        world.Camera.Position = new Vector2((float)session.X, (float)session.Y);
        world.Sync();
        penView.Chosen = session.Chosen;

        var target = session.Target;
        player.Position = world.Camera.Position;
        player.Facing = session.Facing;
        player.PixelSize = 1 / world.Camera.Zoom.X;
        player.Target = target != null ? world.NearCamera(target.X, target.Y) - player.Position : null;
        player.TargetCatchable = target != null && session.Sim.CanCapture(target);
        var plant = session.PlantTarget;
        player.PlantTarget = plant != null ? world.NearCamera(plant.X, plant.Y) - player.Position : null;
        player.PlantRipe = plant != null && session.Sim.IsRipe(plant);
        player.Carried.Clear();
        foreach (var rabbit in session.Bag) player.Carried.Add(Palette.ForCreature(rabbit, session.ColorGene));
        player.QueueRedraw();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } key && session.HandleKey(key.PhysicalKeycode))
            GetViewport().SetInputAsHandled();
    }
}
