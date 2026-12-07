using Godot;

namespace UtopiaViewer;

/// <summary>
/// Un espacio de la barra de herramientas: su número, la herramienta dibujada (la hoz: hoja curva y mango; la azada: mango
/// largo y una hoja plana que cuelga en la punta) y un borde dorado si es la que se tiene en la mano.
/// </summary>
public partial class ToolSlotView : Control
{
    static readonly Color Background = new(0.10f, 0.11f, 0.14f, 0.88f);
    static readonly Color Border = new(1, 1, 1, 0.25f);
    static readonly Color SelectedBorder = new(1.0f, 0.82f, 0.35f);
    static readonly Color Blade = new(0.85f, 0.88f, 0.92f);
    static readonly Color Handle = new(0.55f, 0.36f, 0.18f);

    public ToolSlotView(Inventory items, int slot)
    {
        Items = items;
        Slot = slot;
        CustomMinimumSize = new Vector2(58, 58);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    Inventory Items { get; }
    int Slot { get; }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        var rect = new Rect2(Vector2.Zero, Size);
        bool selected = Items.SelectedTool == Slot;
        DrawRect(rect, Background);
        DrawRect(rect.Grow(-1), selected ? SelectedBorder : Border, filled: false, width: selected ? 3 : 1.5f);
        DrawString(Palette.Font, new Vector2(6, 16), (Slot + 1).ToString(), HorizontalAlignment.Left, -1, 13,
            selected ? SelectedBorder : Palette.TextDim);
        switch (Items.ToolAt(Slot))
        {
            case Tool.Sickle: DrawSickle(rect.GetCenter() + new Vector2(2, 3)); break;
            case Tool.Hoe: DrawHoe(rect.GetCenter() + new Vector2(1, 4)); break;
        }
    }

    /// <summary>La azada: el mango en diagonal y, en su punta de arriba, la hoja plana que cuelga hacia abajo.</summary>
    void DrawHoe(Vector2 c)
    {
        var top = c + new Vector2(8, -13);
        DrawLine(c + new Vector2(-14, 14), top, Handle, 4, true);                                   // mango
        Vector2[] blade = [top + new Vector2(-2, -3), top + new Vector2(10, -3), top + new Vector2(10, 9), top + new Vector2(4, 9)];
        DrawColoredPolygon(blade, Blade);                                                           // hoja
        DrawLine(blade[2], blade[3], Blade.Lightened(0.4f), 2, true);                               // filo
    }

    /// <summary>La hoz: una hoja en media luna, que sube desde el mango y se curva hacia la derecha, y el mango hacia abajo.</summary>
    void DrawSickle(Vector2 c)
    {
        var center = c + new Vector2(4, -3);
        const float radius = 11, from = Mathf.Pi * 0.95f, to = Mathf.Pi * 1.95f;
        var start = center + radius * Vector2.FromAngle(from);
        DrawLine(start + new Vector2(1, 1), start + new Vector2(-5, 15), Handle, 5, true);   // mango
        DrawArc(center, radius, from, to, 16, Blade, 4.5f, true);                           // hoja
        DrawArc(center, radius - 2.5f, from + 0.15f, to - 0.25f, 12, Blade.Lightened(0.4f), 1.2f, true); // filo
    }
}
