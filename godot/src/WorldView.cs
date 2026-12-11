using System.Numerics;
using Godot;
using UtopiaSim;
using Vector2 = Godot.Vector2;

namespace UtopiaViewer;

/// <summary>
/// El mundo visto desde arriba: terreno, seres y selección.
/// Arrastrar mueve la cámara, la rueda hace zoom y un clic selecciona al ser más cercano.
/// </summary>
public partial class WorldView : Node2D
{
    const float MinZoom = 0.02f;
    const float MaxZoom = 4f;
    const int TerrainSamplesPerTile = 8;
    const float ClickTolerancePx = 6;
    const float MinPlantScreenPx = 2.2f;
    const float MinSeedScreenPx = 1.2f;
    const float MinAnimalScreenPx = 6.5f;
    const float MinBurrowScreenPx = 7f;
    const float TerrainSaturation = 0.6f;
    const float TerrainBrightness = 0.55f;
    const float GameMinZoom = 0.3f;
    const float GameMaxZoom = 2f;
    /// <summary>En modo juego, cuánto más allá del borde de la pantalla se sigue dibujando (px del mundo).</summary>
    const float CullMarginPx = 200;

    static readonly Color WaterColor = Rgb(40, 80, 220);

    /// <summary>
    /// El mundo es un toro: alrededor del mapa se dibujan 8 copias atenuadas, así al mirar cerca
    /// de un borde se ve lo que hay "al otro lado" y se nota que no es el mapa principal.
    /// </summary>
    static readonly Color CopyModulate = new(0.6f, 0.6f, 0.6f);

    Simulation? sim;
    GeneDef? colorGene;
    Sprite2D terrain = null!;
    readonly List<Sprite2D> terrainCopies = [];
    CanvasModulate night = null!;
    Node2D creatureRoot = null!;
    SelectionOverlay overlay = null!;
    SpeciesLayer[] layers = [];
    SpeciesLayer? markers; // frutos y abrojos sobre las plantas
    SpeciesLayer? spots;   // con codominancia, las manchas del otro color, encima de todo
    SpeciesLayer? sleepLayer; // con species.sleep, dos burbujas sobre los animales dormidos
    SpeciesLayer? burrowLayer; // madrigueras: sobre las plantas (si no, el pasto las tapa) y bajo los animales
    SpeciesLayer? ruinLayer;   // ruinas de madrigueras derrumbadas, bajo las madrigueras
    SpeciesLayer? tilledLayer; // tierra revuelta: casillas con lugar extra para plantas, bajo todo
    CaveView? caves;           // las cuevas de hibernación, bajo todos los seres
    SpeciesLayer? treeLayer;   // copas de los árboles del bosque (solo dibujo), bajo las plantas
    SpeciesLayer? bushLayer;   // arbustos, sobre las plantas y bajo los animales
    List<ForestDecor.Tree> trees = [];
    bool dragging;
    float dragDistance;

    /// <summary>Ancho del panel de la derecha, para centrar el mundo en el espacio que queda libre.</summary>
    public float PanelWidth { get; set; }
    public Camera2D Camera { get; private set; } = null!;
    public Simulation? Sim => sim;
    public Creature? Selected { get; private set; }
    public bool Follow { get; set; }
    public bool NightTint { get; set; } = true;
    /// <summary>Con world.fertility: teñir el terreno según el suelo de cada casilla (cambiarlo requiere RebuildTerrain).</summary>
    public bool ShowSoil { get; set; } = true;
    /// <summary>
    /// Modo juego (fijarlo antes de SetSimulation): la cámara la mueve el juego, solo se dibuja lo que se ve y cada ser se
    /// dibuja en la copia del toro más cercana a la cámara, así que cruzar el borde del mapa no se nota. El mouse solo hace
    /// zoom (no arrastra ni selecciona).
    /// </summary>
    public bool GameMode { get; set; }

    public event Action<Creature?>? SelectionChanged;

    public override void _Ready()
    {
        Camera = new Camera2D();
        AddChild(Camera);
        Camera.MakeCurrent();

        night = new CanvasModulate();
        AddChild(night);

        foreach (var _ in CopyOffsets(1))
        {
            var copy = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Linear, Modulate = CopyModulate };
            AddChild(copy);
            terrainCopies.Add(copy);
        }
        terrain = new Sprite2D { Centered = false, TextureFilter = TextureFilterEnum.Linear };
        AddChild(terrain);

