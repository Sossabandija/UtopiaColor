using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Las cuevas de hibernación en 3D: una roca grande con la entrada oscura y, encima, cuántos duermen adentro ("zZ 12"). Las
/// madrigueras y arbustos donde alguno hiberna (hibernation.places, Simulation.Dens) llevan solo el "zZ". Cada uno se pone
/// en la copia del toro más cercana al foco.
/// </summary>
public partial class Caves3D : Node3D
{
    readonly List<(Cave Cave, MeshInstance3D Rock, Label3D Label)> caves = [];
    readonly List<Label3D> denLabels = []; // se reusan: los lugares cambian cada invierno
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
        int k = 0;
        foreach (var den in sim.Dens)
        {
            int sleeping = den.Sleepers.Count;
            if (sleeping == 0) continue;
            if (k == denLabels.Count)
            {
                var added = NewLabel(36);
                AddChild(added);
                denLabels.Add(added);
            }
            var label = denLabels[k++];
            label.Position = world.CopyOffset(den.X, den.Y) +
                new Vector3((float)(den.X * World3D.UnitsPerPx), world.GroundY(den.X, den.Y) + 0.9f, (float)(den.Y * World3D.UnitsPerPx));
            label.Text = sleeping > 1 ? $"zZ {sleeping}" : "zZ";
            label.Visible = true;
        }
        for (; k < denLabels.Count; k++) denLabels[k].Visible = false;
    }

    static Label3D NewLabel(int fontSize) => new()
    {
        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
        FontSize = fontSize,
        PixelSize = 0.01f,
        OutlineSize = 12,
        Modulate = new Color(0.85f, 0.9f, 1f),
        Visible = false,
    };

    void Build(Simulation sim, World3D world)
    {
        foreach (var (_, rock, _) in caves) rock.QueueFree();
        caves.Clear();
        foreach (var label in denLabels) label.QueueFree();
        denLabels.Clear();
        built = sim;
        var mesh = Meshes3D.Cave();
        foreach (var cave in sim.Caves)
        {
            var rock = new MeshInstance3D { Mesh = mesh, MaterialOverride = Meshes3D.Material };
            AddChild(rock);
            var label = NewLabel(48);
            label.Position = new Vector3(0, 1.5f, 0);
            rock.AddChild(label);
            caves.Add((cave, rock, label));
        }
    }
}
