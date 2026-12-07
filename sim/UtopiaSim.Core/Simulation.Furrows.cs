namespace UtopiaSim;

// Surcos: casillas donde caben al menos furrows.minPlants plantas comunes (las que caen solas y las que planta el jugador),
// en todas las estaciones, y además furrows.crossSlots lugares de cruza, que solo ocupa la hija de dos plantas de la misma
// casilla. Sin surcos, la simulación es la misma de siempre.
public sealed partial class Simulation
{
    static readonly FurrowConfig DefaultFurrows = new();

    bool[,]? furrow;              // casillas con surco (null hasta el primero)
    int furrowCount;
    readonly int[,] crossPerTile; // plantas en los lugares de cruza de cada casilla (no cuentan en plantsPerTile)
    readonly Rng crossRng;        // la cruza y las semillas de sus hijas: su propio generador

    FurrowConfig FurrowCfg => Config.World.Furrows ?? DefaultFurrows;

    /// <summary>Casillas con surco.</summary>
    public int FurrowCount => furrowCount;

    /// <summary>¿Tiene surco la casilla (tx, ty)?</summary>
    public bool IsFurrow(int tx, int ty) => furrow != null && furrow[tx, ty];

    /// <summary>Las casillas con surco (para dibujarlas).</summary>
    public IEnumerable<(int X, int Y)> Furrows()
    {
        if (furrow == null) yield break;
        for (int tx = 0; tx < Map.Size; tx++)
            for (int ty = 0; ty < Map.Size; ty++)
                if (furrow[tx, ty]) yield return (tx, ty);
    }

    /// <summary>Lugares de cruza de la casilla (tx, ty): furrows.crossSlots en un surco, 0 en el resto.</summary>
    public int CrossSlots(int tx, int ty) => IsFurrow(tx, ty) ? FurrowCfg.CrossSlots : 0;

    /// <summary>Cuántas plantas hay en los lugares de cruza de la casilla (tx, ty).</summary>
    public int CrossPlantsOnTile(int tx, int ty) => crossPerTile[tx, ty];

    /// <summary>¿Le queda un lugar de cruza libre a la casilla (tx, ty)?</summary>
    public bool CrossSlotFree(int tx, int ty) => crossPerTile[tx, ty] < CrossSlots(tx, ty);

    /// <summary>Por qué no se puede hacer un surco en la casilla (tx, ty), o null si se puede: en tierra, sin construcciones.</summary>
    public string? FurrowProblem(int tx, int ty)
    {
        tx = WrapTile(tx);
        ty = WrapTile(ty);
        if (IsFurrow(tx, ty)) return "Ya hay un surco aquí.";
        if (built != null && built[tx, ty]) return "Ahí hay una construcción.";
        if (UnderWater((tx + 0.5) * Map.TileSize, (ty + 0.5) * Map.TileSize)) return "En el agua no se puede hacer un surco.";
        return null;
    }

    /// <summary>Hace un surco en la casilla (tx, ty): desde ahora caben más plantas ahí. Entre ticks.</summary>
    public void MakeFurrow(int tx, int ty)
    {
        if (FurrowProblem(tx, ty) is { } problem) throw new InvalidOperationException(problem);
        furrow ??= new bool[Map.Size, Map.Size];
        furrow[WrapTile(tx), WrapTile(ty)] = true;
        furrowCount++;
        FarmVersion++;
    }

    /// <summary>Por qué no se puede deshacer el surco de la casilla (tx, ty), o null si se puede: tiene que estar sin plantas.</summary>
    public string? RemoveFurrowProblem(int tx, int ty)
    {
        tx = WrapTile(tx);
        ty = WrapTile(ty);
        if (!IsFurrow(tx, ty)) return "Aquí no hay surco.";
        if (plantsPerTile[tx, ty] + crossPerTile[tx, ty] > 0) return "El surco tiene plantas: primero hay que sacarlas.";
        return null;
    }

    /// <summary>Deshace el surco de la casilla (tx, ty), que tiene que estar sin plantas. Entre ticks.</summary>
    public void RemoveFurrow(int tx, int ty)
    {
        if (RemoveFurrowProblem(tx, ty) is { } problem) throw new InvalidOperationException(problem);
        ClearFurrow(WrapTile(tx), WrapTile(ty));
    }

    void ClearFurrow(int tx, int ty)
    {
        if (!IsFurrow(tx, ty)) return;
        furrow![tx, ty] = false;
        furrowCount--;
        FarmVersion++;
    }

    // ------------------------------------------------------------------ surcos naturales

