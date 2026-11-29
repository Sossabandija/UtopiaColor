using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// El corral en 3D: una cerca de postes (uno cada media casilla) con dos travesaños que siguen el terreno, el comedero (un
/// cajón que se llena según las porciones que le quedan) y el bebedero (siempre con agua). Se arma la primera vez que hay
/// corral y se pone en la copia del toro más cercana al foco.
/// </summary>
public partial class Pen3D : Node3D
{
    static readonly Color Rail = new(0.62f, 0.43f, 0.24f);
    static readonly Color Post = new(0.40f, 0.26f, 0.13f);
    static readonly Color Inside = new(0.15f, 0.10f, 0.06f);
    static readonly Color FeedColor = new(0.93f, 0.80f, 0.35f);
    static readonly Color Water = new(0.30f, 0.60f, 1.00f);
    const float PostHeight = 0.56f;
    static readonly float[] RailHeights = [0.22f, 0.44f];
    const float BoxHeight = 0.24f;      // comedero y bebedero
    const float FeedMaxHeight = 0.19f;

    MeshInstance3D? fence;
    MeshInstance3D feed = null!;

    public void Sync(Simulation sim, World3D world)
    {
        if (sim.Pen is not { } pen) return;
        if (fence == null) Build(sim, pen, world);
        Position = world.CopyOffset(pen.CenterX, pen.CenterY);
        float fill = pen.Config.MaxFeed > 0 ? (float)pen.Feed / pen.Config.MaxFeed : 0;
        feed.Visible = fill > 0;
        feed.Scale = new Vector3(1, Math.Max(fill, 0.001f) * FeedMaxHeight, 1);
    }

    void Build(Simulation sim, Pen pen, World3D world)
    {
        const float s = World3D.UnitsPerPx;
        // Un punto del corral, a (dx, dy) px de su centro: en el suelo, en coordenadas del mapa sin dar la vuelta al toro.
        Vector3 At(double dx, double dy)
        {
            double x = pen.CenterX + dx, y = pen.CenterY + dy;
            return new Vector3((float)(x * s), world.GroundY(x, y), (float)(y * s));
        }

        var b = new Meshes3D.Builder();
        double h = pen.HalfSide;
        int n = 2 * pen.Config.SizeTiles; // postes cada media casilla
        var posts = new List<Vector3>();
        for (int k = 0; k < n; k++) posts.Add(At(-h + k * 2 * h / n, -h));
        for (int k = 0; k < n; k++) posts.Add(At(h, -h + k * 2 * h / n));
        for (int k = 0; k < n; k++) posts.Add(At(h - k * 2 * h / n, h));
        for (int k = 0; k < n; k++) posts.Add(At(-h, h - k * 2 * h / n));
        for (int i = 0; i < posts.Count; i++)
        {
            var p = posts[i];
            b.Add(Meshes3D.Box, Meshes3D.T(p + new Vector3(0, PostHeight / 2, 0), new(0.09f, PostHeight, 0.09f)), Post);
            var next = posts[(i + 1) % posts.Count];
            foreach (float y in RailHeights)
                b.Add(Meshes3D.Box, Meshes3D.Segment(p + new Vector3(0, y, 0), next + new Vector3(0, y, 0), 0.05f, 0.05f), Rail);
        }

        // El comedero y el bebedero: cajones abiertos. Feeder y Trough están en [0, ancho): se miden desde el centro.
        var feeder = At(sim.Map.Delta(pen.Feeder.X - pen.CenterX), sim.Map.Delta(pen.Feeder.Y - pen.CenterY));
        var trough = At(sim.Map.Delta(pen.Trough.X - pen.CenterX), sim.Map.Delta(pen.Trough.Y - pen.CenterY));
        AddOpenBox(b, feeder);
        AddOpenBox(b, trough);
        b.Add(Meshes3D.Box, Meshes3D.T(trough + new Vector3(0, BoxHeight - 0.06f, 0), new(0.48f, 0.02f, 0.28f)), Water);

        fence = new MeshInstance3D { Mesh = b.Build(), MaterialOverride = Meshes3D.Material };
        AddChild(fence);
        // La comida: una caja de 1 de alto que se escala según lo que queda.
        feed = new MeshInstance3D
        {
            Mesh = new Meshes3D.Builder().Add(Meshes3D.Box, Meshes3D.T(new(0, 0.5f, 0), new(0.48f, 1, 0.28f)), FeedColor).Build(),
            MaterialOverride = Meshes3D.Material,
            Position = feeder + new Vector3(0, 0.04f, 0),
        };
        AddChild(feed);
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
