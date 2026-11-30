using Godot;

namespace UtopiaViewer;

/// <summary>
/// La pantalla del juego, la misma en 2D y en 3D: arriba la hora y la ayuda de los controles, abajo a la izquierda el
/// corral y los conejos que lleva (un cuadrado de su color por cada uno), al centro el aviso de <see cref="GameSession"/> y
/// abajo a la derecha el minimapa (<see cref="MapView"/>).
///
/// M abre el mapa grande. Esc abre el menú, con las opciones de desarrollador: "Ver todo el mapa" (todos los seres en el
/// mapa grande, en vivo, y los animales en el minimapa) y "Gráficos": a la derecha los gráficos del visor, con lo que anotó
/// la sesión desde el día 1 (G pasa al siguiente), y a la izquierda los genes, como en el visor: cómo se reparte cada gen en
/// cada especie, con los alelos ocultos en tenue, y marcado el conejo al alcance o el elegido (H pasa al gen siguiente).
/// El menú no pausa (para eso, P).
///
/// Con la opción --screenshot guarda una captura a los ~2,5 s (alcanza a medir los cuadros por segundo), escribe cómo está
/// el juego y cierra.
/// </summary>
public partial class GameHud : CanvasLayer
{
    const int ScreenshotFrames = 150;
    const float MinimapSide = 180;
    const float ChartsWidth = 440;
    const float ChartsTop = 112; // debajo de la hora y la ayuda
    const float MenuWidth = 340;
    const float GenesBottomRoom = 150; // lo que deja abajo para el corral y la bolsa
    const string MapLegend = "Flecha: tú · amarillo: el corral · el mapa da la vuelta: tú siempre al centro";
    const string BeingsLegend = "Puntos chicos: plantas · círculos: animales del color de su gen (borde azul: conejos; rojo: depredadores). " +
                                "En el minimapa, solo los animales.";

    public GameSession Session { get; set; } = null!;
    /// <summary>Las opciones de la línea de comandos (la captura, y abrir el mapa, el menú o las opciones de desarrollador).</summary>
    public GameOptions Options { get; set; } = null!;
    /// <summary>La ayuda de los controles de la vista (abajo se agregan las teclas del mapa y el menú, y los cuadros por segundo).</summary>
    public string Help { get; set; } = "";
    /// <summary>Algo más que escribir al guardar la captura (por ejemplo, cuántos seres se dibujaron).</summary>
    public Func<string>? ExtraStats { get; set; }

    Label clockLabel = null!;
    Label helpLabel = null!;
    Label keysLabel = null!;
    Label promptLabel = null!;
    Label bagLabel = null!;
    Label penLabel = null!;
    Label farmLabel = null!;
    HBoxContainer bagRow = null!;
    MapView minimap = null!;
    MapView bigMapView = null!;
    Control bigMap = null!;
    Label bigMapLegend = null!;
    Control menu = null!;
    CheckButton devMapBox = null!;
    CheckButton devChartsBox = null!;
    Control chartsPanel = null!;
    ChartPanel charts = null!;
    Control genesPanel = null!;
    GenePanel genes = null!;
    int screenshotCountdown = -1;
    double chartsTimer;

    public override void _Ready()
    {
        var top = Panel(this, new Vector2(16, 16));
        var topColumn = new VBoxContainer();
        top.AddChild(topColumn);
        clockLabel = MakeLabel("", 17, Colors.White);
        topColumn.AddChild(clockLabel);
        helpLabel = MakeLabel(Help, 13, Palette.TextDim);
        topColumn.AddChild(helpLabel);
        keysLabel = MakeLabel("", 13, Palette.TextDim);
        topColumn.AddChild(keysLabel);

        var bottom = Panel(this, new Vector2(16, 0));
        bottom.AnchorTop = bottom.AnchorBottom = 1;
        bottom.GrowVertical = Control.GrowDirection.Begin;
        bottom.OffsetTop = bottom.OffsetBottom = -16;
        var bagColumn = new VBoxContainer();
        bottom.AddChild(bagColumn);
        penLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(penLabel);
        bagLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(bagLabel);
        farmLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(farmLabel);
        bagRow = new HBoxContainer();
        bagRow.AddThemeConstantOverride("separation", 6);
        bagColumn.AddChild(bagRow);

        promptLabel = MakeLabel("", 18, Colors.White);
        promptLabel.AddThemeConstantOverride("outline_size", 6);
        promptLabel.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        promptLabel.HorizontalAlignment = HorizontalAlignment.Center;
        promptLabel.AnchorLeft = 0;
        promptLabel.AnchorRight = 1;
        promptLabel.AnchorTop = promptLabel.AnchorBottom = 1;
        promptLabel.OffsetTop = promptLabel.OffsetBottom = -110;
        AddChild(promptLabel);

        // Minimapa, abajo a la derecha.
        minimap = new MapView { Session = Session, ShowPlants = false };
        minimap.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        minimap.OffsetLeft = -16 - MinimapSide;
        minimap.OffsetTop = -16 - MinimapSide;
        minimap.OffsetRight = minimap.OffsetBottom = -16;
        AddChild(minimap);

        BuildCharts();
        BuildBigMap();
        BuildMenu();

        Session.BagChanged += RefreshBag;
        RefreshBag();
        CrashTrail.Status = () =>
            $"juego: {Session.ClockText}, {Session.Sim.Creatures.Count} seres, jugador en ({Session.X:0}, {Session.Y:0}), " +
            $"lleva {Session.Bag.Count} conejos y {Session.PlantBag.Count} plantas{(bigMap.Visible ? ", mapa abierto" : "")}" +
            $"{(menu.Visible ? ", menú abierto" : "")}{(ExtraStats != null ? ", " + ExtraStats() : "")}";
        SetDevMap(Options.DevMap);
        SetDevCharts(Options.DevCharts);
        if (Options.Chart >= 0) charts.Select(Options.Chart);
        if (Options.Gene != null && !genes.SelectByName(Options.Gene)) GD.PushWarning($"--gene: no existe el gen '{Options.Gene}'");
        ShowMap(Options.OpenMap);
        ShowMenu(Options.OpenMenu);
        if (Options.ScreenshotPath != null) screenshotCountdown = ScreenshotFrames;
    }

