using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Los gráficos en el tiempo: un selector, la escala log y el gráfico (<see cref="TimeSeriesChart"/>). Cuáles hay depende de
/// las especies y genes de la simulación (<see cref="Setup"/>), y se dibujan con lo que anotan <see cref="PopulationHistory"/>
/// y <see cref="MetricsHistory"/>. Lo usan el visor (<see cref="Main"/>) y el menú de desarrollador del juego
/// (<see cref="GameHud"/>).
/// </summary>
public partial class ChartPanel : VBoxContainer
{
    readonly List<(string Label, Action Refresh)> chartDefs = [];
    readonly TimeSeriesChart chart;
    readonly OptionButton chartPicker;
    PopulationHistory history = new();
    MetricsHistory metricsHistory = new();

    /// <param name="nextKey">La tecla que pasa al gráfico siguiente, para la ayuda del selector.</param>
    public ChartPanel(string nextKey, float chartHeight = 170)
    {
        AddThemeConstantOverride("separation", 6);
        chart = new TimeSeriesChart { CustomMinimumSize = new Vector2(0, chartHeight) };
        var header = new HBoxContainer();
        AddChild(header);
        chartPicker = new OptionButton
        {
            FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TooltipText = $"Qué gráfico mostrar (tecla {nextKey} para pasar al siguiente)",
        };
        chartPicker.ItemSelected += _ => Refresh();
        header.AddChild(chartPicker);
        var logToggle = new CheckBox { Text = "escala log", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        logToggle.Toggled += on =>
        {
            chart.LogScale = on;
            Refresh();
        };
        header.AddChild(logToggle);
        AddChild(chart);
    }

    static readonly Color BirthColor = new(0.92f, 0.92f, 0.92f);
    static readonly Dictionary<DeathCause, (string Name, Color Color)> DeathStyle = new()
    {
        [DeathCause.Starved] = ("de hambre", new Color(0.85f, 0.6f, 0.3f)),
        [DeathCause.Dehydrated] = ("de sed", new Color(0.35f, 0.6f, 1f)),
        [DeathCause.Eaten] = ("comidos", new Color(1f, 0.3f, 0.3f)),
        [DeathCause.Crowded] = ("sin espacio", new Color(0.55f, 0.55f, 0.6f)),
        [DeathCause.Seedling] = ("como brote", new Color(0.55f, 0.85f, 0.35f)),
        [DeathCause.Drowned] = ("ahogadas", new Color(0.3f, 0.45f, 0.9f)),
        [DeathCause.Withered] = ("marchitas (estación)", new Color(0.75f, 0.5f, 0.2f)),
        [DeathCause.OldAge] = ("de viejas", new Color(0.6f, 0.4f, 0.65f)),
        [DeathCause.Trampled] = ("pisadas", new Color(0.5f, 0.35f, 0.25f)),
        [DeathCause.Displaced] = ("desplazadas (brote)", new Color(0.3f, 0.7f, 0.6f)),
    };

    /// <summary>
    /// Arma la lista de gráficos disponibles para esta simulación (depende de sus especies y genes), con lo que anotan
    /// <paramref name="population"/> y <paramref name="metrics"/>. Si ya había uno elegido, sigue en el mismo número.
    /// </summary>
    internal void Setup(Simulation s, PopulationHistory population, MetricsHistory metrics)
    {
        history = population;
        metricsHistory = metrics;
        int previous = chartPicker.Selected;
        chartDefs.Clear();

        chartDefs.Add(("Población", () => chart.SetData(history.Days, s.Species.Select(sp =>
            new ChartSeries(PopulationLegend(s, sp), Palette.ForSpecies(sp.Index), history.Counts[sp.Index])).ToList())));

        foreach (var sp in s.Species.Where(sp => s.PreySpeciesOf(sp.Index).Count > 0))
        {
            string n = sp.Name;
            chartDefs.Add(($"Comida a la vista: {n}", () => chart.SetData(metricsHistory.Days,
            [
                Curve("ve", Palette.TextDim, metricsHistory.Get($"{n}.food.visible")),
                Curve("tamaño justo", new Color(1f, 0.85f, 0.3f), metricsHistory.Get($"{n}.food.rightStage")),
                Curve("comestibles", new Color(0.35f, 1f, 0.45f), metricsHistory.Get($"{n}.food.edible")),
            ])));
        }

        foreach (var sp in s.Species)
        {
            var target = sp;
            chartDefs.Add(($"Nacimientos y muertes: {sp.Name}", () =>
            {
                var curves = new List<ChartSeries> { Curve("nacimientos", BirthColor, metricsHistory.Get($"{target.Name}.births")) };
                foreach (var (cause, style) in DeathStyle)
                {
                    var values = metricsHistory.Get(MetricsHistory.DeathKey(target, cause));
                    if (values.Any(v => v > 0)) curves.Add(Curve(style.Name, style.Color, values));
                }
                var failed = metricsHistory.Get($"{target.Name}.huntsFailed");
                if (failed.Any(v => v > 0)) curves.Add(Curve("cazas fallidas", new Color(0.75f, 0.55f, 1f), failed));
                chart.SetData(metricsHistory.Days, curves);
            }));
        }

        var stageEaters = s.Species.Where(sp => sp.StageGeneIndex >= 0).ToList();
        if (stageEaters.Count > 0)
        {
            chartDefs.Add(("Etapa preferida por especie", () =>
            {
                var curves = stageEaters
                    .Select(sp => Curve(sp.Name, Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.stage")))
                    .ToList();
                // Referencia: desde qué etapa un herbívoro (del mismo color) alcanza a las plantas que ya soltaron semilla.
                var plant = s.Species.FirstOrDefault(sp => sp.IsPlant && stageEaters.Any(e => s.PreySpeciesOf(e.Index).Contains(sp.Index)));
                if (plant != null)
                {
                    var eater = stageEaters.First(e => s.PreySpeciesOf(e.Index).Contains(plant.Index));
                    double reach = plant.Plant.SeedAtSize - plant.Plant.SizeLossOnSeed - (eater.Config.PredationHalfWidth ?? s.Config.Predation.HalfWidth);
                    curves.Add(Curve("alcanza adultas", new Color(0.6f, 0.6f, 0.6f), metricsHistory.Days.Select(_ => reach).ToList()));
                }
                chart.SetData(metricsHistory.Days, curves, max: 1, logAllowed: false);
            }));
        }

        if (s.Config.World.Fertility != null)
        {
            // Malla de suelo: cuántas plantas hay en cada suelo y qué parte de su lugar está ocupada.
            var soils = new[] { Soil.Fertile, Soil.Cultivable, Soil.Sterile };
            chartDefs.Add(("Plantas por suelo", () => chart.SetData(metricsHistory.Days,
                soils.Select(k => Curve(Palette.SoilName(k), Palette.Soil[(int)k], metricsHistory.Get(MetricsHistory.SoilKey(k, "plants")))).ToList())));
            chartDefs.Add(("Suelo ocupado (%)", () => chart.SetData(metricsHistory.Days,
                soils.Select(k => Curve(Palette.SoilName(k), Palette.Soil[(int)k], metricsHistory.Get(MetricsHistory.SoilKey(k, "fill")))).ToList(),
                max: 100, logAllowed: false)));
        }

        var withRefuge = s.Species.Where(sp => s.HasRefuge(sp.Index)).ToList();
        if (withRefuge.Count > 0)
        {
            // Con madrigueras se agregan qué parte está dentro de una y qué parte del cupo está reclamada (dentro o en camino).
            // Con cobertura, qué parte está escondida en una planta (no cuenta como "a salvo": ahí se la puede cazar de cerca).
            chartDefs.Add(("Presas en su refugio (%)", () => chart.SetData(metricsHistory.Days,
                withRefuge.SelectMany(sp =>
                {
                    var color = Palette.ForSpecies(sp.Index);
                    var curves = new List<ChartSeries> { Curve(s.HasBurrows(sp.Index) || s.HasCover(sp.Index) ? $"{sp.Name} a salvo" : sp.Name, color, metricsHistory.Get($"{sp.Name}.inRefuge")) };
                    if (s.HasBurrows(sp.Index))
                    {
                        curves.Add(Curve($"{sp.Name} en madriguera", color.Darkened(0.35f), metricsHistory.Get($"{sp.Name}.inBurrow")));
                        curves.Add(Curve("cupo usado", Palette.BurrowRim, metricsHistory.Get($"{sp.Name}.burrowUse")));
                    }
                    if (s.HasCover(sp.Index))
                        curves.Add(Curve($"{sp.Name} en plantas", new Color(0.45f, 0.80f, 0.45f), metricsHistory.Get($"{sp.Name}.inCover")));
                    return curves;
                }).ToList(),
                max: 100, logAllowed: false)));
        }

        var sleepers = s.Species.Where(sp => sp.Config.Hibernation != null).ToList();
        if (sleepers.Count > 0)
        {
            // Hibernación: cuántos hay y cuántos duermen en sus cuevas.
            chartDefs.Add(("Hibernando en cuevas", () => chart.SetData(metricsHistory.Days,
                sleepers.SelectMany(sp => new[]
                {
                    Curve($"{sp.Name} en total", Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.alive")),
                    Curve($"{sp.Name} en cuevas", Palette.ForSpecies(sp.Index).Darkened(0.45f), metricsHistory.Get($"{sp.Name}.hibernating")),
                }).ToList(),
                logAllowed: false)));
        }

        var diggers = s.Species.Where(sp => sp.Config.Burrows?.Dig != null).ToList();
        if (diggers.Count > 0)
        {
            // Madrigueras que cavan: cuántas hay en el mapa (aparecen al cavar, se derrumban si nadie las usa).
            // Con ruinas, también cuántas impiden cavar cerca.
            chartDefs.Add(("Madrigueras en el mapa", () => chart.SetData(metricsHistory.Days,
                diggers.SelectMany(sp => sp.Config.Burrows!.Collapse is { RuinDays: > 0 }
                    ? new[]
                    {
                        Curve($"{sp.Name} (tope {sp.Config.Burrows!.Dig!.MaxCount})", Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.burrowCount")),
                        Curve($"{sp.Name} ruinas", Palette.Ruin with { A = 1 }, metricsHistory.Get($"{sp.Name}.ruins")),
                    }
                    : [Curve($"{sp.Name} (tope {sp.Config.Burrows!.Dig!.MaxCount})", Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.burrowCount"))]).ToList(),
                logAllowed: false)));
        }

        var dietEaters = s.Species.Where(sp => sp.DietGeneIndex >= 0).ToList();
        if (dietEaters.Count > 0)
        {
            chartDefs.Add(("Dieta por especie (0 folívoro, 1 frugívoro)", () => chart.SetData(metricsHistory.Days,
                dietEaters.Select(sp => Curve(sp.Name, Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.diet"))).ToList(),
                max: 1, logAllowed: false)));
        }

        // Genes de 3 o más esquinas (por ejemplo la dispersión): el peso de cada esquina en el tiempo.
        foreach (var gene in s.Genes.Where(g => g.Space is PolygonSpace { Sides: >= 3 }))
        {
            int sides = ((PolygonSpace)gene.Space).Sides;
            foreach (var sp in s.Species.Where(sp => sp.Mutation[gene.Index] != null))
            {
                var (g, target) = (gene, sp);
                chartDefs.Add(($"Gen {g.Name}: {sp.Name}", () => chart.SetData(metricsHistory.Days,
                    Enumerable.Range(0, sides).Select(i => Curve(
                        g.Config.VertexNames?[i] ?? $"esquina {i + 1}",
                        i < Palette.Dispersal.Length ? Palette.Dispersal[i] : Palette.ForSpecies(i),
                        metricsHistory.Get(MetricsHistory.CornerKey(target, g, i)))).ToList(),
                    max: 1, logAllowed: false)));
            }
        }

        // Con dispersión: qué parte de las plantas está sin especialización (con zona básica, suelta semilla básica) y qué
        // parte se especializó en cada esquina (las mismas zonas que marca el panel de genes).
        foreach (var sp in s.Species.Where(sp => sp.IsPlant && sp.Plant.Dispersal != null))
        {
            var target = sp;
            var names = s.Genes[sp.DispersalGeneIndex].Config.VertexNames;
            string unspecialized = sp.Plant.Dispersal!.SpecializeAt != null ? "semilla básica" : "sin especialización";
            chartDefs.Add(($"Plantas por modo (%): {sp.Name}", () => chart.SetData(metricsHistory.Days,
                Enumerable.Range(0, 4).Select(k => Curve(
                    k == 0 ? unspecialized : names?[k - 1] ?? $"esquina {k}",
                    k == 0 ? Palette.TextDim : Palette.Dispersal[k - 1],
                    metricsHistory.Get(MetricsHistory.ModeKey(target, k)))).ToList(),
                max: 100, logAllowed: false)));
        }

        foreach (var sp in s.Species.Where(sp => sp.IsPlant && sp.Plant.Dispersal != null))
        {
            var target = sp;
            chartDefs.Add(($"Semillas por modo: {sp.Name}", () =>
            {
                var curves = new List<ChartSeries>();
                void Add(string name, Color color, DispersalCounter k)
                {
                    var values = metricsHistory.Get(MetricsHistory.DispersalKey(target, k));
                    if (values.Any(v => v > 0)) curves.Add(Curve(name, color, values));
                }
                Add("cayeron de la madre", Palette.TextDim, DispersalCounter.SeedsParent);
                Add("viento", Palette.Dispersal[1], DispersalCounter.SeedsWind);
                Add("salieron de un estómago", Palette.Dispersal[0], DispersalCounter.SeedsGut);
                Add("cayeron de un abrojo", Palette.Dispersal[2], DispersalCounter.SeedsBurr);
                Add("destruidas en estómagos", Palette.Danger, DispersalCounter.SeedsDigested);
                Add("frutos perdidos (se comieron la planta)", Palette.Dispersal[0].Darkened(0.5f), DispersalCounter.FruitsLostWithPlant);
                chart.SetData(metricsHistory.Days, curves);
            }));
        }

        if (Palette.ColorGene(s) is { } colorGene)
        {
            var mutating = s.Species.Where(sp => sp.Mutation[colorGene.Index] != null).ToList();
            chartDefs.Add(("Tono de color por especie", () => chart.SetData(metricsHistory.Days,
                mutating.Select(sp => Curve(sp.Name, Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.hue"), wraps: true)).ToList(),
                max: 1, logAllowed: false)));
            chartDefs.Add(("Distancia de color a la comida", () => chart.SetData(metricsHistory.Days,
                s.Species.Where(sp => s.PreySpeciesOf(sp.Index).Count > 0)
                    .Select(sp => Curve(sp.Name, Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.food.colorDistance"))).ToList(),
                logAllowed: false)));

            // Genética diploide: qué tan lejos del color de la especie están, en promedio, lo expresado y los alelos ocultos.
            var diploid = s.Species.Where(sp => sp.Config.Diploid != null).ToList();
            if (diploid.Count > 0)
            {
                chartDefs.Add(("Variación de color: expresada y oculta", () => chart.SetData(metricsHistory.Days,
                    diploid.SelectMany(sp => new[]
                    {
                        Curve($"{sp.Name} expresada", Palette.ForSpecies(sp.Index), metricsHistory.Get($"{sp.Name}.colorSpread")),
                        Curve($"{sp.Name} oculta", Palette.ForSpecies(sp.Index).Darkened(0.45f), metricsHistory.Get($"{sp.Name}.colorHidden")),
                    }).ToList(),
                    logAllowed: false)));
            }
        }

        chartPicker.Clear();
        foreach (var (label, _) in chartDefs) chartPicker.AddItem(label);
        chartPicker.Select(previous >= 0 && previous < chartDefs.Count ? previous : 0);
        Refresh();
    }

    /// <summary>Vuelve a dibujar el gráfico elegido con los datos de ahora.</summary>
    public void Refresh()
    {
        int i = chartPicker.Selected;
        if (i >= 0 && i < chartDefs.Count) chartDefs[i].Refresh();
    }

    /// <summary>Cuántos gráficos hay para esta simulación.</summary>
    public int Count => chartDefs.Count;

    /// <summary>Elige el gráfico número <paramref name="index"/> (si existe).</summary>
    public void Select(int index)
    {
        if (index < 0 || index >= chartDefs.Count) return;
        chartPicker.Select(index);
        Refresh();
    }

    /// <summary>Pasa al gráfico siguiente (después del último, vuelve al primero).</summary>
    public void Next()
    {
        if (chartDefs.Count > 0) Select((chartPicker.Selected + 1) % chartDefs.Count);
    }

    string PopulationLegend(Simulation s, SpeciesDef sp) => history.ExtinctDay[sp.Index] is double d
        ? $"{sp.Name}: extinta (día {d + 1:0.0})"
        : $"{sp.Name}: {s.Population(sp.Index)}";

    /// <summary>Una curva cuya leyenda muestra el último valor.</summary>
    static ChartSeries Curve(string name, Color color, IReadOnlyList<double> values, bool wraps = false)
    {
        double last = values.Count > 0 ? values[^1] : double.NaN;
        string legend = double.IsFinite(last) ? $"{name}: {last:0.##}" : name;
        return new ChartSeries(legend, color, values, wraps);
    }
}
