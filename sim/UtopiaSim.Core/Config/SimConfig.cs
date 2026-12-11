using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace UtopiaSim;

public sealed class ConfigException(string message, Exception? inner = null) : Exception(message, inner);

public enum GeneShape { Disk, Polygon }

public enum SpeciesKind { Plant, Animal }

/// <summary>De dónde sacan los genes las crías de animales.</summary>
public enum Inheritance
{
    /// <summary>Copia mutada de un solo padre (el que inició el apareamiento). Así funciona el original.</summary>
    OneParent,

    /// <summary>Promedio de ambos padres, luego mutado.</summary>
    Blend,
}

/// <summary>
/// Toda la configuración de una simulación. Los valores por defecto de los campos numéricos
/// son los del original de Processing. Unidades: distancias en "px" del original
/// (1 casilla = <see cref="WorldConfig.TileSize"/> px); los nombres que terminan en Tiles están en casillas.
/// </summary>
public sealed class SimConfig
{
    public ulong Seed { get; set; } = 1;
    public WorldConfig World { get; set; } = new();
    public MovementConfig Movement { get; set; } = new();
    public NeedsConfig Needs { get; set; } = new();
    public PredationConfig Predation { get; set; } = new();
    public List<GeneConfig> Genes { get; set; } = [];
    public List<SpeciesConfig> Species { get; set; } = [];
    /// <summary>Estaciones del año (cuántas plantas caben por casilla, tierra revuelta que se pierde). Null = sin estaciones.</summary>
    public SeasonsConfig? Seasons { get; set; }
    /// <summary>Los corrales que cerca el jugador del juego (Simulation.AddFence). Null = los valores por defecto.</summary>
    public PenConfig? Pen { get; set; }
    /// <summary>Los precios del granero del juego (no cambian la simulación). Null = los valores por defecto.</summary>
    public ShopConfig? Shop { get; set; }
    /// <summary>
    /// Día dilatado programado (ver <see cref="Simulation.TimeDilation"/>), para medir con experimentos lo que hace la jornada
    /// del juego. Null = nunca (el juego, en la jornada, lo fija él mismo).
    /// </summary>
    public TimeDilationConfig? TimeDilation { get; set; }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        // Un nombre mal escrito en el JSON es un error, no algo que se ignora en silencio.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Lee una configuración. Si tiene <c>"extends": "otra.json"</c> (ruta relativa a este archivo),
    /// parte de esa y le aplica los cambios con <see cref="JsonMerge"/>.
    /// </summary>
    public static SimConfig Load(string path) => FromJson(LoadJson(path), path);

    /// <summary>El JSON de un archivo con sus "extends" ya resueltos (sin comentarios).</summary>
    public static JsonObject LoadJson(string path) => LoadJson(path, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    /// <param name="chain">Los archivos que ya se están leyendo en esta cadena de "extends", para detectar un ciclo.</param>
    static JsonObject LoadJson(string path, HashSet<string> chain)
    {
        if (!chain.Add(Path.GetFullPath(path)))
            throw new ConfigException($"'{path}': se extiende a sí mismo (\"extends\" en ciclo).");
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ConfigException($"No pude leer la configuración '{path}': {e.Message}", e);
        }
        var obj = ParseObject(text, path);
        if (!obj.TryGetPropertyValue("extends", out var ext)) return obj;

        if (ext is not JsonValue v || !v.TryGetValue<string>(out var basePath))
            throw new ConfigException($"'{path}': \"extends\" debe ser la ruta de otro archivo .json.");
        obj.Remove("extends");
        string full = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", basePath);
        return (JsonObject)JsonMerge.Apply(LoadJson(full, chain), obj)!;
    }

