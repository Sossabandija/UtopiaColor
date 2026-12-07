using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Las cuevas donde hibernan las especies con hibernation: una roca gris con la entrada oscura y, si hay alguno durmiendo
/// adentro, cuántos ("zZ 12"). Las madrigueras y arbustos donde alguno hiberna (hibernation.places, Simulation.Dens) llevan
/// solo el "zZ". Se dibujan en coordenadas del mundo, en la copia del toro más cercana a la cámara, debajo de los seres. Las
/// agrega <see cref="WorldView"/> cuando la simulación tiene cuevas o hibernan en madrigueras o arbustos.
/// </summary>
public partial class CaveView : Node2D
{
    static readonly Color Rock = new(0.46f, 0.44f, 0.42f);
    static readonly Color RockDark = new(0.30f, 0.29f, 0.28f);
    static readonly Color Hole = new(0.04f, 0.04f, 0.05f);

    public Simulation? Sim { get; set; }
    public WorldView? View { get; set; }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Sim is not { } sim || View is not { } view) return;
        float tile = (float)sim.Map.TileSize;
        float px = 1f / view.Camera.Zoom.X; // 1 pixel de pantalla en unidades del mundo
        float r = Math.Max(0.6f * tile, 6 * px);
        foreach (var cave in sim.Caves)
        {
            var at = view.NearCamera(cave.X, cave.Y);
            DrawCircle(at, r + 2 * px, RockDark);
            DrawCircle(at, r, Rock);
            DrawCircle(at + new Vector2(0.35f * r, -0.25f * r), 0.45f * r, Rock.Lightened(0.15f));
            DrawCircle(at + new Vector2(0, 0.25f * r), 0.38f * r, Hole);
            int sleeping = cave.Sleepers.Count;
            if (sleeping > 0)
            {
                int size = Math.Max(10, (int)(14 * px));
                DrawString(Palette.Font, at + new Vector2(-r, -r - 4 * px), $"zZ {sleeping}", HorizontalAlignment.Center, 2 * r, size, Palette.Sleep);
            }
        }
        foreach (var den in sim.Dens)
        {
            int sleeping = den.Sleepers.Count;
            if (sleeping == 0) continue;
            var at = view.NearCamera(den.X, den.Y);
            int size = Math.Max(9, (int)(12 * px));
            DrawString(Palette.Font, at + new Vector2(-r, -0.5f * r - 2 * px), sleeping > 1 ? $"zZ {sleeping}" : "zZ",
                HorizontalAlignment.Center, 2 * r, size, Palette.Sleep);
        }
    }
}
