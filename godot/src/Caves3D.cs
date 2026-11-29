using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Las cuevas de hibernación en 3D: una roca grande con la entrada oscura y, encima, cuántos duermen adentro ("zZ 12"). Cada
/// una se pone en la copia del toro más cercana al foco.
/// </summary>
public partial class Caves3D : Node3D
{
    readonly List<(Cave Cave, MeshInstance3D Rock, Label3D Label)> caves = [];
    Simulation? built;

    public void Sync(Simulation sim, World3D world)
    {
        if (built != sim) Build(sim, world);
        foreach (var (cave, rock, label) in caves)
        {
            rock.Position = world.CopyOffset(cave.X, cave.Y) +
                new Vector3((float)(cave.X * World3D.UnitsPerPx), world.GroundY(cave.X, cave.Y), (float)(cave.Y * World3D.UnitsPerPx));
            int sleeping = cave.Sleepers.Count;
            label.Visible = sleeping > 0;
            if (sleeping > 0) label.Text = $"zZ {sleeping}";
        }
    }

    void Build(Simulation sim, World3D world)
    {
        foreach (var (_, rock, _) in caves) rock.QueueFree();
        caves.Clear();
        built = sim;
        var mesh = Meshes3D.Cave();
        foreach (var cave in sim.Caves)
        {
            var rock = new MeshInstance3D { Mesh = mesh, MaterialOverride = Meshes3D.Material };
            AddChild(rock);
            var label = new Label3D
            {
                Position = new Vector3(0, 1.5f, 0),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FontSize = 48,
                PixelSize = 0.01f,
                OutlineSize = 12,
                Modulate = new Color(0.85f, 0.9f, 1f),
                Visible = false,
            };
            rock.AddChild(label);
            caves.Add((cave, rock, label));
        }
    }
}