    public override void _ExitTree() => Session.BagChanged -= RefreshBag;

    public override void _Process(double delta)
    {
        clockLabel.Text = Session.ClockText;
        keysLabel.Text = $"M: mapa · Esc: menú  ·  {Engine.GetFramesPerSecond():0} fps";
        penLabel.Text = Session.PenText;
        farmLabel.Text = Session.FarmText;
        farmLabel.Visible = farmLabel.Text.Length > 0;
        promptLabel.Text = Session.Prompt;
        FitBigMap();
        chartsTimer += delta;
        if (chartsPanel.Visible && chartsTimer >= 0.25)
        {
            chartsTimer = 0;
            charts.Refresh();
            genes.Selected = Session.Target ?? Session.Chosen ?? Session.PlantTarget;
        }
        if (screenshotCountdown > 0 && --screenshotCountdown == 0) SaveScreenshotAndQuit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.PhysicalKeycode)
        {
            case Key.M:
                ShowMap(!bigMap.Visible);
                break;
            case Key.Escape:
                if (bigMap.Visible) ShowMap(false);
                else ShowMenu(!menu.Visible);
                break;
            case Key.G when chartsPanel.Visible:
                charts.Next();
                break;
            case Key.H when genesPanel.Visible:
                genes.Next();
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    // ------------------------------------------------------------------ mapa, menú y gráficos

    void BuildBigMap()
    {
        var panel = CenteredPanel();
        bigMap = panel;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        panel.AddChild(column);
        column.AddChild(MakeLabel("Mapa  ·  M o Esc: cerrar", 17, Colors.White));
        bigMapView = new MapView { Session = Session, MarkScale = 1.8f };
        column.AddChild(bigMapView);
        bigMapLegend = MakeLabel("", 13, Palette.TextDim);
        bigMapLegend.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(bigMapLegend);
    }

    /// <summary>El mapa grande, lo más grande que quepa (hasta 640 px), dejando lugar al título y la leyenda.</summary>
    void FitBigMap()
    {
        if (!bigMap.Visible) return;
        var vp = GetViewport().GetVisibleRect().Size;
        float side = Math.Clamp(Math.Min(vp.X - 80, vp.Y - 150), 200, 640);
        if (bigMapView.CustomMinimumSize.X != side)
        {
            bigMapView.CustomMinimumSize = new Vector2(side, side);
            bigMapLegend.CustomMinimumSize = new Vector2(side, 0);
        }
    }

    void BuildMenu()
    {
        var panel = CenteredPanel();
        menu = panel;
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(MenuWidth, 0) };
        column.AddThemeConstantOverride("separation", 8);
        panel.AddChild(column);
        column.AddChild(MakeLabel("Menú", 20, Colors.White));
        var mapButton = MakeButton("Mapa (M)");
        mapButton.Pressed += () => ShowMap(true);
        column.AddChild(mapButton);

        column.AddChild(new HSeparator());
        column.AddChild(MakeLabel("Desarrollador", 15, Palette.TextDim));
        devMapBox = new CheckButton { Text = "Ver todo el mapa", FocusMode = Control.FocusModeEnum.None };
        devMapBox.Toggled += SetDevMap;
        column.AddChild(devMapBox);
        column.AddChild(Hint("Todos los seres en el mapa (M), en vivo; en el minimapa, los animales."));
        devChartsBox = new CheckButton { Text = "Gráficos", FocusMode = Control.FocusModeEnum.None };
        devChartsBox.Toggled += SetDevCharts;
        column.AddChild(devChartsBox);
        column.AddChild(Hint("Los del visor, desde el día 1 (G: el siguiente), y los genes de cada especie, con los " +
                             "colores ocultos (H: el siguiente)."));

        column.AddChild(new HSeparator());
        var back = MakeButton("Volver al juego (Esc)");
        back.Pressed += () => ShowMenu(false);
        column.AddChild(back);
        column.AddChild(Hint("El menú no detiene el juego: para eso, P."));
    }