    static readonly (int Dx, int Dy)[] FurrowSides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>
    /// Al crear el mundo: manchas de surcos naturales (furrows.natural) en tierra fértil. Cada una parte en una casilla
    /// fértil al azar y crece hasta su tamaño (de minTiles a maxTiles, al azar) por casillas fértiles pegadas por los lados;
    /// si no tiene dónde, queda más chica. Las manchas no se tocan entre sí, ni en diagonal. Con su propio generador al azar.
    /// </summary>
    void PlaceNaturalFurrows(NaturalFurrowConfig cfg)
    {
        var random = new Rng(Seed ^ 0x737572636F73UL); // "surcos"
        int n = Map.Size;
        bool FertileLand(int tx, int ty) =>
            soil![tx, ty] == Soil.Fertile && !UnderWater((tx + 0.5) * Map.TileSize, (ty + 0.5) * Map.TileSize);
        var starts = new List<(int X, int Y)>();
        for (int tx = 0; tx < n; tx++)
            for (int ty = 0; ty < n; ty++)
                if (FertileLand(tx, ty)) starts.Add((tx, ty));
        int blobs = (int)Math.Round(cfg.BlobsPerFertileTile * starts.Count);
        for (int i = starts.Count - 1; i > 0; i--)
        {
            int j = random.Below(i + 1);
            (starts[i], starts[j]) = (starts[j], starts[i]);
        }

        var blobOf = new int[n, n]; // 0 = ninguna; k = la mancha k
        // ¿Puede la mancha id tomar la casilla t? Fértil de tierra, libre y sin casillas de otra mancha alrededor.
        bool Free((int X, int Y) t, int id)
        {
            if (blobOf[t.X, t.Y] != 0 || !FertileLand(t.X, t.Y)) return false;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (blobOf[WrapTile(t.X + dx), WrapTile(t.Y + dy)] is var b && b != 0 && b != id) return false;
            return true;
        }

        int placed = 0;
        var blob = new List<(int X, int Y)>();
        var edge = new List<(int X, int Y)>();
        foreach (var start in starts)
        {
            if (placed == blobs) break;
            int id = placed + 1;
            if (!Free(start, id)) continue;
            int size = cfg.MinTiles + random.Below(cfg.MaxTiles - cfg.MinTiles + 1);
            blob.Clear();
            blob.Add(start);
            blobOf[start.X, start.Y] = id;
            while (blob.Count < size)
            {
                edge.Clear();
                foreach (var (x, y) in blob)
                    foreach (var (dx, dy) in FurrowSides)
                        if ((WrapTile(x + dx), WrapTile(y + dy)) is var t && Free(t, id) && !edge.Contains(t)) edge.Add(t);
                if (edge.Count == 0) break;
                var next = edge[random.Below(edge.Count)];
                blob.Add(next);
                blobOf[next.X, next.Y] = id;
            }
            foreach (var (x, y) in blob) MakeFurrow(x, y);
            placed++;
        }
    }

    // ------------------------------------------------------------------ la cruza

    /// <summary>¿Es híbrida? Una planta diploide de una especie que no lo es: una hija de cruza o una de su linaje.</summary>
    public bool IsHybrid(Creature c) => c.Alleles != null && c.Def.Config.Diploid == null;

    /// <summary>¿Es de una planta híbrida (ver <see cref="IsHybrid(Creature)"/>)?</summary>
    public bool IsHybrid(Genome g) => g.IsDiploid && Species[g.Species].Config.Diploid == null;

    /// <summary>
    /// <paramref name="mother"/> (una planta plantada) suelta una semilla. Si está en un surco con un lugar de cruza libre y
    /// hay otra adulta de su especie en la casilla (la más cercana es el padre), con furrows.crossChance esa semilla es la
    /// hija de las dos (<see cref="PlantCrossChild"/>). Devuelve si hubo cruza (si no, la semilla sale como siempre).
    /// Sin surcos no hace nada ni usa números al azar.
    /// </summary>
    bool TryCross(Creature mother)
    {
        if (furrow == null || !mother.Landed || !furrow[mother.TileX, mother.TileY] || !CrossSlotFree(mother.TileX, mother.TileY))
            return false;
        var father = CrossPartner(mother);
        if (father == null || crossRng.NextDouble() >= FurrowCfg.CrossChance) return false;
        PlantCrossChild(mother, father);
        return true;
    }

    /// <summary>La adulta de su especie más cercana a <paramref name="mother"/> en su misma casilla, o null si no hay.</summary>
    Creature? CrossPartner(Creature mother) =>
        NearestPlant(mother.X, mother.Y, ownSpecies[mother.Species], 1.5 * Map.TileSize, p =>
            p != mother && !p.Dead && p.Landed && p.FirstSeedTick != long.MinValue && p.TileX == mother.TileX && p.TileY == mother.TileY);

