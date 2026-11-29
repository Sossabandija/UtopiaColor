using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// El corral del jugador (cerca, comedero con cuánto le queda y bebedero), una marca en cada animal domesticado y sus parejas. Se dibuja
/// en coordenadas del mundo, en la copia del toro más cercana a la cámara.
/// </summary>
public partial class PenView : Node2D
{
    static readonly Color Fence = new(0.62f, 0.43f, 0.24f);
    static readonly Color Post = new(0.40f, 0.26f, 0.13f);
    static readonly Color FeederBox = new(0.45f, 0.30f, 0.16f);
    static readonly Color FeedColor = new(0.93f, 0.80f, 0.35f);
    static readonly Color Empty = new(0.15f, 0.10f, 0.06f);
    static readonly Color Water = new(0.30f, 0.60f, 1.00f);
    static readonly Color Tame = new(1.00f, 0.86f, 0.35f, 0.9f);
    static readonly Color[] PairColors =
    [
        new(1.00f, 0.35f, 0.75f), new(0.30f, 0.90f, 1.00f), new(1.00f, 0.55f, 0.15f),
        new(0.55f, 1.00f, 0.30f), new(0.70f, 0.50f, 1.00f), new(1.00f, 0.30f, 0.30f),
    ];

    public Simulation? Sim { get; set; }
    public WorldView? View { get; set; }
    /// <summary>El conejo que el jugador eligió para formar una pareja (null si ninguno).</summary>
    public Creature? Chosen { get; set; }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Sim is not { } sim || View is not { } view) return;
        float px = 1f / view.Camera.Zoom.X; // 1 pixel de pantalla en unidades del mundo
        var cam = view.Camera.Position;

        if (sim.Pen is { } pen)
        {
            var center = view.NearCamera(pen.CenterX, pen.CenterY);
            float h = (float)pen.HalfSide, tile = (float)sim.Map.TileSize;
            var rect = new Rect2(center - new Vector2(h, h), new Vector2(2 * h, 2 * h));
            DrawRect(rect, Fence, filled: false, width: Math.Max(6f, 3f * px));
            // Postes en cada casilla de la cerca.
            int posts = (int)Math.Round(2 * h / tile);
            for (int i = 0; i <= posts; i++)
            {
                float t = -h + i * 2 * h / posts;
                foreach (var p in new[] { new Vector2(t, -h), new Vector2(t, h), new Vector2(-h, t), new Vector2(h, t) })
                    DrawRect(new Rect2(center + p - new Vector2(7, 7), new Vector2(14, 14)), Post);
            }

            // Comedero: una caja que se llena según las porciones que le quedan.
            var feeder = view.NearCamera(pen.Feeder.X, pen.Feeder.Y);
            var box = new Rect2(feeder - new Vector2(28, 16), new Vector2(56, 32));
            DrawRect(box.Grow(3), Post);
            DrawRect(box, Empty);
            float fill = pen.Config.MaxFeed > 0 ? (float)pen.Feed / pen.Config.MaxFeed : 0;
            if (fill > 0) DrawRect(new Rect2(box.Position + new Vector2(0, box.Size.Y * (1 - fill)), new Vector2(box.Size.X, box.Size.Y * fill)), FeedColor);

            // Bebedero: siempre con agua.
            var trough = view.NearCamera(pen.Trough.X, pen.Trough.Y);
            var tub = new Rect2(trough - new Vector2(28, 16), new Vector2(56, 32));
            DrawRect(tub.Grow(3), Post);
            DrawRect(tub, Water);
        }

        // Los domesticados: un anillo dorado o, si tienen pareja, del color de su pareja y unidos por una línea.
        var half = GetViewportRect().Size / (2 * view.Camera.Zoom.X);
        bool Visible(Vector2 at) => Math.Abs(at.X - cam.X) <= half.X && Math.Abs(at.Y - cam.Y) <= half.Y;
        foreach (var c in sim.Creatures)
        {
            if (c.Partner is not { Captured: false } p || c.Id > p.Id) continue;
            Vector2 a = view.NearCamera(c.X, c.Y), b = view.NearCamera(p.X, p.Y);
            if (!Visible(a) && !Visible(b)) continue;
            DrawLine(a, b, new Color(0, 0, 0, 0.5f), 6 * px, true);
            DrawLine(a, b, PairColor(c), 3 * px, true);
        }
        foreach (var c in sim.Creatures)
        {
            if (!c.Domesticated) continue;
            var at = view.NearCamera(c.X, c.Y);
            if (!Visible(at)) continue;
            if (c.Partner != null) DrawArc(at, 26, 0, Mathf.Tau, 24, PairColor(c), 4f * px, true);
            else DrawArc(at, 26, 0, Mathf.Tau, 24, Tame, 2.5f * px, true);
        }

        // El primero de la pareja que se está eligiendo: un anillo cortado que gira (el de atrapar es entero).
        if (Chosen is { } chosen)
        {
            var at = view.NearCamera(chosen.X, chosen.Y);
            const int dashes = 8;
            float turn = Time.GetTicksMsec() / 600f, gap = Mathf.Tau / dashes;
            for (int i = 0; i < dashes; i++)
            {
                float from = turn + i * gap;
                DrawArc(at, 42, from, from + 0.55f * gap, 6, new Color(0, 0, 0, 0.6f), 7f * px, true);
                DrawArc(at, 42, from, from + 0.55f * gap, 6, Colors.White, 4f * px, true);
            }
        }
    }

    /// <summary>Un color por pareja (el mismo para los dos), según el menor de sus números.</summary>
    static Color PairColor(Creature c) => PairColors[Math.Min(c.Id, c.Partner!.Id) % PairColors.Length];
}
