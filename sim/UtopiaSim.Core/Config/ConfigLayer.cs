using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UtopiaSim;

/// <summary>
/// Un cambio entre dos configuraciones: dónde (por ejemplo "species[planta].plant.seedAtSize") y los valores antes y
/// después, en JSON (null = no había o era null).
/// </summary>
public sealed record ConfigChange(string Path, string? Old, string? New)
{
    public override string ToString()
    {
        bool item = Path.EndsWith(']'); // un elemento de una lista con nombre (una especie, un gen, una estación)
        if (IsNull(Old) && IsObject(New)) return $"{Path}: {(item ? "agregado" : "activado")}";
        if (IsObject(Old) && IsNull(New)) return $"{Path}: {(item ? "quitado" : "desactivado")}";
        return $"{Path}: {Show(Old)} → {Show(New)}";
    }

    static bool IsNull(string? json) => json is null or "null";
    static bool IsObject(string? json) => json?.StartsWith('{') == true;
    static string Show(string? json) => IsNull(json) ? "null" : IsObject(json) ? "{…}" : json!;
}

/// <summary>
/// Guarda una configuración editada (por ejemplo desde el visor) como una capa: <c>"extends"</c> de la que partió y solo
/// lo que cambió, como las capas escritas a mano. También compara configuraciones campo por campo.
/// </summary>
public static class ConfigLayer
{
    static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // "herbívoro", no "herbívoro"
    };

    static readonly JsonSerializerOptions CompactOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    const int MaxChangeLines = 40;

    /// <summary>Lo que hay que escribir en el archivo y si quedó como capa (con "extends") o completa.</summary>
    public sealed record SavedConfig(string Text, bool IsLayer, List<ConfigChange> Changes);

    /// <summary>
    /// El texto de un archivo de configuración que, al leerlo con <see cref="SimConfig.Load"/> desde
    /// <paramref name="targetPath"/>, da exactamente <paramref name="edited"/>. Con <paramref name="basePath"/>, una capa
    /// sobre ese archivo (ruta relativa) con solo lo que cambia; si los cambios no se pueden escribir así (se quitó,
    /// renombró o reordenó una estación o un gen, o un campo vuelve a null cuando por defecto no lo es), la configuración
    /// completa. Al comienzo, en comentarios, la nota y la lista de cambios.
    /// </summary>
    public static SavedConfig Write(SimConfig edited, string targetPath, string? basePath, string? note, DateTime when)
    {
        var to = edited.ToJsonObject();
        string expected = edited.ToJson();
        var header = new List<string>();
        if (!string.IsNullOrWhiteSpace(note)) header.AddRange(note.Trim().Split('\n').Select(l => l.TrimEnd()));
        string stamp = $"Guardada desde el visor ({when:yyyy-MM-dd HH:mm})";

        if (basePath != null)
        {
            string fullBase = Path.GetFullPath(basePath);
            string rel = Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(targetPath)) ?? ".", fullBase).Replace('\\', '/');
            var from = SimConfig.Load(fullBase).ToJsonObject();
            var changes = Changes(from, to);
            var patch = Diff(from, to);
            if (patch != null && ReadsAs(fullBase, patch, expected))
            {
                var body = new JsonObject { ["extends"] = rel };
                foreach (var (key, value) in patch.ToList())
                {
                    patch.Remove(key);
                    body[key] = value;
                }
                header.Add($"{stamp}: {rel} con {CountText(changes.Count)}{(changes.Count > 0 ? ":" : ".")}");
                header.AddRange(ChangeLines(changes));
                return new SavedConfig(Compose(header, body), true, changes);
            }
            header.Add($"{stamp}, completa: los cambios sobre {rel} no se pueden escribir como capa. Son {CountText(changes.Count)}:");
            header.AddRange(ChangeLines(changes));
            return new SavedConfig(Compose(header, Checked(to, expected, targetPath)), false, changes);
        }
        header.Add($"{stamp}, completa.");
        return new SavedConfig(Compose(header, Checked(to, expected, targetPath)), false, []);
    }

    /// <summary>
    /// Parche (para <see cref="JsonMerge"/>) que convierte <paramref name="from"/> en <paramref name="to"/>, dos
    /// configuraciones completas (<see cref="SimConfig.ToJsonObject"/>). Vacío si son iguales. Null si no se puede escribir
    /// como parche: JsonMerge no quita elementos de una lista con nombre y agrega los nuevos al final.
    /// </summary>
    public static JsonObject? Diff(JsonObject from, JsonObject to)
    {
        if (!TryDiff(from, to, out var patch, out bool changed)) return null;
        return changed ? (JsonObject)patch! : new JsonObject();
    }

    /// <summary>Cada valor que cambia de <paramref name="from"/> a <paramref name="to"/> (configuraciones completas).</summary>
    public static List<ConfigChange> Changes(JsonObject from, JsonObject to)
    {
        var list = new List<ConfigChange>();
        Collect(from, to, "", list);
        return list;
    }

    /// <summary>El archivo que extiende <paramref name="path"/> (ruta completa), o null si no extiende a nadie o no se puede leer.</summary>
    public static string? ExtendsOf(string path)
    {
        if (!File.Exists(path)) return null;
        JsonObject obj;
        try
        {
            obj = SimConfig.ParseObject(File.ReadAllText(path), path);
        }
        catch (Exception e) when (e is ConfigException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return obj["extends"] is JsonValue v && v.TryGetValue<string>(out var b)
            ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", b))
            : null;
    }

    /// <summary><paramref name="path"/> y los archivos que extiende, uno tras otro (rutas completas; si hay un ciclo, hasta
    /// antes de repetir uno).</summary>
    public static List<string> Chain(string path)
    {
        var list = new List<string>();
        for (string? p = Path.GetFullPath(path); p != null && !list.Contains(p, StringComparer.OrdinalIgnoreCase); p = ExtendsOf(p))
            list.Add(p);
        return list;
    }

    public static string CountText(int n) => n == 1 ? "1 cambio" : $"{n} cambios";

    static bool TryDiff(JsonNode? from, JsonNode? to, out JsonNode? patch, out bool changed)
    {
        patch = null;
        changed = false;
        if (from is JsonObject fromObj && to is JsonObject toObj)
        {
            var obj = new JsonObject();
            foreach (var (key, value) in toObj)
            {
                fromObj.TryGetPropertyValue(key, out var old);
                if (!TryDiff(old, value, out var p, out bool c)) return false;
                if (c) obj[key] = p;
            }
            foreach (var (key, _) in fromObj)
                if (!toObj.ContainsKey(key)) obj[key] = null;
            patch = obj;
            changed = obj.Count > 0;
            return true;
        }
        if (from is JsonArray fromList && to is JsonArray { Count: > 0 } toList && IsNamedList(fromList) && IsNamedList(toList))
        {
            var fromNames = fromList.Select(NameOf).ToList();
            var toNames = toList.Select(NameOf).ToList();
            if (toNames.Count < fromNames.Count || !toNames.Take(fromNames.Count).SequenceEqual(fromNames)) return false;
            var list = new JsonArray();
            for (int i = 0; i < toList.Count; i++)
            {
                if (i >= fromList.Count)
                {
                    list.Add(toList[i]!.DeepClone());
                    continue;
                }
                if (!TryDiff(fromList[i], toList[i], out var p, out bool c)) return false;
                if (!c) continue;
                var item = new JsonObject { ["name"] = toNames[i] };
                var fields = (JsonObject)p!;
                foreach (var (key, value) in fields.ToList())
                {
                    fields.Remove(key);
                    item[key] = value;
                }
                list.Add(item);
            }
            patch = list;
            changed = list.Count > 0;
            return true;
        }
        changed = !JsonNode.DeepEquals(from, to);
        patch = to?.DeepClone();
        return true;
    }

    static void Collect(JsonNode? from, JsonNode? to, string path, List<ConfigChange> list)
    {
        if (from is JsonObject fromObj && to is JsonObject toObj)
        {
            foreach (var (key, value) in toObj)
            {
                fromObj.TryGetPropertyValue(key, out var old);
                Collect(old, value, Join(path, key), list);
            }
            foreach (var (key, old) in fromObj)
                if (!toObj.ContainsKey(key)) Collect(old, null, Join(path, key), list);
            return;
        }
        if (from is JsonArray fromList && to is JsonArray toList && fromList.Count + toList.Count > 0 && IsNamedList(fromList) && IsNamedList(toList))
        {
            foreach (var item in toList)
            {
                string name = NameOf(item);
                Collect(fromList.FirstOrDefault(o => NameOf(o) == name), item, $"{path}[{name}]", list);
            }
            foreach (var old in fromList)
            {
                string name = NameOf(old);
                if (!toList.Any(t => NameOf(t) == name)) Collect(old, null, $"{path}[{name}]", list);
            }
            return;
        }
        if (!JsonNode.DeepEquals(from, to)) list.Add(new ConfigChange(path, from?.ToJsonString(CompactOptions), to?.ToJsonString(CompactOptions)));
    }

    static bool ReadsAs(string basePath, JsonObject patch, string expected)
    {
        try
        {
            var merged = (JsonObject)JsonMerge.Apply(SimConfig.LoadJson(basePath), patch)!;
            return SimConfig.FromJson(merged, basePath).ToJson() == expected;
        }
        catch (ConfigException)
        {
            return false;
        }
    }

    static JsonObject Checked(JsonObject full, string expected, string targetPath)
    {
        if (SimConfig.FromJson((JsonObject)full.DeepClone(), targetPath).ToJson() != expected)
            throw new ConfigException($"'{targetPath}': la configuración no se pudo escribir sin cambiarla.");
        return full;
    }

    static IEnumerable<string> ChangeLines(List<ConfigChange> changes)
    {
        foreach (var c in changes.Take(MaxChangeLines)) yield return "  " + c;
        if (changes.Count > MaxChangeLines) yield return $"  … y {changes.Count - MaxChangeLines} más";
    }

    static string Compose(List<string> header, JsonObject body) =>
        string.Concat(header.Select(l => l.Length > 0 ? $"// {l}\n" : "//\n")) + body.ToJsonString(WriteOptions) + "\n";

    static string Join(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";

    static bool IsNamedList(JsonArray a) => a.All(n => n is JsonObject o && o["name"] is JsonValue v && v.TryGetValue<string>(out _));

    static string NameOf(JsonNode? n) => n!["name"]!.GetValue<string>();
}
