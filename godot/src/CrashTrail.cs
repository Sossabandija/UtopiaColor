using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Godot;
using Environment = System.Environment;
using FileAccess = System.IO.FileAccess;

namespace UtopiaViewer;

/// <summary>
/// Rastro para saber por qué se cerró el programa (autoload: corre con el visor y con los juegos). Godot se puede caer
/// adentro del motor sin dejar nada en su registro (por ejemplo, un acceso a memoria inválido en uno de sus hilos), así
/// que se va anotando lo último que pasó: al empezar, la escena, las opciones y la tarjeta de video; las teclas y los
/// clics; cuándo la ventana gana o pierde el foco, se minimiza o cambia de tamaño; los cuadros muy lentos; las
/// simulaciones que empiezan (<see cref="Note"/>); y cada <see cref="BeatSeconds"/> s un pulso con los cuadros por
/// segundo, la memoria y el estado de la escena (<see cref="Status"/>). Cada línea llega al archivo apenas se escribe,
/// así que queda aunque el proceso muera.
///
/// Al empezar se deja una marca (sesion-&lt;pid&gt;.txt) que se borra al cerrar bien, junto con el rastro. Si al empezar
/// hay una marca de una sesión que ya no corre, esa sesión se cayó: se arma un reporte (cierres/cierre-&lt;fecha&gt;.txt)
/// con lo que dice su marca, lo que anotaron Windows y .NET en el registro de aplicaciones (si anotaron algo) y sus
/// últimas líneas, y se avisa en pantalla.
/// Todo queda en user://rastro (en Windows, %APPDATA%\Godot\app_userdata\UtopiaColor Visor\rastro).
///
/// Para probarlo: la opción --crash-after &lt;segundos&gt; (después de "--") hace caer a Godot a propósito (OS.Crash).
/// </summary>
public partial class CrashTrail : Node
{
    /// <summary>Cada cuánto se anota un pulso (segundos).</summary>
    const double BeatSeconds = 10;
    /// <summary>Un cuadro que tarda más que esto se anota.</summary>
    const double SlowFrameSeconds = 0.5;
    /// <summary>Al pasar este tamaño (bytes), el rastro pasa a ".anterior" y empieza otro.</summary>
    const long MaxTrailBytes = 2_000_000;
    /// <summary>Cuántas de sus últimas líneas lleva el reporte, y cada cuántos pulsos (10 minutos) se resume lo anterior.</summary>
    const int ReportLines = 400, ReportBeatEvery = 60;
    const int KeptReports = 20;
    const double NoticeSeconds = 15;
    const string Folder = "user://rastro";

    static CrashTrail? current;

    /// <summary>El estado de la escena para el pulso (lo pone cada escena; una línea).</summary>
    public static Func<string>? Status { get; set; }

    /// <summary>Anota <paramref name="text"/> en el rastro, con la hora.</summary>
    public static void Note(string text) => current?.Write(text);

