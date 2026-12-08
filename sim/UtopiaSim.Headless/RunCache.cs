using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UtopiaSim.Headless;

/// <summary>
/// Corridas ya hechas, para no repetirlas (--compare las busca aquí antes de correr y anota lo que corre). Cada corrida es
/// determinista: con la misma configuración completa (con sus extends resueltos), semilla, días, reglas de la corrida
/// (cuándo se detiene, cada cuánto anota) y el mismo programa da exactamente lo mismo. El programa son UtopiaSim.Core y
/// utopiasim, byte por byte, más la versión de .NET y del sistema: cualquier cambio en el código invalida todo lo
/// guardado (la base se corre de nuevo una vez y queda guardada para los experimentos siguientes).
///
/// No copia las corridas: por cada una guarda su resultado (la fila de summary.csv) y dónde están sus archivos. Al
/// reutilizarla, copia esos archivos a la carpeta nueva, que también queda anotada como lugar de donde copiarla. Si ya no
/// hay ninguno (se borraron esas carpetas de runs/), la corre de nuevo. La carpeta del caché se puede borrar cuando se
/// quiera.
/// </summary>
sealed class RunCache
{
    /// <summary>Lo que escribe una corrida (Runner.Run), sin genes.csv (solo con --genes).</summary>
    static readonly string[] RunFiles = ["populations.csv", "metrics.csv", "deaths.csv", "prey_stage.csv"];
    const string GenesFile = "genes.csv";
    /// <summary>En cada carpeta reutilizada: de dónde se copió.</summary>
    public const string OriginFile = "origen.txt";

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    readonly object saveLock = new();

    public RunCache(string root)
    {
        Root = root;
        ProgramId = ProgramFingerprint();
    }

    public string Root { get; }

    /// <summary>Los ensamblados (su hash), .NET y el sistema: si algo cambia, nada de lo guardado sirve.</summary>
    public string ProgramId { get; }

    /// <summary>
    /// La clave de una configuración con estas reglas, en este programa: un hash de la configuración (con las claves de
    /// cada objeto ordenadas, así da igual en qué orden quedaron al juntar los extends), las reglas y el programa.
    /// </summary>
    public string Key(JsonObject config, RunSettings settings)
    {
        var text = new StringBuilder();
        text.Append(Canonical(config)!.ToJsonString()).Append('\n');
        text.Append(Describe(settings)).Append('\n');
        text.Append(ProgramId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..24].ToLowerInvariant();
    }

    static string Describe(RunSettings s) =>
        $"días {s.Days:R} · poblaciones cada {s.SampleEvery} · mediciones cada {s.MetricsEvery} · genes {s.WriteGenes} · " +
        $"se detiene {s.Stop} · extinción funcional {s.FunctionalExtinction}";

    /// <summary>
    /// Si esta corrida ya se hizo (y sus archivos siguen en alguna parte), los copia a <paramref name="destination"/> y
    /// devuelve su resultado; si no, null.
    /// </summary>
    public RunResult? TryReuse(string key, ulong seed, string destination, RunSettings settings)
    {
        string entryPath = EntryPath(key, seed);
        if (!File.Exists(entryPath)) return null;
        Entry? entry;
        try
        {
            entry = JsonSerializer.Deserialize<Entry>(File.ReadAllText(entryPath), JsonOptions);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
        if (entry == null || entry.Seed != seed) return null;
        var files = FilesOf(settings);
        string target = Path.GetFullPath(destination);
        foreach (string source in entry.Sources)
        {
            if (!files.All(f => File.Exists(Path.Combine(source, f)))) continue;
            try
            {
                Directory.CreateDirectory(target);
                if (!SameFolder(source, target))
                    foreach (string f in files) File.Copy(Path.Combine(source, f), Path.Combine(target, f), overwrite: true);
                File.WriteAllText(Path.Combine(target, OriginFile),
                    $"Corrida reutilizada (misma configuración, semilla, días y programa): copiada de\n{source}\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (!entry.Sources.Any(s => SameFolder(s, target)))
            {
                entry.Sources.Add(target); // de aquí también se puede copiar, por si se borra la original
                Write(entryPath, entry);
            }
            return entry.ToResult();
        }
        return null;
    }

    /// <summary>Anota una corrida recién hecha, cuyos archivos quedaron en <paramref name="folder"/>.</summary>
    public void Save(string key, JsonObject config, RunSettings settings, ulong seed, string folder, RunResult result)
    {
        lock (saveLock)
        {
            string dir = Path.Combine(Root, key);
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "config.json"), Experiment.Pretty(config));
                File.WriteAllText(Path.Combine(dir, "programa.txt"), $"{Describe(settings)}\n{ProgramId}\n");
            }
            Write(EntryPath(key, seed), Entry.From(result, Path.GetFullPath(folder)));
        }
    }