        creatureRoot = new Node2D();
        AddChild(creatureRoot);

        overlay = new SelectionOverlay { View = this };
        AddChild(overlay);
    }

    public void SetSimulation(Simulation s)
    {
        sim = s;
        colorGene = Palette.ColorGene(s);
        Select(null);
        BuildTerrain();

        foreach (var l in layers) l.Free();
        caves?.Free();
        caves = null;
        if (s.Caves.Count > 0 || s.Species.Any(sp => sp.Config.Hibernation is { } h &&
                (h.HibernatesIn(SleepPlace.Burrow) || h.HibernatesIn(SleepPlace.Bush))))
        {
            caves = new CaveView { Sim = s, View = this };
            creatureRoot.AddChild(caves); // primero: queda debajo de las capas que se agregan después
        }
        markers?.Free();
        spots?.Free();
        sleepLayer?.Free();
        burrowLayer?.Free();
        ruinLayer?.Free();
        tilledLayer?.Free();
        treeLayer?.Free();
        bushLayer?.Free();
        // Plantas primero para que queden debajo de los animales; entre medio, sus frutos y abrojos y las madrigueras.
        // Debajo de todo, la tierra revuelta.
        float width = (float)s.Map.Width;
        // En modo juego cada ser ya se ubica cerca de la cámara: no hacen falta copias alrededor.
        IEnumerable<Vector2> Copies() => GameMode ? Enumerable.Empty<Vector2>() : CopyOffsets(width);
        tilledLayer = s.Species.Any(sp => sp.Config.Burrows?.Collapse is { TilledSlots: > 0 })
            ? new SpeciesLayer(creatureRoot, -1, Meshes.Square, withBorder: false, default, Copies())
            : null;
        trees = ForestDecor.Trees(s);
        treeLayer = trees.Count > 0 ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: true, Palette.TreeRim, Copies()) : null;
        layers = new SpeciesLayer[s.Species.Count];
        foreach (var sp in s.Species.Where(sp => sp.IsPlant))
            layers[sp.Index] = new SpeciesLayer(creatureRoot, sp, Palette.ForSpecies(sp.Index), Copies());
        markers = s.Species.Any(sp => sp.IsPlant && sp.Plant.Dispersal != null)
            ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: false, default, Copies())
            : null;
        ruinLayer = s.Species.Any(sp => sp.Config.Burrows?.Collapse is { RuinDays: > 0 })
            ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: false, default, Copies())
            : null;
        burrowLayer = s.Species.Any(sp => s.HasBurrows(sp.Index)) // también si parten en 0 y las cavan
            ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: true, Palette.BurrowRim, Copies())
            : null;
        bushLayer = s.Bushes.Count > 0 ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: true, Palette.BushRim, Copies()) : null;
        foreach (var sp in s.Species.Where(sp => !sp.IsPlant))
            layers[sp.Index] = new SpeciesLayer(creatureRoot, sp, Palette.ForSpecies(sp.Index), Copies());
        spots = colorGene != null && s.Species.Any(sp => sp.Config.Diploid != null)
            ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: false, default, Copies())
            : null;
        sleepLayer = s.Species.Any(sp => sp.Config.Sleep != null)
            ? new SpeciesLayer(creatureRoot, -1, Meshes.Circle, withBorder: false, default, Copies())
            : null;

        if (!GameMode) FitView();
    }

    /// <summary>Encuadra el mundo completo en el espacio a la izquierda del panel.</summary>
    public void FitView()
    {
        if (sim == null) return;
        var vp = GetViewportRect().Size;
        float width = (float)sim.Map.Width;
        float z = 0.95f * Math.Min(vp.X - PanelWidth, vp.Y) / width;
        Camera.Zoom = new Vector2(z, z);
        Camera.Position = new Vector2(width / 2 + PanelWidth / (2 * z), width / 2);
        Follow = false;
    }

    public void Select(Creature? c)
    {
        Selected = c;
        if (c == null) Follow = false;
        SelectionChanged?.Invoke(c);
    }

    /// <summary>Copia el estado de la simulación a lo que se dibuja. Llamar una vez por cuadro.</summary>
    public void Sync()
    {
        if (sim == null) return;

        // Tamaño real en el mundo, pero nunca menos que unos pocos pixeles en pantalla.
        float zoom = Camera.Zoom.X;
        float minPlant = MinPlantScreenPx / zoom, minSeed = MinSeedScreenPx / zoom, minAnimal = MinAnimalScreenPx / zoom;
        var view = GetViewportRect().Size / (2 * zoom) + new Vector2(CullMarginPx, CullMarginPx); // mitad de lo visible

        foreach (var l in layers) l.Begin(sim.Population(l.Species));
        markers?.Begin(2 * sim.Species.Where(sp => sp.IsPlant).Sum(sp => sim.Population(sp.Index)));
        spots?.Begin(2 * sim.Creatures.Count);
        sleepLayer?.Begin(2 * sim.Creatures.Count);
        foreach (var c in sim.Creatures)
        {
            if (!Place(c.X, c.Y, view, out var pos)) continue;
            var color = Palette.ForCreature(c, colorGene);
            if (c.IsPlant)
            {
                float r = c.Landed
                    ? Math.Max(minPlant, 5f + 25f * (float)Math.Clamp(c.PlantSize, 0, 1))
                    : Math.Max(minSeed, 5f);
                if (!c.Landed) color.A = 0.6f;
                layers[c.Species].Add(pos, 0, r, color);
                // Frutos y abrojos: un punto a cada lado, más grande mientras más tenga.
                if (c.Fruits > 0) markers?.Add(pos + new Vector2(-0.6f, -0.6f) * r, 0, Math.Max(minSeed * 2, 5f + 3f * c.Fruits), Palette.Dispersal[0]);
                if (spots != null && c.PatchValue(colorGene!.Index) is { } plantPatch) spots.Add(pos, 0, 0.45f * r, Palette.FromDisk(plantPatch));
                if (c.Burrs > 0) markers?.Add(pos + new Vector2(0.6f, -0.6f) * r, 0, Math.Max(minSeed * 2, 5f + 3f * c.Burrs), Palette.Dispersal[2]);
                // Su cosecha (plant.harvest): un punto abajo que crece y toma el color de lo que da al madurar.
                if (c.Def.Plant.Harvest != null && sim.Ripeness(c) is var ripe && !double.IsNaN(ripe))
                    markers?.Add(pos + new Vector2(0, 0.7f) * r, 0, Math.Max(minSeed * 2, 4f + 8f * (float)ripe),
                        Palette.CropUnripe.Lerp(Palette.Crop(sim.HarvestKindOf(c)), (float)ripe));
            }
            else
            {
                // Más gordo = más lleno, como en el original. Escondido (madriguera, planta o arbusto): semitransparente; en el
                // juego, metido en un arbusto o en su madriguera no se ve (como en el 3D). En el día dilatado, el que se esconde
                // en un arbusto (dilatedHide) se desvanece a medida que los zorros dejan de verlo (Simulation.BushVisibility):
                // en el juego hasta no verse, y en el visor hasta quedar semitransparente.
                float s = Math.Max(minAnimal, 16f + 14f * (float)Math.Clamp(c.Needs[Need.Food], 0, 1));
                bool fades = sim.BushClocksRun(c);
                float shown = fades ? (float)sim.BushVisibility(c) : 1;
                bool inBush = c.Bush != null && sim.InBush(c);
                if (GameMode && (fades ? shown <= 0 : inBush || c.Burrow != null && sim.InBurrow(c))) continue;
                if (fades) color.A = GameMode ? shown : 0.45f + 0.55f * shown;
                else if (inBush || (c.Burrow != null || c.CoverPlant != null) && (sim.InBurrow(c) || sim.InCover(c))) color.A = 0.45f;
                layers[c.Species].Add(pos, (float)c.Angle, s, color, borderAlpha: GameMode && fades ? shown : 1);
                // Codominancia: dos manchas del otro color en el lomo.
                if (spots != null && c.PatchValue(colorGene!.Index) is { } patch)
                {
                    var patchColor = Palette.FromDisk(patch);
                    patchColor.A = color.A;
                    float a = (float)c.Angle;
                    spots.Add(pos + new Vector2(-0.25f, 0.22f).Rotated(a) * s, 0, 0.24f * s, patchColor);
                    spots.Add(pos + new Vector2(-0.05f, -0.24f).Rotated(a) * s, 0, 0.18f * s, patchColor);
                }
                // Dormido: dos burbujas, una más chica y más arriba (como "zz").
                if (c.Asleep && sleepLayer != null)
                {
                    var bubble = Palette.Sleep;
                    bubble.A = color.A;
                    sleepLayer.Add(pos + new Vector2(0.45f, -0.55f) * s, 0, 0.2f * s, bubble);
                    sleepLayer.Add(pos + new Vector2(0.75f, -0.9f) * s, 0, 0.13f * s, bubble);
                }
            }
        }
        foreach (var l in layers) l.End();
        markers?.End();
        spots?.End();
        sleepLayer?.End();

        // Tierra revuelta: la casilla se oscurece más mientras más plantas extra quepan.
        if (tilledLayer != null)
        {
            var map = sim.Map;
            tilledLayer.Begin(map.Size * map.Size);
            float half = 0.5f * (float)map.TileSize;
            for (int tx = 0; tx < map.Size; tx++)
            {
                for (int ty = 0; ty < map.Size; ty++)
                {
                    int extra = sim.TilledSlots(tx, ty);
                    if (extra == 0 || !Place((tx + 0.5) * 2 * half, (ty + 0.5) * 2 * half, view, out var tile)) continue;
                    var tint = Palette.Tilled;
                    tint.A = Math.Min(0.75f, 0.2f + 0.15f * extra);
                    tilledLayer.Add(tile, 0, half, tint);
                }
            }
            tilledLayer.End();
        }

        // Ruinas: mancha de tierra donde hubo una madriguera; mientras se ve, no se puede cavar cerca.
        if (ruinLayer != null)
        {
            float r = Math.Max(MinBurrowScreenPx / zoom, 0.4f * (float)sim.Map.TileSize);
            int n = sim.Species.Sum(sp => sim.RuinsOf(sp.Index).Count);
            ruinLayer.Begin(n);
            foreach (var sp in sim.Species)
                foreach (var ruin in sim.RuinsOf(sp.Index))
                    if (Place(ruin.X, ruin.Y, view, out var at)) ruinLayer.Add(at, 0, r, Palette.Ruin);
            ruinLayer.End();
        }

        // Madrigueras: hoyo oscuro que se llena con el color de su especie según el cupo reclamado. Con madrigueras de un
        // solo color (maxColorDistance), se pinta con el color que deja entrar (el que le fijó el primero), bien visible
        // desde el primero; vacía no tiene color y queda como hoyo (entra cualquiera).
        if (burrowLayer != null)
        {
            burrowLayer.Begin(sim.Burrows.Count);
            float r = Math.Max(MinBurrowScreenPx / zoom, 0.4f * (float)sim.Map.TileSize);
            foreach (var b in sim.Burrows)
            {
                if (!Place(b.X, b.Y, view, out var at)) continue;
                float used = (float)b.Claims / b.Capacity;
                var fill = b.Color is { } bc && colorGene != null && sim.Species[b.Species].BurrowColorGeneIndex == colorGene.Index
                    ? Palette.BurrowHole.Lerp(Palette.FromDisk(bc), 0.7f + 0.3f * used)
                    : Palette.BurrowHole.Lerp(Palette.ForSpecies(b.Species), used);
                burrowLayer.Add(at, 0, r, fill);
            }
            burrowLayer.End();
        }

        // Bosque: las copas de los árboles y los arbustos (más claros mientras más duermen en ellos).
        if (treeLayer != null)
        {
            treeLayer.Begin(trees.Count);
            float r = 0.26f * (float)sim.Map.TileSize;
            foreach (var tree in trees)
                if (Place(tree.X, tree.Y, view, out var at)) treeLayer.Add(at, 0, r * tree.Size, Palette.TreeTop);
            treeLayer.End();
        }
        if (bushLayer != null)
        {
            bushLayer.Begin(sim.Bushes.Count);
            float r = Math.Max(MinBurrowScreenPx / zoom, 0.2f * (float)sim.Map.TileSize);
            foreach (var b in sim.Bushes)
            {
                if (!Place(b.X, b.Y, view, out var at)) continue;
                bushLayer.Add(at, 0, r, Palette.Bush.Lightened(0.35f * b.Claims / b.Capacity));
            }
            bushLayer.End();
        }

        if (Selected is { Dead: true }) Follow = false;
        if (Follow && Selected != null)
            Camera.Position = new Vector2((float)Selected.X + PanelWidth / (2 * Camera.Zoom.X), (float)Selected.Y);

        float f = NightTint ? 0.62f + 0.38f * Mathf.Sqrt((float)sim.Daylight) : 1f;
        night.Color = new Color(f, f, Math.Min(1f, f + 0.08f));
        overlay.QueueRedraw();
    }

    /// <summary>
    /// Dónde dibujar lo que está en (x, y): tal cual, o en modo juego en la copia del toro más cercana a la cámara y solo si
    /// cae a menos de <paramref name="view"/> de ella.
    /// </summary>
    bool Place(double x, double y, Vector2 view, out Vector2 pos)
    {
        if (!GameMode)
        {
            pos = new Vector2((float)x, (float)y);
            return true;
        }
        pos = NearCamera(x, y);
        var d = pos - Camera.Position;
        return Math.Abs(d.X) <= view.X && Math.Abs(d.Y) <= view.Y;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (GameMode)
        {
            // En el juego la cámara sigue al jugador: el mouse solo acerca y aleja.
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
            {
                float factor = wheel.ButtonIndex == MouseButton.WheelUp ? 1.15f : 1 / 1.15f;
                float z = Math.Clamp(Camera.Zoom.X * factor, GameMinZoom, GameMaxZoom);
                Camera.Zoom = new Vector2(z, z);
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true } wheelUp:
                ZoomAt(wheelUp.Position, 1.15f);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true } wheelDown:
                ZoomAt(wheelDown.Position, 1 / 1.15f);
                break;
            case InputEventMouseButton mb when mb.ButtonIndex is MouseButton.Left or MouseButton.Right or MouseButton.Middle:
                if (mb.Pressed)
                {
                    dragging = true;
                    dragDistance = 0;
                }
                else
                {
                    if (dragging && mb.ButtonIndex == MouseButton.Left && dragDistance < ClickTolerancePx)
                        SelectAt(ScreenToWorld(mb.Position));
                    dragging = false;
                }
                break;
            case InputEventMouseMotion mm when dragging:
                if (mm.ButtonMask == 0)
                {
                    dragging = false;
                    return;
                }
                dragDistance += mm.Relative.Length();
                if (dragDistance >= ClickTolerancePx)
                {
                    Follow = false;
                    Camera.Position -= mm.Relative / Camera.Zoom.X;
                }
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    Vector2 ScreenToWorld(Vector2 screen) =>
        Camera.Position + (screen - GetViewportRect().Size / 2) / Camera.Zoom.X;

    void ZoomAt(Vector2 screen, float factor)
    {
        var before = ScreenToWorld(screen);
        float z = Math.Clamp(Camera.Zoom.X * factor, MinZoom, MaxZoom);
        Camera.Zoom = new Vector2(z, z);
        if (!Follow) Camera.Position += before - ScreenToWorld(screen);
    }

    /// <summary>Selecciona al animal más cercano al clic; si no hay, a la planta más cercana.</summary>
    void SelectAt(Vector2 world)
    {
        if (sim == null) return;
        float radius = Math.Max(40f, 14f / Camera.Zoom.X);
        Creature? best = Nearest(world, radius, plants: false) ?? Nearest(world, radius, plants: true);
        Select(best);
    }

    /// <summary>Las 8 posiciones de las copias alrededor del mapa, para un mundo de ancho <paramref name="width"/>.</summary>
    static IEnumerable<Vector2> CopyOffsets(float width)
    {
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
                if (i != 0 || j != 0) yield return new Vector2(i * width, j * width);
    }

    /// <summary>Lleva un punto a la copia del mundo más cercana a la cámara (para dibujar la selección).</summary>
    /// <summary>Agrega <paramref name="node"/> justo encima del terreno y debajo de los seres (los surcos del juego).</summary>
    public void AddGroundLayer(Node2D node)
    {
        AddChild(node);
        MoveChild(node, terrain.GetIndex() + 1);
    }

    public Vector2 NearCamera(double x, double y)
    {
        if (sim == null) return new Vector2((float)x, (float)y);
        return new Vector2(
            Camera.Position.X + (float)sim.Map.Delta(x - Camera.Position.X),
            Camera.Position.Y + (float)sim.Map.Delta(y - Camera.Position.Y));
    }

    Creature? Nearest(Vector2 world, float radius, bool plants)
    {
        Creature? best = null;
        float bestDist = radius;
        foreach (var c in sim!.Creatures)
        {
            if (c.IsPlant != plants) continue;
            float d = (float)sim.Map.LoopDistance(world.X, world.Y, c.X, c.Y); // el clic puede caer en una copia
            if (d < bestDist)
            {
                bestDist = d;
                best = c;
            }
        }
        return best;
    }

    public void RebuildTerrain()
    {
        if (sim != null) BuildTerrain();
    }

    void BuildTerrain()
    {
        var map = sim!.Map;
        int res = map.Size * TerrainSamplesPerTile;
        double step = map.Width / res;
        var img = Image.CreateEmpty(res, res, false, Image.Format.Rgb8);
        for (int i = 0; i < res; i++)
            for (int j = 0; j < res; j++)
                img.SetPixel(i, j, TerrainColor(map, (i + 0.5) * step, (j + 0.5) * step, step));
        var texture = ImageTexture.CreateFromImage(img);
        var scale = new Vector2((float)step, (float)step);
        terrain.Texture = texture;
        terrain.Scale = scale;
        int k = 0;
        foreach (var offset in CopyOffsets((float)map.Width))
        {
            var copy = terrainCopies[k++];
            copy.Texture = texture;
            copy.Scale = scale;
            copy.Position = offset;
            copy.Modulate = GameMode ? Colors.White : CopyModulate; // en el juego el mundo sigue sin costura
        }
    }

    Color TerrainColor(WorldMap map, double x, double y, double step) => Mute(TerrainColor(sim!, x, y, step, ShowSoil));

    /// <summary>
    /// El color del terreno en (<paramref name="x"/>, <paramref name="y"/>), sin apagar: la altura, el relieve (sombreado por
    /// pendiente, muestreado a <paramref name="step"/>), el agua, el bosque y, con <paramref name="soil"/>, el suelo. Lo usan el mundo
    /// 2D (apagado, para que resalten los seres) y el mapa del juego (<see cref="MapView"/>).
    /// </summary>
    internal static Color TerrainColor(Simulation sim, double x, double y, double step, bool soil)
    {
        var map = sim.Map;
        double ground = map.GroundLevel(x, y);
        var c = Palette.Ground(ground / map.TileSize / sim.Config.World.ElevationFactor);

        // Sombreado por pendiente (luz desde arriba a la izquierda) para que se lea el relieve.
        double dx = map.GroundLevel(x + step, y) - map.GroundLevel(x - step, y);
        double dy = map.GroundLevel(x, y + step) - map.GroundLevel(x, y - step);
        float shade = (float)Math.Clamp(1 - (dx + dy) / (4 * step) * 0.6, 0.75, 1.25);
        c = new Color(c.R * shade, c.G * shade, c.B * shade);

        double water = map.WaterLevelPx;
        if (ground < water)
        {
            float prog = (float)Math.Clamp(1 + (ground - water) / 100, 0, 1);
            c = WaterColor.Lerp(c.Darkened(0.25f), prog);
        }
        else
        {
            var (tx, ty) = map.TileOf(x, y);
            if (soil && sim.Config.World.Fertility != null)
            {
                // Malla de suelo: fértil más verde y oscuro, estéril pálido como roca; cultivable queda igual.
                c = sim.SoilOf(tx, ty) switch
                {
                    Soil.Fertile => c.Lerp(SoilFertileTint, 0.40f),
                    Soil.Sterile => c.Lerp(SoilSterileTint, 0.55f),
                    _ => c,
                };
            }
            if (sim.IsForestTile(tx, ty)) c = c.Lerp(Palette.ForestFloor, 0.55f); // bosque: verde oscuro
        }
        return c;
    }

    /// <summary>
    /// Apaga y desatura el terreno: es el fondo. Los datos son los colores de los seres
    /// (sus genes), y tienen que resaltar.
    /// </summary>
    static Color Mute(Color c)
    {
        float luma = 0.3f * c.R + 0.59f * c.G + 0.11f * c.B;
        var gray = new Color(luma, luma, luma);
        var m = gray.Lerp(c, TerrainSaturation);
        return new Color(m.R * TerrainBrightness, m.G * TerrainBrightness, m.B * TerrainBrightness);
    }

    static readonly Color SoilFertileTint = new(0.16f, 0.40f, 0.10f);
    static readonly Color SoilSterileTint = new(0.82f, 0.78f, 0.70f);

    static Color Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

    /// <summary>Los dibujos de una especie: un MultiMesh para el relleno y otro para el borde (solo animales).</summary>
    sealed class SpeciesLayer
    {
        const float BorderScale = 1.35f;
        readonly MultiMesh fill;
        readonly MultiMesh? border;
        // Nodos que dibujan los MultiMesh: el principal y sus copias alrededor (comparten los datos).
        readonly List<MultiMeshInstance2D> nodes = [];
        readonly Color borderColor;
        int capacity;
        int count;

        public SpeciesLayer(Node parent, SpeciesDef sp, Color speciesColor, IEnumerable<Vector2> copyOffsets)
            : this(parent, sp.Index, sp.IsPlant ? Meshes.Circle : Meshes.Arrow, withBorder: !sp.IsPlant, speciesColor, copyOffsets)
        {
        }

        /// <summary><paramref name="species"/> = -1 para una capa que no es de una especie (frutos y abrojos).</summary>
        public SpeciesLayer(Node parent, int species, Mesh mesh, bool withBorder, Color borderColor, IEnumerable<Vector2> copyOffsets)
        {
            Species = species;
            this.borderColor = borderColor;
            if (withBorder) border = NewMultiMesh(mesh);
            fill = NewMultiMesh(mesh);

            var offsets = copyOffsets.ToList();
            foreach (var multimesh in new[] { border, fill })
            {
                if (multimesh == null) continue;
                foreach (var offset in offsets)
                    AddNode(parent, new MultiMeshInstance2D { Multimesh = multimesh, Position = offset, Modulate = CopyModulate });
                AddNode(parent, new MultiMeshInstance2D { Multimesh = multimesh });
            }
        }

        void AddNode(Node parent, MultiMeshInstance2D node)
        {
            parent.AddChild(node);
            nodes.Add(node);
        }

        public int Species { get; }

        static MultiMesh NewMultiMesh(Mesh mesh) => new()
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            Mesh = mesh,
        };

        public void Begin(int expected)
        {
            if (expected > capacity)
            {
                capacity = Math.Max(64, (int)BitOperations.RoundUpToPowerOf2((uint)expected));
                fill.InstanceCount = capacity;
                if (border != null) border.InstanceCount = capacity;
            }
            count = 0;
        }

        /// <param name="borderAlpha">Cuánto se ve el borde (1 = entero, aunque el relleno sea semitransparente).</param>
        public void Add(Vector2 pos, float rotation, float scale, Color color, float borderAlpha = 1)
        {
            if (count >= capacity) return;
            fill.SetInstanceTransform2D(count, new Transform2D(rotation, new Vector2(scale, scale), 0, pos));
            fill.SetInstanceColor(count, color);
            if (border != null)
            {
                float b = scale * BorderScale;
                border.SetInstanceTransform2D(count, new Transform2D(rotation, new Vector2(b, b), 0, pos));
                border.SetInstanceColor(count, borderAlpha < 1 ? borderColor with { A = borderColor.A * borderAlpha } : borderColor);
            }
            count++;
        }

        public void End()
        {
            fill.VisibleInstanceCount = count;
            if (border != null) border.VisibleInstanceCount = count;
        }

        public void Free()
        {
            foreach (var n in nodes) n.QueueFree();
        }
    }

    /// <summary>Formas de radio 1: círculo (plantas) y punta de flecha mirando a +X (animales).</summary>
    static class Meshes
    {
        public static readonly ArrayMesh Circle = Build(CircleFan(16));

        /// <summary>Cuadrado de lado 2 (de -1 a 1): una casilla con escala = media casilla.</summary>
        public static readonly ArrayMesh Square = Build(
        [
            new(-1f, -1f), new(1f, -1f), new(1f, 1f),
            new(-1f, -1f), new(1f, 1f), new(-1f, 1f),
        ]);

        public static readonly ArrayMesh Arrow = Build(
        [
            new(1f, 0f), new(-0.7f, 0.65f), new(-0.35f, 0f),
            new(1f, 0f), new(-0.35f, 0f), new(-0.7f, -0.65f),
        ]);

        static Vector2[] CircleFan(int segments)
        {
            var v = new Vector2[segments * 3];
            for (int i = 0; i < segments; i++)
            {
                float a0 = Mathf.Tau * i / segments, a1 = Mathf.Tau * (i + 1) / segments;
                v[i * 3] = Vector2.Zero;
                v[i * 3 + 1] = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
                v[i * 3 + 2] = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
            }
            return v;
        }

        static ArrayMesh Build(Vector2[] triangles)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = triangles;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