    static Label Hint(string text)
    {
        var label = MakeLabel(text, 13, Palette.TextDim);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    void BuildCharts()
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", PanelStyle());
        panel.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        panel.OffsetLeft = -16 - ChartsWidth;
        panel.OffsetRight = -16;
        panel.OffsetTop = ChartsTop;
        AddChild(panel);
        chartsPanel = panel;
        charts = new ChartPanel("G", chartHeight: 200);
        panel.AddChild(charts);
        charts.Setup(Session.Sim, Session.History, Session.Metrics);

        // Los genes, a la izquierda: todo el alto que dejan la hora arriba y el corral abajo.
        var left = new PanelContainer { AnchorBottom = 1 };
        left.AddThemeStyleboxOverride("panel", PanelStyle());
        left.OffsetLeft = 16;
        left.OffsetRight = 16 + ChartsWidth;
        left.OffsetTop = ChartsTop;
        left.OffsetBottom = -GenesBottomRoom;
        AddChild(left);
        genesPanel = left;
        genes = new GenePanel("H");
        left.AddChild(genes);
        genes.Setup(Session.Sim);
    }

    void ShowMap(bool on)
    {
        bigMap.Visible = on;
        if (on) menu.Visible = false;
        FitBigMap();
    }

    void ShowMenu(bool on)
    {
        menu.Visible = on;
        if (on) bigMap.Visible = false;
    }

    void SetDevMap(bool on)
    {
        devMapBox.SetPressedNoSignal(on);
        minimap.ShowBeings = bigMapView.ShowBeings = on;
        string legend = Session.Sim.Caves.Count > 0 ? $"{MapLegend} · gris: cuevas" : MapLegend;
        if (Session.Sim.HasForest) legend += " · verde oscuro: bosque";
        bigMapLegend.Text = on ? $"{legend}\n{BeingsLegend}" : legend;
    }

    void SetDevCharts(bool on)
    {
        devChartsBox.SetPressedNoSignal(on);
        chartsPanel.Visible = genesPanel.Visible = on;
        if (on)
        {
            charts.Refresh();
            genes.Refresh();
        }
    }

    // ------------------------------------------------------------------ bolsa y captura

    /// <summary>La bolsa: cuántos lleva y un cuadrado del color de cada uno.</summary>
    void RefreshBag()
    {
        foreach (var child in bagRow.GetChildren()) child.QueueFree();
        foreach (var rabbit in Session.Bag)
        {
            var swatch = new Panel { CustomMinimumSize = new Vector2(30, 30) };
            swatch.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = Palette.ForCreature(rabbit, Session.ColorGene),
                BorderColor = new Color(0, 0, 0, 0.8f),
                BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
                CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
            });
            // Con codominancia, una mancha del otro color en la esquina.
            if (Session.ColorGene is { } gene && rabbit.PatchValue(gene.Index) is { } patch)
                swatch.AddChild(new ColorRect { Color = Palette.FromDisk(patch), Position = new Vector2(15, 15), Size = new Vector2(11, 11) });
            bagRow.AddChild(swatch);
        }
        bagLabel.Text = Session.BagText;
    }

    void SaveScreenshotAndQuit()
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(Options.ScreenshotPath!);
        GD.Print(error == Error.Ok ? $"Captura guardada en {Options.ScreenshotPath}" : $"No pude guardar la captura: {error}");
        Session.PrintStats();
        if (ExtraStats != null) GD.Print(ExtraStats());
        GetTree().Quit();
    }

    // ------------------------------------------------------------------ piezas

    static StyleBoxFlat PanelStyle() => new()
    {
        BgColor = Palette.PanelBg,
        CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
        ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8,
    };

    static PanelContainer Panel(Node parent, Vector2 at)
    {
        var panel = new PanelContainer { Position = at };
        panel.AddThemeStyleboxOverride("panel", PanelStyle());
        parent.AddChild(panel);
        return panel;
    }

    /// <summary>Un panel al centro de la pantalla (crece hacia los dos lados según lo que tenga adentro), oculto.</summary>
    PanelContainer CenteredPanel()
    {
        var panel = new PanelContainer { Visible = false };
        panel.AddThemeStyleboxOverride("panel", PanelStyle());
        panel.SetAnchorsPreset(Control.LayoutPreset.Center);
        panel.GrowHorizontal = panel.GrowVertical = Control.GrowDirection.Both;
        AddChild(panel);
        return panel;
    }

    static Button MakeButton(string text) => new() { Text = text, FocusMode = Control.FocusModeEnum.None };

    static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
