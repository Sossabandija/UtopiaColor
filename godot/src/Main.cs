using System.Diagnostics;
using System.Globalization;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Arma la pantalla, carga la configuración y hace avanzar la simulación a la velocidad elegida.
///
/// Opciones de línea de comandos (después de "--"), útiles para pruebas y capturas:
///   --config &lt;archivo.json&gt;   --seed &lt;n&gt;   --advance-days &lt;d&gt;   --select &lt;especie&gt;
///   --gene &lt;nombre&gt; (o "madrigueras")   --speed &lt;0-5&gt;   --zoom &lt;z&gt; (y sigue al seleccionado)   --chart &lt;n&gt;
///   --settings (abre los ajustes)   --settings-filter &lt;texto&gt;   --set &lt;campo&gt;=&lt;valor&gt; (en los ajustes, por ejemplo
///   world.maxPlantsPerTile=3 o species[planta].plant.seedAtSize=1.2; se puede repetir)   --save-as &lt;nombre&gt; (guarda los ajustes)
///   --screenshot &lt;ruta.png&gt; (guarda una captura y cierra)
/// </summary>
public partial class Main : Node
{
    const float PanelWidth = 440;
    /// <summary>1× = 30 ticks por segundo, el ritmo del original (30 fps).</summary>
    const double BaseTicksPerSecond = 30;
    /// <summary>Tiempo máximo por cuadro para simular, para que la ventana no se trabe.</summary>
    const double FrameBudgetSeconds = 0.014;
    static readonly int[] Speeds = [0, 1, 10, 30, 100, -1];
    static readonly string[] SpeedLabels = ["Pausa", "1×", "10×", "30×", "100×", "Máx"];

    const string HelpText =
        "Arrastrar: mover · Rueda: zoom · Clic: ver un ser · F: seguirlo · Esc: soltarlo\n" +
        "Espacio: pausa · Flechas arriba/abajo: velocidad · R: encuadrar · N: noche · C: otro gráfico · G: otro gen · S: suelo · E: ajustes";

    Simulation? sim;
    readonly PopulationHistory history = new();
    readonly MetricsHistory metricsHistory = new();
    readonly List<(string Label, Action Refresh)> chartDefs = [];
    WorldView world = null!;
    TimeSeriesChart chart = null!;
    OptionButton chartPicker = null!;
    GeneView geneView = null!;
    InspectorView inspector = null!;
    PanelContainer inspectorPanel = null!;
    OptionButton configPicker = null!;
    OptionButton genePicker = null!;
    SpinBox seedBox = null!;
    Label statusLabel = null!;
    Label errorLabel = null!;
    Label noticeLabel = null!;
    RichTextLabel soilLegend = null!;
    ConfigEditor editor = null!;
    Button settingsButton = null!;
    Label geneInfo = null!;
    Button followButton = null!;
    readonly List<Button> speedButtons = [];

    int speedIndex = 2;
    int lastRunningSpeed = 2;
    double pendingTicks;
    double uiTimer;
    double tpsTimer;
    long tpsTicks;
    double measuredTps;
    string configDir = "";
    readonly List<string> configFiles = [];
    bool firstConfigList = true;
    /// <summary>La configuración elegida tal como está en su archivo, y con la que corre la simulación (en JSON).</summary>
    string? presetJson;
    string? runningJson;

    string? argConfig;
    ulong? argSeed;
    double argAdvanceDays;
    string? argSelect;
    string? argGene;
    string? argScreenshot;
    float argZoom;
    int argChart = -1;
    bool argSettings;
    string? argSettingsFilter;
    readonly List<string> argSets = [];
    string? argSaveAs;
    int screenshotCountdown = -1;

