using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>Colores compartidos por todas las vistas.</summary>
static class Palette
{
    /// <summary>Color de cada especie en gráficos y bordes (los del original: verde, azul, rojo).</summary>
    static readonly Color[] SpeciesColors =
    [
        new(0.15f, 0.85f, 0.25f),
        new(0.30f, 0.55f, 1.00f),
        new(1.00f, 0.25f, 0.20f),
        new(1.00f, 0.80f, 0.10f),
        new(0.80f, 0.35f, 1.00f),
        new(0.10f, 0.90f, 0.90f),
    ];

    /// <summary>Colores de las necesidades, como en la ficha del original.</summary>
    public static readonly Color[] Needs =
    [
        new(0.59f, 0.39f, 0.20f),
        new(0.15f, 0.35f, 1.00f),
        new(1.00f, 0.00f, 1.00f),
        new(0.50f, 1.00f, 0.00f),
        new(1.00f, 0.00f, 0.00f),
        new(1.00f, 0.74f, 0.47f),
    ];

    public static readonly Color PanelBg = new(0.09f, 0.10f, 0.12f, 0.96f);
    public static readonly Color PlotBg = new(0.05f, 0.06f, 0.08f);
    public static readonly Color Grid = new(1f, 1f, 1f, 0.08f);
    public static readonly Color TextDim = new(0.70f, 0.72f, 0.76f);
    public static readonly Color Danger = new(1.00f, 0.40f, 0.35f);
    /// <summary>Modos de dispersión: fruto, viento, abrojo (mismo orden que las esquinas del gen).</summary>
    public static readonly Color[] Dispersal = [new(1.00f, 0.42f, 0.25f), new(0.55f, 0.85f, 1.00f), new(0.88f, 0.78f, 0.40f)];
    /// <summary>La cosecha recién empieza (verde pálido); al madurar toma el color de <see cref="Crop"/>.</summary>
    public static readonly Color CropUnripe = new(0.80f, 0.88f, 0.60f);

    /// <summary>Color de la cosecha madura: frutillas rojas, trigo dorado, hortaliza verde.</summary>
    public static Color Crop(HarvestKind kind) => kind switch
    {
        HarvestKind.Strawberries => new(0.86f, 0.10f, 0.14f),
        HarvestKind.Wheat => new(0.93f, 0.74f, 0.30f),
        HarvestKind.Vegetable => new(0.24f, 0.78f, 0.22f),
        _ => Colors.White,
    };
    /// <summary>Madrigueras: el hoyo vacío y el borde de tierra; se llenan con el color de su especie según el cupo usado.</summary>
    public static readonly Color BurrowHole = new(0.10f, 0.07f, 0.05f);
    public static readonly Color BurrowRim = new(0.92f, 0.80f, 0.55f);
    /// <summary>Ruina de una madriguera derrumbada (relleno, semitransparente) y tierra revuelta (casilla con lugar extra).</summary>
    public static readonly Color Ruin = new(0.55f, 0.42f, 0.28f, 0.55f);
    public static readonly Color Tilled = new(0.40f, 0.26f, 0.12f);
    /// <summary>Bosques (world.forest): el suelo del bosque, las copas de los árboles (relleno y borde) y los arbustos.</summary>
    public static readonly Color ForestFloor = new(0.10f, 0.30f, 0.12f);
    public static readonly Color TreeTop = new(0.13f, 0.30f, 0.14f, 0.85f);
    public static readonly Color TreeRim = new(0.06f, 0.15f, 0.07f, 0.85f);
    public static readonly Color Bush = new(0.50f, 0.64f, 0.20f);
    public static readonly Color BushRim = new(0.24f, 0.32f, 0.08f);
    /// <summary>Malla de suelo (world.fertility), por <see cref="UtopiaSim.Soil"/>: estéril, cultivable, fértil. Para gráficos y leyenda.</summary>
    public static readonly Color[] Soil = [new(0.70f, 0.70f, 0.72f), new(0.90f, 0.72f, 0.35f), new(0.35f, 0.82f, 0.30f)];

