using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Las marcas del juego en 3D, encima del mundo: el anillo del conejo al alcance (blanco si se puede atrapar, gris si está
/// en su madriguera), el de la planta al alcance (verde claro; dorado si tiene la cosecha madura), uno rosado en cada hija de
/// cruza (en el lugar de cruza de su surco), el de cada domesticado (dorado o, si tiene pareja, del color de su pareja), una línea entre los dos
/// de cada pareja, el elegido para formar una pareja (marcas que giran a su alrededor) y los conejos que lleva el jugador,
/// asomados en su canasto. Las mismas marcas que PlayerView y PenView dibujan en 2D. Los anillos se inclinan como el terreno
/// y las líneas lo siguen, para que no queden enterrados en las pendientes.
/// </summary>
public partial class GameMarks3D : Node3D
{
    static readonly Color CannotCatch = new(0.6f, 0.6f, 0.6f);
    static readonly Color PlantRing = new(0.62f, 0.95f, 0.55f);
    static readonly Color RipeRing = new(1f, 0.82f, 0.25f);
    const float PlantTargetRing = 0.5f;
    const float Lift = 0.03f;           // los anillos, apenas sobre el suelo
    const float TargetRing = 0.75f;
    const float TameRing = 0.55f;
    const float CrossRing = 0.4f;
    const float ChosenRadius = 0.42f;
    const int ChosenDashes = 8;
    const float CarriedLength = 0.15f;

    InstanceLayer3D rings = null!, bars = null!, carried = null!;
    World3D world = null!;

    public void Setup(World3D world)
    {
        this.world = world;
        rings = new InstanceLayer3D(this, Meshes3D.Ring(), colors: true, world.Bounds, shadows: false, Meshes3D.Unshaded);
        bars = new InstanceLayer3D(this, Meshes3D.Cube(), colors: true, world.Bounds, shadows: false, Meshes3D.Unshaded);
        carried = new InstanceLayer3D(this, Meshes3D.Rabbit(), colors: true, world.Bounds, material: Meshes3D.Spotted, custom: true);
    }

    /// <summary>Pone las marcas de este cuadro. <paramref name="player"/> es dónde está el jugador (mirando hacia su +X).</summary>
    public void Sync(GameSession session, World3D world, Transform3D player)
    {
        var sim = session.Sim;
        rings.Begin();
        bars.Begin();
        if (session.Target is { } target && world.Locate(target, out var t))
            Ring(t, TargetRing, sim.CanCapture(target) ? Colors.White : CannotCatch);
        if (session.PlantTarget is { } plant && world.Locate(plant, out var pt))
            Ring(pt, PlantTargetRing, sim.IsRipe(plant) ? RipeRing : PlantRing);

        foreach (var c in sim.Creatures)
        {
            if (c.InCrossSlot && world.Locate(c, out var cross)) Ring(cross, CrossRing, Palette.Cross);
            if (!c.Domesticated || !world.Locate(c, out var at)) continue;
            Ring(at, TameRing, c.Partner != null ? Palette.PairColor(c) : Palette.Tame);
            // La línea de cada pareja, una vez (desde el de menor número) y si el otro no está en la bolsa.
            if (c.Partner is { Captured: false } p && c.Id < p.Id)
            {
                world.Locate(p, out var other);
                Bar(at, other, Palette.PairColor(c));
            }
        }

        // El elegido: marcas en círculo que giran.
        if (session.Chosen is { } chosen && world.Locate(chosen, out var ch))
        {
            float turn = Time.GetTicksMsec() / 600f;
            for (int i = 0; i < ChosenDashes; i++)
            {
                float a = turn + i * Mathf.Tau / ChosenDashes;
                var at = OnGround(ch + new Vector3(ChosenRadius * Mathf.Cos(a), 0, ChosenRadius * Mathf.Sin(a)), 0.06f);
                bars.Add(at, a + Mathf.Pi / 2, new Vector3(0.14f, 0.03f, 0.05f), Colors.White);
            }
        }
        rings.End();
        bars.End();

        // Los que lleva: en el canasto de la espalda, mirando hacia atrás, con la cabeza y las orejas afuera.
        carried.Begin();
        var bag = session.Bag;
        var forward = player.Basis.X;
        float back = Mathf.Atan2(forward.Z, forward.X) + Mathf.Pi;
        for (int i = 0; i < bag.Count; i++)
        {
            var local = new Vector3(-0.27f, 0.62f, (i - (bag.Count - 1) / 2f) * 0.085f);
            carried.Add(player * local, back, new Vector3(CarriedLength, CarriedLength, CarriedLength),
                Palette.ForCreature(bag[i], session.ColorGene), World3D.Spots(bag[i], session.ColorGene));
        }
        carried.End();
    }

    /// <summary>Un anillo en el suelo bajo <paramref name="at"/>, inclinado como el terreno.</summary>
    void Ring(Vector3 at, float diameter, Color color)
    {
        const float s = World3D.UnitsPerPx, e = 10; // px
        double x = at.X / s, y = at.Z / s;
        float slopeX = (world.GroundY(x + e, y) - world.GroundY(x - e, y)) / (2 * e * s);
        float slopeZ = (world.GroundY(x, y + e) - world.GroundY(x, y - e)) / (2 * e * s);
        var up = new Vector3(-slopeX, 1, -slopeZ).Normalized();
        var right = (Vector3.Right - up * up.X).Normalized();
        var basis = new Basis(right * diameter, up * diameter, right.Cross(up) * diameter);
        rings.Add(new Transform3D(basis, OnGround(at, 0) + up * Lift), color);
    }

    /// <summary>El punto del suelo bajo <paramref name="at"/>, <paramref name="lift"/> más arriba.</summary>
    Vector3 OnGround(Vector3 at, float lift) =>
        new(at.X, world.GroundY(at.X / World3D.UnitsPerPx, at.Z / World3D.UnitsPerPx) + lift, at.Z);

    /// <summary>Una línea de <paramref name="from"/> a <paramref name="to"/>, a ras del suelo, en tramos que siguen el terreno.</summary>
    void Bar(Vector3 from, Vector3 to, Color color)
    {
        const int pieces = 6;
        if (new Vector2(to.X - from.X, to.Z - from.Z).Length() < 0.01f) return;
        var a = OnGround(from, 0.06f);
        for (int i = 1; i <= pieces; i++)
        {
            var b = OnGround(from.Lerp(to, (float)i / pieces), 0.06f);
            bars.Add(Meshes3D.Segment(a, b, 0.025f, 0.04f), color);
            a = b;
        }
    }
}
