using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// La descripción de cada campo de la configuración: los comentarios /// de SimConfig.cs, que el núcleo deja en
/// UtopiaSim.Core.xml al compilar (GenerateDocumentationFile). Si no está el archivo, los campos quedan sin ayuda.
/// </summary>
static class ConfigDocs
{
    static Dictionary<string, string>? docs;

    public static string For(PropertyInfo p) => Get($"P:{p.DeclaringType!.FullName}.{p.Name}");

    public static string For(Type t) => Get($"T:{t.FullName}");

    /// <summary>Corta el texto en líneas de hasta <paramref name="width"/> letras: los tooltips de Godot no lo hacen.</summary>
    public static string Wrap(string text, int width = 90)
    {
        var sb = new StringBuilder();
        foreach (var paragraph in text.Split('\n'))
        {
            int line = 0;
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line > 0 && line + 1 + word.Length > width)
                {
                    sb.Append('\n');
                    line = 0;
                }
                else if (line > 0)
                {
                    sb.Append(' ');
                    line++;
                }
                sb.Append(word);
                line += word.Length;
            }
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    static string Get(string id)
    {
        docs ??= Load();
        return docs.TryGetValue(id, out var s) ? s : "";
    }

    static Dictionary<string, string> Load()
    {
        var result = new Dictionary<string, string>();
        foreach (var path in Candidates())
        {
            if (!File.Exists(path)) continue;
            try
            {
                foreach (var member in XDocument.Load(path).Descendants("member"))
                {
                    var name = (string?)member.Attribute("name");
                    var summary = member.Element("summary");
                    if (name != null && summary != null) result[name] = Text(summary);
                }
                return result;
            }
            catch (Exception e) when (e is IOException or System.Xml.XmlException)
            {
                GD.PushWarning($"No pude leer la ayuda de la configuración en {path}: {e.Message}");
            }
        }
        return result;
    }

    static IEnumerable<string> Candidates()
    {
        string location = typeof(SimConfig).Assembly.Location;
        if (location.Length > 0) yield return Path.ChangeExtension(location, ".xml");
        string bin = Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "sim", "UtopiaSim.Core", "bin");
        foreach (var c in new[] { "Debug", "Release" }) yield return Path.Combine(bin, c, "net8.0", "UtopiaSim.Core.xml");
    }

    static string Text(XElement e)
    {
        var sb = new StringBuilder();
        foreach (var node in e.Nodes())
        {
            sb.Append(node switch
            {
                XText t => t.Value,
                XElement { Name.LocalName: "see" or "seealso" } s => Cref((string?)s.Attribute("cref") ?? (string?)s.Attribute("langword") ?? ""),
                XElement { Name.LocalName: "paramref" or "typeparamref" } s => (string?)s.Attribute("name") ?? "",
                XElement x => Text(x),
                _ => "",
            });
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>"P:UtopiaSim.WorldConfig.TileSize" → "tileSize", como en el JSON.</summary>
    static string Cref(string cref)
    {
        bool property = cref.StartsWith("P:");
        int paren = cref.IndexOf('(');
        if (paren >= 0) cref = cref[..paren];
        int colon = cref.IndexOf(':');
        if (colon >= 0) cref = cref[(colon + 1)..];
        int dot = cref.LastIndexOf('.');
        if (dot >= 0) cref = cref[(dot + 1)..];
        return property ? JsonNamingPolicy.CamelCase.ConvertName(cref) : cref;
    }
}
