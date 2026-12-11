using System.Globalization;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Lo que eligió el menú de inicio para la partida que empieza: las opciones, escritas como en la línea de comandos, y los
/// ajustes cambiados sin guardar, si los hay. El juego (2D o 3D) las toma una vez, al empezar; si se abrió su escena
/// directo, sin pasar por el menú, usa las de la línea de comandos.
/// </summary>
public static class GameStart
{
    /// <summary>Las opciones elegidas, como en la línea de comandos (null: no se pasó por el menú).</summary>
    public static string[]? Args { get; set; }
    /// <summary>Los ajustes cambiados sin guardar (null: los del archivo de --config).</summary>
    public static SimConfig? EditedConfig { get; set; }

    /// <summary>Las opciones de esta partida: las del menú (y las borra, para que no se usen dos veces) o las de la línea de comandos.</summary>
    public static GameOptions TakeOptions(Func<string, string, bool>? other = null)
    {
        var options = GameOptions.Parse(Args ?? OS.GetCmdlineUserArgs(), other);
        options.EditedConfig = EditedConfig;
        Args = null;
        EditedConfig = null;
        return options;
    }
}

/// <summary>
/// El menú de inicio del juego (escena Inicio.tscn; lo abren abrir_juego.bat y abrir_juego3d.bat sin opciones, y el botón
/// "Menú de inicio" del menú del juego). Se elige:
///   - la modalidad: libre (el tiempo corre a 1× sin parar) o jornada (vivir un día y dormir tres, ver <see cref="GameSession"/>);
///   - la vista: 2D (<see cref="Game"/>) o 3D (<see cref="Game3D"/>);
///   - con el modo avanzado prendido: la configuración de la simulación (sim/configs y las guardadas) y sus ajustes, con el
///     mismo panel del visor (<see cref="ConfigEditor"/>: lo cambiado sin guardar se juega igual), la semilla, el día y la
///     hora en que parte, con cuántas monedas y tramos de cerca, el ritmo de la jornada y los días que pasan durmiendo, y
///     las opciones de desarrollador. Apagado, el juego parte como siempre (juego.json, semilla 1, el día 3).
/// Recuerda lo elegido para la próxima vez (user://inicio.cfg). Jugar (o Enter) arma las opciones como las de la línea de
/// comandos del juego (<see cref="GameOptions"/>), las deja en <see cref="GameStart"/> y abre el juego.
///
/// Opciones de línea de comandos (después de "--"; se leen solo la primera vez que se abre en la sesión):
///   --view 2d|3d (la vista elegida al abrir)   --advanced (prende el modo avanzado)   --settings (abre los ajustes)
///   --set &lt;campo&gt;=&lt;valor&gt; (en los ajustes, como en el visor; prende el modo avanzado)   --play (juega de inmediato, con lo elegido)   --menu-screenshot &lt;ruta.png&gt; (guarda una captura del menú y cierra).
///   Las demás pasan al juego tal cual (por ejemplo, con --play, --screenshot &lt;ruta.png&gt;).
/// </summary>
public partial class StartMenu : Control
{
    public const string ScenePath = "res://Inicio.tscn";
    const string Scene2D = "res://Juego.tscn", Scene3D = "res://Juego3D.tscn";
    const string SavePath = "user://inicio.cfg";
    const string DefaultConfig = "juego.json";
    const int DefaultSeed = 1;
    const int DefaultDay = 3;
    /// <summary>En la libre parte el día 3 a las 17, al atardecer (como <see cref="GameOptions"/>); en la jornada, a las 5:30.</summary>
    const double FreeStartHour = 17;
    const float ColumnWidth = 660;
    const int DefaultTicksPerDay = 4500;

    static readonly Color Background = new(0.06f, 0.07f, 0.09f);
    static readonly Color Accent = new(1.0f, 0.86f, 0.40f);
    static readonly Color ChangedColor = new(1.00f, 0.80f, 0.30f);

    /// <summary>La línea de comandos se lee solo la primera vez: al volver del juego manda lo recordado.</summary>
    static bool argsRead;

    readonly List<string> configFiles = [];
    readonly List<string> passThrough = [];
    string configDir = "";
    SimConfig? preset;        // la configuración elegida, tal como está en su archivo (null si no se pudo leer)
    SimConfig? defaultPreset; // juego.json: con la que se juega sin el modo avanzado

