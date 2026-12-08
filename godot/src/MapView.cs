using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// El mapa del juego: el mundo entero visto desde arriba, con el jugador al centro. El mundo es un toro (al cruzar un borde
/// se sigue del otro lado), así que con el jugador al centro todo queda a la vista por el camino más corto: si el corral se
/// ve arriba a la derecha, está hacia allá. Arriba es el norte, como en el juego 2D y como mira la cámara del 3D al empezar.
///
/// Muestra el terreno (los colores del mundo 2D), las cuevas de hibernación (triángulos grises; en el mapa grande, con
/// cuántos duermen adentro), el granero (rojo), los corrales (amarillo) con sus cercas y al jugador (una flecha hacia donde
/// mira). Con
/// <see cref="ShowBeings"/> (la opción de desarrollador "Ver todo el mapa") muestra además los seres, en vivo: los animales
/// del color de su gen, con el borde de su especie (como en el visor: azul los conejos, rojo los depredadores) y, con
/// <see cref="ShowPlants"/>, las plantas como puntos chicos. Lo usan el minimapa y el mapa grande de <see cref="GameHud"/>.
/// Los seres son miles por cuadro: se dibujan como cuadrados y octágonos en dos MultiMesh (<see cref="MarkBatch2D"/>).
/// </summary>
public partial class MapView : Control
{
    const int SamplesPerTile = 4;
    const float TerrainSaturation = 0.75f;
    const float TerrainBrightness = 0.8f;
    static readonly Color Border = new(0, 0, 0, 0.9f);
    static readonly Color PenFill = new(0.93f, 0.80f, 0.35f, 0.35f);
    static readonly Color PenLine = new(1.00f, 0.86f, 0.35f);
    static readonly Color Outline = new(0, 0, 0, 0.85f);
    static readonly Color BarnColor = new(0.78f, 0.20f, 0.15f);

    public GameSession? Session { get; set; }
    /// <summary>Mostrar los animales (opción de desarrollador).</summary>
    public bool ShowBeings { get; set; }
    /// <summary>Con <see cref="ShowBeings"/>, también las plantas (en el minimapa no: no se distinguiría nada).</summary>
    public bool ShowPlants { get; set; } = true;
    /// <summary>Tamaño de las marcas: 1 en el minimapa, más en el mapa grande.</summary>
    public float MarkScale { get; set; } = 1;

    ImageTexture? terrain;

    public MapView()
    {
        TextureRepeat = TextureRepeatEnum.Enabled; // el terreno se repite: así se centra en el jugador
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta)
    {
        if (IsVisibleInTree()) QueueRedraw();
    }

    public override void _Draw()
    {
        if (Session is not { } session) return;
        var sim = session.Sim;
        var map = sim.Map;
        terrain ??= BuildTerrain(sim);
        float side = Math.Min(Size.X, Size.Y);
        var area = new Rect2(Vector2.Zero, new Vector2(side, side));
        float scale = side / (float)map.Width; // px del mapa por px del mundo
        var middle = area.GetCenter();
        Vector2 At(double x, double y) =>
            middle + new Vector2((float)map.Delta(x - session.X), (float)map.Delta(y - session.Y)) * scale;

        // El terreno: el toro entero una vez, con el jugador al centro (la textura se repite más allá de sus bordes).
        int res = terrain.GetWidth();
        var center = new Vector2((float)(session.X / map.Width), (float)(session.Y / map.Width)) * res;
        DrawTextureRectRegion(terrain, area, new Rect2(center - new Vector2(res, res) / 2, new Vector2(res, res)));

        if (ShowBeings) DrawBeings(session, At);
        foreach (var cave in sim.Caves) DrawCave(At(cave.X, cave.Y), cave.Sleepers.Count);

        DrawFarm(session, At, scale);

        DrawPlayer(middle, session.Facing);
        DrawRect(area, Border, filled: false, width: 2);
    }

    // Las casillas de los corrales y de los surcos: se buscan en el mapa entero solo cuando cambia la granja
    // (Simulation.FarmVersion), no en cada cuadro.
    readonly List<(int X, int Y)> penTiles = [];
    readonly List<(int X, int Y)> furrowTiles = [];
    int farmVersion = -1;

