using UtopiaSim;

namespace UtopiaViewer;

/// <summary>Lo que se junta en los sacos: una cosecha (frutillas, trigo, hortaliza) o semillas.</summary>
public enum ItemKind { Strawberries, Wheat, Vegetable, Seeds }

/// <summary>Las herramientas de la barra: la hoz (cosechar) y la azada (hacer surcos; se compra en el granero).</summary>
public enum Tool { None, Sickle, Hoe }

/// <summary>
/// Un montón en un saco: cosas iguales, del mismo tipo y clones exactos de la misma planta (<see cref="Genome"/>). Recuerda
/// la planta de donde salió: su color, y la planta que nace de sus semillas (un clon exacto).
/// </summary>
public sealed class ItemStack
{
    public ItemStack(ItemKind kind, HarvestKind crop, Genome genome, bool hybrid)
    {
        Kind = kind;
        Crop = crop;
        Genome = genome;
        Hybrid = hybrid;
    }

    public ItemKind Kind { get; }
    /// <summary>Qué cosecha da la planta de donde salió (para las semillas: qué dará la planta que nazca).</summary>
    public HarvestKind Crop { get; }
    public Genome Genome { get; }
    /// <summary>¿Es de una planta híbrida (una hija de cruza de un surco, o de su linaje)? Su nombre lo dice.</summary>
    public bool Hybrid { get; }
    public int Count { get; internal set; }
    /// <summary>Lo que paga el granero por todo el montón (las cosechas valen según lo madura que estaban; las semillas, 0).</summary>
    public double Value { get; internal set; }

    public bool IsSeeds => Kind == ItemKind.Seeds;

    public bool Matches(ItemKind kind, Genome genome) => Kind == kind && Genome.Equals(genome);

    /// <summary>"hortaliza", "frutillas", "semillas de trigo"... y, de una planta híbrida, "(cruza)".</summary>
    public string Name => Hybrid ? $"{BaseName} (cruza)" : BaseName;

    string BaseName => Kind switch
    {
        ItemKind.Strawberries => "frutillas",
        ItemKind.Wheat => "trigo",
        ItemKind.Vegetable => Count == 1 ? "hortaliza" : "hortalizas",
        _ => Crop switch
        {
            HarvestKind.Strawberries => "semillas de frutilla",
            HarvestKind.Wheat => "semillas de trigo",
            _ => "semillas de hortaliza",
        },
    };

    /// <summary>Cuatro cifras que resumen su genética: dos montones con la misma son (casi seguro) clones.</summary>
    public string Fingerprint => (Genome.GetHashCode() & 0xFFFF).ToString("X4");
}

/// <summary>
/// Lo que lleva el jugador para la granja: la barra de herramientas (<see cref="ToolSlots"/> espacios; parte con la hoz en
/// el primero) y los sacos: <see cref="Sacks"/> para cosechas o semillas, más un espacio extra solo para semillas. Cada saco
/// junta un solo montón, de hasta <see cref="SackSize"/> cosas iguales: del mismo tipo y clones exactos de la misma planta.
/// Como en la naturaleza no hay dos plantas iguales, cada cosecha silvestre ocupa su propio saco; lo que sale de plantas
/// sembradas de una misma semilla (clones) sí se junta.
/// </summary>
public sealed class Inventory
{
    public const int Sacks = 3;
    public const int SackSize = 20;
    public const int ToolSlots = 3;
    /// <summary>El espacio extra, solo para semillas: el último.</summary>
    public const int SeedSlot = Sacks;
    public const int Slots = Sacks + 1;

    readonly ItemStack?[] slots = new ItemStack?[Slots];
    readonly Tool[] hotbar = [Tool.Sickle, Tool.None, Tool.None];

    /// <summary>El montón del espacio <paramref name="slot"/> (0-2 los sacos, 3 el de semillas), o null si está vacío.</summary>
    public ItemStack? this[int slot] => slots[slot];

    public Tool ToolAt(int slot) => hotbar[slot];

    /// <summary>¿Tiene esa herramienta en la barra?</summary>
    public bool Has(Tool tool) => hotbar.Contains(tool);

