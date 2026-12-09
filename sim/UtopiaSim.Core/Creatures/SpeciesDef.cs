namespace UtopiaSim;

/// <summary>Una especie ya resuelta a partir de la configuración (índices en vez de nombres).</summary>
public sealed class SpeciesDef
{
    internal SpeciesDef(int index, SpeciesConfig config, IReadOnlyList<GeneDef> genes)
    {
        Index = index;
        Name = config.Name;
        Config = config;
        IsPlant = config.Kind == SpeciesKind.Plant;
        Plant = config.Plant ?? new PlantConfig();
        var mutation = new MutationConfig?[genes.Count];
        var initial = new Vec2[genes.Count];
        incomplete = new bool[genes.Count];
        foreach (var g in genes)
        {
            if (config.Mutation.TryGetValue(g.Name, out var m)) mutation[g.Index] = m;
            var start = config.InitialGenes.TryGetValue(g.Name, out var value)
                ? new Vec2(value[0], value.Length > 1 ? value[1] : 0)
                : Vec2.Zero;
            initial[g.Index] = g.Space.Project(start);
            if (config.PreferredStageGene == g.Name) StageGeneIndex = g.Index;
            if (config.DietGene == g.Name) DietGeneIndex = g.Index;
            if (config.Diploid?.ExpressionGene == g.Name) ExpressionGeneIndex = g.Index;
            if (config.Diploid?.IncompleteGenes.Contains(g.Name) == true) incomplete[g.Index] = true;
            if (Plant.Dispersal?.Gene == g.Name) DispersalGeneIndex = g.Index;
            if (config.Burrows is { MaxColorDistance: not null } b && b.ColorGene == g.Name) BurrowColorGeneIndex = g.Index;
            if (config.Epigenetics is { } ep && ep.Gene == g.Name) EpigeneticGeneIndex = g.Index;
            if (config.WanderGene == g.Name) WanderGeneIndex = g.Index;
            if (Plant.ReplaceSprouts?.StrongerGene == g.Name) ReplaceSproutsGeneIndex = g.Index;
        }
        Mutation = mutation;
        InitialGenes = initial;
    }

    public int Index { get; }
    public string Name { get; }
    public SpeciesConfig Config { get; }
    public bool IsPlant { get; }
    public PlantConfig Plant { get; }

    /// <summary>Mutación por índice de gen; null = ese gen no muta en esta especie.</summary>
    public IReadOnlyList<MutationConfig?> Mutation { get; }

    public IReadOnlyList<Vec2> InitialGenes { get; }

    /// <summary>Índice del gen de etapa preferida, o -1 si la especie no tiene.</summary>
    public int StageGeneIndex { get; } = -1;

    /// <summary>Índice del gen de dieta (0 folívoro, 1 frugívoro), o -1 si la especie no tiene.</summary>
    public int DietGeneIndex { get; } = -1;

    /// <summary>Con genética diploide: índice del gen que decide cómo se expresan los demás (diploid.expressionGene), o -1.</summary>
    public int ExpressionGeneIndex { get; } = -1;

    readonly bool[] incomplete;

    /// <summary>Con genética diploide: ¿se expresa el gen g siempre como el promedio de sus dos alelos (diploid.incompleteGenes)?</summary>
    public bool IsIncompleteGene(int g) => incomplete[g];

    /// <summary>Solo plantas: índice del gen triangular de dispersión, o -1 si no tiene.</summary>
    public int DispersalGeneIndex { get; } = -1;

    /// <summary>Madrigueras de un solo color: índice del gen que decide quién entra, o -1 si entra cualquiera.</summary>
    public int BurrowColorGeneIndex { get; } = -1;

    /// <summary>Epigenética: índice del gen que se corre hacia lo último que comió la madre, o -1 si no hay.</summary>
    public int EpigeneticGeneIndex { get; } = -1;

    /// <summary>Índice del gen de rumbo al deambular (wanderGene), o -1 si deambula al azar.</summary>
    public int WanderGeneIndex { get; } = -1;

    /// <summary>Solo plantas con plant.replaceSprouts: índice de su strongerGene, o -1 si desplaza a cualquier brote.</summary>
    public int ReplaceSproutsGeneIndex { get; } = -1;
}