    public override void _Ready()
    {
        ParseArgs();
        configDir = FindConfigDir();

        world = new WorldView { PanelWidth = PanelWidth };
        AddChild(world);
        world.SelectionChanged += OnSelectionChanged;

        BuildUi();
        LoadConfigList();
        OnPresetSelected();
        if (argSettings) ShowSettings(true);
        foreach (var set in argSets)
        {
            int eq = set.IndexOf('=');
            if (eq < 0 || !editor.SetField(set[..eq], set[(eq + 1)..])) GD.PushWarning($"--set: no encontré el campo de '{set}'");
        }
        if (argSettingsFilter != null) editor.SetFilter(argSettingsFilter);
        if (argSaveAs != null) editor.SaveAs(argSaveAs);

        if (sim != null && argAdvanceDays > 0)
        {
            long target = (long)(argAdvanceDays * sim.Config.World.TicksPerDay);
            while (sim.Tick < target) StepOnce();
        }
        if (sim != null && argSelect != null)
            world.Select(sim.Creatures.FirstOrDefault(c => c.Def.Name == argSelect));
        if (argZoom > 0)
        {
            world.Camera.Zoom = new Vector2(argZoom, argZoom);
            world.Follow = world.Selected != null;
        }
        if (sim != null && argGene != null)
        {
            int g = sim.Genes.ToList().FindIndex(x => x.Name == argGene);
            if (g < 0 && argGene == "madrigueras" && GeneView.ColorBurrowSpecies(sim) != null) g = sim.Genes.Count;
            if (g >= 0)
            {
                genePicker.Select(g);
                OnGeneSelected(g);
            }
        }
        if (argChart >= 0 && argChart < chartPicker.ItemCount)
        {
            chartPicker.Select(argChart);
            RefreshChart();
        }
        if (argScreenshot != null) screenshotCountdown = 90; // ~1,5 s: alcanza a medir ticks/s
    }

