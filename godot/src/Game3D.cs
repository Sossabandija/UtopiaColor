using System.Globalization;
using Godot;

namespace UtopiaViewer;

/// <summary>
/// El juego en 3D (escena Juego3D.tscn): el mismo juego que el 2D (<see cref="Game"/>), con relieve, agua, cielo con día y
/// noche, y la cámara detrás del jugador. La lógica es <see cref="GameSession"/> y la pantalla, <see cref="GameHud"/>, las
/// mismas del 2D; aquí se camina relativo a la cámara y se dibuja: el mundo (<see cref="World3D"/>), la granja
/// (<see cref="Farm3D"/>: granero, cercas, comederos y bebederos), las marcas (<see cref="GameMarks3D"/>) y el jugador.
///
/// Controles: WASD o flechas: caminar (relativo a la cámara) · Shift: correr · Espacio: saltar · E: atrapar el conejo más
/// cercano · Q: soltar el último · X: cosechar la planta más cercana · T: sacar la planta, el comedero o el bebedero más
/// cercano · V: plantar la última que sacaste · G: granero (comprar y vender) · C: poner o sacar la cerca de enfrente
/// (manteniendo C y caminando, sigue) · F: poner el comedero o echarle alimento · B: poner el bebedero · R: elegir una
/// pareja en un corral ·
/// P: pausa · arrastrar con el mouse: girar la cámara · rueda: acercar o alejar · M: mapa · Esc: menú (con las opciones de
/// desarrollador).
///
/// Normalmente se llega desde el menú de inicio (<see cref="StartMenu"/>). Opciones de línea de comandos (abriendo la escena
/// directo): las de <see cref="GameOptions"/>, más --yaw &lt;grados&gt; (hacia dónde mira la cámara:
/// 0 = este, 90 = sur), --pitch &lt;grados&gt; (cuánto mira hacia abajo) y --distance &lt;d&gt; (de la cámara al jugador).
/// </summary>
public partial class Game3D : Node3D
{
    const string Help = "WASD: caminar · Shift: correr · Mouse: girar la cámara · Rueda: zoom · X: usar la herramienta (la hoz cosecha, la azada hace surcos) · 1-3: elegir herramienta";
    static readonly (string, string)[] ViewControls =
    [
        ("WASD o flechas", "Caminar, relativo a hacia dónde mira la cámara (no entra al agua ni al granero)"),
        ("Shift", "Correr"),
        ("Espacio", "Saltar"),
        ("Arrastrar con el mouse", "Girar la cámara alrededor del jugador, y subirla o bajarla"),
        ("Rueda", "Acercar o alejar la cámara"),
    ];
    const float RunFactor = 2.5f;
    const float JumpSpeed = 3.2f;            // unidades por segundo: salta ~0,5 (~0,65 s; en la jornada, ~6 s)
    const float Gravity = 9.8f;
    const float TurnSpeed = 10;              // qué tan rápido gira el jugador hacia donde camina (radianes por segundo)
    const float EyeHeight = 0.8f;            // la cámara mira a esta altura sobre los pies del jugador
    const float MinDistance = 1.5f, MaxDistance = World3D.MaxCameraDistance;
    const float MinPitch = 0.05f, MaxPitch = 1.50f;
    const float MouseTurn = 0.005f;

    GameSession session = null!;
    World3D world = null!;
    Farm3D farm = null!;
    Caves3D caves = null!;
    GameMarks3D marks = null!;
    Camera3D camera = null!;
    MeshInstance3D player = null!;
    float shownFacing;     // hacia dónde se ve mirar al jugador: gira de a poco hacia session.Facing
    float jump, jumpSpeed; // altura del salto (unidades) y su velocidad
    float walkCycle;
    float yaw = -Mathf.Pi / 2, pitch = 0.45f, distance = 5; // la cámara: mira hacia el norte, un poco desde arriba
    bool dragging;

    public override void _Ready()
    {
        var options = GameStart.TakeOptions(CameraOption); // las del menú de inicio o, si se abrió directo, las de la línea de comandos
        session = new GameSession(options);
        session.Face(yaw);
        shownFacing = yaw;

        GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
        world = new World3D();
        AddChild(world);
        world.SetSimulation(session.Sim);
        farm = new Farm3D();
        AddChild(farm);
        caves = new Caves3D();
        AddChild(caves);
        marks = new GameMarks3D();
        AddChild(marks);
        marks.Setup(world);
        farm.Setup(session, world);
        player = new MeshInstance3D { Mesh = Meshes3D.Player(), MaterialOverride = Meshes3D.Material };
        AddChild(player);
        camera = new Camera3D { Fov = 60, Near = 0.05f, Current = true };
        AddChild(camera);
        world.Camera = camera; // no se dibuja lo que la cámara no ve
        AddChild(new GameHud
        {
            Session = session,
            Options = options,
            Help = Help,
            ViewControls = ViewControls,
            ExtraStats = () => $"{Engine.GetFramesPerSecond():0} fps, {world.Drawn} seres dibujados de {session.Sim.Creatures.Count}",
        });
    }