    bool jornada, view3D;
    bool playNow;
    int playCountdown = -1;
    string? screenshotPath;
    int screenshotCountdown = -1;

    Button freeButton = null!, jornadaButton = null!, view2DButton = null!, view3DButton = null!;
    Label modeHint = null!, viewHint = null!, startHint = null!;
    CheckButton advancedBox = null!;
    Control advancedPanel = null!;
    OptionButton configPicker = null!;
    Button settingsButton = null!;
    Label editedLabel = null!;
    SpinBox seedBox = null!, dayBox = null!, moneyBox = null!, fencesBox = null!, minutesBox = null!, sleepDaysBox = null!;
    OptionButton hourPicker = null!;
    Label minutesHint = null!;
    CheckButton devMapBox = null!, devChartsBox = null!;
    Label errorLabel = null!;
    ConfigEditor editor = null!;
    Control loading = null!;
    Label loadingLabel = null!;

    public override void _Ready()
    {
        configDir = Main.FindConfigDir();
        defaultPreset = TryLoad(Path.Combine(configDir, DefaultConfig), out _);
        SetAnchorsPreset(LayoutPreset.FullRect);
        Build();
        ResetAdvanced();
        Load();
        ReadArgs();
        Refresh();
        CrashTrail.Status = () => $"menú de inicio: {(jornada ? "jornada" : "libre")}, {(view3D ? "3D" : "2D")}" +
                                  (Advanced ? $", avanzado: {configPicker.Text}, semilla {seedBox.Value}" : "");
        if (playNow) Play();
        if (screenshotPath != null) screenshotCountdown = 30;
    }