    /// <summary>Lee un objeto JSON permitiendo comentarios y comas finales.</summary>
    public static JsonObject ParseObject(string text, string source)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text, documentOptions: DocumentOptions);
        }
        catch (JsonException e)
        {
            throw new ConfigException($"Error en '{source}': {e.Message}", e);
        }
        return node as JsonObject ?? throw new ConfigException($"'{source}' debe ser un objeto JSON {{ ... }}.");
    }

    public static SimConfig Parse(string json, string source = "(texto)") => FromJson(ParseObject(json, source), source);

    public static SimConfig FromJson(JsonObject json, string source)
    {
        if (json.ContainsKey("extends"))
            throw new ConfigException($"'{source}': \"extends\" solo funciona al leer un archivo (SimConfig.Load).");
        SimConfig? cfg;
        try
        {
            cfg = json.Deserialize<SimConfig>(JsonOptions);
        }
        catch (JsonException e)
        {
            throw new ConfigException($"Error en '{source}': {e.Message}", e);
        }
        if (cfg == null) throw new ConfigException($"'{source}' está vacío.");
        cfg.Validate(source);
        return cfg;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>La configuración completa como objeto JSON: todos los campos, también los que tienen su valor por defecto.</summary>
    public JsonObject ToJsonObject() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    /// <summary>Copia independiente de un valor de la configuración (la configuración entera, un bloque, una lista), sin validarla.</summary>
    public static object? CloneValue(object? value, Type type) =>
        value == null ? null : JsonSerializer.Deserialize(JsonSerializer.Serialize(value, type, JsonOptions), type, JsonOptions);

    /// <summary>Copia independiente de la configuración, sin validarla.</summary>
    public SimConfig Clone() => (SimConfig)CloneValue(this, typeof(SimConfig))!;

    /// <summary>Revisa que la configuración tenga sentido. Junta todos los problemas en un solo mensaje.</summary>
    public void Validate(string source = "configuración")
    {
        var errors = new List<string>();
        void Check(bool ok, string message)
        {
            if (!ok) errors.Add(message);
        }

        Check(World.Size >= 2, "world.size debe ser al menos 2.");
        Check(World.TileSize > 0, "world.tileSize debe ser positivo.");
        Check(World.TicksPerDay > 0, "world.ticksPerDay debe ser positivo.");
        Check(World.NoiseOctaves >= 1, "world.noiseOctaves debe ser al menos 1.");
        Check(World.PlantUpdateEvery >= 1, "world.plantUpdateEvery debe ser al menos 1.");
        Check(Movement.TickBucketCount >= 1, "movement.tickBucketCount debe ser al menos 1.");
        if (World.Fertility is { } fe)
            Check(fe.Fertile >= 0 && fe.Sterile >= 0 && fe.Fertile + fe.Sterile <= 1 && fe.FertilePlants >= 0 && fe.CultivablePlants >= 0 &&
                  fe.SterilePlants >= 0 && fe.NoiseFrequency > 0 && fe.NoiseOctaves >= 1,
                "world.fertility: fertile y sterile ≥ 0 y que sumen a lo más 1; las plantas por casilla ≥ 0; noiseFrequency > 0 y noiseOctaves ≥ 1.");
        if (World.Forest is { } fo)
            Check(fo.Fraction is >= 0 and <= 1 && fo.NoiseFrequency > 0 && fo.NoiseOctaves >= 1 && fo.VisionTiles >= 0 &&
                  fo.BushesPerForestTile >= 0 && fo.BushesPerOpenTile >= 0 && fo.BushCapacity >= 1 && fo.BushEnterTiles > 0,
                "world.forest: fraction entre 0 y 1; noiseFrequency y bushEnterTiles > 0; noiseOctaves y bushCapacity ≥ 1; visionTiles y arbustos por casilla ≥ 0.");
        if (World.Furrows is { } fu)
        {
            Check(fu.MinPlants >= 0 && fu.CrossSlots >= 0 && fu.CrossChance is >= 0 and <= 1,
                "world.furrows: minPlants y crossSlots ≥ 0; crossChance entre 0 y 1.");
            if (fu.Natural is { } nf)
            {
                Check(nf.BlobsPerFertileTile >= 0 && nf.MinTiles >= 1 && nf.MaxTiles >= nf.MinTiles,
                    "world.furrows.natural: blobsPerFertileTile ≥ 0; minTiles ≥ 1 y maxTiles ≥ minTiles.");
                Check(World.Fertility != null, "world.furrows.natural necesita world.fertility (van en suelo fértil).");
            }
        }
        Check(Needs.Caps.Length == Need.Count, $"needs.caps debe tener {Need.Count} valores ({string.Join(", ", Need.Names)}).");

        var geneNames = new HashSet<string>();
        foreach (var g in Genes)
        {
            Check(!string.IsNullOrWhiteSpace(g.Name), "Hay un gen sin nombre.");
            Check(geneNames.Add(g.Name), $"Gen repetido: '{g.Name}'.");
            if (g.Shape == GeneShape.Polygon)
                Check(g.Sides >= 2, $"Gen '{g.Name}': un polígono necesita sides ≥ 2 (2 = línea).");
            if (g.VertexNames != null)
                Check(g.Shape == GeneShape.Polygon && g.VertexNames.Count == g.Sides,
                    $"Gen '{g.Name}': vertexNames debe tener un nombre por esquina ({g.Sides}) y solo sirve para polygon.");
        }
        bool IsLineGene(string name) => Genes.Any(g => g.Name == name && g.Shape == GeneShape.Polygon && g.Sides == 2);
        bool IsTriangleGene(string name) => Genes.Any(g => g.Name == name && g.Shape == GeneShape.Polygon && g.Sides == 3);

        if (!string.IsNullOrEmpty(Predation.MatchGene))
            Check(geneNames.Contains(Predation.MatchGene), $"predation.matchGene: no existe el gen '{Predation.MatchGene}'.");

        Check(Species.Count > 0, "Debe haber al menos una especie.");
        var speciesNames = new HashSet<string>();
        foreach (var s in Species)
        {
            string who = $"Especie '{s.Name}'";
            Check(!string.IsNullOrWhiteSpace(s.Name), "Hay una especie sin nombre.");
            Check(speciesNames.Add(s.Name), $"Especie repetida: '{s.Name}'.");
            Check(s.InitialCount >= 0, $"{who}: initialCount no puede ser negativo.");
            Check(s.ArrivalDay >= 0, $"{who}: arrivalDay no puede ser negativo.");
            Check(!s.ArriveFromCaves || s.Hibernation?.HibernatesIn(SleepPlace.Cave) == true,
                $"{who}: arriveFromCaves es solo para animales que hibernan en cuevas (hibernation).");
            Check(s.InitialFood is null or > 0 and <= 1, $"{who}: initialFood debe estar entre 0 (sin incluir) y 1.");
            Check(s.InitialFood == null || s.Kind == SpeciesKind.Animal, $"{who}: initialFood es solo para animales.");
            Check(s.BreedMinFood is >= 0 and <= 1, $"{who}: breedMinFood debe estar entre 0 y 1.");
            Check(s.BreedCooldownDays >= 0, $"{who}: breedCooldownDays no puede ser negativo.");
            if (s.Explore is { } ex)
            {
                var seasonNames = Seasons?.List.Select(x => x.Name).ToList() ?? [];
                Check(ex.PerDay >= 0 && ex.DistanceTiles > 0 && ex.MinFood is >= 0 and <= 1 && ex.MinRest is >= 0 and <= 1 &&
                      ex.Seasons.All(seasonNames.Contains),
                    $"{who}: explore necesita perDay ≥ 0, distanceTiles > 0, minFood y minRest entre 0 y 1, y seasons solo puede tener estaciones de seasons.");
                Check(ex.CrowdRadiusTiles > 0 && ex.CrowdMin is null or >= 0,
                    $"{who}: explore.crowdRadiusTiles debe ser positivo y crowdMin ≥ 0.");
            }
            if (s.IdleWander is { } iw)
            {
                var seasonNames = Seasons?.List.Select(x => x.Name).ToList() ?? [];
                Check(iw.MinRest is >= 0 and <= 1 && iw.Seasons.All(seasonNames.Contains),
                    $"{who}: idleWander necesita minRest entre 0 y 1, y seasons solo puede tener estaciones de seasons.");
            }
            if (s.DilatedHide is { } dh)
            {
                Check(World.Forest != null, $"{who}: dilatedHide necesita world.forest (los arbustos).");
                Check(dh.MinFood is >= 0 and <= 1 && dh.MinWater is >= 0 and <= 1 && dh.SearchTiles > 0 &&
                      dh.InvisibleSteps is null or >= 0 && dh.CalmSteps is null or >= 0 && dh.Stages >= 0,
                    $"{who}: dilatedHide necesita minFood y minWater entre 0 y 1, searchTiles > 0, y invisibleSteps, calmSteps y stages ≥ 0.");
            }
            if (s.DilatedPatrol is { } patrol)
            {
                Check(World.Forest != null, $"{who}: dilatedPatrol necesita world.forest (los arbustos).");
                Check(patrol.MinWater is >= 0 and <= 1 && patrol.SearchTiles > 0 && patrol.RecheckSteps >= 0 && patrol.InspectTiles > 0,
                    $"{who}: dilatedPatrol necesita minWater entre 0 y 1, searchTiles e inspectTiles > 0, y recheckSteps ≥ 0.");
            }
            Check(s.PredationHalfWidth is null or > 0, $"{who}: predationHalfWidth debe ser positivo.");
            Check(s.PredationHalfWidth == null || s.Kind == SpeciesKind.Animal, $"{who}: predationHalfWidth es solo para animales.");
            if (s.OldPrey is { } op)
            {
                Check(s.Kind == SpeciesKind.Animal, $"{who}: oldPrey es solo para animales.");
                Check(op.HalfWidth > 0 && op.MinAgeDays >= 0, $"{who}: oldPrey.halfWidth debe ser positivo y minAgeDays ≥ 0.");
            }
            Check(s.CaloriesRate >= 0, $"{who}: caloriesRate no puede ser negativo.");
            if (s.Kind == SpeciesKind.Plant)
            {
                Check(s.Eats.Count == 0, $"{who}: una planta no puede comer (eats debe estar vacío).");
                var p = s.Plant ?? new PlantConfig();
                Check(p.HeightTolerance > 0, $"{who}: plant.heightTolerance debe ser positivo.");
                Check(p.SizeLossOnSeed > 0, $"{who}: plant.sizeLossOnSeed debe ser positivo.");
                Check(p.SeedRangeFactor > 0, $"{who}: plant.seedRangeFactor debe ser positivo.");
                if (p.Harvest is { } hv)
                    Check(hv.AfterAdultDays >= 0 && hv.RipenDays > 0 && hv.MinRipeness is >= 0 and <= 1 &&
                          hv.EarlySeedChance is >= 0 and <= 1 && hv.ExtraSeedChance is >= 0 and <= 1,
                        $"{who}: plant.harvest.afterAdultDays debe ser ≥ 0, ripenDays positivo, y minRipeness, earlySeedChance y " +
                        "extraSeedChance entre 0 y 1.");
                if (p.Seedling is { } sd)
                {
                    Check(sd.UntilSize > 0 && sd.UntilSize <= p.SeedAtSize, $"{who}: plant.seedling.untilSize debe estar entre 0 y plant.seedAtSize.");
                    Check(sd.RiskPerDay >= 0 && sd.ShadeRiskPerDay >= 0 && sd.TerrainRiskPerDay >= 0,
                        $"{who}: los riesgos de plant.seedling no pueden ser negativos.");
                }
                if (p.OldAge is { } oa)
                    Check(oa.FromDays >= 0 && oa.RiskPerDay > 0, $"{who}: plant.oldAge necesita fromDays ≥ 0 y riskPerDay positivo.");
                if (p.ReplaceSprouts is { } rs)
                {
                    var seasonNames = Seasons?.List.Select(x => x.Name).ToList() ?? [];
                    Check(rs.UntilSize > 0 && rs.MinAdvantage >= 0 && (rs.Seasons ?? []).All(seasonNames.Contains),
                        $"{who}: plant.replaceSprouts necesita untilSize positivo, minAdvantage ≥ 0, y seasons solo puede tener estaciones de seasons.");
                    Check(rs.StrongerGene == null || Genes.Any(g => g.Name == rs.StrongerGene),
                        $"{who}: plant.replaceSprouts.strongerGene '{rs.StrongerGene}' no es un gen.");
                }
                if (p.Trample is { } tr)
                    Check(tr.MaxSize > 0 && tr.ChancePerPass is > 0 and <= 1 && tr.RadiusPx > 0 && tr.MinSpeedPx >= 0,
                        $"{who}: plant.trample necesita maxSize y radiusPx positivos, chancePerPass entre 0 (sin incluir) y 1, y minSpeedPx ≥ 0.");
                if (p.Dispersal is { } dp)
                {
                    Check(IsTriangleGene(dp.Gene), $"{who}: plant.dispersal.gene '{dp.Gene}' debe ser un gen polygon de 3 lados (fruto, viento, abrojo).");
                    Check(dp.Exponent > 0, $"{who}: plant.dispersal.exponent debe ser positivo.");
                    Check(dp.SpecializeAt is null or > 1.0 / 3 and < 1, $"{who}: plant.dispersal.specializeAt debe estar entre 1/3 y 1.");
                    Check(dp.SpecializedDefense is >= 0 and <= 1, $"{who}: plant.dispersal.specializedDefense debe estar entre 0 y 1.");
                    Check(dp.SpecializedColorNarrowing >= 0 && dp.SpecializedFruitColorNarrowing >= 0,
                        $"{who}: plant.dispersal.specializedColorNarrowing y specializedFruitColorNarrowing no pueden ser negativos.");
                    if (dp.Wind != null) Check(dp.Wind.MaxRangeFactor >= 1, $"{who}: plant.dispersal.wind.maxRangeFactor debe ser al menos 1.");
                    if (dp.Fruit is { } f)
                        Check(f.MaxSeeds >= 1 && f.Calories >= 0 && f.MaxColorDistance >= 0 && f.TransitDays >= 0 && f.MaxOnPlant >= 1 &&
                              f.MinSeedSurvival is >= 0 and <= 1 && f.SeedToughness is >= 0 and <= 1,
                            $"{who}: plant.dispersal.fruit: maxSeeds y maxOnPlant ≥ 1, minSeedSurvival y seedToughness entre 0 y 1, el resto ≥ 0.");
                    if (dp.Burr is { } b)
                        Check(b.MaxSeeds >= 1 && b.DropEveryDays > 0 && b.MaxOnPlant >= 1,
                            $"{who}: plant.dispersal.burr: maxSeeds y maxOnPlant ≥ 1, dropEveryDays > 0.");
                }
                Check(s.DigestDays == 0 && s.MateRangeTiles == null && s.DietGene == null && s.Territory == null && s.Burrows == null && s.Cover == null &&
                      s.Epigenetics == null && s.Sleep == null && s.ForestVisionTiles == null && s.FoodMemory == null && s.WanderGene == null &&
                      s.BreedCooldownDays == 0 && s.IdleWander == null && s.DigestMinFood == 0 && s.Explore == null &&
                      s.FoodChoice == FoodChoice.Nearest && s.DilatedHide == null && s.DilatedPatrol == null,
                    $"{who}: digestDays, mateRangeTiles, dietGene, territory, burrows, cover, epigenetics, sleep, forestVisionTiles, foodMemory, wanderGene, breedCooldownDays, idleWander, digestMinFood, explore, foodChoice, dilatedHide y dilatedPatrol son solo para animales.");
            }
            else
            {
                Check(s.NeedRates is { Length: Need.Count }, $"{who}: needRates debe tener {Need.Count} valores ({string.Join(", ", Need.Names)}).");
                Check(s.Speed >= 0, $"{who}: speed no puede ser negativo.");
                Check(s.DigestDays >= 0, $"{who}: digestDays no puede ser negativo.");
                Check(s.DigestMinFood is >= 0 and <= 1, $"{who}: digestMinFood debe estar entre 0 y 1.");
                Check(s.MateRangeTiles is null or > 0, $"{who}: mateRangeTiles debe ser positivo.");
                Check(s.ForestVisionTiles is null or >= 0, $"{who}: forestVisionTiles no puede ser negativo.");
                Check(s.Plant == null, $"{who}: plant es solo para plantas.");
                if (s.Territory is { } t)
                    Check(t.RadiusTiles > 0 && t.Interference >= 0 && t.FailCooldownDays >= 0 && t.Tolerance >= 0 && t.MaxRivalsToBreed is null or >= 0,
                        $"{who}: territory.radiusTiles debe ser positivo; interference, tolerance, maxRivalsToBreed y failCooldownDays, ≥ 0.");
                if (s.Burrows is { } b)
                {
                    Check(b.Count >= 0 && b.Capacity >= 1 && (b.Count >= 1 || b.Dig != null),
                        $"{who}: burrows.capacity debe ser al menos 1, y burrows.count también (salvo que la especie cave: dig).");
                    if (b.Dig is { } dg)
                        Check(dg.MaxCount >= 1 && dg.DigDays > 0 && dg.AbandonDays is null or > 0 && dg.FleeDigDays is null or > 0 && dg.FleeSafeTiles >= 0,
                            $"{who}: burrows.dig.maxCount ≥ 1; digDays, abandonDays y fleeDigDays positivos; fleeSafeTiles ≥ 0.");
                    Check(b.PlantSlots >= 0, $"{who}: burrows.plantSlots no puede ser negativo.");
                    if (b.Collapse is { } col)
                        Check(col.HalfLifeDays is null or > 0 && col.RuinDays >= 0 && col.TilledSlots >= 0 && col.MaxTilledSlots >= 0,
                            $"{who}: burrows.collapse: halfLifeDays positivo; ruinDays, tilledSlots y maxTilledSlots ≥ 0.");
                    if (b.MaxColorDistance is double mcd)
                    {
                        Check(mcd >= 0, $"{who}: burrows.maxColorDistance no puede ser negativo.");
                        Check(geneNames.Contains(b.ColorGene), $"{who}: burrows.colorGene: no existe el gen '{b.ColorGene}'.");
                    }
                    Check(b.ColorLockDays is null or > 0, $"{who}: burrows.colorLockDays debe ser positivo.");
                    Check(b.ColorLockDays == null || b.MaxColorDistance != null, $"{who}: burrows.colorLockDays necesita maxColorDistance.");
                    Check(b.SearchTiles > 0 && b.EnterTiles > 0 && b.MinSpacingTiles >= 0 && b.ForestSpacingTiles is null or >= 0,
                        $"{who}: burrows.searchTiles y enterTiles deben ser positivos; minSpacingTiles y forestSpacingTiles, ≥ 0.");
                    Check(b.MinHeight >= 0 && b.MaxHeight <= 1 && b.MinHeight < b.MaxHeight,
                        $"{who}: burrows necesita 0 ≤ minHeight < maxHeight ≤ 1.");
                }
                if (s.Sleep is { } sl)
                {
                    static bool IsPlace(SleepPlace p) => p is SleepPlace.Bush or SleepPlace.Burrow or SleepPlace.Forest or SleepPlace.Cave;
                    Check(sl.Places.Count > 0 && sl.Places.All(IsPlace) && sl.NoDrainIn.All(IsPlace),
                        $"{who}: sleep.places (al menos uno) y sleep.noDrainIn solo pueden tener bush, burrow, forest o cave.");
                    Check(sl.SearchTiles > 0 && sl.ForceAt is >= 0 and <= 1, $"{who}: sleep.searchTiles debe ser positivo y forceAt estar entre 0 y 1.");
                    Check(sl.DrainFactor is >= 0 and <= 1 && sl.OtherDrainFactor is >= 0 and <= 1,
                        $"{who}: sleep.drainFactor y otherDrainFactor deben estar entre 0 y 1.");
                    if (sl.Hours is { } hours)
                        Check(hours.Length >= 2 && hours.Length % 2 == 0 && hours.All(h => h is >= 0 and <= 24) &&
                              Enumerable.Range(0, hours.Length / 2).All(i => hours[2 * i] % 24 != hours[2 * i + 1] % 24) &&
                              sl.WindDownHours is >= 0 and < 24 && sl.Depth is null or (>= 0 and <= 1),
                            $"{who}: sleep.hours son pares desde, hasta (horas de 0 a 24, distintas: [10, 16]); windDownHours " +
                            "entre 0 y 24 (sin llegar) y depth entre 0 y 1.");
                }
                if (s.Cover is { } cv)
                    Check(cv.Capacity >= 1 && cv.SearchTiles > 0 && cv.EnterTiles > 0 && cv.VisibleTiles >= 0 && cv.MinPlantSize >= 0,
                        $"{who}: cover.capacity ≥ 1; searchTiles y enterTiles positivos; visibleTiles y minPlantSize ≥ 0.");
            }
            foreach (var food in s.Eats)
                Check(Species.Any(o => o.Name == food), $"{who}: come '{food}', pero esa especie no existe.");
            foreach (var (gene, value) in s.InitialGenes)
            {
                Check(geneNames.Contains(gene), $"{who}: initialGenes menciona el gen '{gene}', que no existe.");
                Check(value is { Length: 1 or 2 }, $"{who}: initialGenes.{gene} debe ser [x] o [x, y].");
            }
            foreach (var (gene, m) in s.Mutation)
            {
                Check(geneNames.Contains(gene), $"{who}: mutation menciona el gen '{gene}', que no existe.");
                Check(m.MaxStep >= 0, $"{who}: mutation.{gene}.maxStep no puede ser negativo.");
            }
            foreach (var (gene, m) in s.InitialJitterByGene)
            {
                Check(geneNames.Contains(gene), $"{who}: initialJitterByGene menciona el gen '{gene}', que no existe.");
                Check(m.MaxStep >= 0, $"{who}: initialJitterByGene.{gene}.maxStep no puede ser negativo.");
            }
            if (!string.IsNullOrEmpty(s.PreferredStageGene))
                Check(IsLineGene(s.PreferredStageGene), $"{who}: preferredStageGene '{s.PreferredStageGene}' debe ser un gen polygon de 2 lados (una línea).");
            if (s.FoodMemory is { } fm)
                Check(fm.Days > 0 && fm.Bias is >= 0 and <= 1 && fm.ForgetTiles >= 0,
                    $"{who}: foodMemory necesita days > 0, bias entre 0 y 1 y forgetTiles ≥ 0.");
            if (!string.IsNullOrEmpty(s.WanderGene))
                Check(Genes.Any(g => g.Name == s.WanderGene && g.Shape == GeneShape.Disk),
                    $"{who}: wanderGene '{s.WanderGene}' debe ser un gen de disco (shape disk).");
            if (!string.IsNullOrEmpty(s.DietGene))
            {
                Check(IsLineGene(s.DietGene), $"{who}: dietGene '{s.DietGene}' debe ser un gen polygon de 2 lados (una línea).");
                Check(s.DietGene != s.PreferredStageGene, $"{who}: dietGene y preferredStageGene deben ser genes distintos.");
            }
            Check(s.DietExponent > 0, $"{who}: dietExponent debe ser positivo.");
            if (s.Epigenetics is { } ep)
            {
                Check(geneNames.Contains(ep.Gene), $"{who}: epigenetics.gene '{ep.Gene}' no existe.");
                Check(ep.Strength is >= 0 and <= 1, $"{who}: epigenetics.strength debe estar entre 0 y 1.");
            }
            if (s.Diploid is { } dp2)
            {
                Check(dp2.DominanceStep >= 0 && dp2.PollenTiles > 0 && dp2.MinDonorSize >= 0 && dp2.MinDonorSize <= 1,
                    $"{who}: diploid.dominanceStep ≥ 0, pollenTiles > 0 y minDonorSize entre 0 y 1.");
                Check(dp2.InitialHiddenDominance is >= 0 and <= 1, $"{who}: diploid.initialHiddenDominance debe estar entre 0 y 1.");
                Check(dp2.CodominanceSwap is >= 0 and <= 1, $"{who}: diploid.codominanceSwap debe estar entre 0 y 1.");
                Check(dp2.CodominanceBackground == CodominanceBackground.Dominant || Genes.Count <= 64,
                    $"{who}: diploid.codominanceBackground whitest admite hasta 64 genes.");
                foreach (var hidden in dp2.InitialHidden.Keys)
                    Check(geneNames.Contains(hidden), $"{who}: diploid.initialHidden: no existe el gen '{hidden}'.");
                foreach (var averaged in dp2.IncompleteGenes)
                    Check(geneNames.Contains(averaged) && averaged != dp2.ExpressionGene,
                        $"{who}: diploid.incompleteGenes: '{averaged}' debe ser un gen que existe y no el expressionGene.");
                if (dp2.ExpressionGene is { } eg)
                    Check(Genes.Any(g => g.Name == eg && g.Shape == GeneShape.Polygon && g.Sides is 2 or 3),
                        $"{who}: diploid.expressionGene '{eg}' debe ser un gen de 2 o 3 esquinas (shape polygon, sides 2 o 3).");
            }
            if (s.Hibernation is { } hib)
            {
                var seasonNames = Seasons?.List.Select(x => x.Name).ToList() ?? [];
                Check(s.Kind == SpeciesKind.Animal, $"{who}: hibernation es solo para animales.");
                Check(seasonNames.Contains(hib.Season) && seasonNames.Contains(hib.WakeSeason) &&
                      (hib.Season != hib.WakeSeason || hib.WakeDay > hib.StartDay),
                    $"{who}: hibernation necesita estaciones (seasons), y season y wakeSeason deben ser dos de ellas, distintas " +
                    "(o la misma, con wakeDay después de startDay).");
                Check(hib.WakeDay >= 1 && (Seasons == null || hib.WakeDay <= Math.Ceiling(Seasons.LengthDays)),
                    $"{who}: hibernation.wakeDay debe estar entre 1 y el largo de la estación.");
                Check(hib.StartDay >= 1 && (Seasons == null || hib.StartDay <= Math.Ceiling(Seasons.LengthDays)),
                    $"{who}: hibernation.startDay debe estar entre 1 y el largo de la estación.");
                Check((hib.Caves >= 1 || !hib.HibernatesIn(SleepPlace.Cave)) && hib.Capacity >= 1 && hib.EnterTiles > 0,
                    $"{who}: hibernation necesita caves ≥ 1, capacity ≥ 1 y enterTiles > 0.");
                Check(hib.Places is null || hib.Places.Count > 0 &&
                    hib.Places.All(p => p is SleepPlace.Cave or SleepPlace.Burrow or SleepPlace.Bush),
                    $"{who}: hibernation.places debe tener cave, burrow o bush.");
                Check(!hib.HibernatesIn(SleepPlace.Burrow) || s.Burrows != null,
                    $"{who}: hibernation.places con burrow necesita madrigueras (burrows).");
                Check(!hib.HibernatesIn(SleepPlace.Bush) || World.Forest != null,
                    $"{who}: hibernation.places con bush necesita arbustos (world.forest).");
                Check(hib.DenCapacity >= 1, $"{who}: hibernation.denCapacity debe ser 1 o más.");
                Check(hib.MaxHibernating is null or >= 1, $"{who}: hibernation.maxHibernating debe ser 1 o más.");
                Check(hib.MinFood is null or (>= 0 and <= 1), $"{who}: hibernation.minFood debe estar entre 0 y 1.");
                Check(hib.HibernateCapacity is null || hib.HibernateCapacity >= 1 && hib.HibernateCapacity <= hib.Capacity,
                    $"{who}: hibernation.hibernateCapacity debe estar entre 1 y capacity.");
                Check(hib.Cold is null || hib.Cold.Factor >= 1 && hib.Cold.RampDays >= 0,
                    $"{who}: hibernation.cold necesita factor ≥ 1 y rampDays ≥ 0.");
            }
            if (s.Refuge is { } r)
                Check(r.MinHeight >= 0 && r.MaxHeight <= 1 && r.MinHeight < r.MaxHeight,
                    $"{who}: refuge necesita 0 ≤ minHeight < maxHeight ≤ 1.");
        }

        if (Pen is { } pen)
            Check(pen.SizeTiles >= 1 && pen.CapacityPerTile >= 0 && pen.FeedCalories is > 0 and <= 1 && pen.MaxFeed >= 0 &&
                pen.StartFeed >= 0 && pen.BreedMinFood is >= 0 and <= 1,
                "pen: sizeTiles ≥ 1, capacityPerTile ≥ 0, feedCalories y breedMinFood entre 0 y 1, maxFeed ≥ 0 y startFeed ≥ 0.");
        if (Shop is { } shop)
            Check(new[] { shop.StartMoney, shop.StrawberriesPrice, shop.WheatPrice, shop.VegetablePrice, shop.FencePrice,
                          shop.FeederPrice, shop.TroughPrice, shop.FeedPrice, shop.HoePrice, shop.FurrowPrice }.All(v => v >= 0) && shop.FeedPortions >= 1,
                "shop: los precios y el dinero inicial no pueden ser negativos, y feedPortions ≥ 1.");
        if (TimeDilation is { } td)
            Check(td.Factor >= 1 && double.IsFinite(td.Factor) && td.FromDay >= 0 && td.EveryDays >= 1 &&
                  td.FromHour >= 0 && td.FromHour < td.ToHour && td.ToHour <= 24,
                "timeDilation: factor ≥ 1, fromDay ≥ 0, everyDays ≥ 1 y 0 ≤ fromHour < toHour ≤ 24.");
        if (TimeDilation is { } tdb)
        {
            Check(tdb.BreedChance is > 0 and <= 1, "timeDilation.breedChance debe estar entre 0 (sin incluirlo) y 1.");
            Check(tdb.HuntChance is > 0 and <= 1, "timeDilation.huntChance debe estar entre 0 (sin incluirlo) y 1.");
            Check(tdb.HuntFailDays >= 0 && double.IsFinite(tdb.HuntFailDays), "timeDilation.huntFailDays no puede ser negativo.");
        }

        if (Seasons is { } ss)
        {
            Check(ss.LengthDays > 0, "seasons.lengthDays debe ser positivo.");
            Check(ss.HillMinHeight is >= 0 and <= 1, "seasons.hillMinHeight debe estar entre 0 y 1.");
            Check(ss.WitherHalfLifeDays is null or > 0, "seasons.witherHalfLifeDays debe ser positivo.");
            Check(ss.List.Count > 0, "seasons.list debe tener al menos una estación.");
            var seasonNames = new HashSet<string>();
            foreach (var se in ss.List)
            {
                string who = $"Estación '{se.Name}'";
                Check(!string.IsNullOrWhiteSpace(se.Name), "Hay una estación sin nombre.");
                Check(seasonNames.Add(se.Name), $"Estación repetida: '{se.Name}'.");
                Check(se.MaxPlantsPerTile is null or >= 0 && se.HillMaxPlantsPerTile is null or >= 0,
                    $"{who}: maxPlantsPerTile y hillMaxPlantsPerTile no pueden ser negativos.");
                if (se.TilledLoss is { } tl)
                    Check(tl.Fraction is >= 0 and <= 1 && tl.AllAbove is null or >= 0,
                        $"{who}: tilledLoss.fraction debe estar entre 0 y 1 y allAbove no puede ser negativo.");
                Check(se.LeadDays is null || se.LeadDays >= 0 && se.LeadDays < ss.LengthDays,
                    $"{who}: leadDays debe estar entre 0 y seasons.lengthDays (sin llegar).");
            }
        }

        if (errors.Count > 0)
            throw new ConfigException($"Problemas en {source}:\n  - " + string.Join("\n  - ", errors));
    }
}

