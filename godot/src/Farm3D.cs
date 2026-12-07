using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// La granja en 3D: el granero (<see cref="Meshes3D.Barn"/>), los surcos (tierra oscura con camellones de este a oeste, que
/// siguen el terreno), las cercas (un poste en cada esquina y al medio de cada tramo, con dos travesaños que siguen el
/// terreno), los comederos (un cajón que se llena según las porciones que le quedan), los bebederos (siempre con agua),
/// mientras el jugador lleva cercas o mantiene C, el tramo que pondría (transparente) o sacaría (rojo), y con la azada en la
/// mano, el borde de la casilla donde haría (blanco) o desharía (rojo) un surco. Los surcos, cercas, comederos y bebederos
/// son una sola malla que se arma de nuevo cuando cambian
/// (<see cref="Simulation.FarmVersion"/>), en coordenadas del mapa y repetida en las 3 × 3 copias del toro (la niebla tapa
/// las lejanas); la comida, otra que se arma cuando cambia lo que queda en algún comedero.
/// </summary>
public partial class Farm3D : Node3D
{
    static readonly Color Rail = new(0.62f, 0.43f, 0.24f);
    static readonly Color Post = new(0.40f, 0.26f, 0.13f);
    static readonly Color Inside = new(0.15f, 0.10f, 0.06f);
    static readonly Color FeedColor = new(0.93f, 0.80f, 0.35f);
    static readonly Color Water = new(0.30f, 0.60f, 1.00f);
    static readonly Color Placing = new(1, 1, 1, 0.45f);
    static readonly Color Removing = new(1, 0.25f, 0.2f, 0.7f);
    const float PostHeight = 0.56f;
    static readonly float[] RailHeights = [0.22f, 0.44f];
    const float BoxHeight = 0.24f;      // comedero y bebedero
    const float FeedMaxHeight = 0.19f;
    const float RidgeHeight = 0.07f;    // camellones de los surcos
    const int FurrowSamples = 4;        // puntos por lado de la casilla donde los surcos siguen el terreno

    readonly MeshInstance3D[] fences = new MeshInstance3D[9];
    readonly MeshInstance3D[] feed = new MeshInstance3D[9];
    MeshInstance3D barn = null!, ghost = null!, furrowGhost = null!;
    StandardMaterial3D ghostMaterial = null!, furrowGhostMaterial = null!;
    ((int, int) Tile, bool Removes)? furrowGhostShown;
    int version = -1;
    long feedSignature = -1;
    (FenceEdge Edge, bool Removes)? ghostShown;
    World3D world = null!;
    Simulation sim = null!;

