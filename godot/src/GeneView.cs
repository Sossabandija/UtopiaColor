using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// La forma de un gen con un símbolo por ser (como la rueda de color del original).
/// Disco: rueda de color. Polígono: la forma con sus esquinas. Línea: un histograma por especie.
/// Solo se muestran las especies en las que el gen muta (si no muta en ninguna, todas).
/// </summary>
public partial class GeneView : Control
{
    const int MaxSymbolsPerSpecies = 2500;
    const int LineBins = 30;
    static ImageTexture? wheel;

    Simulation? sim;
    GeneDef? gene;
    /// <summary>Especie con madrigueras de un solo color que se está mostrando (vista de madrigueras), o null.</summary>
    SpeciesDef? burrowSpecies;

    public Creature? Selected { get; set; }

    internal void SetSimulation(Simulation s)
    {
        sim = s;
        gene = s.Genes.Count > 0 ? s.Genes[0] : null;
        burrowSpecies = null;
        wheel ??= BuildWheel(256);
        QueueRedraw();
    }

    public void SetGene(int index)
    {
        if (sim == null || index < 0 || index >= sim.Genes.Count) return;
        gene = sim.Genes[index];
        burrowSpecies = null;
        QueueRedraw();
    }

    /// <summary>La primera especie con madrigueras de un solo color medido en un gen de disco, o null.</summary>
    public static SpeciesDef? ColorBurrowSpecies(Simulation s) =>
        s.Species.FirstOrDefault(sp => sp.BurrowColorGeneIndex >= 0 && s.Genes[sp.BurrowColorGeneIndex].Space is DiskSpace);

    /// <summary>Vista de madrigueras: la rueda de color con los colores que deja entrar cada madriguera.</summary>
    public void ShowBurrows()
    {
        if (sim == null || ColorBurrowSpecies(sim) is not { } sp) return;
        burrowSpecies = sp;
        gene = sim.Genes[sp.BurrowColorGeneIndex];
        QueueRedraw();
    }

    public override void _Draw()
    {
        var size = Size;
        DrawRect(new Rect2(Vector2.Zero, size), Palette.PlotBg);
        if (sim == null || gene == null)
        {
            DrawString(Palette.Font, new Vector2(10, 24), "Esta configuración no tiene genes.", HorizontalAlignment.Left, -1, 14, Palette.TextDim);
            return;
        }

        var shown = SpeciesShown();
        float legendHeight = 24;
        float side = Math.Min(size.X, size.Y - legendHeight);
        var center = new Vector2(size.X / 2, side / 2);
        float radius = side / 2 - 18;

        if (burrowSpecies != null)
        {
            DrawBurrowMap(burrowSpecies, center, radius);
            return;
        }
        switch (gene.Space)
        {
            case DiskSpace:
                DrawDisk(center, radius, shown);
                break;
            case PolygonSpace { Sides: 2 } line:
                DrawLineGene(line, new Rect2(10, 8, size.X - 20, size.Y - legendHeight - 16), shown);
                break;
            case PolygonSpace polygon:
                DrawPolygonGene(polygon, center, radius, shown);
                break;
        }
        DrawLegend(new Vector2(10, size.Y - 8), shown);
    }

    /// <summary>Índices de las especies a mostrar, de la más numerosa a la menos (las raras quedan encima).</summary>
    List<int> SpeciesShown()
    {
        var mutating = sim!.Species.Where(sp => sp.Mutation[gene!.Index] != null).Select(sp => sp.Index).ToList();
        if (mutating.Count == 0) mutating = sim.Species.Select(sp => sp.Index).ToList();
        return mutating.OrderByDescending(sim.Population).ToList();
    }

    Vector2 ToScreen(Vec2 p, Vector2 center, float radius) => center + new Vector2((float)p.X, (float)p.Y) * radius;

    void DrawDisk(Vector2 center, float radius, List<int> shown)
    {
        DrawTextureRect(wheel!, new Rect2(center - new Vector2(radius, radius), new Vector2(radius * 2, radius * 2)), false, new Color(0.85f, 0.85f, 0.85f));
        DrawArc(center, radius, 0, Mathf.Tau, 96, new Color(1, 1, 1, 0.5f), 1.5f, true);
        // Sobre la rueda clara, los símbolos van oscuros.
        DrawSymbols(center, radius, shown, s => Palette.ForSpecies(s).Darkened(0.55f));
    }