    /// <summary>Pone <paramref name="tool"/> en el primer espacio libre de la barra; devuelve cuál (-1 si no hay lugar).</summary>
    public int AddTool(Tool tool)
    {
        int slot = Array.IndexOf(hotbar, Tool.None);
        if (slot >= 0) hotbar[slot] = tool;
        return slot;
    }

    /// <summary>En qué espacio de la barra está <paramref name="tool"/> (-1 si no la tiene).</summary>
    public int SlotOf(Tool tool) => Array.IndexOf(hotbar, tool);

    /// <summary>Qué herramienta tiene en la mano (el espacio elegido de la barra).</summary>
    public int SelectedTool { get; set; }

    public Tool InHand => hotbar[SelectedTool];

    /// <summary>Dónde iría una cosa: el montón igual que tiene lugar, o un espacio vacío (las semillas, primero el suyo); -1 si no cabe.</summary>
    public int SlotFor(ItemKind kind, Genome genome)
    {
        for (int i = 0; i < Slots; i++)
            if (slots[i] is { } s && s.Matches(kind, genome) && s.Count < SackSize) return i;
        if (kind == ItemKind.Seeds && slots[SeedSlot] == null) return SeedSlot;
        for (int i = 0; i < Sacks; i++)
            if (slots[i] == null) return i;
        return -1;
    }

    /// <summary>Guarda una cosa que vale <paramref name="value"/> (<paramref name="hybrid"/>: de una planta híbrida); false si no cabe.</summary>
    public bool Add(ItemKind kind, HarvestKind crop, Genome genome, double value = 0, bool hybrid = false)
    {
        int slot = SlotFor(kind, genome);
        if (slot < 0) return false;
        var stack = slots[slot] ??= new ItemStack(kind, crop, genome, hybrid);
        stack.Count++;
        stack.Value += value;
        return true;
    }

    /// <summary>Lo que vale toda la cosecha que lleva.</summary>
    public double CropValue => slots.Where(s => s is { IsSeeds: false }).Sum(s => s!.Value);

    public bool HasCrops => slots.Any(s => s is { IsSeeds: false });

    /// <summary>Saca toda la cosecha (para venderla); devuelve lo que vale.</summary>
    public double TakeCrops()
    {
        double value = CropValue;
        for (int i = 0; i < Slots; i++)
            if (slots[i] is { IsSeeds: false }) slots[i] = null;
        return value;
    }

    /// <summary>Tira el montón de <paramref name="slot"/>.</summary>
    public void Discard(int slot) => slots[slot] = null;

    /// <summary>Saca una semilla del montón de <paramref name="slot"/> (que tiene que ser de semillas).</summary>
    public Genome TakeSeed(int slot)
    {
        var stack = slots[slot] is { IsSeeds: true } s ? s : throw new InvalidOperationException("Ahí no hay semillas.");
        if (--stack.Count == 0) slots[slot] = null;
        return stack.Genome;
    }

    /// <summary>El espacio con semillas que se plantan con V: <paramref name="preferred"/> si tiene semillas; si no, el de semillas o el primer saco con semillas (-1 si no hay).</summary>
    public int SeedSlotToPlant(int preferred)
    {
        if (preferred is >= 0 and < Slots && slots[preferred] is { IsSeeds: true }) return preferred;
        if (slots[SeedSlot] != null) return SeedSlot;
        for (int i = 0; i < Sacks; i++)
            if (slots[i] is { IsSeeds: true }) return i;
        return -1;
    }

    /// <summary>Lo que hay en los sacos, corto, en una o dos líneas ("" si están vacíos).</summary>
    public string Summary
    {
        get
        {
            if (slots.All(s => s == null)) return "";
            static string Short(ItemStack? s) => s == null ? "—" : $"{(s.IsSeeds ? "semillas" : s.Name)} ×{s.Count}";
            string sacks = "Sacos: " + string.Join(" · ", slots.Take(Sacks).Select(Short));
            return slots[SeedSlot] is { } seeds ? $"{sacks}\nEspacio de semillas: {seeds.Name} ×{seeds.Count}" : sacks;
        }
    }
}
