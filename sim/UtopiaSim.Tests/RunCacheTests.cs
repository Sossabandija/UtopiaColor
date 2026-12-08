using System.Text.Json.Nodes;
using UtopiaSim.Headless;
using static UtopiaSim.Tests.SimulationTests;

namespace UtopiaSim.Tests;

/// <summary>--compare reutiliza las corridas ya hechas (RunCache): da lo mismo que correrlas de nuevo, sin correrlas.</summary>
public class RunCacheTests : IDisposable
{
    static readonly string[] RunFiles = ["populations.csv", "metrics.csv", "deaths.csv", "prey_stage.csv"];
    readonly string dir = Path.Combine(Path.GetTempPath(), "utopiasim-cache-" + Guid.NewGuid().ToString("N"));

    public RunCacheTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Un experimento chico sobre original.json: 2 semillas (3 y 4) de 0,05 días, base y un mecanismo.</summary>
    string Experiment(string name, string mechanism = "rapidas")
    {
        string path = Path.Combine(dir, name + ".json");
        string basePath = JsonValue.Create(ConfigPath("original.json"))!.ToJsonString();
        File.WriteAllText(path, $$"""
            { "base": {{basePath}}, "days": 0.05, "runs": 2, "firstSeed": 3,
              "mechanisms": { "{{mechanism}}": { "world": { "plantUpdateEvery": 2 } } } }
            """);
        return path;
    }

    string Out(string name) => Path.Combine(dir, name);

    void RunCompare(string experiment, string output, params string[] extra)
    {
        string[] args = ["--compare", experiment, "-o", Out(output), "--cache", Path.Combine(dir, "cache"), "-p", "2", .. extra];
        Assert.Equal(0, Compare.Run(CliOptions.Parse(args)));
    }

    bool Reused(string output, string variant, int seed) =>
        File.Exists(Path.Combine(Out(output), variant, $"seed-{seed}", RunCache.OriginFile));

    void AssertSameRuns(string a, string b, string variantA, string variantB)
    {
        foreach (int seed in new[] { 3, 4 })
            foreach (string f in RunFiles)
                Assert.Equal(File.ReadAllText(Path.Combine(Out(a), variantA, $"seed-{seed}", f)),
                             File.ReadAllText(Path.Combine(Out(b), variantB, $"seed-{seed}", f)));
    }

    [Fact]
    public void SecondTime_CopiesTheRuns_WithTheSameFilesAndSummary()
    {
        string exp = Experiment("exp");
        RunCompare(exp, "a");
        RunCompare(exp, "b");
        foreach (string variant in new[] { "base", "rapidas" })
        {
            Assert.False(Reused("a", variant, 3), "la primera vez no había nada que reutilizar");
            Assert.True(Reused("b", variant, 3) && Reused("b", variant, 4), $"{variant}: la segunda vez se corrió de nuevo");
            AssertSameRuns("a", "b", variant, variant);
            Assert.Equal(File.ReadAllText(Path.Combine(Out("a"), variant, "summary.csv")),
                         File.ReadAllText(Path.Combine(Out("b"), variant, "summary.csv")));
        }
    }

    [Fact]
    public void NoCache_RunsAgain_AndGivesTheSame()
    {
        string exp = Experiment("exp");
        RunCompare(exp, "a");
        RunCompare(exp, "b", "--no-cache");
        Assert.False(Reused("b", "base", 3));
        AssertSameRuns("a", "b", "base", "base"); // reutilizar es correcto porque cada corrida es determinista
    }

    [Fact]
    public void TheSameConfig_InAnotherExperiment_IsReused()
    {
        RunCompare(Experiment("uno", mechanism: "rapidas"), "a");
        RunCompare(Experiment("otro", mechanism: "otro_nombre"), "b"); // mismo cambio, otro nombre
        Assert.True(Reused("b", "base", 3));
        Assert.True(Reused("b", "otro_nombre", 3));
        AssertSameRuns("a", "b", "rapidas", "otro_nombre");
    }

    [Fact]
    public void OtherDays_AreRunAgain()
    {
        string exp = Experiment("exp");
        RunCompare(exp, "a");
        RunCompare(exp, "b", "-d", "0.06");
        Assert.False(Reused("b", "base", 3));
    }

    [Fact]
    public void IfTheOriginalFolderIsDeleted_ItCopiesFromAReusedOne_AndWithNoneLeft_RunsAgain()
    {
        string exp = Experiment("exp");
        RunCompare(exp, "a");
        RunCompare(exp, "b"); // copia de a, y queda anotada como otro lugar de donde copiar
        Directory.Delete(Out("a"), recursive: true);
        RunCompare(exp, "c");
        Assert.True(Reused("c", "base", 3));
        Assert.Contains(Out("b"), File.ReadAllText(Path.Combine(Out("c"), "base", "seed-3", RunCache.OriginFile)));
        AssertSameRuns("b", "c", "base", "base");

        Directory.Delete(Out("b"), recursive: true);
        Directory.Delete(Out("c"), recursive: true);
        RunCompare(exp, "d");
        Assert.False(Reused("d", "base", 3));
    }

    [Fact]
    public void Key_IgnoresTheOrderOfTheFields_ButNotTheirValues()
    {
        var cache = new RunCache(Path.Combine(dir, "cache"));
        var settings = new RunSettings(100, 150, 450, false, StopRule.FirstExtinction, FunctionalExtinction: true);
        string Key(string json) => cache.Key((JsonObject)JsonNode.Parse(json)!, settings);
        Assert.Equal(Key("""{ "a": 1, "b": { "c": 2, "d": [ 1, 2 ] } }"""), Key("""{ "b": { "d": [ 1, 2 ], "c": 2 }, "a": 1 }"""));
        Assert.NotEqual(Key("""{ "a": 1, "b": { "c": 2, "d": [ 1, 2 ] } }"""), Key("""{ "a": 1, "b": { "c": 3, "d": [ 1, 2 ] } }"""));
        Assert.NotEqual(Key("""{ "d": [ 1, 2 ] }"""), Key("""{ "d": [ 2, 1 ] }""")); // el orden de las listas sí importa
        Assert.NotEqual(Key("""{ "a": 1 }"""), cache.Key((JsonObject)JsonNode.Parse("""{ "a": 1 }""")!, settings with { Days = 50 }));
    }
}