/// <summary>
/// Estaciones: se suceden en el orden de la lista (se parte en la primera), cada una dura lengthDays días, y vuelven a
/// empezar. Cada estación puede cambiar cuántas plantas caben por casilla, en los cerros y en el resto. Cuando una estación
/// admite menos plantas que la anterior, las que sobran en cada casilla se marchitan al comenzar (al azar entre las de la
/// casilla; causa "withered"), o de a poco con witherHalfLifeDays. La tierra revuelta de los derrumbes se suma como
/// siempre, y una estación con tilledLoss la va perdiendo. Con leadDays, las plantas que caben en una estación rigen desde
/// antes de que empiece.
/// </summary>
public sealed class SeasonsConfig
{
    public double LengthDays { get; set; } = 12;
    /// <summary>Altura del suelo (0 = lo más bajo del mapa, 1 = lo más alto) desde la que una casilla es cerro.</summary>
    public double HillMinHeight { get; set; } = 0.7;
    /// <summary>
    /// Marchitar de a poco: las plantas que sobran en una casilla (en cualquier estación) se marchitan con esta vida media,
    /// en días, en vez de todas al comenzar la estación. Se revisa cada hora (1/24 de día). Null = todas de una vez.
    /// </summary>
    public double? WitherHalfLifeDays { get; set; }
    public List<SeasonConfig> List { get; set; } = [];
}

public sealed class SeasonConfig
{
    public string Name { get; set; } = "";
    /// <summary>Plantas que caben por casilla en esta estación. Null = world.maxPlantsPerTile.</summary>
    public int? MaxPlantsPerTile { get; set; }
    /// <summary>Plantas que caben por casilla en los cerros (seasons.hillMinHeight). Null = las mismas que en el resto.</summary>
    public int? HillMaxPlantsPerTile { get; set; }
    /// <summary>La tierra revuelta se va perdiendo durante esta estación. Null = se mantiene.</summary>
    public TilledLossConfig? TilledLoss { get; set; }
    /// <summary>
    /// Las plantas que caben en esta estación (maxPlantsPerTile y hillMaxPlantsPerTile) rigen desde leadDays días antes de
    /// que empiece, al final de la anterior: con 6 en el invierno, las plantas empiezan a caer a mitad del otoño (de 12
    /// días). Lo demás de la estación (su nombre, la tierra revuelta que pierde, la hibernación) empieza como siempre.
    /// Null = al empezar.
    /// </summary>
    public double? LeadDays { get; set; }
}

/// <summary>
/// Pérdida de tierra revuelta durante una estación, de a poco (una revisión por día): al terminar la estación, la perdió
/// (entera) una fracción fraction de las casillas que la tenían, y todas las que tenían más de allAbove plantas extra.
/// </summary>
public sealed class TilledLossConfig
{
    public double Fraction { get; set; } = 2.0 / 3;
    public int? AllAbove { get; set; }
}

public sealed class WorldConfig
{
    /// <summary>Casillas por lado. El mundo es un toro: los bordes se conectan.</summary>
    public int Size { get; set; } = 36;
    public double TileSize { get; set; } = 140;
    public int TicksPerDay { get; set; } = 4500;
    /// <summary>Altura máxima del terreno, en casillas.</summary>
    public double ElevationFactor { get; set; } = 8;
    public double WaterLevelTiles { get; set; } = 2.44;
    /// <summary>Profundidad mínima para que una casilla cuente como "agua para beber".</summary>
    public double DrinkDepthPx { get; set; } = 20;
    public double WaveSizePx { get; set; } = 10;
    public double WavePeriodTicks { get; set; } = 100;
    /// <summary>Frecuencia del ruido del terreno, en ciclos por casilla.</summary>
    public double NoiseFrequency { get; set; } = 0.15;
    public int NoiseOctaves { get; set; } = 4;
    public double NoiseFalloff { get; set; } = 0.5;
    /// <summary>Si al aterrizar una semilla hay más plantas que esto en su casilla (contándola), muere. Con fertility, lo fija el suelo.</summary>
    public int MaxPlantsPerTile { get; set; } = 2;
    /// <summary>
    /// Malla de suelo fértil, cultivable y estéril: cuántas plantas caben en cada casilla (en vez de maxPlantsPerTile).
    /// Null = todas las casillas iguales, como el original.
    /// </summary>
    public FertilityConfig? Fertility { get; set; }
    /// <summary>Bosques y arbustos (ver <see cref="ForestConfig"/>). Null = sin bosques, como el original.</summary>
    public ForestConfig? Forest { get; set; }
    /// <summary>
    /// Surcos (ver <see cref="FurrowConfig"/>): cuántas plantas caben en una casilla con surco. Null = los valores por
    /// omisión (los surcos los hace el jugador; sin surcos la simulación es la misma de siempre).
    /// </summary>
    public FurrowConfig? Furrows { get; set; }
    /// <summary>
    /// Modo rápido de plantas: cada planta ya establecida se actualiza (crece, suelta semilla, riesgo de brote) una vez cada
    /// tantos ticks, con ese múltiplo de crecimiento, en vez de en cada tick. Cada planta tiene su turno (según su número),
    /// para que no crezcan todas en el mismo tick. Las semillas en vuelo se mueven en cada tick. 1 = en cada tick, como el
    /// original. Cambia las corridas (otro uso de los números al azar), no lo que pasa en promedio.
    /// </summary>
    public int PlantUpdateEvery { get; set; } = 1;
}

/// <summary>
/// Malla de suelo. Cada casilla es fértil, cultivable o estéril, y en ella caben fertilePlants, cultivablePlants o
/// sterilePlants plantas (en vez de world.maxPlantsPerTile). Las clases salen de un ruido periódico propio, con manchas de
/// unas 1/noiseFrequency casillas, cortado para que, entre las casillas de tierra, la fracción fertile sea fértil, sterile
/// estéril y el resto cultivable (no depende de la altura). Con estaciones, lo que da el suelo es lo que cabe en las que no
/// fijan maxPlantsPerTile (verano y primavera); una estación que lo fija no puede pasar de lo que da el suelo: caben
/// min(estación, suelo), también en los cerros. La tierra revuelta de los derrumbes se suma encima (también en las
/// estériles) y las madrigueras restan su plantSlots, como siempre. La población inicial de plantas parte solo donde cabe alguna.
/// </summary>
/// <summary>
/// Los corrales del juego: casillas que el jugador encierra con cercas (Simulation.AddFence), de cualquier forma. Ningún
/// animal cruza una cerca, y los de adentro y los de afuera no se ven: ni para comer, ni para criar, ni para huir. Los de
/// adentro beben de su bebedero (o del agua, si queda adentro), comen de su comedero (o las plantas de adentro si se vacía) y
/// no cavan. Comederos y bebederos los pone el jugador (Simulation.PlaceFeeder, PlaceTrough). Un animal que el jugador suelta
/// adentro, o que nace ahí, queda domesticado.
/// </summary>
public sealed class PenConfig
{
    /// <summary>Lado del corral cuadrado de Simulation.BuildPen (pruebas y --auto-pen), en casillas.</summary>
    public int SizeTiles { get; set; } = 3;
    /// <summary>Animales por casilla del corral: con tantos adentro, ya no crían (un 3 × 3 con 2: 18).</summary>
    public int CapacityPerTile { get; set; } = 2;
    /// <summary>
    /// En el corral, una pareja cría solo si los dos tienen al menos esta comida (0-1). Cada cría le quita a cada padre un
    /// tercio de su comida: así los padres no se quedan sin reservas si el comedero se vacía (con 0,8, la mitad de los padres
    /// que morían de hambre al llenar el comedero una vez al día).
    /// </summary>
    public double BreedMinFood { get; set; } = 0.8;
    /// <summary>Comida (0-1) que da una porción del comedero.</summary>
    public double FeedCalories { get; set; } = 0.35;
    /// <summary>Porciones que caben en el comedero (16 conejos comen ~100 al día).</summary>
    public int MaxFeed { get; set; } = 100;
    /// <summary>Porciones con que parte el comedero de Simulation.BuildPen.</summary>
    public int StartFeed { get; set; } = 50;
}