    /// <summary>
    /// Vista de madrigueras de un solo color (burrows.maxColorDistance): sobre la rueda, la especie que las usa en tenue y,
    /// por cada madriguera con color, un círculo con los colores que deja entrar centrado en su color (más grande mientras
    /// más ocupada). Las que no tienen color (vacías, o se les acabó con colorLockDays) dejan entrar a cualquiera: solo se
    /// cuentan. Si el ser seleccionado tiene madriguera, la suya va en amarillo.
    /// </summary>
    void DrawBurrowMap(SpeciesDef sp, Vector2 center, float radius)
    {
        DrawTextureRect(wheel!, new Rect2(center - new Vector2(radius, radius), new Vector2(radius * 2, radius * 2)), false, new Color(0.6f, 0.6f, 0.6f));
        DrawArc(center, radius, 0, Mathf.Tau, 96, new Color(1, 1, 1, 0.5f), 1.5f, true);
        DrawSymbols(center, radius, [sp.Index], s => Palette.ForSpecies(s).Darkened(0.55f) with { A = 0.35f });

        float r = (float)sp.Config.Burrows!.MaxColorDistance!.Value * radius;
        int colored = 0, open = 0;
        foreach (var b in sim!.Burrows)
        {
            if (b.Species != sp.Index) continue;
            if (b.Color is not { } bc)
            {
                open++;
                continue;
            }
            colored++;
            var p = ToScreen(bc, center, radius);
            bool mine = Selected?.Burrow == b;
            DrawArc(p, r, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.8f), 3.2f, true);
            DrawArc(p, r, 0, Mathf.Tau, 48, mine ? new Color(1, 0.85f, 0.2f) : new Color(1, 1, 1, 0.9f), mine ? 2.2f : 1.4f, true);
            float dot = 3 + 2.5f * b.Claims / b.Capacity;
            DrawCircle(p, dot + 1.3f, Colors.Black);
            DrawCircle(p, dot, Palette.FromDisk(bc));
        }