    public override void _Process(double delta)
    {
        if (sim != null)
        {
            RunTicks(delta);
            world.Sync();
        }

        tpsTimer += delta;
        if (tpsTimer >= 1)
        {
            measuredTps = tpsTicks / tpsTimer;
            tpsTicks = 0;
            tpsTimer = 0;
        }
        uiTimer += delta;
        if (uiTimer >= 0.2 || screenshotCountdown == 5)
        {
            uiTimer = 0;
            UpdateUi();
        }
        if (screenshotCountdown > 0 && --screenshotCountdown == 0) SaveScreenshotAndQuit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return; // escribiendo en los ajustes
        switch (key.Keycode)
        {
            case Key.E:
                ShowSettings(!editor.Visible);
                break;
            case Key.Space:
                SetSpeed(speedIndex == 0 ? lastRunningSpeed : 0);
                break;
            case Key.Up:
                SetSpeed(Math.Min(speedIndex + 1, Speeds.Length - 1));
                break;
            case Key.Down:
                SetSpeed(Math.Max(speedIndex - 1, 0));
                break;
            case Key.F:
                world.Follow = !world.Follow && world.Selected is { Dead: false };
                break;
            case Key.Escape:
                world.Select(null);
                break;
            case Key.R:
                world.FitView();
                break;
            case Key.N:
                world.NightTint = !world.NightTint;
                break;
            case Key.S:
                world.ShowSoil = !world.ShowSoil;
                world.RebuildTerrain();
                UpdateSoilLegend();
                break;
            case Key.C when chartPicker.ItemCount > 0:
                chartPicker.Select((chartPicker.Selected + 1) % chartPicker.ItemCount);
                RefreshChart();
                break;
            case Key.G when genePicker.ItemCount > 0:
                int next = (genePicker.Selected + 1) % genePicker.ItemCount;
                genePicker.Select(next);
                OnGeneSelected(next);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    // ------------------------------------------------------------------ simulación

    string CurrentConfigPath => configFiles[Math.Max(0, configPicker.Selected)];

    /// <summary>Lee la configuración elegida; si no se puede, muestra el error y devuelve null.</summary>
    SimConfig? LoadPreset(string path)
    {
        try
        {
            var cfg = SimConfig.Load(path);
            presetJson = cfg.ToJson();
            return cfg;
        }
        catch (ConfigException e)
        {
            presetJson = null;
            ShowError(e.Message);
            return null;
        }
    }

    /// <summary>Se eligió otra configuración: los ajustes vuelven a sus valores y parte de cero.</summary>
    void OnPresetSelected()
    {
        ShowError(null);
        if (configFiles.Count == 0)
        {
            ShowError($"No encontré archivos .json en {configDir}");
            return;
        }
        var cfg = LoadPreset(CurrentConfigPath);
        editor.SetPreset(CurrentConfigPath, cfg);
        if (cfg != null) StartSimulation(cfg);
    }

    /// <summary>
    /// Reiniciar: vuelve a leer el archivo (por si se editó a mano) y parte de cero. Si hay ajustes cambiados, parte
    /// con ellos (Descartar cambios, en los ajustes, vuelve al archivo).
    /// </summary>
    void Restart()
    {
        ShowError(null);
        if (configFiles.Count == 0) return;
        var cfg = LoadPreset(CurrentConfigPath);
        if (!editor.HasChanges)
        {
            editor.SetPreset(CurrentConfigPath, cfg);
            if (cfg != null) StartSimulation(cfg);
            return;
        }
        editor.SetBaseline(CurrentConfigPath, cfg);
        var edited = editor.DraftForRun(out var error);
        if (edited == null) ShowError($"Los ajustes tienen problemas (ver Ajustes): {error}");
        else StartSimulation(edited);
    }

    void StartSimulation(SimConfig config)
    {
        string json = config.ToJson();
        try
        {
            sim = new Simulation(config, (ulong)seedBox.Value);
        }
        catch (ConfigException e)
        {
            ShowError(e.Message);
            return;
        }
        runningJson = json;
        editor.SetRunning(json);
        UpdateNotice();
        UpdateSoilLegend();

        history.Reset(sim);
        metricsHistory.Reset(sim);
        pendingTicks = 0;
        world.SetSimulation(sim);
        BuildChartList(sim);
        geneView.SetSimulation(sim);
        genePicker.Clear();
        foreach (var g in sim.Genes) genePicker.AddItem($"{g.Name} ({ShapeName(g)})");
        if (GeneView.ColorBurrowSpecies(sim) != null) genePicker.AddItem(BurrowViewName); // después de los genes
        if (sim.Genes.Count > 0)
        {
            genePicker.Select(0);
            OnGeneSelected(0);
        }
        UpdateUi();
    }

    void StepOnce()
    {
        sim!.Step();
        history.Observe(sim);
        metricsHistory.Observe(sim);
        tpsTicks++;
    }

    void RunTicks(double delta)
    {
        int speed = Speeds[speedIndex];
        if (speed == 0) return;
        var clock = Stopwatch.StartNew();
        if (speed < 0)
        {
            while (clock.Elapsed.TotalSeconds < FrameBudgetSeconds) StepOnce();
            return;
        }
        pendingTicks += speed * BaseTicksPerSecond * delta;
        while (pendingTicks >= 1)
        {
            StepOnce();
            pendingTicks -= 1;
            if (clock.Elapsed.TotalSeconds > FrameBudgetSeconds)
            {
                pendingTicks = 0; // no alcanza: se va más lento en vez de trabarse
                break;
            }
        }
    }

    void SetSpeed(int index)
    {
        speedIndex = index;
        if (index != 0) lastRunningSpeed = index;
        pendingTicks = 0;
        for (int i = 0; i < speedButtons.Count; i++) speedButtons[i].SetPressedNoSignal(i == index);
    }

    // ------------------------------------------------------------------ interfaz

    void BuildUi()
    {
        var layer = new CanvasLayer();
        AddChild(layer);

        // Panel derecho.
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", PanelStyle());
        layer.AddChild(panel);
        panel.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        panel.OffsetLeft = -PanelWidth;
        panel.OffsetRight = 0;
        panel.OffsetTop = 0;
        panel.OffsetBottom = 0;

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        var column = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        column.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(column);

        var titleRow = new HBoxContainer();
        column.AddChild(titleRow);
        var title = MakeLabel("UtopiaColor", 22, Colors.White);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        titleRow.AddChild(title);
        settingsButton = new Button { Text = "Ajustes (E)", ToggleMode = true, FocusMode = Control.FocusModeEnum.None, TooltipText = "Ver y cambiar los valores de la configuración, y guardar nuevas" };
        settingsButton.Toggled += ShowSettings;
        titleRow.AddChild(settingsButton);

        var configRow = new HBoxContainer();
        column.AddChild(configRow);
        configPicker = new OptionButton
        {
            FocusMode = Control.FocusModeEnum.None,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            TooltipText = "Archivos de configuración en sim/configs",
            // Sin esto se ensancha hasta el nombre más largo y empuja el panel fuera de la ventana.
            FitToLongestItem = false,
            ClipText = true,
        };
        configPicker.ItemSelected += _ => OnPresetSelected();
        configRow.AddChild(configPicker);
        configRow.AddChild(MakeLabel("semilla", 14, Palette.TextDim));
        seedBox = new SpinBox { MinValue = 0, MaxValue = 999_999_999, Step = 1, Rounded = true, Value = 1, CustomMinimumSize = new Vector2(100, 0) };
        configRow.AddChild(seedBox);
        var restart = new Button { Text = "Reiniciar", FocusMode = Control.FocusModeEnum.None, TooltipText = "Vuelve a leer el JSON y parte de cero (con los ajustes, si los cambiaste)" };
        restart.Pressed += Restart;
        configRow.AddChild(restart);

        errorLabel = MakeLabel("", 13, Palette.Danger);
        errorLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(errorLabel);
        noticeLabel = MakeLabel("", 13, new Color(1.00f, 0.80f, 0.30f));
        noticeLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        noticeLabel.Visible = false;
        column.AddChild(noticeLabel);

        var speedRow = new HBoxContainer();
        column.AddChild(speedRow);
        var group = new ButtonGroup();
        for (int i = 0; i < Speeds.Length; i++)
        {
            int index = i;
            var b = new Button
            {
                Text = SpeedLabels[i],
                ToggleMode = true,
                ButtonGroup = group,
                FocusMode = Control.FocusModeEnum.None,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            b.Pressed += () => SetSpeed(index);
            speedRow.AddChild(b);
            speedButtons.Add(b);
        }
        statusLabel = MakeLabel("", 13, Palette.TextDim);
        statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart; // con estaciones es más larga: baja de línea en vez de ensanchar el panel
        column.AddChild(statusLabel);
        soilLegend = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        soilLegend.AddThemeFontSizeOverride("normal_font_size", 13);
        column.AddChild(soilLegend);

        var chartHeader = new HBoxContainer();
        column.AddChild(chartHeader);
        chartPicker = new OptionButton
        {
            FocusMode = Control.FocusModeEnum.None,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TooltipText = "Qué gráfico mostrar (tecla C para pasar al siguiente)",
        };
        chartPicker.ItemSelected += _ => RefreshChart();
        chartHeader.AddChild(chartPicker);
        var logToggle = new CheckBox { Text = "escala log", ButtonPressed = true, FocusMode = Control.FocusModeEnum.None };
        logToggle.Toggled += on =>
        {
            chart.LogScale = on;
            RefreshChart();
        };
        chartHeader.AddChild(logToggle);
        chart = new TimeSeriesChart { CustomMinimumSize = new Vector2(0, 170) };
        column.AddChild(chart);

        var geneHeader = new HBoxContainer();
        column.AddChild(geneHeader);
        var geneTitle = MakeLabel("Genes", 16, Colors.White);
        geneTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        geneHeader.AddChild(geneTitle);
        genePicker = new OptionButton { FocusMode = Control.FocusModeEnum.None };
        genePicker.ItemSelected += i => OnGeneSelected((int)i);
        geneHeader.AddChild(genePicker);
        geneInfo = MakeLabel("", 12, Palette.TextDim);
        geneInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        geneInfo.CustomMinimumSize = new Vector2(0, 32);
        column.AddChild(geneInfo);
        // La vista de genes ocupa todo el alto que sobre en el panel.
        geneView = new GeneView { CustomMinimumSize = new Vector2(0, 250), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        column.AddChild(geneView);

        // Ayuda, arriba a la izquierda.
        var help = MakeLabel(HelpText, 13, new Color(1, 1, 1, 0.85f));
        help.Position = new Vector2(12, 8);
        help.MouseFilter = Control.MouseFilterEnum.Ignore;
        help.AddThemeConstantOverride("outline_size", 4);
        help.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        layer.AddChild(help);

        // Ficha del ser seleccionado, abajo a la izquierda.
        inspectorPanel = new PanelContainer { Visible = false };
        inspectorPanel.AddThemeStyleboxOverride("panel", PanelStyle());
        layer.AddChild(inspectorPanel);
        inspectorPanel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        inspectorPanel.GrowVertical = Control.GrowDirection.Begin;
        inspectorPanel.OffsetLeft = 12;
        inspectorPanel.OffsetRight = 12;
        inspectorPanel.OffsetTop = -12;
        inspectorPanel.OffsetBottom = -12;
        var inspectorColumn = new VBoxContainer();
        inspectorPanel.AddChild(inspectorColumn);
        inspector = new InspectorView();
        inspectorColumn.AddChild(inspector);
        var buttons = new HBoxContainer();
        inspectorColumn.AddChild(buttons);
        followButton = new Button { Text = "Seguir (F)", ToggleMode = true, FocusMode = Control.FocusModeEnum.None };
        followButton.Toggled += on => world.Follow = on && world.Selected is { Dead: false };
        buttons.AddChild(followButton);
        var close = new Button { Text = "Cerrar (Esc)", FocusMode = Control.FocusModeEnum.None };
        close.Pressed += () => world.Select(null);
        buttons.AddChild(close);

        // Ajustes: al lado del panel derecho, sobre el mundo.
        editor = new ConfigEditor { ConfigDir = configDir, Visible = false };
        layer.AddChild(editor);
        editor.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        editor.OffsetLeft = -PanelWidth - ConfigEditor.Width;
        editor.OffsetRight = -PanelWidth;
        editor.OffsetTop = 0;
        editor.OffsetBottom = 0;
        editor.ApplyRequested += StartSimulation;
        editor.CloseRequested += () => ShowSettings(false);
        editor.DraftChanged += UpdateNotice;
        editor.Saved += path =>
        {
            LoadConfigList(path);
            editor.SetPreset(CurrentConfigPath, LoadPreset(CurrentConfigPath));
            if (runningJson != null) editor.SetRunning(runningJson);
            UpdateNotice();
        };
        editor.Deleted += (_, basePath) =>
        {
            LoadConfigList(basePath != null && File.Exists(basePath) ? basePath : Path.Combine(configDir, "original.json"));
            editor.SetBaseline(CurrentConfigPath, LoadPreset(CurrentConfigPath));
            UpdateNotice();
        };

        SetSpeed(speedIndex);
    }

    void ShowSettings(bool on)
    {
        editor.Visible = on;
        settingsButton.SetPressedNoSignal(on);
    }

    /// <summary>Con malla de suelo: qué color es cada suelo y cuántas plantas da.</summary>
    void UpdateSoilLegend()
    {
        var f = sim?.Config.World.Fertility;
        soilLegend.Visible = f != null;
        if (f == null) return;
        string dim = Palette.TextDim.ToHtml(false);
        string Item(Soil s, int plants) => $"[color=#{Palette.Soil[(int)s].ToHtml(false)}]■[/color] {Palette.SoilName(s)} {plants}";
        soilLegend.Text = $"[color=#{dim}]Suelo (plantas por casilla): [/color]" +
                          $"{Item(Soil.Fertile, f.FertilePlants)}  {Item(Soil.Cultivable, f.CultivablePlants)}  {Item(Soil.Sterile, f.SterilePlants)}" +
                          $"[color=#{dim}]  ·  S: {(world.ShowSoil ? "ocultar" : "mostrar")}[/color]";
    }

    /// <summary>Avisa si la simulación corre con valores distintos a los del archivo elegido.</summary>
    void UpdateNotice()
    {
        bool differs = runningJson != null && presetJson != null && runningJson != presetJson;
        noticeLabel.Text = !differs ? ""
            : editor.HasChanges ? "Corre con ajustes cambiados, sin guardar (ver Ajustes)."
            : "Corre con otros valores: Reiniciar usa los de este archivo.";
        noticeLabel.Visible = differs;
    }

    void UpdateUi()
    {
        if (sim == null) return;
        double day = sim.Day;
        double hours = day % 1 * 24;
        // Con estaciones: cuál es y qué día de ella (de 1 a lengthDays).
        string season = sim.Season is { } se ? $"  ·  {se.Name} {(int)sim.SeasonDay + 1}/{Math.Ceiling(sim.Config.Seasons!.LengthDays):0}" : "";
        statusLabel.Text =
            $"Día {(int)day + 1}, {(int)hours:00}:{(int)(hours % 1 * 60):00}{season}  ·  {SpeedLabels[speedIndex]}  ·  " +
            $"{measuredTps / 1000:0.0}k ticks/s  ·  {Engine.GetFramesPerSecond():0} fps  ·  {sim.Creatures.Count} seres";
        RefreshChart();
        geneView.Selected = world.Selected;
        geneView.QueueRedraw();
        followButton.SetPressedNoSignal(world.Follow);
        if (inspectorPanel.Visible) inspector.SetCreature(sim, world.Selected);
    }

    // ------------------------------------------------------------------ gráficos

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
    };

    /// <summary>Arma la lista de gráficos disponibles para esta simulación (depende de sus especies y genes).</summary>
    void BuildChartList(Simulation s)
    {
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
        RefreshChart();
    }

    void RefreshChart()
    {
        int i = chartPicker.Selected;
        if (i >= 0 && i < chartDefs.Count) chartDefs[i].Refresh();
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

    void OnSelectionChanged(Creature? c)
    {
        inspectorPanel.Visible = c != null;
        inspector.SetCreature(sim, c);
        geneView.Selected = c;
        geneView.QueueRedraw();
    }

    const string BurrowViewName = "madrigueras (rueda)";

    void OnGeneSelected(int index)
    {
        if (sim == null) return;
        if (index == sim.Genes.Count && GeneView.ColorBurrowSpecies(sim) is { } bsp)
        {
            var bc = bsp.Config.Burrows!;
            geneView.ShowBurrows();
            geneInfo.Text = $"Madrigueras de {bsp.Name} de un solo color: el primero que entra le fija su color y solo entran " +
                            $"los que estén a {bc.MaxColorDistance:0.##} o menos de él" +
                            (bc.ColorLockDays is double d ? $", por {d:0.##} día(s)." : ", hasta que queda vacía.") +
                            $" Cada círculo es una (el punto, más grande mientras más ocupada). En tenue, cada {bsp.Name}.";
            return;
        }
        if (index < 0 || index >= sim.Genes.Count) return;
        geneView.SetGene(index);
        var g = sim.Genes[index];
        var mutating = sim.Species.Where(sp => sp.Mutation[g.Index] != null).Select(sp => sp.Name).ToList();
        string rule = g.Config.Boundary switch
        {
            BoundaryRule.Reject => "borde que rechaza (empuja hacia adentro)",
            BoundaryRule.Reflect => "borde que rebota (neutral)",
            _ => "borde pegajoso (atrapa en las esquinas)",
        };
        var diploid = sim.Species.Where(sp => sp.Config.Diploid != null).Select(sp => sp.Name).ToList();
        geneInfo.Text = $"{g.Name}: {ShapeName(g)}, {rule}. " +
                        (mutating.Count > 0 ? $"Muta en: {string.Join(", ", mutating)}." : "No muta en ninguna especie.") +
                        (diploid.Count > 0 ? $" Puntos tenues: alelos ocultos ({string.Join(", ", diploid)})." : "");
    }

    void ShowError(string? message)
    {
        errorLabel.Text = message ?? "";
        errorLabel.Visible = !string.IsNullOrEmpty(message);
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

    static StyleBoxFlat PanelStyle() => new()
    {
        BgColor = Palette.PanelBg,
        ContentMarginLeft = 12,
        ContentMarginRight = 12,
        ContentMarginTop = 10,
        ContentMarginBottom = 10,
    };

    static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    // ------------------------------------------------------------------ archivos y línea de comandos

    /// <summary>Busca sim/configs junto al proyecto (o una carpeta configs junto al ejecutable exportado).</summary>
    internal static string FindConfigDir()
    {
        string res = ProjectSettings.GlobalizePath("res://");
        string[] candidates =
        [
            Path.Combine(res, "..", "sim", "configs"),
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "configs"),
        ];
        foreach (var c in candidates)
            if (Directory.Exists(c)) return Path.GetFullPath(c);
        return Path.GetFullPath(candidates[0]);
    }

    /// <summary>
    /// Las configuraciones de sim/configs y, después, las guardadas desde los ajustes (sim/configs/guardadas).
    /// Deja elegida <paramref name="wanted"/> (o, la primera vez, la de --config; si no, original).
    /// </summary>
    void LoadConfigList(string? wanted = null)
    {
        configFiles.Clear();
        configPicker.Clear();
        if (Directory.Exists(configDir)) configFiles.AddRange(Directory.GetFiles(configDir, "*.json").OrderBy(f => f));
        string saved = Path.Combine(configDir, ConfigEditor.SavedFolder);
        if (Directory.Exists(saved)) configFiles.AddRange(Directory.GetFiles(saved, "*.json").OrderBy(f => f));

        if (wanted == null && firstConfigList && argConfig != null)
            wanted = File.Exists(argConfig) ? argConfig : Path.Combine(configDir, argConfig);
        if (wanted != null)
        {
            wanted = Path.GetFullPath(wanted);
            if (!configFiles.Contains(wanted) && File.Exists(wanted)) configFiles.Add(wanted);
        }
        foreach (var f in configFiles)
        {
            string rel = Path.GetRelativePath(configDir, f).Replace('\\', '/');
            configPicker.AddItem(rel.EndsWith(".json") ? rel[..^5] : rel);
        }

        int index = wanted != null ? configFiles.IndexOf(wanted) : -1;
        if (index < 0) index = configFiles.FindIndex(f => Path.GetFileNameWithoutExtension(f) == "original");
        if (configFiles.Count > 0) configPicker.Select(Math.Max(0, index));
        if (firstConfigList) seedBox.Value = argSeed ?? 1;
        firstConfigList = false;
    }

    void ParseArgs()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--settings": argSettings = true; break;
                case "--config": argConfig = value; i++; break;
                case "--seed": argSeed = ulong.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--advance-days": argAdvanceDays = double.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--select": argSelect = value; i++; break;
                case "--gene": argGene = value; i++; break;
                case "--speed": speedIndex = lastRunningSpeed = Math.Clamp(int.Parse(value, CultureInfo.InvariantCulture), 0, Speeds.Length - 1); i++; break;
                case "--screenshot": argScreenshot = value; i++; break;
                case "--zoom": argZoom = float.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--chart": argChart = int.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--settings-filter": argSettingsFilter = value; argSettings = true; i++; break;
                case "--set": argSets.Add(value); argSettings = true; i++; break;
                case "--save-as": argSaveAs = value; i++; break;
            }
        }
    }

    void SaveScreenshotAndQuit()
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(argScreenshot!);
        GD.Print(error == Error.Ok ? $"Captura guardada en {argScreenshot}" : $"No pude guardar la captura: {error}");
        GetTree().Quit();
    }
}