    public override void _Process(double delta)
    {
        if (playCountdown > 0 && --playCountdown == 0)
        {
            // Dos cuadros después de Jugar: alcanza a verse el aviso de que se prepara el mundo (el juego tarda unos segundos en partir).
            var error = GetTree().ChangeSceneToFile(view3D ? Scene3D : Scene2D);
            if (error != Error.Ok)
            {
                loading.Visible = false;
                playCountdown = -1;
                ShowError($"No pude abrir el juego: {error}");
            }
        }
        if (screenshotCountdown > 0 && --screenshotCountdown == 0) SaveScreenshotAndQuit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return; // escribiendo en un número o en los ajustes
        switch (key.Keycode)
        {
            case Key.Enter or Key.KpEnter:
                Play();
                break;
            case Key.E when Advanced:
                ShowSettings(!editor.Visible);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    bool Advanced => advancedBox.ButtonPressed;
    double Hour => hourPicker.Selected / 2.0;
    double DefaultHour => jornada ? GameSession.WakeHour : FreeStartHour;
    int DefaultMoney => (preset?.Shop ?? new ShopConfig()).StartMoney;
    string? CurrentConfigPath => configPicker.GetSelectedId() is var id && id >= 0 && id < configFiles.Count ? configFiles[id] : null;

    // ------------------------------------------------------------------ pantalla

    void Build()
    {
        var background = new ColorRect { Color = Background };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(background);

        // A la izquierda el menú (al centro de lo que queda), y a la derecha los ajustes, cuando están abiertos.
        var row = new HBoxContainer();
        row.SetAnchorsPreset(LayoutPreset.FullRect);
        row.AddThemeConstantOverride("separation", 0);
        AddChild(row);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        row.AddChild(scroll);
        var center = new CenterContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        scroll.AddChild(center);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 24);
        center.AddChild(margin);
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(ColumnWidth, 0) };
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        column.AddChild(MakeLabel("UtopiaColor", 40, Colors.White));
        column.AddChild(Hint("Un mundo que evoluciona solo: atrapa conejos, cultiva, cerca corrales y elige qué parejas crían.", 15));

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", PanelStyle());
        column.AddChild(panel);
        var inner = new VBoxContainer();
        inner.AddThemeConstantOverride("separation", 8);
        panel.AddChild(inner);

        inner.AddChild(MakeLabel("Modalidad de juego", 17, Palette.TextDim));
        var modes = new ButtonGroup();
        freeButton = Choice("Libre", modes);
        freeButton.Pressed += () => SetJornada(false);
        jornadaButton = Choice("Jornada", modes);
        jornadaButton.Pressed += () => SetJornada(true);
        inner.AddChild(Row(8, freeButton, jornadaButton));
        modeHint = Hint("");
        inner.AddChild(modeHint);

        inner.AddChild(new HSeparator());
        inner.AddChild(MakeLabel("Vista", 17, Palette.TextDim));
        var views = new ButtonGroup();
        view2DButton = Choice("2D: desde arriba", views);
        view2DButton.Pressed += () => SetView3D(false);
        view3DButton = Choice("3D: detrás del jugador", views);
        view3DButton.Pressed += () => SetView3D(true);
        inner.AddChild(Row(8, view2DButton, view3DButton));
        viewHint = Hint("");
        inner.AddChild(viewHint);

        inner.AddChild(new HSeparator());
        startHint = Hint("");
        inner.AddChild(startHint);

        inner.AddChild(new HSeparator());
        advancedBox = new CheckButton { Text = "Modo avanzado: la configuración de la simulación y más", FocusMode = FocusModeEnum.None };
        advancedBox.AddThemeFontSizeOverride("font_size", 16);
        advancedBox.Toggled += on =>
        {
            advancedPanel.Visible = on;
            if (!on) ShowSettings(false);
            Refresh();
        };
        inner.AddChild(advancedBox);
        BuildAdvanced(inner);

        errorLabel = Hint("");
        errorLabel.AddThemeColorOverride("font_color", Palette.Danger);
        errorLabel.Visible = false;
        column.AddChild(errorLabel);

        var play = new Button { Text = "Jugar", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 54), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        play.AddThemeFontSizeOverride("font_size", 24);
        var ink = new Color(0.08f, 0.07f, 0.04f);
        foreach (var color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            play.AddThemeColorOverride(color, ink);
        play.AddThemeStyleboxOverride("normal", ButtonStyle(new Color(0.88f, 0.72f, 0.30f), null));
        play.AddThemeStyleboxOverride("hover", ButtonStyle(new Color(0.98f, 0.82f, 0.38f), null));
        play.AddThemeStyleboxOverride("pressed", ButtonStyle(new Color(0.78f, 0.62f, 0.24f), null));
        play.Pressed += Play;
        var quit = new Button { Text = "Salir", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 54) };
        quit.AddThemeFontSizeOverride("font_size", 18);
        quit.Pressed += () => GetTree().Quit();
        column.AddChild(Row(10, play, quit));
        column.AddChild(Hint("Enter: jugar  ·  En el juego, Esc abre el menú: los controles, la jornada y la vuelta a este inicio."));

        editor = new ConfigEditor
        {
            ConfigDir = configDir,
            Visible = false,
            CustomMinimumSize = new Vector2(ConfigEditor.Width, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ApplyText = "Jugar con estos valores",
            ApplyTooltip = "Empieza la partida con estos valores (no los guarda: para eso, Guardar)",
        };
        row.AddChild(editor);
        editor.ApplyRequested += _ => Play();
        editor.CloseRequested += () => ShowSettings(false);
        editor.DraftChanged += RefreshEdited;
        editor.Saved += path =>
        {
            LoadConfigList(path);
            OnConfigSelected();
        };
        editor.Deleted += (deleted, basePath) =>
        {
            LoadConfigList(basePath != null && File.Exists(basePath) ? basePath : DefaultConfig);
            preset = TryLoad(CurrentConfigPath, out _);
            editor.SetBaseline(CurrentConfigPath!, preset); // se queda con los ajustes, ahora comparados con la que extendía
            Refresh();
        };

        // Mientras se prepara el mundo (el juego tarda unos segundos en partir).
        var cover = new ColorRect { Color = new Color(0.02f, 0.03f, 0.06f), Visible = false, MouseFilter = MouseFilterEnum.Stop };
        cover.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(cover);
        loading = cover;
        loadingLabel = MakeLabel("", 22, Colors.White);
        loadingLabel.HorizontalAlignment = HorizontalAlignment.Center;
        loadingLabel.VerticalAlignment = VerticalAlignment.Center;
        loadingLabel.SetAnchorsPreset(LayoutPreset.FullRect);
        cover.AddChild(loadingLabel);
    }

    void BuildAdvanced(VBoxContainer parent)
    {
        var box = new VBoxContainer { Visible = false };
        box.AddThemeConstantOverride("separation", 8);
        parent.AddChild(box);
        advancedPanel = box;

        var grid = Grid(box);
        configPicker = new OptionButton
        {
            FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = "Los archivos de sim/configs (los del juego primero) y los guardados desde los ajustes",
            FitToLongestItem = false, // si no, se ensancha hasta el nombre más largo
            ClipText = true,
        };
        configPicker.ItemSelected += _ => OnConfigSelected();
        settingsButton = new Button { Text = "Ajustes (E)", ToggleMode = true, FocusMode = FocusModeEnum.None,
                                      TooltipText = "Ver y cambiar cada valor de la configuración, como en el visor" };
        settingsButton.Toggled += ShowSettings;
        AddRow(grid, "Configuración", Row(6, configPicker, settingsButton));
        seedBox = Number(0, 999_999_999, 1, 130);
        var random = new Button { Text = "Al azar", FocusMode = FocusModeEnum.None };
        random.Pressed += () => seedBox.Value = Random.Shared.Next(2, 1_000_000);
        AddRow(grid, "Semilla", Row(6, seedBox, random));
        dayBox = Number(1, 60, 1, 90);
        hourPicker = new OptionButton { FocusMode = FocusModeEnum.None };
        for (int i = 0; i < 48; i++) hourPicker.AddItem(HourText(i / 2.0));
        hourPicker.ItemSelected += _ => Refresh();
        AddRow(grid, "Partir el día", Row(6, dayBox, MakeLabel("a las", 14, Palette.TextDim), hourPicker));
        moneyBox = Number(0, 100_000, 1, 110);
        AddRow(grid, "Monedas al empezar", moneyBox);
        fencesBox = Number(0, 500, 1, 110);
        AddRow(grid, "Tramos de cerca al empezar", fencesBox);
        editedLabel = Hint("Hay ajustes cambiados sin guardar: se juega con ellos (en los ajustes, Guardar los deja como una configuración nueva).");
        editedLabel.AddThemeColorOverride("font_color", ChangedColor);
        box.AddChild(editedLabel);

        box.AddChild(MakeLabel("Jornada", 15, Palette.TextDim));
        grid = Grid(box);
        minutesBox = Number(0.25, 10, 0.25, 110);
        minutesBox.Suffix = "min";
        minutesHint = MakeLabel("", 14, Palette.TextDim);
        AddRow(grid, "Una hora del día dura", Row(8, minutesBox, minutesHint));
        sleepDaysBox = Number(0, 30, 1, 110);
        AddRow(grid, "Días que pasan durmiendo", Row(8, sleepDaysBox, MakeLabel("además de la noche", 14, Palette.TextDim)));

        box.AddChild(MakeLabel("Desarrollador", 15, Palette.TextDim));
        devMapBox = new CheckButton { Text = "Ver todo el mapa (todos los seres en el mapa, en vivo)", FocusMode = FocusModeEnum.None };
        box.AddChild(devMapBox);
        devChartsBox = new CheckButton { Text = "Gráficos (los del visor y los genes de cada especie)", FocusMode = FocusModeEnum.None };
        box.AddChild(devChartsBox);

        var reset = new Button { Text = "Valores por defecto", FocusMode = FocusModeEnum.None };
        reset.Pressed += ResetAdvanced;
        var note = Hint("Descarta también los ajustes sin guardar. Con el modo avanzado apagado se juega con los valores por defecto.");
        note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(Row(10, reset, note));
    }

    void Refresh()
    {
        freeButton.SetPressedNoSignal(!jornada);
        jornadaButton.SetPressedNoSignal(jornada);
        view2DButton.SetPressedNoSignal(!view3D);
        view3DButton.SetPressedNoSignal(view3D);

        int ticksPerDay = (Advanced ? preset : defaultPreset)?.World.TicksPerDay ?? DefaultTicksPerDay;
        double minutes = Advanced ? minutesBox.Value : GameSession.DefaultMinutesPerHour;
        int sleepDays = Advanced ? (int)sleepDaysBox.Value : GameSession.DefaultSleepDays;
        // Cuántas veces más lento que en la libre (30 ticks por segundo) va el reloj: una hora del día en `minutes` minutos.
        double slower = GameSession.TicksPerSecond / (ticksPerDay / 24.0 / (60 * minutes));
        modeHint.Text = jornada
            ? $"Vives un día, de 5:30 a 23:00, a {GameSession.JornadaPace(minutes)}, y duermes en el granero (Z): " +
              $"{GameSession.SleepDaysText(sleepDays)}, de fondo. Si a las 23:00 no te has acostado, te desmayas y pierdes lo " +
              "que llevas." + (slower > 1
                  ? $" Tú y los animales se mueven como en la libre, pero el reloj, el hambre y las plantas van ~{slower:0} " +
                    $"veces más lento; los animales sueltos crían menos ({GameSession.JornadaBreedChance * 100:0}% de las veces) " +
                    $"y los zorros cazan menos (resulta {GameSession.JornadaHuntChance * 100:0}% de las cazas). Con tiempo " +
                    "libre, los conejos se esconden en los arbustos hasta no verse, y los zorros (y tú, con R) los revisan."
                  : "")
            : $"El tiempo corre sin parar, a 1×: un día dura {GameSession.Decimal(ticksPerDay / GameSession.TicksPerSecond / 60)} " +
              "minutos. Juegas lo que quieras, sin dormir ni desmayarte.";
        viewHint.Text = view3D
            ? "Con relieve, agua y cielo de día y de noche; la cámara va detrás de ti (arrastrar con el mouse: girarla)."
            : "El mundo visto desde arriba, con la cámara siguiéndote (rueda: zoom).";

        int day = Advanced ? (int)dayBox.Value : DefaultDay;
        double hour = Advanced ? Hour : DefaultHour;
        int money = Advanced ? (int)moneyBox.Value : (defaultPreset?.Shop ?? new ShopConfig()).StartMoney;
        int fences = Advanced ? (int)fencesBox.Value : 0;
        string start = $"Partes el día {day} a las {HourText(hour)}, frente a tu granero, con {money} monedas" +
                       (fences > 0 ? $", {fences} tramos de cerca" : "") + " y la hoz.";
        if (jornada && (hour < GameSession.WakeHour || hour >= GameSession.FaintHour)) start += " Es de noche: duermes hasta las 5:30.";
        if (day > DefaultDay) start += " Cada día de más tarda unos segundos en prepararse.";
        startHint.Text = start;
        minutesHint.Text = $"el día: {GameSession.Decimal((GameSession.FaintHour - GameSession.WakeHour) * minutesBox.Value)} minutos";
        RefreshEdited();
    }

    void RefreshEdited() => editedLabel.Visible = editor.HasChanges;

    void SetJornada(bool on)
    {
        if (on != jornada)
        {
            double oldDefault = DefaultHour;
            jornada = on;
            if (Hour == oldDefault) SelectHour(DefaultHour); // la hora sigue a la modalidad, salvo que se haya cambiado
        }
        Refresh();
    }

    void SetView3D(bool on)
    {
        view3D = on;
        Refresh();
    }

    void ShowSettings(bool on)
    {
        editor.Visible = on;
        settingsButton.SetPressedNoSignal(on);
    }

    void ShowError(string? message)
    {
        errorLabel.Text = message ?? "";
        errorLabel.Visible = !string.IsNullOrEmpty(message);
    }

    void SelectHour(double hour) => hourPicker.Select(Math.Clamp((int)Math.Round(hour * 2), 0, hourPicker.ItemCount - 1));

    static string HourText(double hour) => $"{(int)hour:00}:{(int)Math.Round(hour % 1 * 60):00}";

    // ------------------------------------------------------------------ configuraciones

    /// <summary>
    /// Las configuraciones de sim/configs (primero las del juego) y las guardadas desde los ajustes, y deja elegida
    /// <paramref name="wanted"/> (una ruta, o un nombre en sim/configs; si no está, juego.json).
    /// </summary>
    void LoadConfigList(string wanted)
    {
        configFiles.Clear();
        configPicker.Clear();
        var all = Directory.Exists(configDir) ? Directory.GetFiles(configDir, "*.json").OrderBy(f => f).ToList() : [];
        var game = all.Where(f => Path.GetFileName(f).StartsWith("juego", StringComparison.Ordinal)).ToList();
        string savedDir = Path.Combine(configDir, ConfigEditor.SavedFolder);
        AddGroup("Del juego", game);
        AddGroup("Del visor y los experimentos", all.Except(game).ToList());
        AddGroup("Guardadas en los ajustes", Directory.Exists(savedDir) ? Directory.GetFiles(savedDir, "*.json").OrderBy(f => f).ToList() : []);

        string path = Path.GetFullPath(Path.IsPathRooted(wanted) ? wanted : Path.Combine(configDir, wanted));
        if (!configFiles.Contains(path) && File.Exists(path)) AddGroup("Otra", [path]);
        int id = configFiles.IndexOf(path);
        if (id < 0) id = configFiles.FindIndex(f => Path.GetFileName(f) == DefaultConfig);
        if (id >= 0) configPicker.Select(configPicker.GetItemIndex(id));
    }

    void AddGroup(string title, List<string> files)
    {
        if (files.Count == 0) return;
        configPicker.AddSeparator(title);
        foreach (var file in files)
        {
            string rel = Path.GetRelativePath(configDir, file).Replace('\\', '/');
            configPicker.AddItem(rel.EndsWith(".json", StringComparison.Ordinal) ? rel[..^5] : rel, configFiles.Count);
            configFiles.Add(Path.GetFullPath(file));
        }
    }

    /// <summary>Se eligió otra configuración: los ajustes vuelven a sus valores, y las monedas a las suyas (si no se cambiaron).</summary>
    void OnConfigSelected()
    {
        int oldMoney = DefaultMoney;
        preset = TryLoad(CurrentConfigPath, out string? error);
        ShowError(error);
        if (CurrentConfigPath is { } path) editor.SetPreset(path, preset);
        if ((int)moneyBox.Value == oldMoney) moneyBox.Value = DefaultMoney;
        Refresh();
    }

    static SimConfig? TryLoad(string? path, out string? error)
    {
        error = null;
        if (path == null) return null;
        try
        {
            return SimConfig.Load(path);
        }
        catch (Exception e) when (e is ConfigException or IOException or UnauthorizedAccessException)
        {
            error = $"No pude leer {Path.GetFileName(path)}: {e.Message}";
            return null;
        }
    }

    void ResetAdvanced()
    {
        LoadConfigList(DefaultConfig);
        OnConfigSelected();
        moneyBox.Value = DefaultMoney;
        seedBox.Value = DefaultSeed;
        dayBox.Value = DefaultDay;
        SelectHour(DefaultHour);
        fencesBox.Value = 0;
        minutesBox.Value = GameSession.DefaultMinutesPerHour;
        sleepDaysBox.Value = GameSession.DefaultSleepDays;
        devMapBox.ButtonPressed = devChartsBox.ButtonPressed = false;
        Refresh();
    }

    // ------------------------------------------------------------------ jugar

    /// <summary>Arma las opciones del juego con lo elegido y lo abre (después de mostrar que se prepara el mundo).</summary>
    void Play()
    {
        if (playCountdown >= 0) return;
        var args = new List<string>();
        SimConfig? edited = null;
        if (jornada) args.Add("--jornada");
        if (Advanced)
        {
            if (CurrentConfigPath is not { } path || preset == null)
            {
                ShowError(errorLabel.Visible ? errorLabel.Text : "Elige una configuración que se pueda leer.");
                return;
            }
            if (editor.HasChanges)
            {
                edited = editor.DraftForRun(out string? problem);
                if (edited == null)
                {
                    ShowError($"Los ajustes tienen valores que no sirven (en rojo, en los ajustes): {problem}");
                    ShowSettings(true);
                    return;
                }
            }
            args.AddRange(["--config", path, "--seed", Invariant(seedBox.Value)]);
            if (StartDays() is { } days) args.AddRange(["--advance-days", Invariant(days)]);
            if ((int)moneyBox.Value != DefaultMoney) args.AddRange(["--money", Invariant(moneyBox.Value)]);
            if (fencesBox.Value > 0) args.AddRange(["--fences", Invariant(fencesBox.Value)]);
            if (minutesBox.Value != GameSession.DefaultMinutesPerHour) args.AddRange(["--minutes-per-hour", Invariant(minutesBox.Value)]);
            if ((int)sleepDaysBox.Value != GameSession.DefaultSleepDays) args.AddRange(["--sleep-days", Invariant(sleepDaysBox.Value)]);
            if (devMapBox.ButtonPressed) args.Add("--dev-map");
            if (devChartsBox.ButtonPressed) args.Add("--dev-charts");
        }
        args.AddRange(passThrough);
        GameStart.Args = [.. args];
        GameStart.EditedConfig = edited;
        Save();
        GD.Print($"inicio: {(view3D ? "3D" : "2D")}, {(jornada ? "jornada" : "libre")}: {string.Join(' ', args)}" +
                 (edited != null ? " (con ajustes cambiados)" : ""));

        ShowError(null);
        int day = Advanced ? (int)dayBox.Value : DefaultDay;
        loadingLabel.Text = $"Preparando el mundo…\nLa simulación corre hasta el día {day} a las {HourText(Advanced ? Hour : DefaultHour)}.";
        loading.Visible = true;
        playCountdown = 2;
    }

    /// <summary>
    /// Los días que avanza la simulación antes de empezar, o null si es lo de siempre (el día 3 a las 17 o, en la jornada,
    /// a las 5:30: lo pone <see cref="GameOptions"/>).
    /// </summary>
    double? StartDays()
    {
        int day = (int)dayBox.Value;
        double hour = Hour;
        if (day == DefaultDay && hour == DefaultHour) return null;
        if (jornada && hour == GameSession.WakeHour) hour += 0.01; // a las 5:30 justas, por redondeo, podría ser de noche todavía
        return day - 1 + hour / 24;
    }

    static string Invariant(double x) => x.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ recordar lo elegido (user://inicio.cfg)

    void Save()
    {
        var file = new ConfigFile();
        file.SetValue("inicio", "jornada", jornada);
        file.SetValue("inicio", "vista3d", view3D);
        file.SetValue("inicio", "avanzado", Advanced);
        if (CurrentConfigPath is { } path) file.SetValue("avanzado", "config", Path.GetRelativePath(configDir, path).Replace('\\', '/'));
        file.SetValue("avanzado", "semilla", seedBox.Value);
        file.SetValue("avanzado", "dia", dayBox.Value);
        file.SetValue("avanzado", "hora", Hour == DefaultHour ? -1 : Hour);                       // -1: la de la modalidad
        file.SetValue("avanzado", "monedas", (int)moneyBox.Value == DefaultMoney ? -1 : moneyBox.Value); // -1: las de la configuración
        file.SetValue("avanzado", "cercas", fencesBox.Value);
        file.SetValue("avanzado", "minutosPorHora", minutesBox.Value);
        file.SetValue("avanzado", "diasDurmiendo", sleepDaysBox.Value);
        file.SetValue("avanzado", "verTodoElMapa", devMapBox.ButtonPressed);
        file.SetValue("avanzado", "graficos", devChartsBox.ButtonPressed);
        var error = file.Save(SavePath);
        if (error != Error.Ok) GD.PushWarning($"No pude recordar lo elegido en {SavePath}: {error}");
    }

    void Load()
    {
        var file = new ConfigFile();
        if (file.Load(SavePath) != Error.Ok) return; // la primera vez: los valores por defecto
        jornada = file.GetValue("inicio", "jornada", false).AsBool();
        view3D = file.GetValue("inicio", "vista3d", false).AsBool();
        string config = file.GetValue("avanzado", "config", DefaultConfig).AsString();
        LoadConfigList(Path.Combine(configDir, config));
        OnConfigSelected();
        seedBox.Value = file.GetValue("avanzado", "semilla", DefaultSeed).AsDouble();
        dayBox.Value = file.GetValue("avanzado", "dia", DefaultDay).AsDouble();
        double hour = file.GetValue("avanzado", "hora", -1).AsDouble();
        SelectHour(hour >= 0 ? hour : DefaultHour);
        double money = file.GetValue("avanzado", "monedas", -1).AsDouble();
        if (money >= 0) moneyBox.Value = money;
        fencesBox.Value = file.GetValue("avanzado", "cercas", 0).AsDouble();
        minutesBox.Value = file.GetValue("avanzado", "minutosPorHora", GameSession.DefaultMinutesPerHour).AsDouble();
        sleepDaysBox.Value = file.GetValue("avanzado", "diasDurmiendo", GameSession.DefaultSleepDays).AsDouble();
        devMapBox.ButtonPressed = file.GetValue("avanzado", "verTodoElMapa", false).AsBool();
        devChartsBox.ButtonPressed = file.GetValue("avanzado", "graficos", false).AsBool();
        advancedBox.ButtonPressed = file.GetValue("inicio", "avanzado", false).AsBool();
    }

    // ------------------------------------------------------------------ línea de comandos y captura

    void ReadArgs()
    {
        if (argsRead) return;
        argsRead = true;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--view": view3D = value.Equals("3d", StringComparison.OrdinalIgnoreCase); i++; break;
                case "--advanced": advancedBox.ButtonPressed = true; break;
                case "--settings": advancedBox.ButtonPressed = true; ShowSettings(true); break;
                case "--set":
                    // Como en el visor: escribe el valor en los ajustes (y prende el modo avanzado, para que se use).
                    advancedBox.ButtonPressed = true;
                    int eq = value.IndexOf('=');
                    if (eq < 0 || !editor.SetField(value[..eq], value[(eq + 1)..])) GD.PushWarning($"--set: no encontré el campo de '{value}'");
                    i++;
                    break;
                case "--play": playNow = true; break;
                case "--menu-screenshot": screenshotPath = value; i++; break;
                default: passThrough.Add(args[i]); break; // para el juego
            }
        }
    }