/// <summary>
/// Día dilatado programado (ver <see cref="Simulation.TimeDilation"/>): desde el día <see cref="FromDay"/> (0 = el primero),
/// cada <see cref="EveryDays"/> días, de las <see cref="FromHour"/> a las <see cref="ToHour"/>, el reloj avanza un tick cada
/// <see cref="Factor"/> pasos. Los valores por defecto son los de la jornada del juego: el jugador vive el día 3 en pantalla
/// (el 2 contando desde 0) de las 5:30 a las 23:00 y luego uno de cada 4 (1 vivido y 3 durmiendo), a una hora del día por
/// minuto, y con los animales a la velocidad de 1× son 9,6 pasos por tick (30 por segundo, contra 3,125 ticks).
/// </summary>
public sealed class TimeDilationConfig
{
    public double Factor { get; set; } = 9.6;
    public int FromDay { get; set; } = 2;
    public int EveryDays { get; set; } = 4;
    public double FromHour { get; set; } = 5.5;
    public double ToHour { get; set; } = 23;
    /// <summary>
    /// En sus horas, qué fracción de los apareamientos da cría (fuera de los corrales; ver
    /// <see cref="Simulation.DilatedBreedChance"/>). 1 = todos, como siempre.
    /// </summary>
    public double BreedChance { get; set; } = 1;
    /// <summary>
    /// En sus horas, qué fracción de las cazas resulta (ver <see cref="Simulation.DilatedHuntChance"/>). 1 = todas, como
    /// siempre.
    /// </summary>
    public double HuntChance { get; set; } = 1;
    /// <summary>
    /// Días que no busca comida el cazador al que se le escapó la presa por <see cref="HuntChance"/> (ver
    /// <see cref="Simulation.DilatedHuntFailDays"/>; como territory.failCooldownDays).
    /// </summary>
    public double HuntFailDays { get; set; } = 0.05;
}

/// <summary>
/// El granero del juego: ahí se vende lo cosechado y se compran cercas (por tramo: el largo del perímetro), comederos,
/// bebederos y alimento. Precios en monedas; no cambian la simulación.
/// </summary>
public sealed class ShopConfig
{
    /// <summary>Monedas al empezar (poco: primero hay que cosechar y vender).</summary>
    public int StartMoney { get; set; } = 20;
    /// <summary>Lo que paga el granero por cada cosecha.</summary>
    public int StrawberriesPrice { get; set; } = 3;
    public int WheatPrice { get; set; } = 4;
    public int VegetablePrice { get; set; } = 5;
    /// <summary>Un tramo de cerca (el borde de una casilla). Un corral de 3 × 3 lleva 12.</summary>
    public int FencePrice { get; set; } = 4;
    public int FeederPrice { get; set; } = 30;
    public int TroughPrice { get; set; } = 30;
    /// <summary>Un saco de alimento, de feedPortions porciones para el comedero.</summary>
    public int FeedPrice { get; set; } = 8;
    public int FeedPortions { get; set; } = 25;
    /// <summary>La azada, para hacer surcos (se compra una vez).</summary>
    public int HoePrice { get; set; } = 25;
    /// <summary>Hacer un surco (una casilla) con la azada.</summary>
    public int FurrowPrice { get; set; } = 2;
}

public sealed class FertilityConfig
{
    /// <summary>Fracción de las casillas de tierra que son fértiles.</summary>
    public double Fertile { get; set; } = 0.3;
    /// <summary>Fracción de las casillas de tierra que son estériles. El resto son cultivables.</summary>
    public double Sterile { get; set; } = 0.3;
    public int FertilePlants { get; set; } = 2;
    public int CultivablePlants { get; set; } = 1;
    public int SterilePlants { get; set; }
    /// <summary>Frecuencia del ruido del suelo, en ciclos por casilla: con 0,12, manchas de unas 8 casillas.</summary>
    public double NoiseFrequency { get; set; } = 0.12;
    public int NoiseOctaves { get; set; } = 3;
}

/// <summary>
/// Surcos: casillas trabajadas (Simulation.MakeFurrow). En un surco caben las plantas que cabrían sin él (con su suelo, su
/// estación, su tierra revuelta y sus madrigueras), pero nunca menos de minPlants, en todas las estaciones: son los lugares
/// comunes, para las que caen solas y las que planta el jugador. Además tiene crossSlots lugares de cruza, que solo ocupa la
/// hija de dos plantas de la misma casilla (las semillas que caen y el jugador no los usan). Una casilla estéril (0) con
/// surco tiene 2 + 1; una con 3, 3 + 1.
/// </summary>
public sealed class FurrowConfig
{
    /// <summary>Plantas comunes que caben en un surco, como mínimo (si sin el surco caben más, caben esas).</summary>
    public int MinPlants { get; set; } = 2;
    /// <summary>Lugares de cruza de cada surco, aparte de los comunes.</summary>
    public int CrossSlots { get; set; } = 1;
    /// <summary>
    /// Cuando una planta adulta de un surco suelta una semilla, si queda un lugar de cruza libre y hay otra adulta en la
    /// casilla: probabilidad de que esa semilla sea la hija de las dos, que cae ahí mismo, en el lugar de cruza (en vez de
    /// salir volando). La hija es diploide (una copia de cada gen de cada madre, con el leve cambio de siempre) y se ve el
    /// promedio de sus dos copias.
    /// </summary>
    public double CrossChance { get; set; } = 0.5;
    /// <summary>Surcos naturales, en suelo fértil (ver <see cref="NaturalFurrowConfig"/>). Null = no hay: solo los del jugador.</summary>
    public NaturalFurrowConfig? Natural { get; set; }
}

/// <summary>
/// Surcos naturales: al crear el mundo, manchas de minTiles a maxTiles casillas pegadas por los lados (el tamaño, al azar),
/// todas de tierra fértil (world.fertility), una cada 1/blobsPerFertileTile casillas fértiles de tierra. Las manchas no se
/// tocan entre sí, ni en diagonal. Son permanentes. Usa su propio generador al azar: el terreno, el suelo y la población
/// inicial no cambian.
/// </summary>
public sealed class NaturalFurrowConfig
{
    /// <summary>Manchas por casilla fértil de tierra (0,05 = una cada 20).</summary>
    public double BlobsPerFertileTile { get; set; } = 0.05;
    public int MinTiles { get; set; } = 1;
    public int MaxTiles { get; set; } = 3;
}

/// <summary>
/// Bosques: manchas de casillas de tierra, de un ruido propio (de unas 1/noiseFrequency casillas), que cubren la fracción
/// fraction de la tierra. En el bosque se ve menos: un animal que está en el bosque ve hasta visionTiles, y a uno que está
/// en el bosque se lo ve también solo hasta visionTiles (al buscar comida y al ver a su depredador o al jugador; la búsqueda
/// de pareja no cambia). Hay arbustos, bushesPerForestTile por casilla de bosque y bushesPerOpenTile por casilla de tierra
/// fuera del bosque, donde duermen hasta bushCapacity animales (ver species.sleep); no protegen de nada. Con
/// burrows.forestSpacingTiles, las madrigueras del bosque pueden quedar más juntas. Los árboles son solo del dibujo.
/// Usa su propio generador al azar: no cambia el resto del mapa ni la población inicial.
/// </summary>
public sealed class ForestConfig
{
    /// <summary>Fracción de las casillas de tierra que son bosque.</summary>
    public double Fraction { get; set; } = 0.2;
    /// <summary>Frecuencia del ruido de los bosques, en ciclos por casilla: con 0,06, manchas de unas 16 casillas.</summary>
    public double NoiseFrequency { get; set; } = 0.06;
    public int NoiseOctaves { get; set; } = 3;
    /// <summary>
    /// Hasta dónde se ve en el bosque (casillas), hacia afuera y hacia adentro (en vez de movement.visionTiles). Una especie
    /// puede tener la suya (forestVisionTiles).
    /// </summary>
    public double VisionTiles { get; set; } = 3;
    /// <summary>Arbustos por casilla de bosque (0,1 = uno cada 10 casillas, al azar).</summary>
    public double BushesPerForestTile { get; set; } = 0.1;
    /// <summary>Arbustos por casilla de tierra fuera del bosque.</summary>
    public double BushesPerOpenTile { get; set; } = 0.01;
    /// <summary>Cuántos animales duermen a la vez en un arbusto.</summary>
    public int BushCapacity { get; set; } = 10;
    /// <summary>A qué distancia del arbusto (casillas) ya está en él.</summary>
    public double BushEnterTiles { get; set; } = 0.3;
}

public sealed class MovementConfig
{
    public double Friction { get; set; } = 0.85;
    public double Accel { get; set; } = 2;
    public double WanderAccel { get; set; } = 1;
    /// <summary>Radianes por tick al girar.</summary>
    public double TurnSpeed { get; set; } = 0.1;
    public double JumpVelocity { get; set; } = 18;
    public double Gravity { get; set; } = 1;
    public double JumpChance { get; set; } = 0.02;
    /// <summary>Un animal lleno corre hasta este porcentaje más lento.</summary>
    public double HungerSpeedPenalty { get; set; } = 0.25;
    public double VisionTiles { get; set; } = 8.6;
    public double CollisionDistancePx { get; set; } = 33;
    /// <summary>Los animales re-buscan objetivo cada tantos ticks (repartidos para no hacerlo todos juntos).</summary>
    public int TickBucketCount { get; set; } = 20;
    /// <summary>Al perseguir, apuntan a donde estará el objetivo en tantos ticks.</summary>
    public double LookAheadTicks { get; set; } = 7;
    public double BirthBurstSpeedMin { get; set; } = 2;
    public double BirthBurstSpeedMax { get; set; } = 11;
    public double BirthBurstUp { get; set; } = 18;
}

public sealed class NeedsConfig
{
    /// <summary>Valor mínimo de cada necesidad. Orden: hambre, sed, pareja, sueño, huir, cuidar crías.</summary>
    public double[] Caps { get; set; } = [0, 0, 0.6, 0.6, 0, 0];
    /// <summary>Multiplicador de needRates de cada especie.</summary>
    public double RateScale { get; set; } = 0.00003;
    /// <summary>Si el animal no se mueve, el hambre baja a esta fracción de la velocidad normal.</summary>
    public double IdleHungerFactor { get; set; } = 0.3333;
    /// <summary>Las ganas de pareja suben a (min + (1-min)·comida) de la velocidad normal: con hambre, menos ganas.</summary>
    public double MateDrainMinFactor { get; set; } = 0.2;
    /// <summary>Cuánta sed se recupera por tick dentro del agua.</summary>
    public double WaterGain { get; set; } = 0.40;
    /// <summary>Cuánto se "llenan" las ganas de pareja de quien inicia un apareamiento.</summary>
    public double MateCooldown { get; set; } = 0.25;
    /// <summary>A esta distancia de un depredador (casillas), huir es 100% urgente.</summary>
    public double FleeNearTiles { get; set; } = 1.0;
    /// <summary>A FleeNearTiles + esto, huir deja de ser urgente.</summary>
    public double FleeRangeTiles { get; set; } = 3.5;
}

/// <summary>
/// Quién puede comer a quién (además de la red trófica <c>eats</c>).
/// Una presa es comestible si su tamaño (planta) o peso (animal) cae en la ventana
/// <c>centro ± halfWidth · (1 - distancia·distanceFactor)^exponent</c>,
/// donde distancia es la distancia entre los genes <c>matchGene</c> de cazador y presa.
/// </summary>
public sealed class PredationConfig
{
    /// <summary>Gen cuya similitud hace la presa más fácil de comer. Vacío = todos se parecen.</summary>
    public string? MatchGene { get; set; } = "color";
    /// <summary>Centro de la ventana para especies sin preferredStageGene.</summary>
    public double Center { get; set; } = 0.5;
    public double HalfWidth { get; set; } = 0.21;
    public double DistanceFactor { get; set; } = 0.5;
    public double Exponent { get; set; } = 4;
}

public sealed class GeneConfig
{
    public string Name { get; set; } = "";
    public GeneShape Shape { get; set; } = GeneShape.Disk;
    /// <summary>Solo para polygon: 2 = línea, 3 = triángulo, 4 = cuadrado...</summary>
    public int Sides { get; set; }
    public BoundaryRule Boundary { get; set; } = BoundaryRule.Reject;
    /// <summary>Solo para polygon: nombre de cada esquina, para el visor y los CSV (por ejemplo ["fruto", "viento", "abrojo"]).</summary>
    public List<string>? VertexNames { get; set; }
}

public sealed class MutationConfig
{
    /// <summary>Salto máximo. Para comparar con el original: maxStep = MUTATION^exponente.</summary>
    public double MaxStep { get; set; }
    public double Exponent { get; set; } = 1;
}

