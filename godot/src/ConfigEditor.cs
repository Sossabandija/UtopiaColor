using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Panel de ajustes: todos los campos de la configuración, editables, partiendo de la elegida arriba (las de
/// sim/configs son las preselecciones). Los campos se leen de las clases de SimConfig por reflexión, así que un campo
/// nuevo aparece solo, con su comentario /// como ayuda (ver <see cref="ConfigDocs"/>).
///   - Lo que cambia respecto a la configuración elegida se marca en amarillo; ↺ lo vuelve a su valor.
///   - "Aplicar y reiniciar" parte una simulación nueva con estos valores.
///   - "Guardar" la escribe en sim/configs/guardadas/ como una capa: "extends" la elegida y solo lo que cambió
///     (<see cref="ConfigLayer"/>). Queda en la lista de configuraciones, y la consola la puede correr.
/// </summary>
public partial class ConfigEditor : PanelContainer
{
    public const float Width = 470;
    public const string SavedFolder = "guardadas";

    /// <summary>Pide reiniciar la simulación con esta configuración (validada; es una copia).</summary>
    public event Action<SimConfig>? ApplyRequested;
    /// <summary>Se guardó una configuración en este archivo.</summary>
    public event Action<string>? Saved;
    /// <summary>Se borró este archivo de guardadas; el segundo es el archivo que extendía (o null).</summary>
    public event Action<string, string?>? Deleted;
    public event Action? CloseRequested;
    /// <summary>Cambió algún valor de los ajustes (o la configuración con que se comparan).</summary>
    public event Action? DraftChanged;

    /// <summary>Carpeta sim/configs.</summary>
    public string ConfigDir { get; set; } = "";
    /// <summary>El botón que pide <see cref="ApplyRequested"/> y su ayuda (se fijan antes de agregar el panel).</summary>
    public string ApplyText { get; set; } = "Aplicar y reiniciar";
    public string ApplyTooltip { get; set; } = "Parte una simulación nueva con estos valores (no los guarda)";
    string SavedDir => Path.Combine(ConfigDir, SavedFolder);

    string? presetPath;
    JsonObject? presetJson;
    SimConfig? preset;
    SimConfig? draft;
    string? runningJson;
    List<ConfigChange> changes = [];
    string? problems;

    readonly HashSet<string> expanded = ["species"];
    readonly List<Section> sections = [];
    readonly List<Row> rows = [];
    int restoreScroll = -1;
    int restoreFrames;
    string? confirmOverwrite;
    string? confirmDelete;

    ScrollContainer scroll = null!;
    VBoxContainer tree = null!;
    VBoxContainer changesBox = null!;
    LineEdit filter = null!;
    Label presetLabel = null!;
    Label summary = null!;
    Button changesButton = null!;
    Label problemsLabel = null!;
    Button applyButton = null!;
    Button discardButton = null!;
    LineEdit nameEdit = null!;
    LineEdit noteEdit = null!;
    Button saveButton = null!;
    Button deleteButton = null!;
    Label messageLabel = null!;

    static readonly Color ChangedColor = new(1.00f, 0.80f, 0.30f);
    static readonly Color OffColor = new(0.50f, 0.52f, 0.56f);
    static readonly Color BadColor = new(1.00f, 0.40f, 0.35f);
    static readonly object Missing = new();
    static readonly NullabilityInfoContext Nullability = new();

    /// <summary>Orden de las secciones de arriba (lo que más se cambia primero).</summary>
    static readonly string[] RootOrder = ["species", "seasons", "world", "predation", "needs", "movement", "pen", "shop", "genes"];

    /// <summary>Nombre en castellano de cada bloque (la clave del JSON va al lado).</summary>
    static readonly Dictionary<string, string> TitleNames = new()
    {
        ["species"] = "Especies", ["seasons"] = "Estaciones", ["world"] = "Mundo", ["predation"] = "Depredación",
        ["needs"] = "Necesidades", ["movement"] = "Movimiento", ["genes"] = "Genes", ["list"] = "lista de estaciones",
        ["plant"] = "planta", ["dispersal"] = "dispersión de semillas", ["wind"] = "viento", ["fruit"] = "fruto",
        ["burr"] = "abrojo", ["seedling"] = "brote", ["burrows"] = "madrigueras", ["dig"] = "cavar", ["collapse"] = "derrumbes",
        ["refuge"] = "refugio", ["cover"] = "cobertura", ["diploid"] = "genética diploide", ["epigenetics"] = "epigenética",
        ["territory"] = "territorio", ["oldPrey"] = "veda: presas viejas", ["initialJitter"] = "variación inicial",
        ["initialJitterByGene"] = "variación inicial por gen", ["mutation"] = "mutación", ["initialGenes"] = "genes iniciales",
        ["tilledLoss"] = "pérdida de tierra revuelta", ["pen"] = "Corrales (juego)", ["shop"] = "Granero (juego)",
        ["harvest"] = "cosecha", ["furrows"] = "surcos (juego)",
    };

    /// <summary>Campos de SpeciesConfig que solo usan los animales (en las plantas no se muestran).</summary>
    static readonly HashSet<string> AnimalOnly =
    [
        "InitialFood", "BreedMinFood", "PredationHalfWidth", "OldPrey", "Eats", "Speed", "NeedRates", "Inheritance",
        "PreferredStageGene", "DietGene", "DietExponent", "DigestDays", "MateRangeTiles", "Burrows", "Cover", "Epigenetics", "Territory",
        "FearsPlayer", "FoodChoice",
    ];

    sealed class Section
    {
        public required string Path;
        public required string Title;
        public Section? Parent;
        public required VBoxContainer Box;
        public required Button Fold;
        public required Control Body;
        public required VBoxContainer Content;
        public Button? Reset;
        public bool HasContent;
        public bool Expanded;
        public bool Off;
    }

    sealed class Row
    {
        public required string Path;
        public Section? Parent;
        public required VBoxContainer Root;
        public required Label Label;
        public Button? Reset;
        public string Search = "";
    }

    public override void _Ready()
    {
        var style = new StyleBoxFlat
        {
            BgColor = Palette.PanelBg,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10,
            BorderWidthRight = 1, BorderColor = new Color(1, 1, 1, 0.12f),
        };
        AddThemeStyleboxOverride("panel", style);

        var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 6);
        AddChild(column);

        var titleRow = new HBoxContainer();
        column.AddChild(titleRow);
        var title = Text("Ajustes del mapa", 18, Colors.White);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleRow.AddChild(title);
        var close = SmallButton("✕", "Cerrar (E)");
        close.Pressed += () => CloseRequested?.Invoke();
        titleRow.AddChild(close);

        presetLabel = Text("", 13, Palette.TextDim);
        presetLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(presetLabel);

        filter = new LineEdit { PlaceholderText = "Buscar un campo (por ejemplo: fruit, invierno, maxPlants)", ClearButtonEnabled = true };
        Small(filter);
        filter.TextChanged += _ => ApplyFilter();
        column.AddChild(filter);

        scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(scroll);
        var inner = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(inner);
        changesBox = new VBoxContainer { Visible = false };
        inner.AddChild(changesBox);
        tree = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tree.AddThemeConstantOverride("separation", 2);
        inner.AddChild(tree);

        var summaryRow = new HBoxContainer();
        column.AddChild(summaryRow);
        summary = Text("", 13, Palette.TextDim);
        summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        summary.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        summaryRow.AddChild(summary);
        changesButton = new Button { Text = "ver cambios", ToggleMode = true, FocusMode = FocusModeEnum.None };
        Small(changesButton);
        changesButton.Toggled += on =>
        {
            changesBox.Visible = on;
            if (on) scroll.ScrollVertical = 0;
        };
        summaryRow.AddChild(changesButton);

        problemsLabel = Text("", 12, BadColor);
        problemsLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(problemsLabel);

        var actions = new HBoxContainer();
        column.AddChild(actions);
        applyButton = new Button { Text = ApplyText, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = ApplyTooltip };
        applyButton.Pressed += Apply;
        actions.AddChild(applyButton);
        discardButton = new Button { Text = "Descartar cambios", FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Vuelve a los valores de la configuración elegida" };
        discardButton.Pressed += Discard;
        actions.AddChild(discardButton);

        var saveRow = new HBoxContainer();
        column.AddChild(saveRow);
        nameEdit = new LineEdit { PlaceholderText = "nombre (en sim/configs/guardadas)", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Small(nameEdit);
        nameEdit.TextChanged += _ => ClearConfirmations();
        nameEdit.TextSubmitted += _ => Save();
        saveRow.AddChild(nameEdit);
        saveButton = new Button { Text = "Guardar", FocusMode = FocusModeEnum.None, TooltipText = "Guarda estos valores como una configuración nueva: una capa con \"extends\" de la elegida y solo lo que cambió" };
        saveButton.Pressed += Save;
        saveRow.AddChild(saveButton);
        deleteButton = new Button { Text = "Borrar", FocusMode = FocusModeEnum.None, TooltipText = "Borra esta configuración guardada" };
        deleteButton.Pressed += Delete;
        saveRow.AddChild(deleteButton);

        noteEdit = new LineEdit { PlaceholderText = "nota (opcional; queda como comentario en el archivo)" };
        Small(noteEdit);
        column.AddChild(noteEdit);

        messageLabel = Text("", 12, Palette.TextDim);
        messageLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(messageLabel);

        Rebuild();
    }

    public override void _Process(double delta)
    {
        if (restoreScroll >= 0 && --restoreFrames <= 0)
        {
            scroll.ScrollVertical = restoreScroll;
            restoreScroll = -1;
        }
    }

    // ------------------------------------------------------------------ desde Main

    /// <summary>La configuración elegida arriba: los ajustes vuelven a sus valores. Null si no se pudo leer.</summary>
    public void SetPreset(string path, SimConfig? config)
    {
        presetPath = Path.GetFullPath(path);
        preset = config;
        presetJson = config?.ToJsonObject();
        draft = config?.Clone();
        nameEdit.Text = IsSaved(presetPath) ? Path.GetFileNameWithoutExtension(presetPath) : "";
        noteEdit.Text = IsSaved(presetPath) ? NoteOf(presetPath) : "";
        messageLabel.Text = "";
        ClearConfirmations();
        Rebuild();
    }

    /// <summary>
    /// Cambia la configuración contra la que se comparan los ajustes sin perderlos (al reiniciar con cambios, o al
    /// borrar la guardada de la que se partía).
    /// </summary>
    public void SetBaseline(string path, SimConfig? config)
    {
        if (draft == null || config == null)
        {
            SetPreset(path, config);
            return;
        }
        presetPath = Path.GetFullPath(path);
        preset = config;
        presetJson = config.ToJsonObject();
        nameEdit.Text = IsSaved(presetPath) ? Path.GetFileNameWithoutExtension(presetPath) : "";
        Rebuild();
    }

    /// <summary>La configuración con que corre la simulación, en JSON (para decir si los ajustes ya se aplicaron).</summary>
    public void SetRunning(string configJson)
    {
        runningJson = configJson;
        UpdateSummary();
    }

    public bool HasChanges => changes.Count > 0;

    /// <summary>Una copia de los ajustes para correrlos, o null (y el problema) si no son válidos.</summary>
    public SimConfig? DraftForRun(out string? error)
    {
        error = problems;
        return draft != null && problems == null ? draft.Clone() : null;
    }

    // --- para pruebas y capturas (línea de comandos de Main)

    /// <summary>Escribe <paramref name="text"/> en el campo <paramref name="path"/>, como si lo hubiera escrito el usuario.</summary>
    public bool SetField(string path, string text)
    {
        var row = rows.FirstOrDefault(r => r.Path == path);
        if (row == null) return false;
        var controls = Descendants(row.Root).ToList();
        if (controls.OfType<LineEdit>().FirstOrDefault(e => e.Editable) is { } edit)
        {
            edit.Text = text;
            edit.EmitSignal(LineEdit.SignalName.TextSubmitted, text);
            return true;
        }
        if (controls.OfType<OptionButton>().FirstOrDefault() is { } picker)
        {
            for (int i = 0; i < picker.ItemCount; i++)
            {
                if (picker.GetItemText(i) != text) continue;
                picker.Select(i);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, i);
                return true;
            }
            return false;
        }
        if (controls.OfType<CheckBox>().FirstOrDefault() is { } box && bool.TryParse(text, out bool on))
        {
            box.ButtonPressed = on;
            return true;
        }
        return false;
    }

    public void SetFilter(string text)
    {
        filter.Text = text;
        ApplyFilter();
    }

    public void SaveAs(string name)
    {
        nameEdit.Text = name;
        Save();
    }

    static IEnumerable<Node> Descendants(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    // ------------------------------------------------------------------ acciones

    void Apply()
    {
        var cfg = DraftForRun(out var error);
        if (cfg == null)
        {
            messageLabel.Text = error ?? "";
            return;
        }
        ApplyRequested?.Invoke(cfg);
    }

    void Discard()
    {
        if (presetPath == null) return;
        draft = preset?.Clone();
        messageLabel.Text = "";
        Rebuild();
    }

    void Save()
    {
        if (draft == null || presetPath == null) return;
        if (problems != null)
        {
            Message("No se puede guardar: hay valores que no sirven (en rojo, arriba).", bad: true);
            return;
        }
        string name = nameEdit.Text.Trim();
        if (!Regex.IsMatch(name, @"^[\p{L}\p{N}_\- ]+$"))
        {
            Message("Escribe un nombre: letras, números, espacios, guiones o guiones bajos.", bad: true);
            return;
        }
        string target = Path.GetFullPath(Path.Combine(SavedDir, name + ".json"));
        string shortName = $"{SavedFolder}/{name}";
        string? basePath;
        if (SamePath(target, presetPath))
        {
            // Guardar sobre la misma: la capa sigue extendiendo lo que extendía.
            basePath = ConfigLayer.ExtendsOf(target);
        }
        else
        {
            if (ConfigLayer.Chain(presetPath).Any(p => SamePath(p, target)))
            {
                Message($"La configuración elegida parte de {shortName}: guardar ahí la haría extenderse a sí misma. Elige otro nombre.", bad: true);
                return;
            }
            if (File.Exists(target) && !SamePath(confirmOverwrite, target))
            {
                confirmOverwrite = target;
                Message($"Ya existe {shortName}. Presiona Guardar otra vez para reemplazarla.", bad: true);
                return;
            }
            basePath = presetPath;
        }

        ConfigLayer.SavedConfig saved;
        try
        {
            saved = ConfigLayer.Write(draft, target, basePath, noteEdit.Text, DateTime.Now);
            Directory.CreateDirectory(SavedDir);
            File.WriteAllText(target, saved.Text);
        }
        catch (Exception e) when (e is ConfigException or IOException or UnauthorizedAccessException)
        {
            Message($"No pude guardar {shortName}: {e.Message}", bad: true);
            return;
        }
        ClearConfirmations();
        Saved?.Invoke(target);
        string how = saved.IsLayer
            ? $"una capa sobre {DisplayName(basePath!)} con {ConfigLayer.CountText(saved.Changes.Count)}"
            : basePath == null ? "completa" : $"completa (los cambios sobre {DisplayName(basePath)} no se pueden escribir como capa)";
        Message($"Guardada en sim/configs/{shortName}.json: {how}.");
    }

    void Delete()
    {
        if (presetPath == null || !IsSaved(presetPath)) return;
        string shortName = DisplayName(presetPath);
        var users = Directory.GetFiles(SavedDir, "*.json")
            .Where(f => !SamePath(f, presetPath) && ConfigLayer.Chain(f).Any(p => SamePath(p, presetPath)))
            .Select(DisplayName).ToList();
        if (users.Count > 0)
        {
            Message($"No se puede borrar: {string.Join(", ", users)} parte{(users.Count > 1 ? "n" : "")} de {shortName}.", bad: true);
            return;
        }
        if (!SamePath(confirmDelete, presetPath))
        {
            confirmDelete = presetPath;
            Message($"Presiona Borrar otra vez para borrar {shortName}.json.", bad: true);
            return;
        }
        string? basePath = ConfigLayer.ExtendsOf(presetPath);
        try
        {
            File.Delete(presetPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message($"No pude borrar {shortName}: {e.Message}", bad: true);
            return;
        }
        string deleted = presetPath;
        ClearConfirmations();
        Deleted?.Invoke(deleted, basePath);
        Message($"Borrada {shortName}.json. Los ajustes siguen como estaban.");
    }

    void ClearConfirmations()
    {
        confirmOverwrite = null;
        confirmDelete = null;
    }

    void Message(string text, bool bad = false)
    {
        messageLabel.Text = text;
        messageLabel.AddThemeColorOverride("font_color", bad ? BadColor : Palette.TextDim);
    }

    // ------------------------------------------------------------------ armar el árbol

    void Rebuild()
    {
        if (tree == null) return;
        if (restoreScroll < 0) restoreScroll = scroll.ScrollVertical;
        restoreFrames = 2; // el contenedor se reacomoda al cuadro siguiente
        foreach (var child in tree.GetChildren())
        {
            tree.RemoveChild(child);
            child.QueueFree();
        }
        sections.Clear();
        rows.Clear();
        if (draft != null)
        {
            foreach (var key in RootOrder)
                AddProperty(draft, typeof(SimConfig).GetProperty(Pascal(key))!, key, root => root, tree, null);
        }
        OnChanged();
    }

    /// <summary>Rebuild al final del cuadro: los controles que lo piden pueden estar emitiendo su señal.</summary>
    void RebuildLater() => Callable.From(Rebuild).CallDeferred();

    void BuildObject(object obj, Type type, string path, Func<SimConfig, object?> presetOf, VBoxContainer into, Section? parent)
    {
        bool plant = obj is SpeciesConfig { Kind: SpeciesKind.Plant };
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanWrite && p.GetSetMethod() != null && p.GetIndexParameters().Length == 0)
                     .OrderBy(p => p.MetadataToken))
        {
            if (obj is SpeciesConfig && p.Name is "Name" or "Kind") continue; // van en el título
            if (obj is SpeciesConfig && (plant ? AnimalOnly.Contains(p.Name) : p.Name == "Plant")) continue;
            AddProperty(obj, p, Join(path, Camel(p.Name)), presetOf, into, parent);
        }
    }

    void AddProperty(object obj, PropertyInfo p, string path, Func<SimConfig, object?> presetOf, VBoxContainer into, Section? parent)
    {
        var type = p.PropertyType;
        var under = Nullable.GetUnderlyingType(type);
        var vt = under ?? type;
        bool nullable = under != null || (!type.IsValueType && Nullability.Create(p).WriteState == NullabilityState.Nullable);
        string key = Camel(p.Name);
        string help = ConfigDocs.For(p);
        object? PresetValue() => preset != null && presetOf(preset) is { } c ? p.GetValue(c) : Missing;
        Action? reset = PresetValue() == Missing ? null : () =>
        {
            p.SetValue(obj, SimConfig.CloneValue(PresetValue(), type));
            RebuildLater();
        };

        if (vt == typeof(double) || vt == typeof(int))
            NumberRow(obj, p, vt, nullable, path, key, help, parent, into, reset, PresetValue);
        else if (vt == typeof(bool))
            BoolRow(obj, p, path, key, help, parent, into, reset);
        else if (vt.IsEnum)
            EnumRow(obj, p, vt, path, key, help, parent, into, reset);
        else if (vt == typeof(string))
            TextRow(obj, p, nullable, path, key, help, parent, into, reset);
        else if (vt == typeof(double[]))
            ArrayRow(obj, p, nullable, path, key, help, parent, into, reset);
        else if (vt == typeof(List<string>))
            StringListRow(obj, p, nullable, path, key, help, parent, into, reset);
        else if (vt.IsGenericType && vt.GetGenericTypeDefinition() == typeof(List<>) && vt.GetGenericArguments()[0].IsEnum)
            EnumListRow(obj, p, vt.GetGenericArguments()[0], path, key, help, parent, into, reset);
        else if (vt.IsGenericType && vt.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            DictionarySection(obj, p, vt, path, key, help, presetOf, parent, into);
        else if (vt.IsGenericType && vt.GetGenericTypeDefinition() == typeof(List<>) && vt.GetGenericArguments()[0].GetProperty("Name") != null)
            NamedListSection(obj, p, vt.GetGenericArguments()[0], path, key, help, presetOf, parent, into, reset);
        else if (vt.IsClass)
            ObjectSection(obj, p, vt, nullable, path, key, help, presetOf, parent, into, reset, PresetValue);
    }

    // --- campos

    void NumberRow(object obj, PropertyInfo p, Type vt, bool nullable, string path, string key, string help, Section? parent,
                   VBoxContainer into, Action? reset, Func<object?> presetValue)
    {
        var (_, line) = MakeRow(path, key, help, parent, into, reset);
        object? value = p.GetValue(obj);
        var edit = Field(110);
        edit.Text = Format(value);
        string committed = edit.Text;
        object? remembered = null;
        if (nullable)
        {
            edit.PlaceholderText = "null";
            edit.Editable = value != null;
            var on = Toggle(value != null, "Sin marcar = null (apagado o el valor que diga la ayuda)");
            on.Toggled += pressed =>
            {
                if (pressed)
                {
                    var v = remembered ?? (presetValue() is { } pv && pv != Missing ? pv : vt == typeof(int) ? 0 : (object)0.0);
                    p.SetValue(obj, v);
                    edit.Text = committed = Format(v);
                }
                else
                {
                    remembered = p.GetValue(obj);
                    p.SetValue(obj, null);
                    edit.Text = committed = "";
                }
                edit.Editable = pressed;
                OnChanged();
            };
            line.AddChild(on);
        }
        void Commit()
        {
            if (!edit.Editable || edit.Text == committed) return;
            if (TryParseNumber(edit.Text, vt, out var v))
            {
                p.SetValue(obj, v);
                edit.Text = committed = Format(v);
                edit.RemoveThemeColorOverride("font_color");
                OnChanged();
            }
            else edit.AddThemeColorOverride("font_color", BadColor);
        }
        edit.TextSubmitted += _ => Commit();
        edit.FocusExited += Commit;
        line.AddChild(edit);
    }

    void BoolRow(object obj, PropertyInfo p, string path, string key, string help, Section? parent, VBoxContainer into, Action? reset)
    {
        var (_, line) = MakeRow(path, key, help, parent, into, reset);
        var box = Toggle((bool)p.GetValue(obj)!, "");
        box.Text = (bool)p.GetValue(obj)! ? "sí" : "no";
        box.Toggled += on =>
        {
            p.SetValue(obj, on);
            box.Text = on ? "sí" : "no";
            OnChanged();
        };
        line.AddChild(box);
    }

    void EnumRow(object obj, PropertyInfo p, Type vt, string path, string key, string help, Section? parent, VBoxContainer into, Action? reset)
    {
        var (_, line) = MakeRow(path, key, help, parent, into, reset);
        var values = Enum.GetValues(vt);
        var picker = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 0) };
        Small(picker);
        foreach (var v in values) picker.AddItem(Camel(v.ToString()!));
        picker.Select(Array.IndexOf(values, p.GetValue(obj)));
        picker.ItemSelected += i =>
        {
            p.SetValue(obj, values.GetValue((int)i));
            OnChanged();
        };
        line.AddChild(picker);
    }

    void TextRow(object obj, PropertyInfo p, bool nullable, string path, string key, string help, Section? parent, VBoxContainer into, Action? reset)
    {
        var (_, line) = MakeRow(path, key, help, parent, into, reset);
        var edit = Field(150);
        edit.Text = (string?)p.GetValue(obj) ?? "";
        if (nullable) edit.PlaceholderText = "null";
        string committed = edit.Text;
        void Commit()
        {
            if (edit.Text == committed) return;
            committed = edit.Text;
            p.SetValue(obj, nullable && edit.Text.Trim().Length == 0 ? null : edit.Text.Trim());
            if (p.Name == "Name") RebuildLater(); // cambia el título y la ruta del elemento
            else OnChanged();
        }
        edit.TextSubmitted += _ => Commit();
        edit.FocusExited += Commit;
        line.AddChild(edit);
    }

    void StringListRow(object obj, PropertyInfo p, bool nullable, string path, string key, string help, Section? parent, VBoxContainer into, Action? reset)
    {
        var (_, line) = MakeRow(path, key, help + "\nVarios separados por coma.", parent, into, reset);
        var edit = Field(150);
        edit.Text = p.GetValue(obj) is List<string> list ? string.Join(", ", list) : "";
        edit.PlaceholderText = nullable ? "null" : "(ninguno)";
        string committed = edit.Text;
        void Commit()
        {
            if (edit.Text == committed) return;
            committed = edit.Text;
            var items = edit.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            p.SetValue(obj, nullable && items.Count == 0 ? null : items);
            OnChanged();
        }
        edit.TextSubmitted += _ => Commit();
        edit.FocusExited += Commit;
        line.AddChild(edit);
    }

    /// <summary>Una lista de valores de un enum (por ejemplo sleep.places): sus nombres separados por coma.</summary>
    void EnumListRow(object obj, PropertyInfo p, Type itemType, string path, string key, string help, Section? parent, VBoxContainer into,
                     Action? reset)
    {
        var names = Enum.GetNames(itemType).Select(Camel).ToList();
        var (_, line) = MakeRow(path, key, help + $"\nVarios separados por coma, de: {string.Join(", ", names)}.", parent, into, reset);
        var edit = Field(150);
        edit.Text = p.GetValue(obj) is IList list ? string.Join(", ", list.Cast<object>().Select(v => Camel(v.ToString()!))) : "";
        edit.PlaceholderText = "(ninguno)";
        string committed = edit.Text;
        void Commit()
        {
            if (edit.Text == committed) return;
            var items = edit.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;
            foreach (var item in items)
            {
                if (!Enum.TryParse(itemType, item, ignoreCase: true, out var value))
                {
                    edit.Text = committed; // un nombre que no existe: vuelve a lo de antes
                    return;
                }
                list.Add(value);
            }
            committed = edit.Text;
            p.SetValue(obj, list);
            OnChanged();
        }
        edit.TextSubmitted += _ => Commit();
        edit.FocusExited += Commit;
        line.AddChild(edit);
    }

    void ArrayRow(object obj, PropertyInfo p, bool nullable, string path, string key, string help, Section? parent, VBoxContainer into, Action? reset)
    {
        var (row, line) = MakeRow(path, key, help, parent, into, reset);
        var values = (double[]?)p.GetValue(obj);
        bool perNeed = p.Name is "NeedRates" or "Caps";
        if (nullable)
        {
            var on = Toggle(values != null, "Sin marcar = null");
            on.Toggled += pressed =>
            {
                p.SetValue(obj, pressed ? new double[perNeed ? Need.Count : 1] : null);
                RebuildLater();
            };
            line.AddChild(on);
        }
        if (values == null)
        {
            line.AddChild(Spacer(150));
            return;
        }
        if (perNeed && values.Length == Need.Count)
        {
            // Una casilla por necesidad, con su nombre encima.
            var grid = new GridContainer { Columns = Need.Count };
            grid.AddThemeConstantOverride("h_separation", 3);
            foreach (var n in Need.Names) grid.AddChild(Text(n, 11, Palette.TextDim));
            for (int i = 0; i < values.Length; i++)
            {
                int index = i;
                var edit = Field(62);
                edit.Text = Format(values[i]);
                edit.TooltipText = Need.Names[i];
                string committed = edit.Text;
                void Commit()
                {
                    if (edit.Text == committed) return;
                    if (TryParseNumber(edit.Text, typeof(double), out var v))
                    {
                        values[index] = (double)v;
                        edit.Text = committed = Format(v);
                        edit.RemoveThemeColorOverride("font_color");
                        OnChanged();
                    }
                    else edit.AddThemeColorOverride("font_color", BadColor);
                }
                edit.TextSubmitted += _ => Commit();
                edit.FocusExited += Commit;
                grid.AddChild(edit);
            }
            var margin = new MarginContainer();
            margin.AddThemeConstantOverride("margin_left", 8);
            margin.AddChild(grid);
            row.Root.AddChild(margin);
            return;
        }
        var list = Field(150);
        list.Text = string.Join(", ", values.Select(v => Format(v)));
        list.TooltipText = "Números separados por coma (decimales con punto)";
        string listCommitted = list.Text;
        void CommitList()
        {
            if (list.Text == listCommitted) return;
            var parts = list.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var parsed = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryParseNumber(parts[i], typeof(double), out var v))
                {
                    list.AddThemeColorOverride("font_color", BadColor);
                    return;
                }
                parsed[i] = (double)v;
            }
            p.SetValue(obj, parsed);
            listCommitted = list.Text;
            list.RemoveThemeColorOverride("font_color");
            OnChanged();
        }
        list.TextSubmitted += _ => CommitList();
        list.FocusExited += CommitList;
        line.AddChild(list);
    }

    // --- bloques

    void ObjectSection(object obj, PropertyInfo p, Type vt, bool nullable, string path, string key, string help,
                       Func<SimConfig, object?> presetOf, Section? parent, VBoxContainer into, Action? reset, Func<object?> presetValue)
    {
        var value = p.GetValue(obj);
        string typeHelp = ConfigDocs.For(vt);
        string tooltip = string.Join("\n\n", new[] { help, typeHelp }.Where(s => s.Length > 0).Distinct());
        var section = MakeSection(path, TitleOf(key), tooltip, parent, into,
            enabled: nullable ? value != null : null,
            onToggle: on =>
            {
                p.SetValue(obj, on ? NewBlock(vt, presetValue()) : null);
                if (on) expanded.Add(path);
                RebuildLater();
            },
            reset: reset);
        if (value != null)
            BuildObject(value, vt, path, root => presetOf(root) is { } c ? p.GetValue(c) : null, section.Content, section);
    }

    void NamedListSection(object obj, PropertyInfo p, Type itemType, string path, string key, string help,
                          Func<SimConfig, object?> presetOf, Section? parent, VBoxContainer into, Action? reset)
    {
        var list = (IList)p.GetValue(obj)!;
        bool editable = itemType != typeof(SpeciesConfig); // estaciones y genes se pueden agregar y quitar; especies no
        var section = MakeSection(path, TitleOf(key), help, parent, into, reset: editable ? reset : null);
        var nameProp = itemType.GetProperty("Name")!;
        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i]!;
            string name = (string)nameProp.GetValue(item)!;
            string itemPath = $"{path}[{name}]";
            string title = item is SpeciesConfig sc ? $"{name} · {(sc.Kind == SpeciesKind.Plant ? "vegetal" : "animal")}" : name;
            Action? remove = editable ? () =>
            {
                list.Remove(item);
                RebuildLater();
            } : null;
            var itemSection = MakeSection(itemPath, title, ConfigDocs.For(itemType), section, section.Content, remove: remove);
            BuildObject(item, itemType, itemPath,
                root => (presetOf(root) is { } c ? p.GetValue(c) as IList : null)?.Cast<object>()
                    .FirstOrDefault(o => (string?)nameProp.GetValue(o) == name),
                itemSection.Content, itemSection);
        }
        if (!editable) return;
        var add = new Button { Text = itemType == typeof(SeasonConfig) ? "+ agregar estación" : "+ agregar", Flat = true, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left };
        Small(add);
        add.Pressed += () =>
        {
            var names = list.Cast<object>().Select(o => (string?)nameProp.GetValue(o)).ToHashSet();
            string stem = itemType == typeof(SeasonConfig) ? "estación" : itemType == typeof(GeneConfig) ? "gen" : "nuevo";
            int n = list.Count + 1;
            while (names.Contains($"{stem} {n}")) n++;
            var item = Activator.CreateInstance(itemType)!;
            nameProp.SetValue(item, $"{stem} {n}");
            list.Add(item);
            expanded.Add($"{path}[{stem} {n}]");
            RebuildLater();
        };
        section.Content.AddChild(add);
    }

    void DictionarySection(object obj, PropertyInfo p, Type vt, string path, string key, string help,
                           Func<SimConfig, object?> presetOf, Section? parent, VBoxContainer into)
    {
        var dict = (IDictionary)p.GetValue(obj)!;
        var valueType = vt.GetGenericArguments()[1];
        var section = MakeSection(path, TitleOf(key), help + "\nUna entrada por gen; marca las que van.", parent, into);
        // Las claves son genes: se ofrecen todos los de la configuración (y las que ya tenga, aunque el gen no exista).
        var keys = draft!.Genes.Select(g => g.Name).Concat(dict.Keys.Cast<string>()).Distinct().ToList();
        IDictionary? PresetDict(SimConfig root) => presetOf(root) is { } c ? p.GetValue(c) as IDictionary : null;
        foreach (var gene in keys)
        {
            string entryPath = $"{path}.{gene}";
            object? PresetEntry() => preset != null && PresetDict(preset) is { } d && d.Contains(gene) ? d[gene] : null;
            if (valueType == typeof(double[]))
            {
                var (_, line) = MakeRow(entryPath, gene, "Valor inicial del gen, en coordenadas de su forma: [x] o [x, y]. Sin marcar = parte en el centro.", section, section.Content, null);
                var values = dict.Contains(gene) ? (double[]?)dict[gene] : null;
                var on = Toggle(values != null, "");
                on.Toggled += pressed =>
                {
                    if (pressed) dict[gene] = SimConfig.CloneValue(PresetEntry(), valueType) ?? new double[] { 0, 0 };
                    else dict.Remove(gene);
                    RebuildLater();
                };
                line.AddChild(on);
                if (values == null)
                {
                    line.AddChild(Spacer(150)); // la casilla queda alineada con las de los demás
                    continue;
                }
                var edit = Field(150);
                edit.Text = string.Join(", ", values.Select(v => Format(v)));
                string committed = edit.Text;
                void Commit()
                {
                    if (edit.Text == committed) return;
                    var parts = edit.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var parsed = new double[parts.Length];
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (!TryParseNumber(parts[i], typeof(double), out var v))
                        {
                            edit.AddThemeColorOverride("font_color", BadColor);
                            return;
                        }
                        parsed[i] = (double)v;
                    }
                    dict[gene] = parsed;
                    committed = edit.Text;
                    edit.RemoveThemeColorOverride("font_color");
                    OnChanged();
                }
                edit.TextSubmitted += _ => Commit();
                edit.FocusExited += Commit;
                line.AddChild(edit);
                continue;
            }
            var entry = dict.Contains(gene) ? dict[gene] : null;
            var sub = MakeSection(entryPath, gene, ConfigDocs.For(valueType), section, section.Content,
                enabled: entry != null,
                onToggle: on =>
                {
                    if (on)
                    {
                        dict[gene] = SimConfig.CloneValue(PresetEntry(), valueType) ?? Activator.CreateInstance(valueType)!;
                        expanded.Add(entryPath);
                    }
                    else dict.Remove(gene);
                    RebuildLater();
                });
            if (entry != null)
                BuildObject(entry, valueType, entryPath, root => PresetDict(root) is { } d && d.Contains(gene) ? d[gene] : null, sub.Content, sub);
        }
    }

    /// <summary>Un bloque que se activa: el de la configuración elegida si lo tiene; si no, los valores por defecto.</summary>
    static object NewBlock(Type type, object? presetValue)
    {
        if (presetValue != null && presetValue != Missing) return SimConfig.CloneValue(presetValue, type)!;
        if (type == typeof(SeasonsConfig))
            return new SeasonsConfig { List = [new() { Name = "verano" }, new() { Name = "otoño" }, new() { Name = "invierno" }, new() { Name = "primavera" }] };
        return Activator.CreateInstance(type)!;
    }

    // --- piezas

    (Row Row, HBoxContainer Line) MakeRow(string path, string key, string help, Section? parent, VBoxContainer into, Action? reset)
    {
        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 1);
        into.AddChild(root);
        var line = new HBoxContainer();
        root.AddChild(line);
        var label = Text(key, 13, Colors.White);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.ClipText = true;
        label.MouseFilter = MouseFilterEnum.Pass;
        label.TooltipText = ConfigDocs.Wrap($"{path}\n{help}".Trim());
        line.AddChild(label);
        var row = new Row { Path = path, Parent = parent, Root = root, Label = label };
        if (reset != null) row.Reset = ResetButton(line, reset);
        row.Search = $"{path} {TitlesOf(parent)}".ToLowerInvariant();
        rows.Add(row);
        return (row, line);
    }

    Section MakeSection(string path, string title, string help, Section? parent, VBoxContainer into,
                        bool? enabled = null, Action<bool>? onToggle = null, Action? reset = null, Action? remove = null)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        into.AddChild(box);
        var header = new HBoxContainer();
        box.AddChild(header);
        if (enabled != null)
        {
            var toggle = Toggle(enabled.Value, "Activar (sin marcar = null: apagado)");
            toggle.Toggled += on => onToggle!(on);
            header.AddChild(toggle);
        }
        var fold = new Button
        {
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            FocusMode = FocusModeEnum.None,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TooltipText = ConfigDocs.Wrap($"{path}\n{help}".Trim()),
        };
        fold.AddThemeFontSizeOverride("font_size", parent == null ? 15 : 13);
        header.AddChild(fold);
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 16);
        box.AddChild(margin);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 2);
        margin.AddChild(content);
        var section = new Section
        {
            Path = path, Title = title, Parent = parent, Box = box, Fold = fold, Body = margin, Content = content,
            HasContent = enabled != false, Off = enabled == false, Expanded = expanded.Contains(path),
        };
        if (reset != null) section.Reset = ResetButton(header, reset);
        if (remove != null)
        {
            var x = SmallButton("✕", "Quitar");
            x.Pressed += remove;
            header.AddChild(x);
        }
        fold.Pressed += () =>
        {
            if (!section.HasContent) return;
            section.Expanded = !section.Expanded;
            if (section.Expanded) expanded.Add(path);
            else expanded.Remove(path);
            UpdateFold(section);
        };
        sections.Add(section);
        UpdateFold(section);
        return section;
    }

    void UpdateFold(Section s)
    {
        if (filter.Text.Trim().Length > 0) return; // buscando: ApplyFilter decide qué se ve
        s.Fold.Text = (s.HasContent ? s.Expanded ? "▾ " : "▸ " : "   ") + s.Title;
        s.Body.Visible = s.HasContent && s.Expanded;
    }

    Button ResetButton(HBoxContainer line, Action reset)
    {
        var b = SmallButton("↺", "");
        b.Visible = false;
        b.Pressed += reset;
        line.AddChild(b);
        return b;
    }

    // ------------------------------------------------------------------ cambios, problemas y filtro

    void OnChanged()
    {
        if (draft == null)
        {
            changes = [];
            problems = null;
        }
        else
        {
            changes = presetJson != null ? ConfigLayer.Changes(presetJson, draft.ToJsonObject()) : [];
            try
            {
                draft.Validate("los ajustes");
                problems = null;
            }
            catch (ConfigException e)
            {
                problems = e.Message;
            }
        }

        foreach (var row in rows)
        {
            bool changed = IsChanged(row.Path);
            row.Label.AddThemeColorOverride("font_color", changed ? ChangedColor : Colors.White);
            if (row.Reset != null)
            {
                row.Reset.Visible = changed;
                row.Reset.TooltipText = $"Volver al valor de {PresetName}: {PresetText(row.Path)}";
            }
        }
        foreach (var s in sections)
        {
            bool changed = IsChanged(s.Path) || changes.Any(c => c.Path.StartsWith(s.Path + ".") || c.Path.StartsWith(s.Path + "["));
            var color = changed ? ChangedColor : s.Off ? OffColor : Colors.White;
            foreach (var name in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
                s.Fold.AddThemeColorOverride(name, color);
            if (s.Reset != null)
            {
                s.Reset.Visible = IsChanged(s.Path);
                s.Reset.TooltipText = $"Volver a como está en {PresetName}";
            }
        }

        foreach (var child in changesBox.GetChildren())
        {
            changesBox.RemoveChild(child);
            child.QueueFree();
        }
        changesBox.AddChild(Text($"Cambios respecto a {PresetName}:", 13, ChangedColor));
        foreach (var c in changes)
        {
            var line = Text("  " + c, 12, Palette.TextDim);
            line.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
            changesBox.AddChild(line);
        }
        if (changes.Count == 0) changesBox.AddChild(Text("  (ninguno)", 12, Palette.TextDim));

        problemsLabel.Text = problems ?? "";
        problemsLabel.Visible = problems != null;
        applyButton.Disabled = draft == null || problems != null;
        saveButton.Disabled = draft == null || problems != null;
        discardButton.Disabled = changes.Count == 0;
        deleteButton.Visible = presetPath != null && IsSaved(presetPath);
        ApplyFilter();
        UpdateSummary();
        DraftChanged?.Invoke();
    }

    void UpdateSummary()
    {
        if (presetLabel == null) return;
        presetLabel.Text = presetPath == null ? "" : preset == null
            ? $"No se pudo leer {PresetName} (el error está en el panel de la derecha)."
            : $"Parte de {PresetName} (sim/configs/{PresetName}.json). Pasa el mouse sobre un campo para ver qué es.";
        if (draft == null)
        {
            summary.Text = "";
            changesButton.Visible = false;
            return;
        }
        string text = changes.Count == 0 ? $"Igual a {PresetName}." : $"{Palette.Capitalize(ConfigLayer.CountText(changes.Count))} respecto a {PresetName}.";
        if (runningJson != null)
            text += runningJson == draft.ToJson() ? " Es lo que está corriendo." : " La simulación corre con otros valores: «Aplicar» la reinicia con estos.";
        summary.Text = text;
        changesButton.Visible = changes.Count > 0;
        if (changes.Count == 0 && changesButton.ButtonPressed) changesButton.ButtonPressed = false;
    }

    bool IsChanged(string path) => changes.Any(c => c.Path == path || path.StartsWith(c.Path + ".") || path.StartsWith(c.Path + "["));

    string PresetText(string path) => changes.FirstOrDefault(c => c.Path == path) is { } c ? c.Old ?? "null" : "";

    void ApplyFilter()
    {
        string f = filter.Text.Trim().ToLowerInvariant();
        if (f.Length == 0)
        {
            foreach (var row in rows) row.Root.Visible = true;
            foreach (var s in sections)
            {
                s.Box.Visible = true;
                UpdateFold(s);
            }
            return;
        }
        var shown = new HashSet<Section>();
        foreach (var row in rows)
        {
            bool match = row.Search.Contains(f);
            row.Root.Visible = match;
            if (match)
                for (var s = row.Parent; s != null; s = s.Parent) shown.Add(s);
        }
        foreach (var s in sections.Where(s => s.Title.ToLowerInvariant().Contains(f) || s.Path.ToLowerInvariant().EndsWith(f)))
            for (var a = s; a != null; a = a.Parent) shown.Add(a);
        foreach (var s in sections)
        {
            s.Box.Visible = shown.Contains(s);
            s.Body.Visible = s.HasContent && shown.Contains(s);
            s.Fold.Text = (s.HasContent ? "▾ " : "   ") + s.Title;
        }
    }

    // ------------------------------------------------------------------ utilidades

    string PresetName => presetPath == null ? "" : DisplayName(presetPath);

    /// <summary>"ecosistema3" o "guardadas/mia": la ruta desde sim/configs, sin .json.</summary>
    string DisplayName(string path)
    {
        string rel = Path.GetRelativePath(ConfigDir, path).Replace('\\', '/');
        return rel.EndsWith(".json") ? rel[..^5] : rel;
    }

    bool IsSaved(string path) => SamePath(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(SavedDir));

    static bool SamePath(string? a, string? b) =>
        a != null && b != null && string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>La nota de una configuración guardada: los comentarios del comienzo, antes de "Guardada desde el visor".</summary>
    static string NoteOf(string path)
    {
        try
        {
            var lines = File.ReadLines(path).TakeWhile(l => l.StartsWith("//") && !l.Contains("Guardada desde el visor"))
                .Select(l => l[2..].Trim()).Where(l => l.Length > 0);
            return string.Join(" ", lines);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    static string TitlesOf(Section? s)
    {
        var parts = new List<string>();
        for (; s != null; s = s.Parent) parts.Add(s.Title);
        return string.Join(" ", parts);
    }

    static string TitleOf(string key) => TitleNames.TryGetValue(key, out var t) ? (t == Palette.Capitalize(t) ? t : $"{t} · {key}") : key;

    static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);

    static string Pascal(string key) => char.ToUpperInvariant(key[0]) + key[1..];

    static string Join(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";

    static string Format(object? v) => v switch
    {
        null => "",
        double d => d.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    /// <summary>Acepta coma o punto decimal.</summary>
    static bool TryParseNumber(string text, Type type, out object value)
    {
        text = text.Trim().Replace(',', '.');
        if (type == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
        {
            value = i;
            return true;
        }
        if (type == typeof(double) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
        {
            value = d;
            return true;
        }
        value = 0;
        return false;
    }

    static Control Spacer(float width) => new() { CustomMinimumSize = new Vector2(width, 0), MouseFilter = MouseFilterEnum.Ignore };

    static LineEdit Field(float width)
    {
        var edit = new LineEdit { CustomMinimumSize = new Vector2(width, 0), SelectAllOnFocus = true };
        Small(edit);
        return edit;
    }

    static CheckBox Toggle(bool on, string tooltip)
    {
        var box = new CheckBox { ButtonPressed = on, FocusMode = FocusModeEnum.None, TooltipText = tooltip };
        Small(box);
        // Las casillas del tema por defecto casi no se ven sin marcar sobre el panel oscuro.
        box.AddThemeIconOverride("unchecked", UncheckedIcon);
        box.AddThemeIconOverride("unchecked_disabled", UncheckedIcon);
        box.AddThemeIconOverride("checked", CheckedIcon);
        box.AddThemeIconOverride("checked_disabled", CheckedIcon);
        return box;
    }

    static Texture2D? uncheckedIcon, checkedIcon;
    static Texture2D UncheckedIcon => uncheckedIcon ??= BoxIcon(filled: false);
    static Texture2D CheckedIcon => checkedIcon ??= BoxIcon(filled: true);

    /// <summary>Un cuadrado de borde claro, relleno si está marcado.</summary>
    static Texture2D BoxIcon(bool filled)
    {
        const int size = 16;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var border = new Color(0.78f, 0.80f, 0.84f);
        var fill = new Color(0.45f, 0.78f, 1.00f);
        for (int x = 1; x < size - 1; x++)
        {
            for (int y = 1; y < size - 1; y++)
            {
                bool edge = x == 1 || y == 1 || x == size - 2 || y == size - 2;
                bool inside = x >= 4 && y >= 4 && x <= size - 5 && y <= size - 5;
                if (edge) image.SetPixel(x, y, border);
                else if (filled && inside) image.SetPixel(x, y, fill);
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    static Button SmallButton(string text, string tooltip)
    {
        var b = new Button { Text = text, Flat = true, FocusMode = FocusModeEnum.None, TooltipText = tooltip };
        Small(b);
        return b;
    }

    static void Small(Control c) => c.AddThemeFontSizeOverride("font_size", 13);

    static Label Text(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