    void SaveScreenshotAndQuit()
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(screenshotPath!);
        GD.Print(error == Error.Ok ? $"Captura guardada en {screenshotPath}" : $"No pude guardar la captura: {error}");
        GetTree().Quit();
    }

    // ------------------------------------------------------------------ piezas

    static StyleBoxFlat PanelStyle() => new()
    {
        BgColor = Palette.PanelBg,
        CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
        ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 14, ContentMarginBottom = 14,
    };

    /// <summary>Un botón de una opción de un grupo (modalidad o vista): se ve apretado el elegido.</summary>
    static Button Choice(string text, ButtonGroup group)
    {
        var button = new Button
        {
            Text = text, ToggleMode = true, ButtonGroup = group, FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 44),
        };
        button.AddThemeFontSizeOverride("font_size", 18);
        button.AddThemeColorOverride("font_pressed_color", Accent);
        button.AddThemeColorOverride("font_hover_pressed_color", Accent);
        button.AddThemeStyleboxOverride("normal", ButtonStyle(new Color(0.13f, 0.14f, 0.17f), new Color(1, 1, 1, 0.10f)));
        button.AddThemeStyleboxOverride("hover", ButtonStyle(new Color(0.17f, 0.18f, 0.22f), new Color(1, 1, 1, 0.22f)));
        var chosen = ButtonStyle(new Color(0.20f, 0.18f, 0.11f), Accent);
        button.AddThemeStyleboxOverride("pressed", chosen);
        button.AddThemeStyleboxOverride("hover_pressed", chosen);
        return button;
    }

    /// <summary>El fondo de un botón: redondeado y, si se da, con borde.</summary>
    static StyleBoxFlat ButtonStyle(Color background, Color? border)
    {
        var style = new StyleBoxFlat
        {
            BgColor = background,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 6, ContentMarginBottom = 6,
        };
        if (border is { } b)
        {
            style.BorderColor = b;
            style.BorderWidthLeft = style.BorderWidthRight = style.BorderWidthTop = style.BorderWidthBottom = 2;
        }
        return style;
    }

    SpinBox Number(double min, double max, double step, float width)
    {
        var box = new SpinBox { MinValue = min, MaxValue = max, Step = step, Rounded = step >= 1, CustomMinimumSize = new Vector2(width, 0) };
        box.ValueChanged += _ => Refresh();
        return box;
    }

    static GridContainer Grid(Container parent)
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 8);
        parent.AddChild(grid);
        return grid;
    }

    static void AddRow(GridContainer grid, string label, Control control)
    {
        grid.AddChild(MakeLabel(label, 15, Colors.White));
        // Una fila (como la configuración con su botón) ocupa todo el ancho; un número solo, lo suyo.
        control.SizeFlagsHorizontal = control is HBoxContainer ? SizeFlags.ExpandFill : SizeFlags.ShrinkBegin;
        grid.AddChild(control);
    }

    static HBoxContainer Row(int separation, params Control[] children)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", separation);
        foreach (var child in children) row.AddChild(child);
        return row;
    }

    static Label Hint(string text, int size = 14)
    {
        var label = MakeLabel(text, size, Palette.TextDim);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