    public void Setup(GameSession session, World3D w)
    {
        world = w;
        sim = session.Sim;
        float width = (float)(sim.Map.Width * World3D.UnitsPerPx);
        for (int i = 0; i < 9; i++)
        {
            var offset = new Vector3((i % 3 - 1) * width, 0, (i / 3 - 1) * width);
            fences[i] = new MeshInstance3D { MaterialOverride = Meshes3D.Material, Position = offset };
            feed[i] = new MeshInstance3D { MaterialOverride = Meshes3D.Material, Position = offset };
            AddChild(fences[i]);
            AddChild(feed[i]);
        }
        barn = new MeshInstance3D { Mesh = Meshes3D.Barn(), MaterialOverride = Meshes3D.Material };
        AddChild(barn);
        ghostMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            NoDepthTest = false,
        };
        ghost = new MeshInstance3D { MaterialOverride = ghostMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        AddChild(ghost);
        furrowGhostMaterial = (StandardMaterial3D)ghostMaterial.Duplicate();
        furrowGhost = new MeshInstance3D { MaterialOverride = furrowGhostMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        AddChild(furrowGhost);
    }

    public void Sync(GameSession session)
    {
        if (sim.FarmVersion != version)
        {
            version = sim.FarmVersion;
            SetMesh(fences, BuildFences());
            feedSignature = -1;
        }
        long signature = 17;
        foreach (var f in sim.Feeders) signature = signature * 31 + f.Feed;
        if (signature != feedSignature)
        {
            feedSignature = signature;
            SetMesh(feed, BuildFeed());
        }

        // El granero, en la copia más cercana: con la base en el suelo de su centro (sus cimientos tapan la pendiente).
        double t = sim.Map.TileSize, cx = (session.Barn.X + 0.5 * GameSession.BarnTiles) * t, cy = (session.Barn.Y + 0.5 * GameSession.BarnTiles) * t;
        barn.Position = new Vector3((float)(cx * World3D.UnitsPerPx), world.GroundY(cx, cy), (float)(cy * World3D.UnitsPerPx)) +
                        world.CopyOffset(cx, cy);

        SyncFurrowGhost(session);

        // El tramo que pondría o sacaría C.
        ghost.Visible = session.ShowFenceTarget;
        if (!ghost.Visible) return;
        var edge = session.FenceTarget;
        bool removes = session.FenceTargetRemoves;
        if (ghostShown != (edge, removes))
        {
            ghostShown = (edge, removes);
            var (a, b) = sim.EdgeEnds(edge);
            var builder = new Meshes3D.Builder();
            AddFence(builder, At(a.X, a.Y), At((a.X + b.X) / 2, (a.Y + b.Y) / 2), At(b.X, b.Y), posts: [true, true, true]);
            ghost.Mesh = builder.Build();
            ghostMaterial.AlbedoColor = removes ? Removing : Placing;
        }
        var (ga, gb) = sim.EdgeEnds(edge);
        ghost.Position = world.CopyOffset((ga.X + gb.X) / 2, (ga.Y + gb.Y) / 2) + new Vector3(0, removes ? 0.01f : 0, 0);
    }

    /// <summary>Con la azada en la mano: el borde de la casilla que trabajaría, sobre el terreno.</summary>
    void SyncFurrowGhost(GameSession session)
    {
        furrowGhost.Visible = session.ShowFurrowTarget;
        if (!furrowGhost.Visible) return;
        var tile = session.FurrowTarget;
        bool removes = session.FurrowTargetRemoves;
        double t = sim.Map.TileSize, x0 = tile.X * t, y0 = tile.Y * t;
        if (furrowGhostShown != (tile, removes))
        {
            furrowGhostShown = (tile, removes);
            var b = new Meshes3D.Builder();
            var lift = new Vector3(0, 0.05f, 0);
            for (int i = 0; i < FurrowSamples; i++)
            {
                double f0 = (double)i / FurrowSamples, f1 = (double)(i + 1) / FurrowSamples;
                foreach (var (a, c) in new[]
                         {
                             (At(x0 + f0 * t, y0), At(x0 + f1 * t, y0)), (At(x0 + f0 * t, y0 + t), At(x0 + f1 * t, y0 + t)),
                             (At(x0, y0 + f0 * t), At(x0, y0 + f1 * t)), (At(x0 + t, y0 + f0 * t), At(x0 + t, y0 + f1 * t)),
                         })
                    b.Add(Meshes3D.Box, Meshes3D.Segment(a + lift, c + lift, 0.05f, 0.07f), Colors.White);
            }
            furrowGhost.Mesh = b.Build();
            furrowGhostMaterial.AlbedoColor = removes ? Removing : new Color(1, 1, 1, 0.7f);
        }
        furrowGhost.Position = world.CopyOffset(x0 + t / 2, y0 + t / 2);
    }

    static void SetMesh(MeshInstance3D[] copies, ArrayMesh? mesh)
    {
        foreach (var copy in copies)
        {
            copy.Mesh = mesh;
            copy.Visible = mesh != null;
        }
    }

    /// <summary>Un punto del mapa (px) en el suelo, sin dar la vuelta al toro.</summary>
    Vector3 At(double x, double y) => new((float)(x * World3D.UnitsPerPx), world.GroundY(x, y), (float)(y * World3D.UnitsPerPx));

    /// <summary>Los surcos, las cercas, los comederos y los bebederos (null si no hay nada).</summary>
    ArrayMesh? BuildFences()
    {
        if (sim.FenceCount == 0 && sim.Feeders.Count == 0 && sim.Troughs.Count == 0 && sim.FurrowCount == 0) return null;
        var b = new Meshes3D.Builder();
        foreach (var (tx, ty) in sim.Furrows()) AddFurrow(b, tx, ty);
        var corners = new HashSet<(int, int)>(); // un solo poste en cada esquina, aunque lleguen varios tramos
        foreach (var e in sim.Fences)
        {
            var (a, z) = sim.EdgeEnds(e);
            var start = (e.X, e.Y);
            var end = e.Vertical ? (e.X, e.Y + 1) : (e.X + 1, e.Y);
            AddFence(b, At(a.X, a.Y), At((a.X + z.X) / 2, (a.Y + z.Y) / 2), At(z.X, z.Y),
                posts: [corners.Add(Wrapped(start)), true, corners.Add(Wrapped(end))]);
        }
        foreach (var f in sim.Feeders) AddOpenBox(b, At(f.X, f.Y));
        foreach (var t in sim.Troughs)
        {
            var at = At(t.X, t.Y);
            AddOpenBox(b, at);
            b.Add(Meshes3D.Box, Meshes3D.T(at + new Vector3(0, BoxHeight - 0.06f, 0), new(0.48f, 0.02f, 0.28f)), Water);
        }
        return b.Build();
    }

    (int, int) Wrapped((int X, int Y) corner) => (corner.X % sim.Map.Size, corner.Y % sim.Map.Size);

    /// <summary>La comida de cada comedero: una caja que sube según lo que le queda (null si están todos vacíos).</summary>
    ArrayMesh? BuildFeed()
    {
        var b = new Meshes3D.Builder();
        bool any = false;
        foreach (var f in sim.Feeders)
        {
            float fill = sim.MaxFeed > 0 ? (float)f.Feed / sim.MaxFeed : 0;
            if (fill <= 0) continue;
            any = true;
            float h = Math.Max(fill, 0.02f) * FeedMaxHeight;
            b.Add(Meshes3D.Box, Meshes3D.T(At(f.X, f.Y) + new Vector3(0, 0.04f + h / 2, 0), new(0.48f, h, 0.28f)), FeedColor);
        }
        return any ? b.Build() : null;
    }

    /// <summary>Un tramo de cerca de <paramref name="a"/> a <paramref name="c"/> pasando por <paramref name="mid"/>: postes donde dice <paramref name="posts"/> y dos travesaños.</summary>
    static void AddFence(Meshes3D.Builder b, Vector3 a, Vector3 mid, Vector3 c, bool[] posts)
    {
        var points = new[] { a, mid, c };
        for (int i = 0; i < 3; i++)
            if (posts[i])
                b.Add(Meshes3D.Box, Meshes3D.T(points[i] + new Vector3(0, PostHeight / 2, 0), new(0.09f, PostHeight, 0.09f)), Post);
        foreach (float y in RailHeights)
        {
            var up = new Vector3(0, y, 0);
            b.Add(Meshes3D.Box, Meshes3D.Segment(a + up, mid + up, 0.05f, 0.05f), Rail);
            b.Add(Meshes3D.Box, Meshes3D.Segment(mid + up, c + up, 0.05f, 0.05f), Rail);
        }
    }

    /// <summary>
    /// El surco de la casilla (tx, ty): franjas de tierra oscura y, entre ellas, camellones más claros, de oeste a este, en
    /// tramos que siguen el terreno.
    /// </summary>
    void AddFurrow(Meshes3D.Builder b, int tx, int ty)
    {
        double t = sim.Map.TileSize, x0 = (tx + 0.03) * t, width = 0.94 * t;
        float strip = (float)(t / FurrowView.Ridges * World3D.UnitsPerPx);
        for (int r = 0; r < FurrowView.Ridges; r++)
        {
            double y = (ty + (r + 0.5) / FurrowView.Ridges) * t;
            for (int i = 0; i < FurrowSamples; i++)
            {
                var a = At(x0 + width * i / FurrowSamples, y);
                var c = At(x0 + width * (i + 1) / FurrowSamples, y);
                b.Add(Meshes3D.Box, Meshes3D.Segment(a + new Vector3(0, 0.012f, 0), c + new Vector3(0, 0.012f, 0), 0.02f, strip * 0.96f),
                    Palette.FurrowSoil with { A = 1 });
                b.Add(Meshes3D.Box, Meshes3D.Segment(a + new Vector3(0, RidgeHeight / 2, 0), c + new Vector3(0, RidgeHeight / 2, 0),
                    RidgeHeight, strip * 0.4f), Palette.FurrowRidge);
            }
        }
    }

    /// <summary>Un cajón abierto de 0,56 × 0,36 (fondo y cuatro paredes), con la base en <paramref name="at"/>.</summary>
    static void AddOpenBox(Meshes3D.Builder b, Vector3 at)
    {
        const float w = 0.56f, d = 0.36f, wall = 0.04f;
        b.Add(Meshes3D.Box, Meshes3D.T(at + new Vector3(0, 0.02f, 0), new(w, 0.04f, d)), Inside);
        var up = new Vector3(0, BoxHeight / 2, 0);
        b.Add(Meshes3D.Box, Meshes3D.T(at + up + new Vector3(0, 0, (d - wall) / 2), new(w, BoxHeight, wall)), Post);
        b.Add(Meshes3D.Box, Meshes3D.T(at + up - new Vector3(0, 0, (d - wall) / 2), new(w, BoxHeight, wall)), Post);
        b.Add(Meshes3D.Box, Meshes3D.T(at + up + new Vector3((w - wall) / 2, 0, 0), new(wall, BoxHeight, d)), Post);
        b.Add(Meshes3D.Box, Meshes3D.T(at + up - new Vector3((w - wall) / 2, 0, 0), new(wall, BoxHeight, d)), Post);
    }
}
