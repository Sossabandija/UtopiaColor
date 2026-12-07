using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// La granja en 2D: el granero, las cercas (con un poste en cada esquina), los comederos (con cuánto les queda), los
/// bebederos, el tramo que pondría (blanco) o sacaría (rojo) C, la casilla donde la azada haría (blanco) o desharía (rojo)
/// un surco, un anillo rosado en cada hija de cruza (en el lugar de cruza de su surco), una marca en cada animal
/// domesticado y sus parejas. Los surcos van debajo de los seres (<see cref="FurrowView"/>). Se dibuja en coordenadas del
/// mundo, en la copia del toro más cercana a la cámara.
/// </summary>
public partial class PenView : Node2D
{
    static readonly Color Fence = new(0.62f, 0.43f, 0.24f);
    static readonly Color Post = new(0.40f, 0.26f, 0.13f);
    static readonly Color FeedColor = new(0.93f, 0.80f, 0.35f);
    static readonly Color Empty = new(0.15f, 0.10f, 0.06f);
    static readonly Color Water = new(0.30f, 0.60f, 1.00f);
    static readonly Color BarnRed = new(0.66f, 0.17f, 0.13f);
    static readonly Color BarnRoof = new(0.32f, 0.27f, 0.26f);
    static readonly Color Trim = new(0.93f, 0.91f, 0.86f);

