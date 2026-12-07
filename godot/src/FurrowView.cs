using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Los surcos en 2D: cada casilla con surco, de tierra oscura con camellones de este a oeste. Va justo encima del terreno y
/// debajo de los seres (<see cref="WorldView.AddGroundLayer"/>). Se dibuja en coordenadas del mundo, en la copia del toro
/// más cercana a la cámara; la lista de casillas se arma de nuevo cuando cambia la granja (Simulation.FarmVersion).
/// </summary>
public partial class FurrowView : Node2D
{
    public const int Ridges = 4;

    public GameSession? Session { get; set; }
    public WorldView? View { get; set; }

    readonly List<(int X, int Y)> tiles = [];
    int version = -1;

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Session is not { } session || View is not { } view) return;
        var sim = session.Sim;
        if (sim.FarmVersion != version)
        {
            version = sim.FarmVersion;
            tiles.Clear();
            tiles.AddRange(sim.Furrows());
        }
        if (tiles.Count == 0) return;
        var cam = view.Camera.Position;
        var half = GetViewportRect().Size / (2 * view.Camera.Zoom.X);
        float tile = (float)sim.Map.TileSize;
        foreach (var (tx, ty) in tiles)
        {
            var center = view.NearCamera((tx + 0.5) * tile, (ty + 0.5) * tile);
            if (Math.Abs(center.X - cam.X) > half.X + tile || Math.Abs(center.Y - cam.Y) > half.Y + tile) continue;
            DrawFurrow(this, center, tile);
        }
    }

    /// <summary>Un surco con centro en <paramref name="center"/>: la tierra y sus camellones (también para el mapa, a otra escala).</summary>
    public static void DrawFurrow(CanvasItem canvas, Vector2 center, float tile)
    {
        var size = new Vector2(tile, tile) * 0.94f;
        canvas.DrawRect(new Rect2(center - size / 2, size), Palette.FurrowSoil);
        float step = size.Y / Ridges, width = Math.Max(1f, step * 0.38f);
        for (int i = 0; i < Ridges; i++)
        {
            float y = center.Y - size.Y / 2 + (i + 0.5f) * step;
            canvas.DrawLine(new Vector2(center.X - size.X / 2, y), new Vector2(center.X + size.X / 2, y), Palette.FurrowRidge, width);
        }
    }
}