    /// <summary>Los surcos, los corrales (sus casillas), las cercas y el granero.</summary>
    void DrawFarm(GameSession session, Func<double, double, Vector2> at, float scale)
    {
        var sim = session.Sim;
        var map = sim.Map;
        double t = map.TileSize;
        float tile = (float)t * scale;
        if (sim.FarmVersion != farmVersion)
        {
            farmVersion = sim.FarmVersion;
            penTiles.Clear();
            if (sim.Enclosures.Count > 0)
                for (int x = 0; x < map.Size; x++)
                    for (int y = 0; y < map.Size; y++)
                        if (sim.EnclosureId((x + 0.5) * t, (y + 0.5) * t) != 0) penTiles.Add((x, y));
            furrowTiles.Clear();
            furrowTiles.AddRange(sim.Furrows());
        }
        foreach (var (x, y) in penTiles)
            DrawRect(new Rect2(at((x + 0.5) * t, (y + 0.5) * t) - new Vector2(tile, tile) / 2, new Vector2(tile, tile)), PenFill);
        foreach (var (x, y) in furrowTiles) FurrowView.DrawFurrow(this, at((x + 0.5) * t, (y + 0.5) * t), Math.Max(2f, tile));
        float width = Math.Max(1.5f, 1.2f * MarkScale);
        foreach (var e in sim.Fences)
        {
            var (a, b) = sim.EdgeEnds(e);
            var mid = at((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var along = e.Vertical ? new Vector2(0, tile / 2) : new Vector2(tile / 2, 0);
            DrawLine(mid - along, mid + along, Outline, width + 2);
            DrawLine(mid - along, mid + along, PenLine, width);
        }
        float side = Math.Max(4f * MarkScale, GameSession.BarnTiles * tile);
        var barn = at((session.Barn.X + 0.5 * GameSession.BarnTiles) * t, (session.Barn.Y + 0.5 * GameSession.BarnTiles) * t);
        var rect = new Rect2(barn - new Vector2(side, side) / 2, new Vector2(side, side));
        DrawRect(rect.Grow(1), Outline);
        DrawRect(rect, BarnColor);
    }

    // Los seres van en dos tandas, una llamada de dibujo cada una (ver MarkBatch2D: dibujarlos uno a uno con
    // DrawColoredPolygon dejaba el juego con "Ver todo" a 16–28 fps).
    readonly MarkBatch2D plantMarks = new(MarkBatch2D.Square);
    readonly MarkBatch2D animalMarks = new(MarkBatch2D.Octagon);

    void DrawBeings(GameSession session, Func<double, double, Vector2> at)
    {
        var sim = session.Sim;
        if (ShowPlants)
        {
            float half = Math.Max(1.5f, 1.6f * MarkScale) / 2;
            plantMarks.Clear();
            foreach (var c in sim.Creatures)
            {
                if (c.Dead || !c.IsPlant) continue;
                plantMarks.Add(at(c.X, c.Y), half, Palette.ForCreature(c, session.ColorGene) with { A = 0.8f });
            }
            plantMarks.Draw(this);
        }
        float animal = 2.4f * MarkScale;
        animalMarks.Clear();
        foreach (var c in sim.Creatures)
        {
            if (c.Dead || c.IsPlant) continue;
            var p = at(c.X, c.Y);
            animalMarks.Add(p, animal + 1, Palette.ForSpecies(c.Species)); // el borde, del color de la especie
            animalMarks.Add(p, animal, Palette.ForCreature(c, session.ColorGene));
        }
        animalMarks.Draw(this);
    }

    static readonly Color CaveRock = new(0.62f, 0.60f, 0.58f);

    /// <summary>Una cueva: un triángulo gris (un cerro); en el mapa grande, con cuántos duermen adentro.</summary>
    void DrawCave(Vector2 at, int sleeping)
    {
        float s = 5 * MarkScale;
        Vector2[] hill = [at + new Vector2(0, -s), at + new Vector2(s, 0.7f * s), at + new Vector2(-s, 0.7f * s)];
        DrawColoredPolygon(hill, CaveRock);
        DrawPolyline([.. hill, hill[0]], Outline, 1.5f, true);
        DrawCircle(at + new Vector2(0, 0.35f * s), 0.3f * s, Outline);
        if (sleeping > 0 && MarkScale > 1)
            DrawString(Palette.Font, at + new Vector2(s + 2, 0.4f * s), $"zZ {sleeping}", HorizontalAlignment.Left, -1, 12, Colors.White);
    }

    /// <summary>Una flecha blanca con borde negro, hacia <paramref name="facing"/> (radianes: 0 = este, π/2 = sur).</summary>
    void DrawPlayer(Vector2 at, float facing)
    {
        var dir = Vector2.FromAngle(facing);
        var side = new Vector2(-dir.Y, dir.X);
        float s = 1.6f * MarkScale;
        Vector2[] arrow = [at + dir * 6 * s, at - dir * 4 * s + side * 4 * s, at - dir * 2 * s, at - dir * 4 * s - side * 4 * s];
        DrawColoredPolygon(arrow, Colors.White);
        DrawPolyline([.. arrow, arrow[0]], Outline, 1.5f, true);
    }

    /// <summary>El terreno, una vez: los colores del mundo 2D (sin el suelo), un poco menos apagados para que se lea.</summary>
    static ImageTexture BuildTerrain(Simulation sim)
    {
        var map = sim.Map;
        int res = map.Size * SamplesPerTile;
        double step = map.Width / res;
        var img = Image.CreateEmpty(res, res, false, Image.Format.Rgb8);
        for (int i = 0; i < res; i++)
        {
            for (int j = 0; j < res; j++)
            {
                var c = WorldView.TerrainColor(sim, (i + 0.5) * step, (j + 0.5) * step, step, soil: false);
                float luma = 0.3f * c.R + 0.59f * c.G + 0.11f * c.B;
                var m = new Color(luma, luma, luma).Lerp(c, TerrainSaturation);
                img.SetPixel(i, j, new Color(m.R * TerrainBrightness, m.G * TerrainBrightness, m.B * TerrainBrightness));
            }
        }
        return ImageTexture.CreateFromImage(img);
    }
}