public sealed class SpeciesConfig
{
    public string Name { get; set; } = "";
    public SpeciesKind Kind { get; set; } = SpeciesKind.Animal;
    public int InitialCount { get; set; }
    /// <summary>
    /// Día en que llega la población inicial (initialCount individuos, repartidos al azar). 0 = desde el comienzo,
    /// como el original. Sirve para que un depredador llegue cuando ya hay presas.
    /// </summary>
    public double ArrivalDay { get; set; }
    /// <summary>
    /// Animales que hibernan en cuevas: la población inicial (al comienzo o al llegar, con arrivalDay) sale de sus cuevas,
    /// repartida entre ellas, a menos de una casilla de cada una (como al despertar), en vez de en lugares al azar. False =
    /// al azar, como el original.
    /// </summary>
    public bool ArriveFromCaves { get; set; }
    /// <summary>
    /// Animales: comida con que parte la población inicial (0-1; 1 = recién comidos). Null = al azar entre 1/3 y 2/3,
    /// como el original. El peso es la comida, así que una presa llena queda fuera de la ventana de los cazadores
    /// hasta que le vuelve el hambre.
    /// </summary>
    public double? InitialFood { get; set; }
    /// <summary>
    /// Animales: después de tener una cría, los dos padres no crían en estos días (no buscan pareja y no aceptan a quien los
    /// busca). 0 = pueden volver a criar apenas tengan ganas, como el original.
    /// </summary>
    public double BreedCooldownDays { get; set; }
    /// <summary>
    /// Animales: de día, sin nada urgente, deambulan en vez de descansar (ver <see cref="IdleWanderConfig"/>). Null = descansan.
    /// </summary>
    public IdleWanderConfig? IdleWander { get; set; }
    /// <summary>Animales: de vez en cuando van de excursión a un punto lejano (ver <see cref="ExploreConfig"/>). Null = no.</summary>
    public ExploreConfig? Explore { get; set; }
    /// <summary>
    /// Animales (presas), solo con el día dilatado (Simulation.TimeDilation): en su tiempo libre se esconden en un arbusto,
    /// y de a poco dejan de verse y de vigilar (ver <see cref="DilatedHideConfig"/>). Null = no.
    /// </summary>
    public DilatedHideConfig? DilatedHide { get; set; }
    /// <summary>
    /// Animales (cazadores), solo con el día dilatado (Simulation.TimeDilation): satisfechos pasean en vez de ir a tomar agua,
    /// y con hambre y sin presa a la vista revisan arbustos (ver <see cref="DilatedPatrolConfig"/>). Null = no.
    /// </summary>
    public DilatedPatrolConfig? DilatedPatrol { get; set; }
    /// <summary>
    /// Animales: solo crían con al menos esta comida (0-1). Con menos, no buscan pareja y no aceptan a quien los busca.
    /// 0 = siempre, como el original (tener una cría le quita a cada padre 1/3 de su comida).
    /// </summary>
    public double BreedMinFood { get; set; }
    /// <summary>
    /// Animales: le temen al jugador del juego (Simulation.SetPlayer). Lo notan como a un depredador (a movement.visionTiles,
    /// en su turno de re-buscar, si está más cerca que su depredador) y reaccionan igual: se meten en su madriguera, cavan una,
    /// se esconden en una planta o huyen. Sin jugador (la consola, los experimentos) no cambia nada.
    /// </summary>
    public bool FearsPlayer { get; set; }
    /// <summary>
    /// Animales: ancho propio de su ventana de presas (reemplaza a predation.halfWidth para esta especie). Más ancho = come
    /// presas de más pesos y, como la distancia de color angosta la ventana en proporción, también de colores más lejanos.
    /// Null = predation.halfWidth.
    /// </summary>
    public double? PredationHalfWidth { get; set; }
    /// <summary>
    /// Animales: veda de las presas jóvenes. Con presas de minAgeDays o más (viejas), la ventana se ensancha a halfWidth;
    /// las más jóvenes solo se cazan con la ventana normal. Null = sin veda.
    /// </summary>
    public OldPreyConfig? OldPrey { get; set; }
    /// <summary>Nombres de las especies que puede comer.</summary>
    public List<string> Eats { get; set; } = [];
    public double Speed { get; set; }
    /// <summary>Calorías que da al ser comida, multiplicadas por su tamaño (planta) o peso (animal).</summary>
    public double CaloriesRate { get; set; } = 1;
    /// <summary>Solo animales: velocidad a la que baja cada necesidad (hambre, sed, pareja, sueño, huir, cuidar crías).</summary>
    public double[]? NeedRates { get; set; }
    public Inheritance Inheritance { get; set; } = Inheritance.OneParent;
    /// <summary>Valor inicial de cada gen, en coordenadas de su forma. Los que falten parten en el centro.</summary>
    public Dictionary<string, double[]> InitialGenes { get; set; } = [];
    /// <summary>Variación al azar de los genes iniciales.</summary>
    public MutationConfig InitialJitter { get; set; } = new() { MaxStep = 0.1, Exponent = 1 };
    /// <summary>Variación inicial distinta para algunos genes (por nombre); los demás usan initialJitter.</summary>
    public Dictionary<string, MutationConfig> InitialJitterByGene { get; set; } = [];
    /// <summary>Mutación por gen al nacer. Un gen que no aparece aquí no muta en esta especie.</summary>
    public Dictionary<string, MutationConfig> Mutation { get; set; } = [];
    /// <summary>
    /// Gen (una línea) que decide qué etapa de la presa prefiere: 0 = temprano, 1 = tardío.
    /// Si falta, se usa predation.center para todos.
    /// </summary>
    public string? PreferredStageGene { get; set; }
    /// <summary>
    /// Gen (una línea) de dieta: 0 = folívoro (celulosa: come la planta entera y destruye las semillas),
    /// 1 = frugívoro (fructosa: come frutos y las semillas pasan intactas). Calorías de la planta entera × (1 − dieta)^dietExponent,
    /// de un fruto × dieta^dietExponent. Si falta, come plantas enteras como en el original y nunca frutos.
    /// </summary>
    public string? DietGene { get; set; }
    /// <summary>Con dietExponent > 1 un generalista (dieta 0.5) saca menos de ambas cosas: conviene especializarse.</summary>
    public double DietExponent { get; set; } = 1;
    /// <summary>
    /// Cómo elige qué comer de lo que ve: nearest (por defecto) lo más cercano que le dé algo, aunque sea casi nada;
    /// bestValue lo que más calorías le da por cada px de camino, y nada que le dé menos de lo que gasta en llegar.
    /// </summary>
    public FoodChoice FoodChoice { get; set; } = FoodChoice.Nearest;
    /// <summary>
    /// Saciedad: después de comer, no vuelve a buscar comida durante digestDays × calorías de esa comida
    /// (una comida de 0.5 calorías con digestDays 1 = medio día sin cazar). 0 = apagada, como el original.
    /// Ojo: saciado no come aunque se le acabe la comida (salvo con digestMinFood).
    /// </summary>
    public double DigestDays { get; set; }
    /// <summary>
    /// La saciedad (digestDays) se corta si la comida baja de esto (0-1): con hambre vuelve a buscar comida aunque no haya
    /// terminado de digerir. 0 = no se corta, como antes.
    /// </summary>
    public double DigestMinFood { get; set; }
    /// <summary>Hasta qué distancia (casillas) encuentra pareja. Null = movement.visionTiles, como el original.</summary>
    public double? MateRangeTiles { get; set; }
    /// <summary>Refugio: zona del terreno donde nadie puede comerse a esta especie. Null = sin refugio, como el original.</summary>
    public RefugeConfig? Refuge { get; set; }
    /// <summary>Madrigueras con cupo donde se esconde esta especie. Null = sin madrigueras, como el original.</summary>
    public BurrowConfig? Burrows { get; set; }
    /// <summary>Animales: hibernan en cuevas durante una parte del año (ver <see cref="HibernationConfig"/>). Null = no.</summary>
    public HibernationConfig? Hibernation { get; set; }
    /// <summary>
    /// Animales, con bosques (world.forest): hasta dónde ve esta especie en el bosque (casillas): estando en el bosque, y
    /// mirando hacia adentro desde afuera. Null = world.forest.visionTiles.
    /// </summary>
    public double? ForestVisionTiles { get; set; }
    /// <summary>Animales: recuerdan dónde vieron comida por última vez y, con hambre y sin comida a la vista, van hacia allá (ver <see cref="FoodMemoryConfig"/>). Null = no.</summary>
    public FoodMemoryConfig? FoodMemory { get; set; }
    /// <summary>
    /// Animales: un gen de disco que le da a cada uno un rumbo al deambular (con hambre o buscando pareja, sin nada a la
    /// vista): la dirección del punto en el disco es el rumbo y su distancia al centro, la probabilidad de seguirlo en cada
    /// turno de deambular (en el centro, al azar como siempre). Se hereda y muta como los demás genes (con diploid, con
    /// dominancia). Null = deambulan al azar.
    /// </summary>
    public string? WanderGene { get; set; }
    /// <summary>Animales: duermen en un lugar (arbusto, madriguera, bosque o cueva; ver <see cref="SleepConfig"/>). Null = donde estén.</summary>
    public SleepConfig? Sleep { get; set; }
    /// <summary>Cobertura: se esconde en plantas grandes, donde los cazadores lo ven solo de cerca. Null = sin cobertura, como el original.</summary>
    public CoverConfig? Cover { get; set; }
    /// <summary>
    /// Genética diploide: dos alelos por gen, se expresa el más dominante. Reemplaza a <see cref="Inheritance"/>.
    /// En plantas además las vuelve sexuales (polen de una vecina). Null = un solo valor por gen, como el original.
    /// </summary>
    public DiploidConfig? Diploid { get; set; }
    /// <summary>
    /// Animales: epigenética de lo último que comieron. Null = sin efecto, como el original.
    /// </summary>
    public EpigeneticsConfig? Epigenetics { get; set; }
    /// <summary>Territorialidad: cazar con rivales de su especie cerca sale peor. Null = apagada, como el original.</summary>
    public TerritoryConfig? Territory { get; set; }
    public PlantConfig? Plant { get; set; }
}

public sealed class PlantConfig
{
    /// <summary>Altura del terreno (0 = lo más bajo, 1 = lo más alto) donde mejor crece.</summary>
    public double IdealHeight { get; set; } = 0.55;
    /// <summary>
    /// No crece en el agua: una semilla que cae bajo el nivel del agua no prende (muere ahogada) y la población inicial se
    /// reparte solo en tierra. false = como el original (crece en el agua, lento por la altura).
    /// </summary>
    public bool DrownInWater { get; set; }
    public double HeightTolerance { get; set; } = 0.3;
    public double HeightExponent { get; set; } = 1.6;
    public double MinHeightFactor { get; set; } = 0.05;
    public double BaseGrowth { get; set; } = 0.01;
    public double CrowdingFactor { get; set; } = 0.48;
    public double GrowthRate { get; set; } = 3.0;
    public double GrowthNoiseMin { get; set; } = 0.001;
    public double GrowthNoiseMax { get; set; } = 0.002;
    /// <summary>Al llegar a este tamaño suelta una semilla...</summary>
    public double SeedAtSize { get; set; } = 1.0;
    /// <summary>...y pierde esto de tamaño.</summary>
    public double SizeLossOnSeed { get; set; } = 0.5;
    public double SeedBounceChance { get; set; } = 0.5;
    /// <summary>
    /// Alcance de las semillas, en veces el normal: multiplica la velocidad con que sale disparada toda semilla (también la de
    /// viento, la que sale de un estómago o de un abrojo, y cada rebote). 1 = como el original (la mitad cae a menos de
    /// ~2,5 casillas, pero los rebotes llevan algunas a más de 10).
    /// </summary>
    public double SeedRangeFactor { get; set; } = 1;
    /// <summary>Etapa de brote frágil. Null = apagada (como el original: el brote solo muere si cae en una casilla llena).</summary>
    public SeedlingConfig? Seedling { get; set; }
    /// <summary>Vejez: desde cierta edad la planta puede morir. Null = apagada (como el original: no muere de vieja).</summary>
    public PlantOldAgeConfig? OldAge { get; set; }
    /// <summary>
    /// Una semilla que cae en una casilla llena le quita el lugar a un brote. Null = apagado (como el original: la semilla
    /// muere sin espacio).
    /// </summary>
    public ReplaceSproutsConfig? ReplaceSprouts { get; set; }
    /// <summary>Los animales pisan las plantas chicas. Null = apagado (como el original).</summary>
    public TrampleConfig? Trample { get; set; }
    /// <summary>Modos de dispersión de semillas según un gen triangular. Null = apagada (semilla normal, como el original).</summary>
    public DispersalConfig? Dispersal { get; set; }
    /// <summary>
    /// Para el juego: la última etapa de la planta, cosechable. Solo lleva la cuenta de cuándo se puede cosechar (no cambia
    /// la simulación); cosechar, sacar y plantar lo hace el jugador. Null = sin cosecha.
    /// </summary>
    public HarvestConfig? Harvest { get; set; }
}

/// <summary>
/// Dispersión de semillas. Un gen triangular (polygon de 3 lados) reparte la reproducción entre tres modos,
/// uno por esquina: 0 = fruto (endozoocoria), 1 = viento (anemocoria), 2 = abrojo (epizoocoria).
/// Cada vez que la planta se reproduce sortea el modo con los pesos de su gen como probabilidades.
/// La intensidad de cada modo crece con peso^exponent: con exponent > 1 las mezclas rinden poco y conviene especializarse.
/// Un modo sin su bloque (wind, fruit o burr en null) produce una semilla normal.
/// Con specializeAt, en vez de sortear: si el peso de la esquina dominante es menor que specializeAt, la planta suelta
/// semillas básicas (caen cerca de la madre, como sin dispersión); si no, usa siempre el modo de esa esquina, con una
/// intensidad que va de 0 en el borde de esa zona a 1 en la esquina (elevada a exponent). Con 0,5 la zona básica es el
/// triángulo central que une los puntos medios de los lados.
/// </summary>
public sealed class DispersalConfig
{
    public string Gene { get; set; } = "";
    public double Exponent { get; set; } = 2;
    /// <summary>Peso de la esquina dominante desde el que la planta se especializa (entre 1/3 y 1). Null = sortea el modo.</summary>
    public double? SpecializeAt { get; set; }
    /// <summary>
    /// Las plantas especializadas son más difíciles de comer enteras: la ventana de presas de quien se la quiere comer se
    /// multiplica por 1 − specializedDefense × especialización (0 en el centro del gen, 1 en una esquina; ver
    /// Simulation.Specialization). Con 1, una planta en una esquina no se puede comer entera. Los frutos se comen igual.
    /// 0 = apagado.
    /// </summary>
    public double SpecializedDefense { get; set; }
    /// <summary>
    /// La especialización angosta el rango de color con que se la puede comer entera: la distancia de color (matchGene) entre
    /// quien se la come y la planta cuenta 1 + specializedColorNarrowing × especialización veces. Como un herbívoro va a la
    /// comida comestible más cercana, cambia tanto lo que puede comer como lo que elige. 0 = apagado.
    /// </summary>
    public double SpecializedColorNarrowing { get; set; }
    /// <summary>Lo mismo para sus frutos: la distancia de color se compara con fruit.maxColorDistance así agrandada. 0 = apagado.</summary>
    public double SpecializedFruitColorNarrowing { get; set; }
    public WindConfig? Wind { get; set; }
    public FruitConfig? Fruit { get; set; }
    public BurrConfig? Burr { get; set; }
}

