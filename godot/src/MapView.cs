using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// El mapa del juego: el mundo entero visto desde arriba, con el jugador al centro. El mundo es un toro (al cruzar un borde
/// se sigue del otro lado), así que con el jugador al centro todo queda a la vista por el camino más corto: si el corral se
/// ve arriba a la derecha, está hacia allá. Arriba es el norte, como en el juego 2D y como mira la cámara del 3D al empezar.
///
/// Muestra el terreno (los colores del mundo 2D), las cuevas de hibernación (triángulos grises; en el mapa grande, con
/// cuántos duermen adentro), el corral y al jugador (una flecha hacia donde mira). Con
/// <see cref="ShowBeings"/> (la opción de desarrollador "Ver todo el mapa") muestra además los seres, en vivo: los animales
/// del color de su gen, con el borde de su especie (como en el visor: azul los conejos, rojo los depredadores) y, con
/// <see cref="ShowPlants"/>, las plantas como puntos chicos. Lo usan el minimapa y el mapa grande de <see cref="GameHud"/>.
/// Los seres se dibujan como cuadrados y octágonos, no círculos: son ~1.500 por cuadro.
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

        if (sim.Pen is { } pen)
        {
            float h = Math.Max(3f * MarkScale, (float)pen.HalfSide * scale);
            var rect = new Rect2(At(pen.CenterX, pen.CenterY) - new Vector2(h, h), new Vector2(2 * h, 2 * h));
            DrawRect(rect, PenFill);
            DrawRect(rect.Grow(1), Outline, filled: false, width: 1);
            DrawRect(rect, PenLine, filled: false, width: 2);
        }

        DrawPlayer(middle, session.Facing);
        DrawRect(area, Border, filled: false, width: 2);
    }

    static readonly Vector2[] Octagon = Enumerable.Range(0, 8).Select(i => Vector2.FromAngle(i * Mathf.Tau / 8)).ToArray();
    readonly Vector2[] shape = new Vector2[8];

    void DrawBeings(GameSession session, Func<double, double, Vector2> at)
    {
        var sim = session.Sim;
        if (ShowPlants)
        {
            float plant = Math.Max(1.5f, 1.6f * MarkScale);
            var size = new Vector2(plant, plant);
            foreach (var c in sim.Creatures)
            {
                if (c.Dead || !c.IsPlant) continue;
                DrawRect(new Rect2(at(c.X, c.Y) - size / 2, size), Palette.ForCreature(c, session.ColorGene) with { A = 0.8f });
            }
        }
        float animal = 2.4f * MarkScale;
        foreach (var c in sim.Creatures)
        {
            if (c.Dead || c.IsPlant) continue;
            var p = at(c.X, c.Y);
            DrawOctagon(p, animal + 1, Palette.ForSpecies(c.Species));
            DrawOctagon(p, animal, Palette.ForCreature(c, session.ColorGene));
        }
    }

    void DrawOctagon(Vector2 at, float radius, Color color)
    {
        for (int i = 0; i < 8; i++) shape[i] = at + Octagon[i] * radius;
        DrawColoredPolygon(shape, color);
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