    string EntryPath(string key, ulong seed) => Path.Combine(Root, key, $"seed-{seed}.json");

    static string[] FilesOf(RunSettings settings) => settings.WriteGenes ? [.. RunFiles, GenesFile] : RunFiles;

    static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Escribe en un archivo aparte y lo pone en su lugar: si se corta a la mitad, no queda una entrada a medias.</summary>
    static void Write(string path, Entry entry)
    {
        string tmp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(entry, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>El mismo JSON con las claves de cada objeto en orden alfabético.</summary>
    internal static JsonNode? Canonical(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => KeyValuePair.Create(kv.Key, Canonical(kv.Value)))),
        JsonArray a => new JsonArray(a.Select(Canonical).ToArray()),
        _ => node?.DeepClone(),
    };

    static string ProgramFingerprint()
    {
        var text = new StringBuilder();
        foreach (var assembly in new[] { typeof(Simulation).Assembly, typeof(RunCache).Assembly })
            text.Append(assembly.GetName().Name).Append(' ').Append(Hash(assembly)).Append('\n');
        text.Append(RuntimeInformation.FrameworkDescription).Append(" · ").Append(RuntimeInformation.OSDescription)
            .Append(" · ").Append(RuntimeInformation.ProcessArchitecture);
        return text.ToString();
    }

    static string Hash(Assembly assembly) => assembly.Location is { Length: > 0 } path && File.Exists(path)
        ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
        : assembly.ManifestModule.ModuleVersionId.ToString();

    /// <summary>Lo que se guarda de una corrida: su resultado y dónde están sus archivos.</summary>
    sealed class Entry
    {
        public List<string> Sources { get; set; } = [];
        public ulong Seed { get; set; }
        public double Days { get; set; }
        public bool StoppedEarly { get; set; }
        public string[] SpeciesNames { get; set; } = [];
        public int[] Final { get; set; } = [];
        public int[] Min { get; set; } = [];
        public int[] Max { get; set; } = [];
        public double?[] ExtinctDay { get; set; } = [];
        public long[] Births { get; set; } = [];
        public long[][] Deaths { get; set; } = [];
        public double TicksPerSecond { get; set; }

        public static Entry From(RunResult r, string folder) => new()
        {
            Sources = [folder],
            Seed = r.Seed,
            Days = r.Days,
            StoppedEarly = r.StoppedEarly,
            SpeciesNames = r.SpeciesNames,
            Final = r.Final,
            Min = r.Min,
            Max = r.Max,
            ExtinctDay = r.ExtinctDay,
            Births = r.Births,
            Deaths = Enumerable.Range(0, r.Deaths.GetLength(0))
                .Select(s => Enumerable.Range(0, r.Deaths.GetLength(1)).Select(c => r.Deaths[s, c]).ToArray()).ToArray(),
            TicksPerSecond = r.TicksPerSecond,
        };

        public RunResult ToResult()
        {
            int causes = Deaths.Length > 0 ? Deaths[0].Length : 0;
            var deaths = new long[Deaths.Length, causes];
            for (int s = 0; s < Deaths.Length; s++)
                for (int c = 0; c < causes; c++) deaths[s, c] = Deaths[s][c];
            return new RunResult(Seed, Days, StoppedEarly, SpeciesNames, Final, Min, Max, ExtinctDay, Births, deaths, TicksPerSecond);
        }
    }
}