/// <summary>Anemocoria: la semilla sale disparada más lejos (velocidad × hasta maxRangeFactor).</summary>
public sealed class WindConfig
{
    /// <summary>Alcance de una planta 100% viento, en veces el alcance normal (0,5 a 3 casillas).</summary>
    public double MaxRangeFactor { get; set; } = 4;
}

/// <summary>
/// Endozoocoria: la planta adulta cuelga un fruto con varias semillas. Un animal con gen de dieta (dietGene)
/// puede comerse el fruto sin matar a la planta; cada semilla sobrevive a su estómago con probabilidad = su dieta
/// (0 folívoro, 1 frugívoro) y sale transitDays después donde esté el animal. Un fruto que nadie come termina
/// cayendo bajo la madre como una semilla normal.
/// </summary>
public sealed class FruitConfig
{
    /// <summary>Semillas en el fruto de una planta 100% fruto (con menos peso, menos semillas; mínimo 1).</summary>
    public int MaxSeeds { get; set; } = 6;
    /// <summary>Calorías que da un fruto a un frugívoro puro.</summary>
    public double Calories { get; set; } = 0.5;
    /// <summary>Solo se come el fruto de una planta con color (matchGene) a lo más a esta distancia.</summary>
    public double MaxColorDistance { get; set; } = 0.6;
    /// <summary>Días que tardan las semillas en atravesar el estómago.</summary>
    public double TransitDays { get; set; } = 0.1;
    /// <summary>Frutos que puede colgar a la vez; con uno más, el más viejo cae.</summary>
    public int MaxOnPlant { get; set; } = 3;
    /// <summary>
    /// Supervivencia base de una semilla en un estómago, la misma para todas las plantas. Ver <see cref="SeedToughness"/>.
    /// </summary>
    public double MinSeedSurvival { get; set; }
    /// <summary>
    /// Dureza de la semilla según cuánto se especializó la planta en fruto: la supervivencia base suma
    /// seedToughness × intensidad del fruto (0 sin peso en la esquina del fruto, 1 en la esquina). Una semilla sobrevive
    /// con base + (1 − base) × dieta del animal, con base = minSeedSurvival + seedToughness × intensidad (hasta 1).
    /// Con las dos en 0, como siempre: sobrevive con probabilidad igual a la dieta (un folívoro puro las destruye todas).
    /// </summary>
    public double SeedToughness { get; set; }
    /// <summary>Qué pasa con los frutos que colgaban si un animal se come la planta entera.</summary>
    public FruitsOnEatenPlant OnPlantEaten { get; set; } = FruitsOnEatenPlant.Lost;
}

/// <summary>
/// Frutos de una planta que un animal se come entera:
/// Lost = se pierden (como siempre); Fall = caen ahí y cada uno queda como una semilla normal (la planta murió y dejó lugar);
/// Swallowed = el animal se los traga con la planta y sus semillas pasan por su estómago como si hubiera comido los frutos.
/// </summary>
public enum FruitsOnEatenPlant { Lost, Fall, Swallowed }

/// <summary>
/// Cómo elige un animal qué comer (species.foodChoice). Nearest: lo más cercano que le dé algo, como el original. BestValue:
/// lo que más calorías le da por cada px de camino (a lo menos collisionDistancePx, lo que alcanza a comer sin moverse),
/// sin contar lo que le da menos de lo que gasta en llegar: la comida que pierde caminando hasta ahí (needRates de comida ×
/// needs.rateScale por tick, a la velocidad a la que llega con el hambre que tiene: accel × speed × (1 −
/// hungerSpeedPenalty × comida) × friction / (1 − friction) px por tick).
/// </summary>
public enum FoodChoice { Nearest, BestValue }

/// <summary>
/// Epizoocoria: la planta adulta tiene un abrojo con varias semillas que se pega al primer animal que la toca
/// (de cualquier especie); el animal va soltando una semilla cada dropEveryDays. Un abrojo que nadie se lleva
/// termina cayendo bajo la madre como una semilla normal.
/// </summary>
public sealed class BurrConfig
{
    /// <summary>Semillas en el abrojo de una planta 100% abrojo (con menos peso, menos semillas; mínimo 1).</summary>
    public int MaxSeeds { get; set; } = 4;
    public double DropEveryDays { get; set; } = 0.05;
    /// <summary>Abrojos que puede tener a la vez; con uno más, el más viejo cae.</summary>
    public int MaxOnPlant { get; set; } = 2;
}

/// <summary>
/// Refugio de una presa: mientras esté donde el suelo tiene una altura entre minHeight y maxHeight, nadie se la puede comer.
/// Alturas de 0 (lo más bajo del mapa) a 1 (lo más alto). El agua cubre hasta world.waterLevelTiles / world.elevationFactor
/// (≈ 0,3 con la configuración original): { "maxHeight": 0.3 } = el agua; { "minHeight": 0.7 } = los cerros.
/// </summary>
public sealed class RefugeConfig
{
    public double MinHeight { get; set; }
    public double MaxHeight { get; set; } = 1;
    /// <summary>Al huir, corre hacia el punto de refugio más cercano (si no, se aleja del depredador como el original).</summary>
    public bool FleeToRefuge { get; set; } = true;
}

/// <summary>
/// Madrigueras: sitios fijos en tierra seca, repartidos al azar con la semilla de la corrida, donde caben hasta
/// <see cref="Capacity"/> individuos de esta especie. Dentro (a menos de enterTiles del centro) nadie se los puede comer.
/// Al sentirse amenazado corre a la madriguera más cercana con cupo a menos de searchTiles; si no hay, huye como siempre.
/// Sale cuando otra necesidad (hambre, sed...) pesa más que el miedo. El cupo cuenta también a los que van en camino.
/// A diferencia de una zona de refugio, protege a un número fijo de individuos: con muchos, casi todos quedan afuera;
/// con pocos, caben todos.
/// </summary>
/// <summary>
/// Hibernación (requiere estaciones): al empezar la estación <see cref="Season"/>, cada uno reclama la cueva más cercana que
/// tenga cupo y va hacia ella (antes que cualquier necesidad); al llegar duerme adentro, fuera del mundo: nadie lo ve, no
/// se mueve ni gasta sus necesidades, pero sigue contando en la población. Si no queda cupo en ninguna, sigue como siempre
/// (y vuelve a probar en su turno de re-buscar). Todos salen el día <see cref="WakeDay"/> de la estación
/// <see cref="WakeSeason"/>, junto a su cueva; los que iban en camino siguen como siempre. Hay <see cref="Caves"/> cuevas
/// en el mapa, en cerros (seasons.hillMinHeight) si hay, repartidas lejos unas de otras; no cambian el resto del mapa.
/// </summary>
public sealed class HibernationConfig
{
    /// <summary>Estación (por nombre) en que van a hibernar.</summary>
    public string Season { get; set; } = "invierno";
    /// <summary>Día de <see cref="Season"/> (1 = el primero) en que empiezan a hibernar.</summary>
    public int StartDay { get; set; } = 1;
    /// <summary>
    /// Estación (por nombre) en que salen, el día <see cref="WakeDay"/> (1 = el primero). Puede ser la misma
    /// <see cref="Season"/>, con <see cref="WakeDay"/> después de <see cref="StartDay"/>.
    /// </summary>
    public string WakeSeason { get; set; } = "primavera";
    public int WakeDay { get; set; } = 4;
    /// <summary>
    /// Dónde hibernan: en las cuevas del mapa (cave: <see cref="Caves"/> cuevas), en las madrigueras de su especie (burrow) o
    /// en los arbustos (bush, world.forest), <see cref="DenCapacity"/> en cada madriguera o arbusto: los que hay al empezar
    /// <see cref="Season"/>. Va al lugar con cupo más cercano. Null = solo cuevas.
    /// </summary>
    public List<SleepPlace>? Places { get; set; }
    /// <summary>Cuántos hibernan en cada madriguera o arbusto (con burrow o bush en <see cref="Places"/>).</summary>
    public int DenCapacity { get; set; } = 1;
    /// <summary>
    /// Cuántos de la especie pueden hibernar a la vez en todo el mapa (cuentan los que van en camino): llegado el tope, los
    /// demás siguen como siempre aunque quede lugar. Null = sin tope (solo los cupos de cada lugar).
    /// </summary>
    public int? MaxHibernating { get; set; }
    /// <summary>¿Hiberna en <paramref name="place"/> (cave, burrow o bush)?</summary>
    public bool HibernatesIn(SleepPlace place) => Places?.Contains(place) ?? place == SleepPlace.Cave;
    /// <summary>Cuántas cuevas hay en el mapa.</summary>
    public int Caves { get; set; } = 4;
    /// <summary>Cuántos caben en cada cueva.</summary>
    public int Capacity { get; set; } = 20;
    /// <summary>
    /// Cuántos pueden hibernar en cada cueva, si son menos que <see cref="Capacity"/> (el resto del cupo queda para dormir
    /// con species.sleep). Null = <see cref="Capacity"/>.
    /// </summary>
    public int? HibernateCapacity { get; set; }
    /// <summary>A qué distancia de la cueva (casillas) se entra.</summary>
    public double EnterTiles { get; set; } = 0.5;
    /// <summary>
    /// Solo va a hibernar (reclama la cueva, va hacia ella y entra) con la comida en esto o más (la necesidad va de 1,
    /// saciado, a 0): con más hambre, suelta la cueva si la tenía y sigue como siempre hasta comer. Null = con cualquier hambre.
    /// </summary>
    public double? MinFood { get; set; }
    /// <summary>
    /// Frío: durante <see cref="Season"/>, a los que no están en una cueva (hibernando, o durmiendo en una con species.sleep)
    /// la comida les baja más rápido: lo normal por un factor que parte en 1 al empezar la estación y sube parejo hasta
    /// <see cref="ColdConfig.Factor"/> a los <see cref="ColdConfig.RampDays"/> días, y ahí se queda hasta que termina.
    /// Durmiendo, por el mismo factor lo que diga sleep (con drainFactor 0, nada). Null = sin frío.
    /// </summary>
    public ColdConfig? Cold { get; set; }
}

/// <summary>El frío de la estación de hibernación, para los que no están en una cueva (hibernation.cold).</summary>
public sealed class ColdConfig
{
    /// <summary>Por cuánto se multiplica lo que les baja la comida cuando el frío ya subió del todo (1 = nada).</summary>
    public double Factor { get; set; } = 2;
    /// <summary>En cuántos días, desde que empieza la estación, sube parejo de 1 a <see cref="Factor"/> (0 = de inmediato).</summary>
    public double RampDays { get; set; } = 6;
}

/// <summary>
/// Dónde duerme un animal (species.sleep). Bush = un arbusto (world.forest); Burrow = una madriguera suya (burrows);
/// Forest = el bosque (world.forest); Cave = una cueva suya (hibernation). En el estado de un animal, None = no duerme y
/// Open = se durmió donde estaba.
/// </summary>
public enum SleepPlace { None, Bush, Burrow, Forest, Cave, Open }

/// <summary>
/// Dormir en un lugar. Cuando el sueño pasa a ser su necesidad más urgente, va a dormir al arbusto, madriguera o cueva con
/// cupo más cercano de los de places, a menos de searchTiles (reclamarlo ocupa su cupo); si no hay, al bosque más cercano a
/// esa distancia, si el bosque está en places. Al llegar se duerme y no se mueve hasta que otra necesidad pese más. Si no
/// hay ningún lugar a su alcance, o si el sueño llega a forceAt o menos antes de llegar, duerme donde está.
/// Mientras duerme en un lugar de noDrainIn, la comida y la sed le bajan a drainFactor de lo normal (0 = no le bajan), y en
/// otra parte, a otherDrainFactor.
/// Dormir en una madriguera protege como siempre; en un arbusto o en el bosque, no (en el bosque solo se lo ve de cerca).
/// En el corral duerme donde está.
/// Con hours, el sueño no sigue la luz del día sino su horario: descansa en sus tramos del día (por ejemplo, conejos de 10 a
/// 16 y zorros de 8 a 17), y le da sueño un poco antes, para que vaya a su lugar.
/// </summary>
public sealed class SleepConfig
{
    /// <summary>Dónde puede dormir: bush, burrow, forest, cave.</summary>
    public List<SleepPlace> Places { get; set; } = [SleepPlace.Bush, SleepPlace.Burrow, SleepPlace.Forest];
    /// <summary>Hasta qué distancia (casillas) busca dónde dormir.</summary>
    public double SearchTiles { get; set; } = 8;
    /// <summary>
    /// Con el sueño en esto o menos (la necesidad va de 1, descansado, a needs.caps de sueño a medianoche), duerme donde
    /// esté aunque no haya llegado. Con caps 0,6, 0,65 es hacia las 21:20. Con hours, el sueño llega a depth al empezar el
    /// tramo: con forceAt menor que depth, nunca se duerme en el camino.
    /// </summary>
    public double ForceAt { get; set; } = 0.65;
    /// <summary>Dónde no le bajan (o le bajan menos, con drainFactor) la comida y la sed mientras duerme: bush, burrow, forest, cave.</summary>
    public List<SleepPlace> NoDrainIn { get; set; } = [SleepPlace.Bush, SleepPlace.Burrow];
    /// <summary>
    /// Durmiendo en un lugar de noDrainIn, la comida y la sed le bajan a esta fracción de lo normal (0 = no le bajan; 0,5 =
    /// a la mitad).
    /// </summary>
    public double DrainFactor { get; set; }
    /// <summary>
    /// Durmiendo en cualquier otra parte (al aire libre, o en un lugar que no está en noDrainIn), la comida y la sed le bajan
    /// a esta fracción de lo normal (la comida, además, como a cualquiera que no se mueve: needs.idleHungerFactor). 1 = como
    /// siempre.
    /// </summary>
    public double OtherDrainFactor { get; set; } = 1;
    /// <summary>
    /// Horario: los tramos del día en que descansa, como pares desde, hasta en horas (0 = medianoche, 12 = mediodía; un
    /// tramo puede cruzar la medianoche): [10, 16] es de 10 a 16, y [10, 16, 23, 3], además de 23 a 3. Null = como siempre: el
    /// sueño sigue la luz del día (needs.caps de sueño a medianoche, 1 a mediodía). Con horario, el sueño vale depth dentro de
    /// un tramo, baja parejo de 1 a depth en las windDownHours anteriores (le da sueño y va a su lugar) y vale 1 el resto del
    /// día: al terminar el tramo despierta, salvo que otra necesidad lo retenga. Lo que pide "de día" (explore e idleWander,
    /// con minRest) pasa a ser "en sus horas despierto".
    /// </summary>
    public double[]? Hours { get; set; }
    /// <summary>Con hours: cuántas horas antes de cada tramo le empieza a dar sueño.</summary>
    public double WindDownHours { get; set; } = 1.5;
    /// <summary>
    /// Con hours: cuánto vale el sueño dentro de un tramo, de 0 a 1 (menos es más sueño: duerme salvo que otra necesidad esté
    /// más baja). Null = needs.caps de sueño (0,6 empata con las ganas de pareja en su tope, y en el empate gana la pareja).
    /// </summary>
    public double? Depth { get; set; }