    StreamWriter? writer;
    string folder = "", trailPath = "", markerPath = "";
    readonly Stopwatch clock = Stopwatch.StartNew();
    Process self = null!;
    double beatTimer, slowest;
    int frames, wheel;
    bool focused = true, sceneNoted;
    DisplayServer.WindowMode mode;
    Control? notice;
    double noticeLeft;
    double crashAfter = -1;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        try
        {
            folder = Path.GetFullPath(ProjectSettings.GlobalizePath(Folder));
            Directory.CreateDirectory(folder);
            var crashed = ReportCrashedSessions(folder); // antes de dejar la marca de esta sesión
            self = Process.GetCurrentProcess();
            markerPath = Path.Combine(folder, $"sesion-{self.Id}.txt");
            trailPath = TrailPath(folder, self.Id);
            WriteMarker(null);
            writer = new StreamWriter(new FileStream(trailPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), Encoding.UTF8)
                { AutoFlush = true };
            current = this;
            Write($"empieza: {Arguments()}");
            mode = DisplayServer.WindowGetMode();
            focused = GetWindow().HasFocus();
            GetTree().Root.SizeChanged += OnResized;
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Write($"excepción de .NET sin atrapar: {e.ExceptionObject}");
            // Solo se avisa si Windows o .NET anotaron un error: cerrarlo a la fuerza (Detener en el editor) no es una caída.
            if (crashed.Any(c => c.Logged)) ShowNotice(crashed.Where(c => c.Logged).ToList());
            var args = OS.GetCmdlineUserArgs();
            int at = Array.IndexOf(args, "--crash-after");
            if (at >= 0 && at + 1 < args.Length)
                crashAfter = double.Parse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Rastro de cierres: no pudo empezar ({e.Message})");
            writer = null;
            current = null;
        }
    }

    public override void _ExitTree()
    {
        if (writer == null) return;
        Write("cierre normal");
        writer.Dispose();
        writer = null;
        current = null;
        TryDelete(markerPath);
        TryDelete(trailPath);
        TryDelete(PreviousTrailPath(trailPath));
    }

    public override void _Process(double delta)
    {
        if (notice != null && (noticeLeft -= delta) <= 0)
        {
            notice.GetParent().QueueFree();
            notice = null;
        }
        if (writer == null) return;
        if (!sceneNoted && GetTree().CurrentScene is { } scene)
        {
            sceneNoted = true;
            Write($"escena: {scene.SceneFilePath}");
            WriteMarker(scene.SceneFilePath);
        }
        frames++;
        slowest = Math.Max(slowest, delta);
        if (delta > SlowFrameSeconds) Write($"cuadro lento: {delta * 1000:0} ms");
        var now = DisplayServer.WindowGetMode();
        if (now != mode)
        {
            mode = now;
            Write($"ventana: {ModeName(mode)}");
        }
        beatTimer += delta;
        if (beatTimer >= BeatSeconds) Beat();
        if (crashAfter >= 0 && clock.Elapsed.TotalSeconds >= crashAfter)
        {
            Write("--crash-after: se cae a propósito");
            OS.Crash("--crash-after: prueba del rastro de cierres");
        }
    }

    public override void _Input(InputEvent e)
    {
        switch (e)
        {
            case InputEventKey { Pressed: true, Echo: false } key:
                Write($"tecla {key.AsTextPhysicalKeycode()}");
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight }:
                wheel++; // muchas: van en el pulso
                break;
            case InputEventMouseButton { Pressed: true } button:
                Write($"clic {button.ButtonIndex} en ({button.Position.X:0}, {button.Position.Y:0})");
                break;
        }
    }

    public override void _Notification(int what)
    {
        switch ((long)what)
        {
            case NotificationApplicationFocusIn:
                focused = true;
                Write("ventana: con foco");
                break;
            case NotificationApplicationFocusOut:
                focused = false;
                Write("ventana: sin foco");
                break;
            case NotificationWMCloseRequest:
                Write("piden cerrar la ventana");
                break;
            case NotificationCrash:
                Write("Godot avisa que se cae");
                break;
        }
    }

    void OnResized()
    {
        var size = GetTree().Root.Size;
        Write($"ventana: {size.X}×{size.Y}");
    }

    /// <summary>El pulso: cuadros por segundo, memoria, el sistema y el estado de la escena.</summary>
    void Beat()
    {
        double seconds = beatTimer;
        beatTimer = 0;
        self.Refresh();
        string status;
        try
        {
            status = Status?.Invoke().ReplaceLineEndings(" ") ?? "";
        }
        catch (Exception e)
        {
            status = $"estado: {e.GetType().Name}: {e.Message}";
        }
        var size = GetTree().Root.Size;
        Write($"pulso {clock.Elapsed.TotalMinutes:0.0} min · {frames / seconds:0} fps, el cuadro más lento {slowest * 1000:0} ms · " +
              $"memoria {Mb(self.PrivateMemorySize64)} (Godot {Mb(Monitor(Performance.Monitor.MemoryStatic))}, " +
              $"video {Mb(Monitor(Performance.Monitor.RenderVideoMemUsed))}, .NET {Mb(GC.GetTotalMemory(false))}) · " +
              $"{self.HandleCount} handles, {self.Threads.Count} hilos, {Monitor(Performance.Monitor.ObjectCount):0} objetos, " +
              $"{Monitor(Performance.Monitor.ObjectNodeCount):0} nodos, {Monitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0} dibujos · " +
              $"ventana {size.X}×{size.Y} {ModeName(mode)}, {(focused ? "con foco" : "sin foco")}{(wheel > 0 ? $", rueda ×{wheel}" : "")}" +
              (status.Length > 0 ? $" · {status}" : ""));
        frames = 0;
        slowest = 0;
        wheel = 0;
    }

    void Write(string text)
    {
        if (writer == null) return;
        try
        {
            writer.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
            if (writer.BaseStream.Position > MaxTrailBytes)
            {
                writer.Dispose();
                File.Move(trailPath, PreviousTrailPath(trailPath), overwrite: true);
                writer = new StreamWriter(new FileStream(trailPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), Encoding.UTF8)
                    { AutoFlush = true };
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"Rastro de cierres: dejó de anotar ({e.Message})");
            writer = null;
            current = null;
        }
    }

    /// <summary>La marca de la sesión: qué es y cuándo empezó el proceso (para reconocer su error en Windows).</summary>
    void WriteMarker(string? scene)
    {
        var driver = OS.GetVideoAdapterDriverInfo();
        // Cuándo se compiló el código del proyecto (Godot lo carga desde la memoria: se busca el archivo de su carpeta).
        string? built = null;
        try
        {
            string bin = ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin");
            var dll = new DirectoryInfo(bin).GetFiles(typeof(CrashTrail).Assembly.GetName().Name + ".dll", SearchOption.AllDirectories)
                .MaxBy(f => f.LastWriteTime);
            built = dll?.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch (Exception)
        {
            // sin la hora de compilación (por ejemplo, exportado)
        }
        File.WriteAllLines(markerPath,
        [
            $"pid={self.Id}",
            $"inicio={self.StartTime:yyyy-MM-dd HH:mm:ss}",
            $"inicio_filetime={FileTimeHex(self.StartTime)}",
            $"escena={scene ?? ProjectSettings.GetSetting("application/run/main_scene").AsString() + " (aún cargando)"}",
            $"argumentos={Arguments()}",
            $"godot={Engine.GetVersionInfo()["string"].AsString()}, {RenderingServer.GetCurrentRenderingDriverName()} " +
            $"({RenderingServer.GetCurrentRenderingMethod()})",
            $"video={RenderingServer.GetVideoAdapterName()} ({RenderingServer.GetVideoAdapterVendor()}), " +
            $"API {RenderingServer.GetVideoAdapterApiVersion()}, driver {(driver.Length > 1 ? driver[1] : "?")}",
            $"sistema={OS.GetName()} {OS.GetVersion()}, {OS.GetProcessorName()}, {OS.GetProcessorCount()} procesadores",
            $"compilado={built ?? "?"}",
        ]);
    }

    // ------------------------------------------------------------------ reportes de las sesiones que se cayeron

    /// <summary>Arma un reporte por cada marca de una sesión que ya no corre; devuelve qué pasó en cada una y dónde quedó su reporte.</summary>
    static List<(string Summary, string Report, bool Logged)> ReportCrashedSessions(string folder)
    {
        var crashed = new List<(string, string, bool)>();
        foreach (var marker in Directory.GetFiles(folder, "sesion-*.txt"))
        {
            try
            {
                var info = File.ReadAllLines(marker).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0], p => p[1]);
                if (!int.TryParse(info.GetValueOrDefault("pid"), out int pid))
                {
                    File.Delete(marker);
                    continue;
                }
                if (StillRunning(pid, info.GetValueOrDefault("inicio_filetime"))) continue; // otra ventana abierta
                string trail = TrailPath(folder, pid);
                crashed.Add(WriteReport(folder, info, pid, trail));
                File.Delete(marker);
                TryDelete(trail);
                TryDelete(PreviousTrailPath(trail));
            }
            catch (Exception e)
            {
                GD.PushWarning($"Rastro de cierres: no pude revisar {marker} ({e.Message})");
            }
        }
        if (crashed.Count > 0)
        {
            var reports = new DirectoryInfo(Path.Combine(folder, "cierres")).GetFiles("cierre-*.txt");
            foreach (var old in reports.OrderByDescending(f => f.Name).Skip(KeptReports)) old.Delete();
        }
        return crashed;
    }

    static bool StillRunning(int pid, string? startFileTime)
    {
        if (pid == Environment.ProcessId) return false; // la marca es de otro proceso que tuvo este mismo número
        try
        {
            using var p = Process.GetProcessById(pid);
            return FileTimeHex(p.StartTime) == startFileTime;
        }
        catch (Exception)
        {
            return false; // ya no existe
        }
    }

    /// <summary>
    /// Escribe el reporte de la sesión <paramref name="pid"/>; devuelve qué pasó (una línea), dónde quedó y si Windows o .NET
    /// anotaron un error.
    /// </summary>
    static (string Summary, string Report, bool Logged) WriteReport(string folder, Dictionary<string, string> info, int pid, string trail)
    {
        var lines = new List<string>();
        foreach (var path in new[] { PreviousTrailPath(trail), trail })
            if (File.Exists(path)) lines.AddRange(ReadShared(path));
        var last = File.Exists(trail) ? File.GetLastWriteTime(trail) : DateTime.Now;
        string? startFileTime = info.GetValueOrDefault("inicio_filetime");
        var error = WindowsError(pid, startFileTime);
        var dotnet = DotnetErrors(pid, startFileTime);

        var text = new StringBuilder();
        text.AppendLine("UtopiaColor: una sesión que se cerró sin avisar");
        text.AppendLine();
        text.AppendLine($"Empezó:           {info.GetValueOrDefault("inicio", "?")} (proceso {pid})");
        text.AppendLine($"Última anotación: {last:yyyy-MM-dd HH:mm:ss}");
        foreach (var key in new[] { "escena", "argumentos", "godot", "video", "sistema", "compilado" })
            if (info.TryGetValue(key, out var value)) text.AppendLine($"{Capitalize(key) + ":",-18}{value}");
        text.AppendLine();
        string summary;
        if (error != null)
        {
            string code = error.GetValueOrDefault("ExceptionCode", "?");
            summary = $"{DescribeCode(code)} en {error.GetValueOrDefault("ModuleName", "?")} (error {code})";
            text.AppendLine($"Windows anotó el cierre a las {error.GetValueOrDefault("Time", "?")}:");
            text.AppendLine($"  {summary}, versión {error.GetValueOrDefault("ModuleVersion", "?")}, " +
                            $"dirección {error.GetValueOrDefault("FaultingOffset", "?")}");
            text.AppendLine($"  módulo: {error.GetValueOrDefault("ModulePath", "?")}");
        }
        else if (dotnet.Count > 0)
        {
            var code = Regex.Match(dotnet[^1].Text, "exit code 0x([0-9a-fA-F]+)");
            summary = code.Success ? $"{DescribeCode(code.Groups[1].Value)}, lo detuvo .NET (error {code.Groups[1].Value.ToLowerInvariant()})"
                                   : "lo detuvo .NET";
        }
        else
        {
            summary = "sin error anotado por Windows";
            text.AppendLine("Windows no anotó un error de la aplicación: pudo cerrarse a la fuerza (desde el Administrador de " +
                            "tareas o cerrando la consola), o se apagó el equipo.");
        }
        // .NET lo anota cuando la falla pasa por código C# (en el hilo principal, llamando a Godot desde un script).
        foreach (var (time, message) in dotnet)
        {
            text.AppendLine($".NET anotó a las {time}:");
            foreach (var line in message.TrimEnd().Split('\n')) text.AppendLine("  " + line.TrimEnd());
        }
        if (error != null && dotnet.Count == 0)
            text.AppendLine("(.NET no anotó nada: la falla no pasó por código C#; fue adentro del motor, en un hilo suyo o dibujando.)");
        text.AppendLine();
        var beats = lines.Where(l => l.Contains(" pulso ")).ToList();
        if (beats.Count > ReportBeatEvery)
        {
            text.AppendLine("Un pulso cada 10 minutos (de lo que guardó el rastro):");
            for (int i = 0; i < beats.Count; i += ReportBeatEvery) text.AppendLine("  " + beats[i]);
            text.AppendLine();
        }
        text.AppendLine(lines.Count > ReportLines ? $"Sus últimas {ReportLines} líneas:" : "Su rastro:");
        foreach (var line in lines.TakeLast(ReportLines)) text.AppendLine("  " + line);

        string reports = Path.Combine(folder, "cierres");
        Directory.CreateDirectory(reports);
        string report = Path.Combine(reports, $"cierre-{last:yyyy-MM-dd_HH-mm-ss}.txt");
        File.WriteAllText(report, text.ToString());
        bool logged = error != null || dotnet.Count > 0;
        string said = $"La sesión que empezó el {info.GetValueOrDefault("inicio", "?")} se cerró sin avisar ({summary}). Reporte: {report}";
        if (logged) GD.PrintErr(said);
        else GD.Print(said);
        return (summary, report, logged);
    }

    /// <summary>El error que anotó Windows para ese proceso (Application Error, 1000), si anotó uno: sus datos por nombre.</summary>
    static Dictionary<string, string>? WindowsError(int pid, string? startFileTime)
    {
        string query = $"*[System[Provider[@Name='Application Error'] and (EventID=1000)] and EventData[Data[@Name='ProcessId']='0x{pid:x}']]";
        foreach (var e in QueryEvents(query))
        {
            var data = Regex.Matches(e, "<Data Name='(\\w+)'>(.*?)</Data>", RegexOptions.Singleline)
                .ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
            if (startFileTime != null && data.GetValueOrDefault("ProcessCreationTime") != startFileTime) continue; // otro proceso con el mismo número
            data["Time"] = EventTime(e);
            return data;
        }
        return null;
    }

    /// <summary>Lo que anotó .NET desde ese proceso (".NET Runtime": error interno, excepción sin atrapar con su pila), del más viejo al último.</summary>
    static List<(string Time, string Text)> DotnetErrors(int pid, string? startFileTime)
    {
        var found = new List<(string, string)>();
        if (startFileTime == null) return found;
        var start = DateTime.FromFileTimeUtc(Convert.ToInt64(startFileTime, 16));
        string query = $"*[System[Provider[@Name='.NET Runtime'] and Level<=2 and Execution[@ProcessID='{pid}'] and " +
                       $"TimeCreated[@SystemTime>='{start:yyyy-MM-ddTHH:mm:ss.fffZ}']]]";
        foreach (var e in QueryEvents(query))
        {
            var data = Regex.Matches(e, "<Data>(.*?)</Data>", RegexOptions.Singleline).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value));
            found.Add((EventTime(e), string.Join("\n", data)));
        }
        found.Reverse(); // vienen del último al primero
        return found;
    }

    /// <summary>Los eventos del registro de aplicaciones que cumplen <paramref name="xpath"/> (en XML, del último al primero; a lo más 5).</summary>
    static List<string> QueryEvents(string xpath)
    {
        var events = new List<string>();
        if (!OperatingSystem.IsWindows()) return events;
        try
        {
            var start = new ProcessStartInfo("wevtutil")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var arg in new[] { "qe", "Application", "/c:5", "/rd:true", "/f:xml", "/q:" + xpath }) start.ArgumentList.Add(arg);
            using var p = Process.Start(start)!;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(5000) || !output.Wait(1000)) return events;
            foreach (Match e in Regex.Matches(output.Result, "<Event .*?</Event>", RegexOptions.Singleline)) events.Add(e.Value);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Rastro de cierres: no pude leer el registro de Windows ({e.Message})");
        }
        return events;
    }

    static string EventTime(string e)
    {
        var time = Regex.Match(e, "SystemTime='([^']+)'");
        return time.Success && DateTime.TryParse(time.Groups[1].Value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t)
            ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : "?";
    }

    static string DescribeCode(string code) => code.ToLowerInvariant() switch
    {
        "c0000005" => "acceso a memoria inválido",
        "c0000374" => "memoria dañada",
        "c0000409" => "el programa se detuvo a sí mismo por un error grave",
        "c00000fd" => "desborde de la pila",
        "c000001d" => "instrucción inválida",
        "80000003" => "punto de interrupción",
        "e0434352" => "excepción de .NET",
        _ => "error del programa",
    };

    // ------------------------------------------------------------------ aviso en pantalla

    void ShowNotice(List<(string Summary, string Report, bool Logged)> crashed)
    {
        string text = string.Join("\n", crashed.Select(c =>
            $"Una sesión anterior se cerró sin avisar: {c.Summary}.\nReporte: {c.Report}"));
        var layer = new CanvasLayer { Layer = 100 };
        AddChild(layer);
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.25f, 0.08f, 0.08f, 0.92f),
            ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 8, ContentMarginBottom = 8,
            CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6,
        });
        panel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        panel.GrowHorizontal = Control.GrowDirection.Both;
        panel.OffsetTop = 110; // debajo de la barra del juego
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", 15);
        panel.AddChild(label);
        layer.AddChild(panel);
        notice = panel;
        noticeLeft = NoticeSeconds;
    }

    // ------------------------------------------------------------------ ayudas

    /// <summary>Las opciones con que se abrió: las de Godot y, después de "--", las del proyecto.</summary>
    static string Arguments()
    {
        var user = OS.GetCmdlineUserArgs();
        return string.Join(' ', user.Length > 0 ? [.. OS.GetCmdlineArgs(), "--", .. user] : OS.GetCmdlineArgs());
    }

    static string TrailPath(string folder, int pid) => Path.Combine(folder, $"rastro-{pid}.log");

    static string PreviousTrailPath(string trail) => Path.ChangeExtension(trail, ".anterior.log");

    /// <summary>Lee un archivo aunque otro proceso lo tenga abierto.</summary>
    static IEnumerable<string> ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }

    static void TryDelete(string path)
    {
        try
        {
            if (path.Length > 0) File.Delete(path);
        }
        catch (Exception)
        {
            // queda: se revisa la próxima vez
        }
    }

    static string FileTimeHex(DateTime time) => "0x" + time.ToFileTimeUtc().ToString("x");

    static double Monitor(Performance.Monitor monitor) => Performance.GetMonitor(monitor);

    static string Mb(double bytes) => $"{bytes / (1 << 20):0} MB";

    static string Capitalize(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    static string ModeName(DisplayServer.WindowMode mode) => mode switch
    {
        DisplayServer.WindowMode.Minimized => "minimizada",
        DisplayServer.WindowMode.Maximized => "maximizada",
        DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen => "pantalla completa",
        _ => "normal",
    };
}