        var font = Palette.Font;
        var pos = new Vector2(10, Size.Y - 8);
        DrawArc(pos + new Vector2(5, -5), 5, 0, Mathf.Tau, 16, Colors.White, 1.4f, true);
        string text = $"colores que entran · {colored} con color, {open} abiertas (entra cualquiera)";
        DrawString(font, pos + new Vector2(15, 0), text, HorizontalAlignment.Left, Size.X - 25, 13, Palette.TextDim);
    }

    static readonly Color ZoneFill = new(0.24f, 0.25f, 0.30f);
    static readonly Color ZoneEdge = new(1, 1, 1, 0.6f);

    /// <summary>La planta que usa este gen (de 3 esquinas) para dispersar sus semillas, o null.</summary>
    SpeciesDef? DispersalSpecies(PolygonSpace polygon) => polygon.Sides != 3 ? null
        : sim!.Species.FirstOrDefault(sp => sp.IsPlant && sp.DispersalGeneIndex == gene!.Index && sp.Plant.Dispersal != null);

    /// <summary>
    /// Gen de dispersión: dónde las plantas no se especializan y dónde sí, y en qué. Cada esquina se tiñe con el color de su
    /// modo hasta las líneas que separan las especializaciones (donde dos esquinas pesan igual: del centro al punto medio de
    /// cada lado). Encima, más oscura, la zona sin especialización: con zona básica (specializeAt = t), la zona real donde
    /// ninguna esquina pesa más que t (triángulo con t ≤ 0,5, hexágono con t &gt; 0,5), donde la planta suelta semillas básicas;
    /// sin ella (cada semilla sortea su modo con los pesos), un círculo donde ningún modo pasa del 50 %.
    /// Devuelve qué parte de las plantas está en cada zona: [sin especialización, esquina 0, 1, 2] (NaN si no hay plantas).
    /// </summary>
    double[] DrawDispersalZones(SpeciesDef sp, PolygonSpace polygon, Vector2 center, float radius)
    {
        var v = polygon.Vertices;
        var c = Simulation.TriangleCenter(polygon);
        Vec2 Mid(int k) => (v[k] + v[(k + 1) % 3]) * 0.5; // punto medio del lado k → k+1
        Vector2 S(Vec2 p) => ToScreen(p, center, radius);

        for (int k = 0; k < 3; k++)
            DrawColoredPolygon([S(v[k]), S(Mid(k)), S(c), S(Mid((k + 2) % 3))], Palette.Dispersal[k] with { A = 0.2f });

        double? t = sp.Plant.Dispersal!.SpecializeAt;
        double circle = Simulation.UnspecializedRadius(polygon); // ningún peso pasa de 0,5
        double linesFrom; // desde dónde van las líneas entre especializaciones: 0 = centro, 1 = punto medio del lado
        if (t is double at)
        {
            var zone = new List<Vec2>();
            if (at <= 0.5)
            {
                for (int k = 0; k < 3; k++) zone.Add(v[(k + 1) % 3] * at + v[(k + 2) % 3] * at + v[k] * (1 - 2 * at));
            }
            else
            {
                for (int i = 0; i < 3; i++)
                {
                    int j = (i + 1) % 3;
                    zone.Add(v[i] * at + v[j] * (1 - at));
                    zone.Add(v[i] * (1 - at) + v[j] * at);
                }
            }
            var pts = zone.Select(S).ToArray();
            DrawColoredPolygon(pts, ZoneFill);
            DrawPolyline([.. pts, pts[0]], ZoneEdge, 1.5f, true);
            linesFrom = Math.Clamp(6 * at - 2, 0, 1); // en esa línea el peso mayor va de 1/3 (centro) a 1/2 (punto medio)
        }
        else
        {
            DrawCircle(S(c), (float)(circle * radius), ZoneFill);
            DrawArc(S(c), (float)(circle * radius), 0, Mathf.Tau, 64, ZoneEdge, 1.5f, true);
            linesFrom = 0.5;
        }
        for (int k = 0; k < 3; k++)
            if (linesFrom < 1) DrawLine(S(c + (Mid(k) - c) * linesFrom), S(Mid(k)), ZoneEdge, 1.5f, true);

        // Qué parte de las plantas (ya caídas) está en cada zona (las mismas que mide planta_mode_* en los CSV).
        var counts = new double[4];
        int total = 0;
        foreach (var p in sim!.Creatures)
        {
            if (p.Species != sp.Index || !p.Landed) continue;
            total++;
            counts[sim.DispersalZone(p) + 1]++;
        }
        for (int k = 0; k < 4; k++) counts[k] = total > 0 ? counts[k] / total : double.NaN;
        return counts;
    }

    /// <summary>Arriba a la izquierda: qué parte de las plantas está sin especialización y cuál en cada especialización.</summary>
    void DrawDispersalKey(SpeciesDef sp, double[] shares)
    {
        var font = Palette.Font;
        string Pct(double f) => double.IsNaN(f) ? "—" : $"{100 * f:0}%";
        bool basic = sp.Plant.Dispersal!.SpecializeAt != null;

        var icon = new Vector2(16, 11);
        if (basic)
        {
            var box = new Rect2(icon - new Vector2(6, 6), new Vector2(12, 12));
            DrawRect(box, ZoneFill);
            DrawRect(box, ZoneEdge, false, 1.5f);
        }
        else
        {
            DrawCircle(icon, 6, ZoneFill);
            DrawArc(icon, 6, 0, Mathf.Tau, 20, ZoneEdge, 1.5f, true);
        }
        string what = basic ? $"sin especialización (semilla básica): {Pct(shares[0])}"
                            : $"sin especialización: {Pct(shares[0])} · ningún modo pasa del 50%";
        DrawString(font, new Vector2(28, 16), what, HorizontalAlignment.Left, Size.X - 32, 13, Palette.TextDim);

        float x = 10, y = 35;
        const string head = "especializadas:";
        DrawString(font, new Vector2(x, y), head, HorizontalAlignment.Left, -1, 13, Palette.TextDim);
        x += font.GetStringSize(head, HorizontalAlignment.Left, -1, 13).X + 10;
        var names = gene!.Config.VertexNames;
        for (int k = 0; k < 3; k++)
        {
            DrawRect(new Rect2(x, y - 10, 10, 10), Palette.Dispersal[k]);
            string text = $"{names?[k] ?? $"esquina {k + 1}"} {Pct(shares[k + 1])}";
            DrawString(font, new Vector2(x + 14, y), text, HorizontalAlignment.Left, -1, 13, Palette.Dispersal[k]);
            x += 26 + font.GetStringSize(text, HorizontalAlignment.Left, -1, 13).X;
        }
    }

    void DrawPolygonGene(PolygonSpace polygon, Vector2 center, float radius, List<int> shown)
    {
        var verts = polygon.Vertices.Select(v => ToScreen(v, center, radius)).ToArray();
        DrawColoredPolygon(verts, new Color(0.16f, 0.17f, 0.21f));
        var dispersal = DispersalSpecies(polygon);
        double[]? shares = dispersal != null ? DrawDispersalZones(dispersal, polygon, center, radius) : null;
        DrawPolyline([.. verts, verts[0]], new Color(1, 1, 1, 0.6f), 1.5f, true);
        var names = gene!.Config.VertexNames;
        for (int i = 0; i < verts.Length; i++)
        {
            string text = names?[i] ?? (i + 1).ToString();
            var label = verts[i] + (verts[i] - center).Normalized() * 12;
            float w = Palette.Font.GetStringSize(text, HorizontalAlignment.Left, -1, 13).X;
            float x = Math.Clamp(label.X - w / 2, 2, Size.X - w - 2);
            var color = dispersal != null ? Palette.Dispersal[i] : Palette.TextDim; // dispersión: cada esquina con el color de su modo
            DrawString(Palette.Font, new Vector2(x, label.Y + 5), text, HorizontalAlignment.Left, -1, 13, color);
        }
        DrawSymbols(center, radius, shown, Palette.ForSpecies);
        if (dispersal != null) DrawDispersalKey(dispersal, shares!);
    }

    void DrawSymbols(Vector2 center, float radius, List<int> shown, Func<int, Color> colorOf)
    {
        int g = gene!.Index;
        // Genética diploide: primero los alelos ocultos, como puntos tenues debajo de los símbolos.
        foreach (int s in shown)
        {
            if (sim!.Species[s].Config.Diploid == null) continue;
            int stride = Math.Max(1, sim.Population(s) / MaxSymbolsPerSpecies);
            int k = 0;
            var faint = colorOf(s) with { A = 0.45f };
            foreach (var c in sim.Creatures)
            {
                if (c.Species != s || k++ % stride != 0 || c.Alleles is not { } al) continue;
                int h = Allele.Hidden(al[2 * g], al[2 * g + 1]);
                if (h >= 0) DrawCircle(ToScreen(al[2 * g + h].Value, center, radius), 1.6f, faint);
            }
        }
        foreach (int s in shown)
        {
            int stride = Math.Max(1, sim!.Population(s) / MaxSymbolsPerSpecies);
            int k = 0;
            var color = colorOf(s);
            foreach (var c in sim.Creatures)
            {
                if (c.Species != s || k++ % stride != 0) continue;
                DrawSymbol(s, ToScreen(c.Genes[g], center, radius), color);
            }
        }
        if (Selected is { } sel)
        {
            var p = ToScreen(sel.Genes[g], center, radius);
            // Su alelo oculto: un anillo fino unido a lo que expresa.
            if (sel.Alleles is { } al && Allele.Hidden(al[2 * g], al[2 * g + 1]) is >= 0 and var h)
            {
                var q = ToScreen(al[2 * g + h].Value, center, radius);
                DrawDashedLine(p, q, new Color(1, 1, 1, 0.7f), 1.2f, 4);
                DrawArc(q, 5, 0, Mathf.Tau, 16, new Color(1, 1, 1, 0.8f), 1.2f, true);
            }
            DrawArc(p, 8, 0, Mathf.Tau, 20, Colors.White, 2.5f, true);
            DrawArc(p, 10.5f, 0, Mathf.Tau, 20, Colors.Black, 1.5f, true);
        }
    }

    /// <summary>Símbolos del original: planta X, herbívoro cuadrado, carnívoro círculo.</summary>
    void DrawSymbol(int species, Vector2 p, Color color, float r = 3.5f)
    {
        switch (species % 4)
        {
            case 0:
                DrawLine(p + new Vector2(-r, -r), p + new Vector2(r, r), color, 1.2f);
                DrawLine(p + new Vector2(-r, r), p + new Vector2(r, -r), color, 1.2f);
                break;
            case 1:
                DrawRect(new Rect2(p - new Vector2(r, r), new Vector2(2 * r, 2 * r)), color, false, 1.2f);
                break;
            case 2:
                DrawArc(p, r, 0, Mathf.Tau, 10, color, 1.2f);
                break;
            default:
                DrawPolyline([p + new Vector2(0, -r), p + new Vector2(r, r), p + new Vector2(-r, r), p + new Vector2(0, -r)], color, 1.2f);
                break;
        }
    }

    void DrawLineGene(PolygonSpace line, Rect2 area, List<int> shown)
    {
        var font = Palette.Font;
        int g = gene!.Index;
        float axisY = area.End.Y - 14;
        float rowHeight = Math.Min(90, (axisY - area.Position.Y) / Math.Max(1, shown.Count));
        float binWidth = area.Size.X / LineBins;

        for (int r = 0; r < shown.Count; r++)
        {
            int s = shown[r];
            var bins = new int[LineBins];
            var hiddenBins = new int[LineBins]; // genética diploide: dónde están los alelos ocultos
            bool diploid = sim!.Species[s].Config.Diploid != null;
            double sum = 0;
            int n = 0;
            foreach (var c in sim.Creatures)
            {
                if (c.Species != s) continue;
                double v = line.LinePosition(c.Genes[g]);
                bins[Math.Min(LineBins - 1, (int)(v * LineBins))]++;
                sum += v;
                n++;
                if (c.Alleles is { } al && Allele.Hidden(al[2 * g], al[2 * g + 1]) is >= 0 and var h)
                    hiddenBins[Math.Min(LineBins - 1, (int)(line.LinePosition(al[2 * g + h].Value) * LineBins))]++;
            }
            float top = area.Position.Y + r * rowHeight;
            float barMax = rowHeight - 24;
            int peak = Math.Max(1, bins.Max());
            var color = Palette.ForSpecies(s);
            for (int b = 0; b < LineBins; b++)
            {
                float h = barMax * bins[b] / peak;
                DrawRect(new Rect2(area.Position.X + b * binWidth, top + rowHeight - 4 - h, binWidth - 1, h), color);
            }
            if (diploid)
            {
                // Alelos ocultos: contorno tenue con la misma escala.
                var faint = new Color(1, 1, 1, 0.55f);
                for (int b = 0; b < LineBins; b++)
                {
                    if (hiddenBins[b] == 0) continue;
                    float h = barMax * Math.Min(hiddenBins[b], peak) / peak;
                    DrawRect(new Rect2(area.Position.X + b * binWidth, top + rowHeight - 4 - h, binWidth - 1, h), faint, false, 1);
                }
            }
            string mean = n > 0 ? $"media {sum / n:0.00}" : "sin individuos";
            DrawString(font, new Vector2(area.Position.X, top + 14), $"{sim.Species[s].Name}: {mean}", HorizontalAlignment.Left, -1, 13, color);
            if (n > 0)
            {
                float mx = area.Position.X + (float)(sum / n) * area.Size.X;
                DrawLine(new Vector2(mx, top + 18), new Vector2(mx, top + rowHeight - 4), Colors.White, 1.5f);
            }
            if (Selected is { } sel && sel.Species == s)
            {
                float sx = area.Position.X + (float)line.LinePosition(sel.Genes[g]) * area.Size.X;
                DrawColoredPolygon([new(sx, top + rowHeight - 2), new(sx - 6, top + rowHeight + 8), new(sx + 6, top + rowHeight + 8)], Colors.White);
            }
        }

        DrawLine(new Vector2(area.Position.X, axisY), new Vector2(area.End.X, axisY), Palette.TextDim, 1);
        bool isStage = sim!.Species.Any(sp => sp.StageGeneIndex == g);
        bool isDiet = sim.Species.Any(sp => sp.DietGeneIndex == g);
        var (left, right) = isStage ? ("0 = temprano", "1 = tardío") : isDiet ? ("0 = folívoro", "1 = frugívoro") : ("0", "1");
        DrawString(font, new Vector2(area.Position.X, axisY + 14), left, HorizontalAlignment.Left, -1, 12, Palette.TextDim);
        DrawString(font, new Vector2(area.Position.X, axisY + 14), right, HorizontalAlignment.Right, area.Size.X, 12, Palette.TextDim);
    }

    void DrawLegend(Vector2 pos, List<int> shown)
    {
        float x = pos.X;
        foreach (int s in shown.OrderBy(i => i))
        {
            DrawSymbol(s, new Vector2(x + 5, pos.Y - 5), Palette.ForSpecies(s), 4.5f);
            string text = sim!.Species[s].Name;
            DrawString(Palette.Font, new Vector2(x + 15, pos.Y), text, HorizontalAlignment.Left, -1, 13, Palette.ForSpecies(s));
            x += 30 + Palette.Font.GetStringSize(text, HorizontalAlignment.Left, -1, 13).X;
        }
    }

    static ImageTexture BuildWheel(int n)
    {
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int px = 0; px < n; px++)
        {
            for (int py = 0; py < n; py++)
            {
                double x = (px + 0.5) / n * 2 - 1, y = (py + 0.5) / n * 2 - 1;
                img.SetPixel(px, py, x * x + y * y > 1 ? new Color(0, 0, 0, 0) : Palette.FromDisk(new Vec2(x, y)));
            }
        }
        return ImageTexture.CreateFromImage(img);
    }
}