    /// <summary>
    /// Con hours: el sueño a la hora <paramref name="hour"/> (de 0 a 24): depth dentro de un tramo, de 1 a depth en las
    /// windDownHours anteriores, 1 el resto. <paramref name="defaultDepth"/> es el que vale si depth es null.
    /// </summary>
    public double RestAt(double hour, double defaultDepth)
    {
        double depth = Depth ?? defaultDepth, rest = 1;
        if (WindowAt(hour) != null) return depth;
        for (int i = 0; i + 1 < Hours!.Length; i += 2)
        {
            double until = (Hours[i] - hour + 24) % 24; // horas hasta que empieza el tramo
            if (until < WindDownHours) rest = Math.Min(rest, depth + (1 - depth) * until / WindDownHours);
        }
        return rest;
    }

    /// <summary>Con hours: el tramo de descanso en que cae la hora <paramref name="hour"/> (de 0 a 24), o null si cae fuera.</summary>
    public (double From, double To)? WindowAt(double hour)
    {
        for (int i = 0; i + 1 < Hours!.Length; i += 2)
        {
            double from = Hours[i], to = Hours[i + 1];
            if (from < to ? hour >= from && hour < to : hour >= from || hour < to) return (from, to);
        }
        return null;
    }

    /// <summary>Con hours: el próximo tramo que empieza en menos de windDownHours (le está dando sueño), o null.</summary>
    public (double From, double To)? WindingDownTo(double hour)
    {
        for (int i = 0; i + 1 < Hours!.Length; i += 2)
            if ((Hours[i] - hour + 24) % 24 < WindDownHours && WindowAt(hour) == null) return (Hours[i], Hours[i + 1]);
        return null;
    }
}

/// <summary>
/// Memoria de comida: cada vez que ve comida (al buscarla con hambre), recuerda dónde estaba. Si después tiene hambre y no
/// ve comida, en cada turno de deambular (cada movement.tickBucketCount ticks) va hacia ese lugar con probabilidad bias, y
/// si no, deambula al azar como siempre. Lo olvida a los days días, o al llegar a forgetTiles del lugar sin ver nada.
/// </summary>
/// <summary>
/// Deambular sin nada que hacer: de día (el sueño en minRest o más), si lo más urgente es descansar, deambula en vez de
/// quedarse quieto o ir a dormir, solo en las estaciones de seasons (vacío = todo el año). Con foodMemory, en su turno de
/// re-buscar se fija si ve comida y la recuerda.
/// </summary>
/// <summary>
/// Excursiones: de día (el sueño en minRest o más), en las estaciones de seasons (vacío = todo el año) y con la comida y el
/// agua en minFood o más, en cada turno de re-buscar empieza una excursión con probabilidad perDay excursiones por día:
/// elige un punto en tierra a distanceTiles en una dirección al azar y camina hacia allá, antes que la comida, la pareja
/// o el descanso. La deja al llegar (a 1 casilla), al aparecer un peligro, si le da hambre o sed (menos de minFood), al
/// atardecer (sueño bajo minRest) o al terminar la estación. Sirve para que recorran el mapa y pasen por zonas sin comida.
/// </summary>
public sealed class ExploreConfig
{
    /// <summary>Estaciones (por nombre) en que van de excursión; vacío = todo el año.</summary>
    public List<string> Seasons { get; set; } = [];
    /// <summary>Cuántas excursiones empieza en promedio por día (si se dan las condiciones todo el día).</summary>
    public double PerDay { get; set; } = 1;
    /// <summary>A qué distancia (casillas) queda el punto al que va.</summary>
    public double DistanceTiles { get; set; } = 10;
    /// <summary>Solo con la comida y el agua en esto o más (0-1); si bajan de esto, deja la excursión.</summary>
    public double MinFood { get; set; } = 0.5;
    /// <summary>
    /// Solo de día: con el sueño en esto o más (con needs.caps 0,6, 0,9 es con luz 0,75 o más; con sleep.hours, en sus horas
    /// despierto).
    /// </summary>
    public double MinRest { get; set; } = 0.9;
    /// <summary>
    /// Dispersión por densidad: solo empieza una excursión si tiene más de esto de su especie a crowdRadiusTiles. Null = no
    /// importa cuántos tenga cerca.
    /// </summary>
    public int? CrowdMin { get; set; }
    /// <summary>Radio (casillas) en que cuenta a los de su especie, para crowdMin y towardEmpty.</summary>
    public double CrowdRadiusTiles { get; set; } = 3;
    /// <summary>
    /// Hacia dónde: de 8 direcciones (en tierra), la que tiene menos de su especie a crowdRadiusTiles del punto de llegada.
    /// False = una dirección al azar.
    /// </summary>
    public bool TowardEmpty { get; set; }
}

/// <summary>
/// Esconderse en arbustos (world.forest), solo con el día dilatado (Simulation.TimeDilation mayor que 1). Tiene tiempo libre
/// cuando lo más urgente es la comida o el agua (no la pareja, el peligro, sus crías ni el sueño), las dos están en minFood y
/// minWater o más, y no está en un corral: entonces, en su turno de re-buscar, reclama el arbusto con cupo más cercano a menos
/// de searchTiles (el cupo es el de dormir, world.forest.bushCapacity), va hacia él y al llegar (a bushEnterTiles) se queda
/// quieto. Desde que llega corren dos relojes, en pasos (Simulation.Steps: tiempo de los animales, no del reloj del día): la
/// distancia desde la que lo ven baja de la normal a 0 en invisibleSteps pasos, y la distancia a la que él ve a sus
/// depredadores y al jugador baja de su visión normal a 0 en calmSteps pasos (ya no los ve ni les teme). Si ve a uno lo
/// bastante cerca para huir, huye. Si un cazador revisa su arbusto (dilatedPatrol), los dos relojes vuelven a empezar. Sale
/// del arbusto al dejar de tener tiempo libre o al terminar el día dilatado; si le toca dormir y duerme en arbustos, se
/// duerme ahí mismo, con sus relojes.
/// </summary>
public sealed class DilatedHideConfig
{
    /// <summary>Tiempo libre solo con la comida en esto o más (0-1).</summary>
    public double MinFood { get; set; } = 0.7;
    /// <summary>Tiempo libre solo con el agua en esto o más (0-1).</summary>
    public double MinWater { get; set; } = 0.7;
    /// <summary>Hasta qué distancia (casillas) busca un arbusto con cupo. Si no hay, sigue como siempre.</summary>
    public double SearchTiles { get; set; } = 8;
    /// <summary>
    /// Pasos en el arbusto hasta que nadie lo ve (a 30 pasos por segundo, 300 son 10 s). 0 = apenas llega; null = nunca (se
    /// lo ve como siempre).
    /// </summary>
    public int? InvisibleSteps { get; set; } = 300;
    /// <summary>Pasos en el arbusto hasta que deja de ver a sus depredadores y al jugador. 0 = apenas llega; null = nunca.</summary>
    public int? CalmSteps { get; set; } = 600;
    /// <summary>
    /// Cómo bajan las dos distancias: 0 = parejas en el tiempo (lineal); k = a saltos, en k periodos iguales (con 1, de golpe
    /// al final del plazo).
    /// </summary>
    public int Stages { get; set; }
    /// <summary>
    /// Los que duermen en un arbusto (species.sleep) también, con sus relojes desde que se durmieron ahí (o desde que llegaron
    /// a esconderse, si se durmieron escondidos).
    /// </summary>
    public bool Asleep { get; set; } = true;
}

/// <summary>
/// Cazadores, solo con el día dilatado (Simulation.TimeDilation mayor que 1). Con wander, satisfechos (digiriendo, o
/// esperando tras una caza fallida) y con el agua en minWater o más, pasean (deambulan) en vez de ir a tomar agua. Con
/// checkBushes, si lo más urgente es la comida y no ven presa, en su turno de re-buscar eligen el arbusto más cercano a
/// menos de searchTiles que ningún cazador haya revisado en los últimos recheckSteps pasos, y van hacia él; al llegar a
/// inspectTiles lo revisan: a los que se escondían ahí (dilatedHide) se les reinician los relojes (se los ve y ven como
/// siempre), y el cazador vuelve a buscar presa en el acto.
/// </summary>
public sealed class DilatedPatrolConfig
{
    /// <summary>Satisfecho, pasea en vez de ir a tomar agua.</summary>
    public bool Wander { get; set; } = true;
    /// <summary>Pasea solo con el agua en esto o más (0-1); con menos, va a tomar agua.</summary>
    public double MinWater { get; set; } = 0.7;
    /// <summary>Con hambre y sin presa a la vista, revisa arbustos.</summary>
    public bool CheckBushes { get; set; } = true;
    /// <summary>Hasta qué distancia (casillas) elige el arbusto que va a revisar.</summary>
    public double SearchTiles { get; set; } = 8;
    /// <summary>Un arbusto revisado no se vuelve a elegir por estos pasos (900 son 30 s a 30 pasos por segundo).</summary>
    public int RecheckSteps { get; set; } = 900;
    /// <summary>A qué distancia (casillas) del arbusto lo revisa.</summary>
    public double InspectTiles { get; set; } = 0.5;
}

public sealed class IdleWanderConfig
{
    /// <summary>Estaciones (por nombre) en que deambula; vacío = todo el año.</summary>
    public List<string> Seasons { get; set; } = [];
    /// <summary>
    /// Solo con el sueño en esto o más (la necesidad va de needs.caps de sueño a medianoche a 1 a mediodía): con caps 0,6,
    /// 0,9 es con luz 0,75 o más. Con sleep.hours, el sueño sigue su horario: fuera de sus tramos (y del rato antes) vale 1.
    /// </summary>
    public double MinRest { get; set; } = 0.9;
}

public sealed class FoodMemoryConfig
{
    /// <summary>Cuánto dura el recuerdo (días).</summary>
    public double Days { get; set; } = 1;
    /// <summary>En cada turno de deambular con hambre, probabilidad de ir hacia lo recordado (0-1).</summary>
    public double Bias { get; set; } = 0.75;
    /// <summary>A qué distancia del lugar recordado (casillas) lo olvida si no ve comida.</summary>
    public double ForgetTiles { get; set; } = 1;
}

public sealed class BurrowConfig
{
    public int Count { get; set; } = 30;
    public int Capacity { get; set; } = 2;
    public double SearchTiles { get; set; } = 8;
    /// <summary>Distancia mínima entre dos madrigueras, para repartirlas por el mapa.</summary>
    public double MinSpacingTiles { get; set; } = 3;
    /// <summary>Distancia mínima en el bosque (world.forest): para una madriguera nueva en el bosque. Null = minSpacingTiles.</summary>
    public double? ForestSpacingTiles { get; set; }
    public double EnterTiles { get; set; } = 0.3;
    /// <summary>Alturas del suelo (0-1, como en refuge) donde se puede cavar; siempre fuera del agua.</summary>
    public double MinHeight { get; set; }
    public double MaxHeight { get; set; } = 1;
    /// <summary>La especie cava sus propias madrigueras. Null = solo las <see cref="Count"/> iniciales, fijas.</summary>
    public DigConfig? Dig { get; set; }
    /// <summary>
    /// Cuántas plantas menos caben en la casilla de una madriguera (el tope es world.maxPlantsPerTile).
    /// Las plantas que ya están no mueren: solo baja el cupo para las semillas que caen ahí. 0 = no ocupa lugar.
    /// </summary>
    public int PlantSlots { get; set; }
    /// <summary>
    /// Madriguera de un solo color: el primero que la reclama le fija su color (gen colorGene) y solo entran los que estén
    /// a esta distancia de color o menos; cuando queda vacía, pierde el color. Null = entra cualquiera.
    /// </summary>
    public double? MaxColorDistance { get; set; }
    public string ColorGene { get; set; } = "color";
    /// <summary>
    /// Con maxColorDistance: cuántos días dura el color que fija el primero (su posesión), aunque la madriguera quede vacía
    /// entretanto. Al cumplirse, queda abierta aunque haya alguien dentro (nadie sale), y el próximo que la reclama le fija
    /// su color por otro tanto. Null = dura hasta que queda vacía.
    /// </summary>
    public double? ColorLockDays { get; set; }
    /// <summary>Derrumbes por el tiempo, ruinas y tierra revuelta. Null = solo se derrumban por abandono (dig.abandonDays).</summary>
    public CollapseConfig? Collapse { get; set; }
}

/// <summary>
/// Derrumbe de madrigueras. Con halfLifeDays, cada madriguera (también las iniciales) dura un tiempo al azar con esa vida
/// media: la mitad se cae antes de halfLifeDays, la mitad de las que quedan antes del doble, etc. Al caerse, los que estaban
/// dentro o iban hacia ella salen. Cualquier derrumbe (por tiempo o por abandono) deja:
///   - una ruina que impide cavar otra a menos de minSpacingTiles durante ruinDays, como si siguiera ahí;
///   - tierra revuelta: en su casilla caben tilledSlots plantas más, acumulable hasta maxTilledSlots (para siempre).
/// Cada parte está apagada con su valor por defecto.
/// </summary>
public sealed class CollapseConfig
{
    /// <summary>Vida media de una madriguera, en días. Null = no se caen por el tiempo.</summary>
    public double? HalfLifeDays { get; set; }
    public double RuinDays { get; set; }
    public int TilledSlots { get; set; }
    public int MaxTilledSlots { get; set; } = 3;
}

