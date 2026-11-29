using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Los genes: un selector, qué es el gen elegido y cómo se reparte en cada especie (<see cref="GeneView"/>: la rueda de
/// color, la línea de la dieta como histograma, el triángulo de la dispersión, etc.), con los alelos ocultos en tenue. Con
/// madrigueras de un solo color, al final está la vista de madrigueras. <see cref="Selected"/> se marca con un anillo,
/// unido a su alelo oculto. Lo usan el visor (<see cref="Main"/>) y el menú de desarrollador del juego
/// (<see cref="GameHud"/>).
/// </summary>
public partial class GenePanel : VBoxContainer
{
    const string BurrowViewName = "madrigueras (rueda)";

    readonly OptionButton picker;
    readonly Label info;
    readonly GeneView view;
    Simulation? sim;

    /// <param name="nextKey">La tecla que pasa al gen siguiente, para la ayuda del selector.</param>
    public GenePanel(string nextKey)
    {
        AddThemeConstantOverride("separation", 6);
        var header = new HBoxContainer();
        AddChild(header);
        var title = new Label { Text = "Genes", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        title.AddThemeFontSizeOverride("font_size", 16);
        title.AddThemeColorOverride("font_color", Colors.White);
        header.AddChild(title);
        picker = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = $"Qué gen mostrar (tecla {nextKey} para pasar al siguiente)" };
        picker.ItemSelected += i => Show((int)i);
        header.AddChild(picker);
        info = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(0, 32) };
        info.AddThemeFontSizeOverride("font_size", 12);
        info.AddThemeColorOverride("font_color", Palette.TextDim);
        AddChild(info);
        // La vista ocupa todo el alto que sobre.
        view = new GeneView { CustomMinimumSize = new Vector2(0, 250), SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(view);
    }

    /// <summary>El ser que se marca (null: ninguno). Se dibuja de nuevo al cambiarlo.</summary>
    public Creature? Selected
    {
        get => view.Selected;
        set
        {
            view.Selected = value;
            view.QueueRedraw();
        }
    }

    /// <summary>Cuántas vistas hay (los genes y, si hay, la de madrigueras).</summary>
    public int Count => picker.ItemCount;

    /// <summary>Arma la lista de genes de esta simulación y muestra el primero.</summary>
    internal void Setup(Simulation s)
    {
        sim = s;
        view.SetSimulation(s);
        picker.Clear();
        foreach (var g in s.Genes) picker.AddItem($"{g.Name} ({ShapeName(g)})");
        if (GeneView.ColorBurrowSpecies(s) != null) picker.AddItem(BurrowViewName); // después de los genes
        if (s.Genes.Count > 0) Select(0);
    }

    /// <summary>Vuelve a dibujar con los datos de ahora.</summary>
    public void Refresh() => view.QueueRedraw();

    public void Select(int index)
    {
        if (index < 0 || index >= picker.ItemCount) return;
        picker.Select(index);
        Show(index);
    }

    /// <summary>Elige un gen por su nombre ("madrigueras": la vista de madrigueras). Devuelve false si no existe.</summary>
    public bool SelectByName(string name)
    {
        if (sim == null) return false;
        int g = sim.Genes.ToList().FindIndex(x => x.Name == name);
        if (g < 0 && name == "madrigueras" && GeneView.ColorBurrowSpecies(sim) != null) g = sim.Genes.Count;
        Select(g);
        return g >= 0;
    }

    /// <summary>Pasa al gen siguiente (después del último, vuelve al primero).</summary>
    public void Next()
    {
        if (picker.ItemCount > 0) Select((picker.Selected + 1) % picker.ItemCount);
    }

    void Show(int index)
    {
        if (sim == null) return;
        if (index == sim.Genes.Count && GeneView.ColorBurrowSpecies(sim) is { } bsp)
        {
            var bc = bsp.Config.Burrows!;
            view.ShowBurrows();
            info.Text = $"Madrigueras de {bsp.Name} de un solo color: el primero que entra le fija su color y solo entran " +
                        $"los que estén a {bc.MaxColorDistance:0.##} o menos de él" +
                        (bc.ColorLockDays is double d ? $", por {d:0.##} día(s)." : ", hasta que queda vacía.") +
                        $" Cada círculo es una (el punto, más grande mientras más ocupada). En tenue, cada {bsp.Name}.";
            return;
        }
        if (index < 0 || index >= sim.Genes.Count) return;
        view.SetGene(index);
        var g = sim.Genes[index];
        var mutating = sim.Species.Where(sp => sp.Mutation[g.Index] != null).Select(sp => sp.Name).ToList();
        string rule = g.Config.Boundary switch
        {
            BoundaryRule.Reject => "borde que rechaza (empuja hacia adentro)",
            BoundaryRule.Reflect => "borde que rebota (neutral)",
            _ => "borde pegajoso (atrapa en las esquinas)",
        };
        var diploid = sim.Species.Where(sp => sp.Config.Diploid != null).Select(sp => sp.Name).ToList();
        info.Text = $"{g.Name}: {ShapeName(g)}, {rule}. " +
                    (mutating.Count > 0 ? $"Muta en: {string.Join(", ", mutating)}." : "No muta en ninguna especie.") +
                    (diploid.Count > 0 ? $" Puntos tenues: alelos ocultos ({string.Join(", ", diploid)})." : "");
    }

    static string ShapeName(GeneDef g) => g.Space switch
    {
        DiskSpace => "rueda",
        PolygonSpace { Sides: 2 } => "línea",
        PolygonSpace { Sides: 3 } => "triángulo",
        PolygonSpace { Sides: 4 } => "cuadrado",
        PolygonSpace p => $"{p.Sides} lados",
        _ => "?",
    };
}