    public override void _Process(double delta)
    {
        if (session.Sleeping)
        {
            // La noche se simula en otro hilo: el mundo 3D no se sincroniza (dibujarlo no lee la simulación) y la pantalla de
            // dormir lo tapa.
            session.Update(delta);
            return;
        }
        Walk((float)delta);
        session.Update(delta);
        world.CameraDistance = distance;
        camera.Far = distance + World3D.ViewUnits + 5;
        // Primero el jugador y la cámara: el mundo dibuja solo lo que ve la cámara de este cuadro.
        PlacePlayer();
        PlaceCamera();
        world.SeeThrough = (camera.GlobalPosition, PlayerPosition); // los árboles no tapan al jugador
        world.Sync(session.X, session.Y, session.TickFraction);
        farm.Sync(session);
        caves.Sync(session.Sim, world);
        marks.Sync(session, world, player.Transform);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                distance = Math.Max(MinDistance, distance * 0.9f);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                distance = Math.Min(MaxDistance, distance / 0.9f);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button:
                dragging = button.Pressed;
                break;
            case InputEventMouseMotion motion when dragging:
                yaw += motion.Relative.X * MouseTurn;
                pitch = Math.Clamp(pitch + motion.Relative.Y * MouseTurn, MinPitch, MaxPitch);
                break;
            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Space }:
                if (jump <= 0) jumpSpeed = JumpSpeed;
                break;
            case InputEventKey { Pressed: true, Echo: false } key when session.HandleKey(key.PhysicalKeycode):
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    // ------------------------------------------------------------------ jugador y cámara

    /// <summary>Camina con WASD o las flechas, relativo a hacia dónde mira la cámara; el salto solo se ve.</summary>
    void Walk(float delta)
    {
        if (jump > 0 || jumpSpeed > 0)
        {
            float t = delta * (float)session.TimeScale; // en la jornada, en cámara lenta (igual de alto, ~10 veces más largo)
            jump += jumpSpeed * t;
            jumpSpeed -= Gravity * t;
            if (jump <= 0) jump = jumpSpeed = 0;
        }

        var input = Vector2.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) input.Y += 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) input.Y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) input.X += 1;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) input.X -= 1;
        if (input != Vector2.Zero)
        {
            input = input.Normalized();
            // Adelante es hacia donde mira la cámara; la derecha, 90° más.
            float cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
            bool run = Input.IsPhysicalKeyPressed(Key.Shift);
            session.Walk(cos * input.Y - sin * input.X, sin * input.Y + cos * input.X,
                session.WalkSpeed * (run ? RunFactor : 1) * delta);
            // El paso, al ritmo de lo que avanza (en la jornada, más lento).
            walkCycle += delta * (run ? 16 : 10) * (float)session.TimeScale;
        }
        else walkCycle = 0;
        shownFacing += Mathf.Wrap(session.Facing - shownFacing, -Mathf.Pi, Mathf.Pi) * Math.Min(1, TurnSpeed * delta);
    }

    Vector3 PlayerPosition => new((float)(session.X * World3D.UnitsPerPx), world.GroundY(session.X, session.Y) + jump,
        (float)(session.Y * World3D.UnitsPerPx));

    void PlacePlayer()
    {
        float bob = walkCycle > 0 && jump == 0 ? 0.04f * Math.Abs(Mathf.Sin(walkCycle)) : 0;
        var basis = new Basis(Vector3.Up, -shownFacing); // +X del modelo hacia (cos, sin) de la simulación
        player.Transform = new Transform3D(basis, PlayerPosition + new Vector3(0, bob, 0));
    }

    /// <summary>Detrás del jugador, a <see cref="distance"/>, mirando su cabeza. No se mete en los cerros ni bajo el agua.</summary>
    void PlaceCamera()
    {
        var target = PlayerPosition + new Vector3(0, EyeHeight, 0);
        var forward = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
        var position = target - forward * (Mathf.Cos(pitch) * distance) + Vector3.Up * (Mathf.Sin(pitch) * distance);
        // Si un cerro queda entre la cámara y el jugador, la cámara sube hasta verlo por encima.
        float lift = 0;
        for (int i = 1; i <= 8; i++)
        {
            float f = i / 8f;
            var p = target.Lerp(position, f);
            float floor = Math.Max(world.GroundY(p.X / World3D.UnitsPerPx, p.Z / World3D.UnitsPerPx), world.WaterY) + 0.3f;
            if (p.Y < floor) lift = Math.Max(lift, (floor - p.Y) / f);
        }
        position.Y += lift;
        camera.LookAtFromPosition(position, target, Vector3.Up);
    }

    /// <summary>Las opciones de la cámara en la línea de comandos (--yaw, --pitch, --distance).</summary>
    bool CameraOption(string flag, string value)
    {
        float Number() => float.Parse(value, CultureInfo.InvariantCulture);
        switch (flag)
        {
            case "--yaw": yaw = Mathf.DegToRad(Number()); return true;
            case "--pitch": pitch = Math.Clamp(Mathf.DegToRad(Number()), MinPitch, MaxPitch); return true;
            case "--distance": distance = Math.Clamp(Number(), MinDistance, MaxDistance); return true;
            default: return false;
        }
    }
}