/// <summary>
/// Cavar madrigueras. Un animal que duerme en tierra seca, sin otra madriguera de su especie a menos de minSpacingTiles,
/// cava una donde está: la termina tras digDays durmiendo ahí (si se mueve más de media casilla, empieza de nuevo).
/// Con fleeDigDays, también cava al huir: si está amenazado, no consiguió madriguera con cupo y el depredador está a más
/// de fleeSafeTiles, se detiene a cavar ahí mismo; al terminar (fleeDigDays después) se mete en ella. Si el depredador se
/// acerca a fleeSafeTiles o menos, deja de cavar y arranca (pierde lo avanzado).
/// La especie no puede tener más de maxCount en el mapa (contando las iniciales). Una madriguera que nadie reclama durante
/// abandonDays se derrumba (también las iniciales). Así el número de refugios sigue a dónde viven los animales,
/// pero con tope.
/// </summary>
public sealed class DigConfig
{
    public int MaxCount { get; set; } = 30;
    public double DigDays { get; set; } = 0.1;
    /// <summary>Null = nunca se derrumban.</summary>
    public double? AbandonDays { get; set; } = 3;
    /// <summary>Días que tarda en cavar una madriguera de emergencia al huir. Null = no cava al huir.</summary>
    public double? FleeDigDays { get; set; }
    /// <summary>Solo cava al huir mientras el depredador esté a más de esto (casillas).</summary>
    public double FleeSafeTiles { get; set; } = 2;
}

/// <summary>
/// Cobertura: las plantas grandes (tamaño ≥ minPlantSize) esconden a esta especie, hasta <see cref="Capacity"/> por planta.
/// Al sentirse amenazado, si no consiguió madriguera y el depredador está a más de visibleTiles, corre a la planta grande con
/// cupo más cercana a menos de searchTiles. Si el depredador ya está a visibleTiles o menos, esconderse no sirve: sale arrancando.
/// (Sin esta regla, en las pruebas el 60-75% de los herbívoros cazados estaba quieto en una planta con el carnívoro al lado.)
/// Escondido (a menos de enterTiles de la planta), se queda quieto y un cazador solo lo ve a visibleTiles o menos
/// (sin cobertura lo ve a movement.visionTiles). No es invulnerable: si el cazador llega cerca, lo caza igual.
/// Si se comen la planta, queda al descubierto. Sale cuando otra necesidad pesa más que el miedo.
/// </summary>
public sealed class CoverConfig
{
    public double MinPlantSize { get; set; } = 0.75;
    public int Capacity { get; set; } = 1;
    public double SearchTiles { get; set; } = 1.5;
    public double EnterTiles { get; set; } = 0.2;
    public double VisibleTiles { get; set; } = 2;
}

/// <summary>
/// Genética diploide (mendeliana). Cada gen tiene dos alelos, uno de cada padre, y cada alelo tiene una dominancia de 0 a 1
/// que también se hereda. Se expresa el alelo más dominante (con la misma dominancia, el punto medio); el otro queda oculto:
/// no lo ve la selección, así que puede derivar lejos y reaparecer cuando se cruzan dos portadores.
/// Al nacer, cada padre pasa uno de sus dos alelos al azar; el valor muta como siempre (mutation) y la dominancia cambia
/// hasta ± dominanceStep. En la población inicial las dominancias son al azar.
/// Plantas: el padre es la planta de su especie más cercana a la madre (a menos de pollenTiles y de tamaño ≥ minDonorSize),
/// elegida al formarse cada semilla. Sin vecina, se autopoliniza (selfing) o, con selfing = false, la semilla no se forma.
/// </summary>
public sealed class OldPreyConfig
{
    /// <summary>Ancho de la ventana de presas para las viejas (en vez de predationHalfWidth o predation.halfWidth).</summary>
    public double HalfWidth { get; set; } = 0.3;
    /// <summary>Edad (días desde que nació) desde la que una presa cuenta como vieja.</summary>
    public double MinAgeDays { get; set; } = 1;
}

public sealed class EpigeneticsConfig
{
    /// <summary>Gen que se corre; lo último que comió se mide en ese mismo gen (normalmente el color).</summary>
    public string Gene { get; set; } = "color";
    /// <summary>
    /// Fracción (0-1) del camino que se corre la cría, al nacer y después de la mutación, hacia el valor del gen en lo
    /// último que comió su madre; si hereda de los dos padres (blend o diploide), hacia el promedio de lo que comieron.
    /// </summary>
    public double Strength { get; set; } = 0.1;
    /// <summary>
    /// false (por defecto): el corrimiento dura una generación: la cría lo muestra, pero a sus propias crías les pasa el
    /// gen sin correr. true: sin genética diploide el corrimiento se hereda y se acumula generación tras generación (una
    /// fuerza que siempre empuja hacia el color de la comida: con strength 0,05 deja la variación de color en ~0,15).
    /// Con diploide nunca se hereda (se corre lo que se expresa, no los alelos).
    /// </summary>
    public bool Heritable { get; set; }
}

/// <summary>
/// La cosecha (plant.harvest, para el juego). Una planta es adulta desde que suelta su primera semilla; <see cref="AfterAdultDays"/>
/// después pasa a ser cosechable y su cosecha madura en <see cref="RipenDays"/>. Qué da depende de su especialización en
/// dispersión (<see cref="HarvestKind"/>): las de fruto dan frutillas (vuelven a madurar después de cosecharlas), las de
/// abrojo trigo y las sin especializar hortalizas (cosecharlas se lleva la planta); las de viento no se cosechan.
/// Se puede cosechar antes de que madure del todo, desde <see cref="MinRipeness"/>; lo que vale y las semillas que da los
/// decide el juego (con <see cref="EarlySeedChance"/> y <see cref="ExtraSeedChance"/>).
/// </summary>
public sealed class HarvestConfig
{
    /// <summary>Días como adulta (desde su primera semilla) hasta que es cosechable.</summary>
    public double AfterAdultDays { get; set; } = 1;
    /// <summary>Días que tarda en madurar cada cosecha.</summary>
    public double RipenDays { get; set; } = 2;
    /// <summary>Desde qué madurez (0-1) se puede cosechar: antes no hay nada que cosechar.</summary>
    public double MinRipeness { get; set; } = 0.2;
    /// <summary>Juego: probabilidad de que una cosecha que no maduró del todo dé una semilla.</summary>
    public double EarlySeedChance { get; set; } = 0.1;
    /// <summary>Juego: madura del todo, da una semilla segura, y con esta probabilidad una segunda.</summary>
    public double ExtraSeedChance { get; set; } = 0.2;
}

/// <summary>
/// Qué da una planta al cosecharla (<see cref="HarvestConfig"/>): None (las de viento, o sin plant.harvest), Strawberries (las
/// de fruto: frutillas, y la planta sigue), Wheat (las de abrojo: trigo) o Vegetable (las sin especializar, o sin
/// plant.dispersal: una hortaliza); trigo y hortaliza se llevan la planta.
/// </summary>
public enum HarvestKind { None, Strawberries, Wheat, Vegetable }

public sealed class DiploidConfig
{
    public double DominanceStep { get; set; } = 0.05;
    /// <summary>
    /// Cómo se expresan los dos alelos: dominance (dominancia completa, por defecto: el más dominante, y el otro queda
    /// oculto), incomplete (dominancia incompleta: el promedio) o codominance (los dos: el más dominante de fondo y el otro
    /// como manchas; para comer y ser comido cuenta el fondo).
    /// </summary>
    public Expression Expression { get; set; } = Expression.Dominance;
    /// <summary>
    /// Opcional: un gen que decide el modo de cada individuo, en vez de <see cref="Expression"/>: la esquina que más pesa
    /// en lo que expresa (<see cref="Allele.Mode"/>). Con 2 esquinas (shape polygon, sides 2, una línea): 1 liso
    /// (completa), 2 manchado (codominancia); con 3 (sides 3): 1 completa, 2 incompleta, 3 codominancia. Ese gen se
    /// expresa siempre con dominancia completa, y se hereda y muta como los demás.
    /// </summary>
    public string? ExpressionGene { get; set; }
    /// <summary>
    /// Genes (por nombre) que se expresan siempre con dominancia incompleta (el promedio de los dos alelos), sea cual sea
    /// el modo del individuo: para rasgos cuantitativos como la dieta. Con dominancia completa, la mitad de los alelos
    /// quedan ocultos a la selección y esos rasgos evolucionan más lento (experimentos/diploide_juego.json). Vacío = todos
    /// siguen el modo.
    /// </summary>
    public List<string> IncompleteGenes { get; set; } = [];
    /// <summary>
    /// Población inicial, solo en estos genes (por nombre): el segundo alelo varía así alrededor de initialGenes (en vez
    /// de initialJitter) y su dominancia se sortea entre 0 e <see cref="InitialHiddenDominance"/>. Vacío = el segundo alelo
    /// es como el primero en todos los genes.
    /// </summary>
    public Dictionary<string, MutationConfig> InitialHidden { get; set; } = [];
    /// <summary>
    /// Dominancia máxima del segundo alelo en los genes de <see cref="InitialHidden"/> (la del primero se sortea entre 0
    /// y 1). Con poco, el segundo casi siempre queda oculto: un recesivo que se ve recién cuando se juntan dos que lo llevan.
    /// </summary>
    public double InitialHiddenDominance { get; set; } = 1;
    /// <summary>
    /// Con codominancia, en los genes de color (disco): qué alelo queda de fondo (lo que se ve y cuenta para comer y ser
    /// comido) y cuál son las manchas. Por defecto (dominant) el más dominante; con whitest, el más cercano al blanco (el
    /// centro de la rueda). Los genes que no son de disco (la dieta, la etapa) siguen la dominancia.
    /// </summary>
    public CodominanceBackground CodominanceBackground { get; set; } = CodominanceBackground.Dominant;
    /// <summary>
    /// Con codominanceBackground whitest: probabilidad de que sea al revés (el más lejano al blanco de fondo), sorteada
    /// para cada individuo y gen al nacer. 0 = nunca.
    /// </summary>
    public double CodominanceSwap { get; set; }
    /// <summary>Solo plantas.</summary>
    public double PollenTiles { get; set; } = 3;
    /// <summary>Solo plantas.</summary>
    public double MinDonorSize { get; set; } = 0.5;
    /// <summary>Solo plantas.</summary>
    public bool Selfing { get; set; } = true;
}

/// <summary>
/// Territorialidad. Rivales = otros de su especie a menos de radiusTiles. Dos efectos, cada uno opcional:
/// - Cría (maxRivalsToBreed): con más rivales que esto cerca, no busca pareja. Con pocos individuos no cambia nada;
///   con muchos juntos dejan de nacer crías. Frena la explosión sin matar de hambre.
/// - Caza (interference): al alcanzar a su presa, la caza resulta con probabilidad 1 / (1 + interference × max(0, rivales − tolerance));
///   si falla, la presa escapa y no vuelve a cazar por failCooldownDays. Ojo: en las pruebas mató de hambre a los carnívoros,
///   porque se juntan donde están las presas.
/// </summary>
public sealed class TerritoryConfig
{
    public double RadiusTiles { get; set; } = 4;
    /// <summary>Null = la cría no depende de los rivales.</summary>
    public int? MaxRivalsToBreed { get; set; }
    /// <summary>0 = cazar no depende de los rivales.</summary>
    public double Interference { get; set; }
    /// <summary>Rivales que no molestan (pareja, crías).</summary>
    public int Tolerance { get; set; }
    public double FailCooldownDays { get; set; } = 0.05;
}

/// <summary>
/// Brote: desde que aterriza hasta llegar a <see cref="UntilSize"/>, la planta puede morir en cualquier tick.
/// El riesgo es una tasa por día: 1 = en promedio muere en un día; 0.1 = el 10% muere por día.
/// Riesgo total = base + sombra × (otras plantas en su casilla) + terreno × (1 − qué tan bien crece a esa altura).
/// Una planta establecida (más grande que UntilSize) ya no muere así: solo muere comida.
/// </summary>
public sealed class SeedlingConfig
{
    public double UntilSize { get; set; } = 0.3;
    public double RiskPerDay { get; set; }
    public double ShadeRiskPerDay { get; set; }
    public double TerrainRiskPerDay { get; set; }
}

/// <summary>
/// Vejez de una planta: desde <see cref="FromDays"/> de edad (desde que nació; las iniciales, desde el comienzo) puede morir
/// en cualquier tick, con <see cref="RiskPerDay"/> por día (0,1 = el 10% de las que pasan esa edad muere cada día: en
/// promedio vive 1 / riskPerDay días más).
/// </summary>
public sealed class PlantOldAgeConfig
{
    public double FromDays { get; set; } = 12;
    public double RiskPerDay { get; set; } = 0.1;
}

/// <summary>
/// Recambio de brotes: una semilla que cae en una casilla llena, en vez de morir, le quita el lugar a un brote de su especie
/// en esa casilla (una planta ya caída más chica que <see cref="UntilSize"/>), que muere desplazado. Solo si con ese lugar le
/// basta. Sin <see cref="StrongerGene"/>, a cualquier brote (el más chico). Con él, solo a uno cuyo gen esté más cerca del
/// centro que el de la semilla, por al menos <see cref="MinAdvantage"/>, y al más cercano al centro: con el color, la
/// semilla de tono más fuerte le gana el lugar al brote más pálido. Con <see cref="Seasons"/>, solo en esas estaciones. La
/// planta del lugar de cruza de un surco no se desplaza.
/// </summary>
public sealed class ReplaceSproutsConfig
{
    public double UntilSize { get; set; } = 0.3;
    public string? StrongerGene { get; set; }
    public double MinAdvantage { get; set; }
    public List<string>? Seasons { get; set; }
}

/// <summary>
/// Pisoteo: un animal que camina (en el suelo, a <see cref="MinSpeedPx"/> px por tick o más) sobre una planta ya caída más
/// chica que <see cref="MaxSize"/> (a menos de <see cref="RadiusPx"/>) la mata con probabilidad
/// <see cref="ChancePerPass"/> por pasada: en cada tick, chancePerPass × velocidad / (2 × radiusPx).
/// </summary>
public sealed class TrampleConfig
{
    public double MaxSize { get; set; } = 0.3;
    public double ChancePerPass { get; set; } = 0.5;
    public double RadiusPx { get; set; } = 12;
    public double MinSpeedPx { get; set; } = 0.5;
}