    /// <summary>
    /// La hija de <paramref name="mother"/> y <paramref name="father"/>: diploide, con una copia de cada gen de cada una (de
    /// una planta que ya es diploide, una de sus dos al azar), cada copia con el leve cambio de las semillas de su especie, y
    /// se ve el promedio de las dos. Cae en un punto al azar de la casilla, en el lugar de cruza. Cuenta como nacimiento.
    /// Con una especie diploide (species.diploid), en cambio, se hereda y se expresa como dice ella.
    /// </summary>
    void PlantCrossChild(Creature mother, Creature father)
    {
        var sp = mother.Def;
        Vec2[] genes;
        Allele[] alleles;
        Expressed expressed;
        if (sp.Config.Diploid != null)
        {
            genes = InheritAlleles(sp, mother, father, out alleles, out expressed);
        }
        else
        {
            alleles = new Allele[2 * Genes.Count];
            genes = new Vec2[Genes.Count];
            for (int g = 0; g < Genes.Count; g++)
            {
                alleles[2 * g] = CrossGamete(sp, mother, g);
                alleles[2 * g + 1] = CrossGamete(sp, father, g);
                genes[g] = Genes[g].Space.Blend(alleles[2 * g].Value, alleles[2 * g + 1].Value);
            }
            expressed = new Expressed(Expression.Incomplete, 0, 0);
        }
        var (x, y) = CrossSpot(mother);
        var child = CreateCreature(sp, x, y, crossRng.Angle(), genes, Math.Max(mother.Generation, father.Generation) + 1, mother, father);
        child.Alleles = alleles;
        expressed.ApplyTo(child);
        child.Z = Map.GroundLevel(x, y);
        child.Landed = true;
        child.InCrossSlot = true;
        Add(child);
        Stats.Births[sp.Index]++;
        Stats.Crossed[sp.Index]++;
        Raise(SimEventType.Born, child, mother);
    }

    /// <summary>La copia del gen <paramref name="g"/> que pasa <paramref name="parent"/> a una hija de cruza, ya con su leve cambio.</summary>
    Allele CrossGamete(SpeciesDef sp, Creature parent, int g)
    {
        var a = parent.Alleles is { } al ? al[2 * g + crossRng.Below(2)] : new Allele(HeritableGene(parent, g), 0.5);
        return MutatedAllele(sp, a, g);
    }

    Allele MutatedAllele(SpeciesDef sp, Allele a, int g) =>
        sp.Mutation[g] is { } m ? new Allele(Genes[g].Space.Mutate(a.Value, crossRng, m.MaxStep, m.Exponent), a.Dominance) : a;

    /// <summary>Un punto al azar en tierra de la casilla de <paramref name="mother"/> (si no lo encuentra, donde está ella).</summary>
    (double X, double Y) CrossSpot(Creature mother)
    {
        double t = Map.TileSize;
        for (int i = 0; i < 8; i++)
        {
            double x = (mother.TileX + crossRng.NextDouble()) * t, y = (mother.TileY + crossRng.NextDouble()) * t;
            if (!UnderWater(x, y)) return (x, y);
        }
        return (mother.X, mother.Y);
    }

    /// <summary>
    /// Una semilla de una hija de cruza (diploide en una especie que no lo es), donde sea que caiga: lleva sus dos copias de
    /// cada gen, cada una con el leve cambio de siempre, y se ve el promedio. Así el linaje sigue diploide.
    /// </summary>
    Vec2[] HybridSeedGenes(SpeciesDef sp, Creature parent, out Allele[] alleles, out Expressed expressed)
    {
        var from = parent.Alleles!;
        alleles = new Allele[from.Length];
        var genes = new Vec2[Genes.Count];
        for (int g = 0; g < Genes.Count; g++)
        {
            alleles[2 * g] = MutatedAllele(sp, from[2 * g], g);
            alleles[2 * g + 1] = MutatedAllele(sp, from[2 * g + 1], g);
            genes[g] = Genes[g].Space.Blend(alleles[2 * g].Value, alleles[2 * g + 1].Value);
        }
        expressed = new Expressed(Expression.Incomplete, 0, 0);
        return genes;
    }

    /// <summary>
    /// Para las pruebas: planta en (x, y) un clon exacto de <paramref name="genome"/> en el lugar de cruza de su casilla
    /// (como <see cref="Sow"/>, pero en ese lugar). La cruza de verdad la hace la simulación.
    /// </summary>
    internal Creature SowInCrossSlot(Genome genome, double x, double y)
    {
        x = Map.Wrap(x);
        y = Map.Wrap(y);
        var (tx, ty) = Map.TileOf(x, y);
        if (UnderWater(x, y)) throw new InvalidOperationException("En el agua no crece.");
        if (!CrossSlotFree(tx, ty)) throw new InvalidOperationException("No hay un lugar de cruza libre aquí.");
        return SowAt(genome, x, y, cross: true);
    }
}