    public static string SoilName(UtopiaSim.Soil s) => s switch
    {
        UtopiaSim.Soil.Fertile => "fértil",
        UtopiaSim.Soil.Cultivable => "cultivable",
        _ => "estéril",
    };

    // Colores del terreno del original, de lo más bajo a lo más alto: arena gris, arena, pasto, bosque, roca y nieve.
    static readonly Color[] GroundColors =
    [
        new(150 / 255f, 135 / 255f, 120 / 255f), new(150 / 255f, 135 / 255f, 120 / 255f), new(237 / 255f, 219 / 255f, 199 / 255f),
        new(121 / 255f, 212 / 255f, 85 / 255f), new(41 / 255f, 163 / 255f, 61 / 255f), new(153 / 255f, 153 / 255f, 153 / 255f),
        new(124 / 255f, 138 / 255f, 156 / 255f), new(1f, 1f, 1f), new(1f, 1f, 1f),
    ];

    /// <summary>Color del terreno a una altura (0 = lo más bajo, 1 = world.elevationFactor), como en el original.</summary>
    public static Color Ground(double height)
    {
        double e = Math.Clamp(height, 0, 1);
        e = Math.Max(0, -0.1 + e * 1.1); // el mismo ajuste del original, para más arena
        double fac = e * (GroundColors.Length - 1 - 0.001);
        int k = (int)fac;
        return GroundColors[k].Lerp(GroundColors[k + 1], (float)(fac - k));
    }

    public static Color ForSpecies(int index) => SpeciesColors[index % SpeciesColors.Length];

    /// <summary>Los surcos: la tierra trabajada y sus camellones.</summary>
    public static readonly Color FurrowSoil = new(0.27f, 0.18f, 0.11f, 0.85f);
    public static readonly Color FurrowRidge = new(0.45f, 0.31f, 0.18f);

    /// <summary>El anillo de una planta en el lugar de cruza de su surco (una hija de cruza).</summary>
    public static readonly Color Cross = new(0.95f, 0.50f, 0.90f, 0.9f);
    /// <summary>Dormir: las burbujas sobre un animal dormido y el "zZ" de las cuevas.</summary>
    public static readonly Color Sleep = new(0.80f, 0.85f, 1.00f);

    /// <summary>El anillo de un animal domesticado (del jugador) sin pareja.</summary>
    public static readonly Color Tame = new(1.00f, 0.86f, 0.35f, 0.9f);

    static readonly Color[] PairColors =
    [
        new(1.00f, 0.35f, 0.75f), new(0.30f, 0.90f, 1.00f), new(1.00f, 0.55f, 0.15f),
        new(0.55f, 1.00f, 0.30f), new(0.70f, 0.50f, 1.00f), new(1.00f, 0.30f, 0.30f),
    ];

    /// <summary>El color de la pareja de <paramref name="c"/> (el mismo para los dos), según el menor de sus números.</summary>
    public static Color PairColor(Creature c) => PairColors[Math.Min(c.Id, c.Partner!.Id) % PairColors.Length];

    /// <summary>Color de un punto de un gen de disco (la rueda de color).</summary>
    public static Color FromDisk(Vec2 p)
    {
        var (r, g, b) = ColorUtil.DiskToRgb(p);
        return new Color((float)r, (float)g, (float)b);
    }

    /// <summary>El primer gen con forma de disco (normalmente "color"), o null.</summary>
    public static GeneDef? ColorGene(Simulation sim) =>
        sim.Genes.FirstOrDefault(g => g.Name == "color" && g.Space is DiskSpace)
        ?? sim.Genes.FirstOrDefault(g => g.Space is DiskSpace);

    /// <summary>Color con el que se dibuja un ser: su gen de color, o el de su especie si no hay.</summary>
    public static Color ForCreature(Creature c, GeneDef? colorGene) =>
        colorGene == null ? ForSpecies(c.Species) : FromDisk(c.Genes[colorGene.Index]);

    public static Font Font => ThemeDB.FallbackFont;

    public static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
