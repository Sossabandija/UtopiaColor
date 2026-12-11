using Godot;

namespace UtopiaViewer;

/// <summary>
/// La pantalla del juego, la misma en 2D y en 3D: arriba la hora y la ayuda de los controles, abajo a la izquierda las
/// monedas, el corral, lo que lleva y los conejos que lleva (un cuadrado de su color por cada uno), al centro el aviso de
/// <see cref="GameSession"/> y abajo a la derecha el minimapa (<see cref="MapView"/>).
///
/// Junto al granero, G abre su tienda: vender lo cosechado y comprar cercas, comederos, bebederos, alimento y la azada (1-7
/// o con el mouse; G o Esc la cierran, y se cierra sola al alejarse). La simulación espera mientras está abierta.
///
/// Abajo al centro, la barra de herramientas (1-3 eligen; la hoz parte en el 1 y la azada, al comprarla, va al 2). I abre el inventario: las herramientas,
/// los sacos (con el color, cuántos, lo que valen y la huella de la planta de cada montón; ahí se elige qué semilla plantar
/// con V y se tira lo que no sirve) y todo lo demás que lleva; la simulación espera mientras está abierto. En el menú (Esc)
/// están también el inventario y los controles: cada tecla y para qué sirve.
///
/// M abre el mapa grande. Esc abre el menú, con las opciones de desarrollador: "Ver todo el mapa" (todos los seres en el
/// mapa grande, en vivo, y los animales en el minimapa) y "Gráficos": a la derecha los gráficos del visor, con lo que anotó
/// la sesión desde el día 1 (N pasa al siguiente), y a la izquierda los genes, como en el visor: cómo se reparte cada gen en
/// cada especie, con los alelos ocultos en tenue, y marcado el conejo al alcance o el elegido (H pasa al gen siguiente).
/// El menú no pausa (para eso, P). Su último botón vuelve al menú de inicio (<see cref="StartMenu"/>; pide confirmar, porque
/// la partida se pierde).
/// En el menú está también la jornada (<see cref="GameSession.Jornada"/>): mientras duerme, una pantalla oscura tapa todo y
/// muestra los días que pasan.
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
    const string MapLegend = "Flecha: tú · rojo: el granero · amarillo: tus corrales y cercas · café: surcos · el mapa da la vuelta: tú siempre al centro";
    const string ComingSoon = "Con la azada (X) se hacen surcos: caben 2 plantas todo el año y una cruza de ellas. Pronto, más herramientas.";
    const string BeingsLegend = "Puntos chicos: plantas · círculos: animales del color de su gen (borde azul: conejos; rojo: depredadores). " +
                                "En el minimapa, solo los animales.";

    public GameSession Session { get; set; } = null!;
    /// <summary>Las opciones de la línea de comandos (la captura, y abrir el mapa, el menú o las opciones de desarrollador).</summary>
    public GameOptions Options { get; set; } = null!;
    /// <summary>La ayuda de los controles de la vista (abajo se agregan las teclas del mapa y el menú, y los cuadros por segundo).</summary>
    public string Help { get; set; } = "";
    /// <summary>Algo más que escribir al guardar la captura (por ejemplo, cuántos seres se dibujaron).</summary>
    public Func<string>? ExtraStats { get; set; }
    /// <summary>Las teclas propias de la vista (caminar, la cámara), para la pantalla de controles.</summary>
    public (string Key, string What)[] ViewControls { get; set; } = [];

    Label clockLabel = null!;
    Label helpLabel = null!;
    Label keysLabel = null!;
    Label promptLabel = null!;
    Label bagLabel = null!;
    Label penLabel = null!;
    Label farmLabel = null!;
    Label moneyLabel = null!;
    Control shopPanel = null!;
    Control inventoryPanel = null!;
    Control controlsPanel = null!;
    Label inventoryMoney = null!;
    Label inventoryHand = null!;
    Label inventoryOther = null!;
    readonly List<(ColorRect Swatch, Label Text, Button Plant, Button Discard)> inventoryRows = [];
    Label shopMoney = null!;
    readonly List<Button> shopButtons = [];
    HBoxContainer bagRow = null!;
    MapView minimap = null!;
    MapView bigMapView = null!;
    Control bigMap = null!;
    Label bigMapLegend = null!;
    Control hotbar = null!;
    Control menu = null!;
    CheckButton devMapBox = null!;
    CheckButton jornadaBox = null!;
    Control sleepScreen = null!;
    Label sleepLabel = null!;
    ProgressBar sleepBar = null!;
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
        moneyLabel = MakeLabel("", 17, new Color(1.0f, 0.86f, 0.40f));
        bagColumn.AddChild(moneyLabel);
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
        promptLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart; // un aviso largo pasa a dos líneas, hacia arriba
        promptLabel.GrowVertical = Control.GrowDirection.Begin;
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
        BuildShop();
        BuildInventory();
        BuildControls();
        BuildHotbar();
        BuildSleepScreen(); // al final: queda encima de todo

        Session.BagChanged += RefreshBag;
        RefreshBag();
        CrashTrail.Status = () => Session.Sleeping
            ? $"juego: durmiendo (la noche va en otro hilo), {Session.SleepProgress:P0}" // no se puede leer la simulación
            : $"juego: {Session.ClockText}, {Session.Sim.Creatures.Count} seres, jugador en ({Session.X:0}, {Session.Y:0}), " +
            $"lleva {Session.Bag.Count} conejos y {Session.PlantBag.Count} plantas{(bigMap.Visible ? ", mapa abierto" : "")}" +
            $"{(menu.Visible ? ", menú abierto" : "")}{(ExtraStats != null ? ", " + ExtraStats() : "")}";
        SetDevMap(Options.DevMap);
        SetDevCharts(Options.DevCharts);
        if (Options.Chart >= 0) charts.Select(Options.Chart);
        if (Options.Gene != null && !genes.SelectByName(Options.Gene)) GD.PushWarning($"--gene: no existe el gen '{Options.Gene}'");
        ShowMap(Options.OpenMap);
        ShowMenu(Options.OpenMenu);
        if (Options.OpenInventory) ShowInventory(true);
        if (Options.OpenControls) ShowControls(true);
        if (Options.ScreenshotPath != null) screenshotCountdown = ScreenshotFrames;
    }

    public override void _ExitTree()
    {
        Session.BagChanged -= RefreshBag;
        Session.StopNight(); // si se va durmiendo (se cerró la escena), que no siga simulando de fondo
    }

    public override void _Process(double delta)
    {
        sleepScreen.Visible = Session.Sleeping;
        HideForSleep(Session.Sleeping);
        if (Session.Sleeping)
        {
            sleepLabel.Text = Session.SleepText;
            sleepBar.Value = Session.SleepProgress;
            return; // lo demás lee la simulación, que ahora corre en otro hilo
        }
        if (jornadaBox.ButtonPressed != Session.Jornada) jornadaBox.SetPressedNoSignal(Session.Jornada);
        clockLabel.Text = Session.ClockText;
        keysLabel.Text = $"I: inventario · Esc: menú y controles · M: mapa  ·  {Engine.GetFramesPerSecond():0} fps";
        moneyLabel.Text = Session.MoneyText;
        penLabel.Text = Session.PenText;
        farmLabel.Text = Session.FarmText;
        farmLabel.Visible = farmLabel.Text.Length > 0;
        promptLabel.Text = Session.Prompt;
        promptLabel.Visible = !menu.Visible; // con la ventana baja, el aviso y la barra caen sobre el menú
        shopPanel.Visible = Session.ShopOpen;
        if (shopPanel.Visible) RefreshShop();
        hotbar.Visible = !bigMap.Visible && !controlsPanel.Visible && !menu.Visible; // no tapa la leyenda del mapa, los controles ni el menú
        if (inventoryPanel.Visible) RefreshInventory();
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
        if (e is not InputEventKey { Pressed: true, Echo: false } key || Session.Sleeping) return; // durmiendo: ni mapa ni menú
        switch (key.PhysicalKeycode)
        {
            case Key.M:
                ShowMap(!bigMap.Visible);
                break;
            case Key.I:
                ShowInventory(!inventoryPanel.Visible);
                break;
            case Key.Escape:
                if (controlsPanel.Visible) ShowControls(false);
                else if (inventoryPanel.Visible) ShowInventory(false);
                else if (Session.ShopOpen) Session.CloseShop();
                else if (bigMap.Visible) ShowMap(false);
                else ShowMenu(!menu.Visible);
                break;
            case Key.N when chartsPanel.Visible:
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
        var inventoryButton = MakeButton("Inventario (I)");
        inventoryButton.Pressed += () => ShowInventory(true);
        inventoryButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var mapButton = MakeButton("Mapa (M)");
        mapButton.Pressed += () => ShowMap(true);
        mapButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var firstRow = new HBoxContainer(); // en una fila, para que el menú quepa en una ventana baja
        firstRow.AddChild(inventoryButton);
        firstRow.AddChild(mapButton);
        column.AddChild(firstRow);
        var controlsButton = MakeButton("Controles: las teclas y para qué sirven");
        controlsButton.Pressed += () => ShowControls(true);
        column.AddChild(controlsButton);

        column.AddChild(new HSeparator());
        column.AddChild(MakeLabel("Juego", 15, Palette.TextDim));
        string sleep = Session.SleepDays switch { 0 => "la noche", 1 => "uno", 2 => "dos", 3 => "tres", int n => $"{n}" };
        jornadaBox = new CheckButton { Text = $"Jornada: vivir un día y dormir {sleep}", FocusMode = Control.FocusModeEnum.None,
                                       ButtonPressed = Session.Jornada };
        jornadaBox.Toggled += Session.SetJornada;
        column.AddChild(jornadaBox);
        column.AddChild(Hint($"El día va de las 5:30 a las 23:00, {Session.PaceText}; tú y los animales se mueven a 1×, y " +
                             "el reloj, el hambre y las plantas más lento. Duermes en el granero (Z); " +
                             "a las 23:00 te desmayas y pierdes lo que llevas (menos las herramientas y las monedas). Al dormir " +
                             $"{GameSession.SleepDaysText(Session.SleepDays)}, de fondo. Apagada, el tiempo corre a 1×, como siempre."));

        column.AddChild(new HSeparator());
        column.AddChild(MakeLabel("Desarrollador", 15, Palette.TextDim));
        devMapBox = new CheckButton { Text = "Ver todo el mapa", FocusMode = Control.FocusModeEnum.None };
        devMapBox.Toggled += SetDevMap;
        column.AddChild(devMapBox);
        column.AddChild(Hint("Todos los seres en el mapa (M), en vivo; en el minimapa, los animales."));
        devChartsBox = new CheckButton { Text = "Gráficos", FocusMode = Control.FocusModeEnum.None };
        devChartsBox.Toggled += SetDevCharts;
        column.AddChild(devChartsBox);
        column.AddChild(Hint("Los del visor, desde el día 1 (N: el siguiente), y los genes de cada especie, con los " +
                             "colores ocultos (H: el siguiente)."));

        column.AddChild(new HSeparator());
        var back = MakeButton("Volver al juego (Esc)");
        back.Pressed += () => ShowMenu(false);
        column.AddChild(back);
        startButton = MakeButton(StartText);
        startButton.Pressed += GoToStart;
        column.AddChild(startButton);
        column.AddChild(Hint("El menú no detiene el juego: para eso, P."));
    }

    const string StartText = "Menú de inicio (modalidad y configuración)";
    Button startButton = null!;
    bool confirmStart;

    /// <summary>Vuelve al menú de inicio (<see cref="StartMenu"/>); como la partida se pierde, pide confirmarlo.</summary>
    void GoToStart()
    {
        if (!confirmStart)
        {
            confirmStart = true;
            startButton.Text = "¿Seguro? Se pierde esta partida (clic otra vez)";
            return;
        }
        GetTree().ChangeSceneToFile(StartMenu.ScenePath);
    }

    // ------------------------------------------------------------------ el granero

    void BuildShop()
    {
        var panel = CenteredPanel();
        shopPanel = panel;
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        column.AddThemeConstantOverride("separation", 6);
        panel.AddChild(column);
        column.AddChild(MakeLabel("Granero", 20, Colors.White));
        shopMoney = MakeLabel("", 16, new Color(1.0f, 0.86f, 0.40f));
        column.AddChild(shopMoney);
        column.AddChild(new HSeparator());
        for (int i = 0; i < Session.ShopItems.Count; i++)
        {
            var button = MakeButton("");
            button.Alignment = HorizontalAlignment.Left;
            int key = i;
            button.Pressed += () => Session.HandleKey(Key.Key1 + key);
            column.AddChild(button);
            shopButtons.Add(button);
            if (i == 0) column.AddChild(new HSeparator()); // vender, y abajo lo que se compra
        }
        column.AddChild(new HSeparator());
        column.AddChild(Hint(ComingSoon));
        column.AddChild(Hint($"1-{Session.ShopItems.Count} o clic: comprar o vender  ·  G o Esc: cerrar. Mientras está abierto, el tiempo no corre."));
    }

    void RefreshShop()
    {
        shopMoney.Text = $"Tienes {Session.MoneyText}";
        var items = Session.ShopItems;
        for (int i = 0; i < shopButtons.Count && i < items.Count; i++)
        {
            var item = items[i];
            string price = item.Sells ? (item.Price > 0 ? $"+{item.Price}" : "") : $"{item.Price} monedas";
            shopButtons[i].Text = $"{i + 1}   {item.Name}   {price}{(item.Problem != null ? $"   ({item.Problem})" : "")}";
            shopButtons[i].Disabled = item.Problem != null;
        }
    }

    // ------------------------------------------------------------------ herramientas, inventario y controles

    /// <summary>La barra de herramientas, abajo al centro.</summary>
    void BuildHotbar()
    {
        var bar = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        hotbar = bar;
        bar.AddThemeConstantOverride("separation", 6);
        for (int i = 0; i < Inventory.ToolSlots; i++) bar.AddChild(new ToolSlotView(Session.Items, i));
        bar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        bar.GrowHorizontal = Control.GrowDirection.Both;
        bar.GrowVertical = Control.GrowDirection.Begin;
        bar.OffsetTop = bar.OffsetBottom = -16;
        AddChild(bar);
    }

    void BuildInventory()
    {
        var panel = CenteredPanel();
        inventoryPanel = panel;
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(600, 0) };
        column.AddThemeConstantOverride("separation", 6);
        panel.AddChild(column);
        column.AddChild(MakeLabel("Inventario  ·  I o Esc: cerrar", 20, Colors.White));
        inventoryMoney = MakeLabel("", 16, new Color(1.0f, 0.86f, 0.40f));
        column.AddChild(inventoryMoney);

        column.AddChild(new HSeparator());
        column.AddChild(MakeLabel("Herramientas (1-3: elegir; X: usar)", 15, Palette.TextDim));
        var tools = new HBoxContainer();
        tools.AddThemeConstantOverride("separation", 6);
        for (int i = 0; i < Inventory.ToolSlots; i++) tools.AddChild(new ToolSlotView(Session.Items, i));
        inventoryHand = MakeLabel("", 15, Colors.White);
        tools.AddChild(inventoryHand);
        column.AddChild(tools);

        column.AddChild(new HSeparator());
        column.AddChild(MakeLabel($"Sacos (hasta {Inventory.SackSize} clones idénticos cada uno)", 15, Palette.TextDim));
        for (int i = 0; i < Inventory.Slots; i++)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var swatch = new ColorRect { CustomMinimumSize = new Vector2(22, 22), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            row.AddChild(swatch);
            var text = MakeLabel("", 15, Colors.White);
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(text);
            int slot = i;
            var plant = MakeButton("Plantar con V");
            plant.Pressed += () => Session.SeedToPlant = slot;
            row.AddChild(plant);
            var discard = MakeButton("Tirar");
            discard.Pressed += () => Session.Items.Discard(slot);
            row.AddChild(discard);
            column.AddChild(row);
            inventoryRows.Add((swatch, text, plant, discard));
        }
        column.AddChild(Hint("Cada planta silvestre es un poco distinta, así que su cosecha ocupa un saco para ella sola (la huella " +
                             "dice cuáles son clones). Las semillas que plantas dan clones exactos de su planta: lo que cosechas de " +
                             "ellas sí se junta. Con los sacos llenos no se puede cosechar."));

        column.AddChild(new HSeparator());
        column.AddChild(MakeLabel("Además llevas", 15, Palette.TextDim));
        inventoryOther = MakeLabel("", 15, Colors.White);
        column.AddChild(inventoryOther);
    }

    void ShowInventory(bool on)
    {
        inventoryPanel.Visible = on;
        Session.InventoryOpen = on;
        if (!on) return;
        menu.Visible = bigMap.Visible = controlsPanel.Visible = false;
        RefreshInventory();
    }

    void RefreshInventory()
    {
        var items = Session.Items;
        inventoryMoney.Text = $"Tienes {Session.MoneyText}";
        inventoryHand.Text = items.InHand == Tool.Sickle ? "  En la mano: la hoz (cosecha)" : "  No tienes nada en la mano";
        int seedSlot = items.SeedSlotToPlant(Session.SeedToPlant);
        for (int i = 0; i < inventoryRows.Count; i++)
        {
            var (swatch, text, plant, discard) = inventoryRows[i];
            string where = i == Inventory.SeedSlot ? "Semillas (espacio extra)" : $"Saco {i + 1}";
            if (items[i] is not { } stack)
            {
                text.Text = $"{where}: vacío";
                swatch.Color = new Color(1, 1, 1, 0.08f);
                plant.Visible = discard.Visible = false;
                continue;
            }
            swatch.Color = Session.ColorGene is { } gene ? Palette.FromDisk(stack.Genome.Gene(gene.Index)) : Colors.White;
            string value = stack.IsSeeds ? (i == seedSlot ? "  ·  se plantan con V" : "") : $"  ·  valen {stack.Value:0.#}";
            text.Text = $"{where}: {stack.Name} ×{stack.Count}{value}  ·  huella {stack.Fingerprint}";
            plant.Visible = stack.IsSeeds && i != seedSlot;
            discard.Visible = true;
        }
        inventoryOther.Text = Session.OtherItemsText;
    }

    void BuildControls()
    {
        var panel = CenteredPanel();
        controlsPanel = panel;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        panel.AddChild(column);
        column.AddChild(MakeLabel("Controles  ·  Esc: cerrar", 20, Colors.White));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 4);
        column.AddChild(grid);
        var rows = ViewControls.Concat(GameSession.ActionControls)
            .Append(("N, H", "Con los gráficos del menú abiertos: el gráfico y el gen siguientes"));
        foreach (var (key, what) in rows)
        {
            grid.AddChild(MakeLabel(key, 15, new Color(1.0f, 0.86f, 0.40f)));
            var label = MakeLabel(what, 14, Colors.White);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.CustomMinimumSize = new Vector2(620, 0);
            grid.AddChild(label);
        }
    }

    /// <summary>
    /// La pantalla de dormir (jornada): oscura, encima de todo, con el día y la hora que van pasando y cuánto falta para las
    /// 5:30. Mientras tanto la simulación corre de fondo.
    /// </summary>
    void BuildSleepScreen()
    {
        var screen = new ColorRect { Color = new Color(0.02f, 0.03f, 0.06f), Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        screen.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(screen);
        sleepScreen = screen;
        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        column.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 14);
        screen.AddChild(column);
        column.AddChild(new Label { Text = "zZ", HorizontalAlignment = HorizontalAlignment.Center, LabelSettings = new LabelSettings { FontSize = 48, FontColor = Palette.Sleep } });
        sleepLabel = MakeLabel("", 20, Colors.White);
        sleepLabel.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(sleepLabel);
        sleepBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(360, 10),
                                     SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        column.AddChild(sleepBar);
        var note = MakeLabel("La simulación corre de fondo mientras duermes.", 14, Palette.TextDim);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(note);
    }

    readonly List<CanvasItem> hiddenForSleep = [];
    bool hiddenSleeping;

    /// <summary>
    /// Durmiendo, la noche se simula en otro hilo (GameSession.SleepSome) y nada más puede leer la simulación: lo que se
    /// ve del HUD (minimapa, mapa, gráficos, menú...) se esconde bajo la pantalla de dormir, para que no se dibuje, y vuelve
    /// como estaba al despertar.
    /// </summary>
    void HideForSleep(bool sleeping)
    {
        if (sleeping == hiddenSleeping) return;
        hiddenSleeping = sleeping;
        if (sleeping)
        {
            if (inventoryPanel.Visible) ShowInventory(false); // y vuelve a correr el tiempo al despertar
            foreach (var child in GetChildren())
            {
                if (child is not CanvasItem { Visible: true } item || item == sleepScreen) continue;
                item.Visible = false;
                hiddenForSleep.Add(item);
            }
            return;
        }
        foreach (var item in hiddenForSleep) item.Visible = true;
        hiddenForSleep.Clear();
    }

    void ShowControls(bool on)
    {
        controlsPanel.Visible = on;
        if (on) menu.Visible = bigMap.Visible = false;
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
        charts = new ChartPanel("N", chartHeight: 200);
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
        confirmStart = false; // la confirmación de ir al inicio vale solo mientras sigue abierto
        startButton.Text = StartText;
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