    public GameSession? Session { get; set; }
    public WorldView? View { get; set; }
    /// <summary>El conejo que el jugador eligió para formar una pareja (null si ninguno).</summary>
    public Creature? Chosen { get; set; }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Session is not { } session || View is not { } view) return;
        var sim = session.Sim;
        float px = 1f / view.Camera.Zoom.X; // 1 pixel de pantalla en unidades del mundo
        var cam = view.Camera.Position;
        var half = GetViewportRect().Size / (2 * view.Camera.Zoom.X);
        bool Visible(Vector2 at, float margin = 0) => Math.Abs(at.X - cam.X) <= half.X + margin && Math.Abs(at.Y - cam.Y) <= half.Y + margin;
        float tile = (float)sim.Map.TileSize;

        DrawBarn(session, view, tile);

        // Las cercas: cada tramo, con un poste en cada punta y al medio.
        foreach (var e in sim.Fences)
        {
            var (a, b) = sim.EdgeEnds(e);
            var mid = view.NearCamera((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            if (!Visible(mid, tile)) continue;
            DrawEdge(mid, e.Vertical, tile, Fence, Post, px);
        }
        if (session.ShowFenceTarget)
        {
            var e = session.FenceTarget;
            var (a, b) = sim.EdgeEnds(e);
            bool removes = session.FenceTargetRemoves;
            DrawEdge(view.NearCamera((a.X + b.X) / 2, (a.Y + b.Y) / 2), e.Vertical, tile,
                removes ? new Color(1, 0.25f, 0.2f, 0.8f) : new Color(1, 1, 1, 0.45f), removes ? new Color(0.7f, 0.1f, 0.1f, 0.8f) : new Color(1, 1, 1, 0.6f), px);
        }

        // La casilla que trabajaría la azada.
        if (session.ShowFurrowTarget)
        {
            var (tx, ty) = session.FurrowTarget;
            var center = view.NearCamera((tx + 0.5) * tile, (ty + 0.5) * tile);
            bool removes = session.FurrowTargetRemoves;
            var rect = new Rect2(center - new Vector2(tile, tile) / 2, new Vector2(tile, tile)).Grow(-4);
            DrawRect(rect, new Color(0, 0, 0, 0.5f), filled: false, width: Math.Max(7f, 4f * px));
            DrawRect(rect, removes ? new Color(1, 0.3f, 0.25f, 0.9f) : new Color(1, 1, 1, 0.75f), filled: false, width: Math.Max(4f, 2f * px));
        }

        // Las hijas de cruza, en el lugar de cruza de su surco.
        foreach (var c in sim.Creatures)
        {
            if (!c.InCrossSlot) continue;
            var at = view.NearCamera(c.X, c.Y);
            if (!Visible(at, tile)) continue;
            DrawArc(at, 22, 0, Mathf.Tau, 20, new Color(0, 0, 0, 0.45f), 4.5f * px, true);
            DrawArc(at, 22, 0, Mathf.Tau, 20, Palette.Cross, 2.5f * px, true);
        }

        // Comederos: una caja que se llena según las porciones que le quedan. Bebederos: siempre con agua.
        foreach (var f in sim.Feeders)
        {
            var at = view.NearCamera(f.X, f.Y);
            if (!Visible(at, tile)) continue;
            var box = new Rect2(at - new Vector2(28, 16), new Vector2(56, 32));
            DrawRect(box.Grow(3), Post);
            DrawRect(box, Empty);
            float fill = sim.MaxFeed > 0 ? (float)f.Feed / sim.MaxFeed : 0;
            if (fill > 0) DrawRect(new Rect2(box.Position + new Vector2(0, box.Size.Y * (1 - fill)), new Vector2(box.Size.X, box.Size.Y * fill)), FeedColor);
        }
        foreach (var t in sim.Troughs)
        {
            var at = view.NearCamera(t.X, t.Y);
            if (!Visible(at, tile)) continue;
            var tub = new Rect2(at - new Vector2(28, 16), new Vector2(56, 32));
            DrawRect(tub.Grow(3), Post);
            DrawRect(tub, Water);
        }

        // Los domesticados: un anillo dorado o, si tienen pareja, del color de su pareja y unidos por una línea.
        foreach (var c in sim.Creatures)
        {
            if (c.Partner is not { Captured: false } p || c.Id > p.Id) continue;
            Vector2 a = view.NearCamera(c.X, c.Y), b = view.NearCamera(p.X, p.Y);
            if (!Visible(a) && !Visible(b)) continue;
            DrawLine(a, b, new Color(0, 0, 0, 0.5f), 6 * px, true);
            DrawLine(a, b, Palette.PairColor(c), 3 * px, true);
        }
        foreach (var c in sim.Creatures)
        {
            if (!c.Domesticated) continue;
            var at = view.NearCamera(c.X, c.Y);
            if (!Visible(at)) continue;
            if (c.Partner != null) DrawArc(at, 26, 0, Mathf.Tau, 24, Palette.PairColor(c), 4f * px, true);
            else DrawArc(at, 26, 0, Mathf.Tau, 24, Palette.Tame, 2.5f * px, true);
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

    /// <summary>Un tramo de cerca con centro en <paramref name="mid"/>: la línea y tres postes.</summary>
    void DrawEdge(Vector2 mid, bool vertical, float tile, Color line, Color post, float px)
    {
        var along = vertical ? new Vector2(0, tile / 2) : new Vector2(tile / 2, 0);
        DrawLine(mid - along, mid + along, line, Math.Max(6f, 3f * px));
        foreach (var p in new[] { mid - along, mid, mid + along })
            DrawRect(new Rect2(p - new Vector2(7, 7), new Vector2(14, 14)), post);
    }

    /// <summary>El granero visto desde arriba: el techo a dos aguas (la cumbrera de norte a sur) y el portón al sur.</summary>
    void DrawBarn(GameSession session, WorldView view, float tile)
    {
        float side = GameSession.BarnTiles * tile, inset = 0.06f * tile;
        var center = view.NearCamera((session.Barn.X + 0.5 * GameSession.BarnTiles) * tile, (session.Barn.Y + 0.5 * GameSession.BarnTiles) * tile);
        var rect = new Rect2(center - new Vector2(side, side) / 2, new Vector2(side, side)).Grow(-inset);
        DrawRect(rect.Grow(6), new Color(0, 0, 0, 0.35f));
        DrawRect(new Rect2(rect.Position, new Vector2(rect.Size.X / 2, rect.Size.Y)), BarnRoof);
        DrawRect(new Rect2(rect.Position + new Vector2(rect.Size.X / 2, 0), new Vector2(rect.Size.X / 2, rect.Size.Y)), BarnRoof.Lightened(0.15f));
        DrawLine(new Vector2(center.X, rect.Position.Y), new Vector2(center.X, rect.End.Y), BarnRoof.Darkened(0.4f), 6);
        DrawRect(rect, BarnRed, filled: false, width: 10);
        var door = new Rect2(new Vector2(center.X - 0.22f * side, rect.End.Y - 8), new Vector2(0.44f * side, 16));
        DrawRect(door, BarnRed.Darkened(0.3f));
        DrawRect(door, Trim, filled: false, width: 4);
    }
}
