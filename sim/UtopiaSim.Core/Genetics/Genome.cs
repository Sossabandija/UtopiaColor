namespace UtopiaSim;

/// <summary>
/// La genética de un ser, copiada (juego: la cosecha y las semillas recuerdan la planta de donde salieron, y
/// <see cref="Simulation.Sow"/> planta un clon exacto). Dos genomas son iguales solo si son clones exactos: misma especie,
/// mismos genes y, con genética diploide, mismos alelos y la misma forma de expresarlos. En la naturaleza cada semilla
/// nace con un leve cambio, así que dos plantas silvestres nunca son iguales.
/// </summary>
public sealed class Genome : IEquatable<Genome>
{
    readonly Vec2[] genes;
    readonly Allele[]? alleles;
    readonly Expression expression;
    readonly ulong byRule, second;

    Genome(int species, Vec2[] genes, Allele[]? alleles, Expression expression, ulong byRule, ulong second)
    {
        Species = species;
        this.genes = genes;
        this.alleles = alleles;
        this.expression = expression;
        this.byRule = byRule;
        this.second = second;
    }

    /// <summary>La genética de <paramref name="c"/>, copiada (no cambia aunque <paramref name="c"/> muera).</summary>
    public static Genome Of(Creature c) =>
        new(c.Species, (Vec2[])c.Genes.Clone(), (Allele[]?)c.Alleles?.Clone(), c.Expression, c.BackgroundByRule, c.BackgroundIsSecond);

    public int Species { get; }

    /// <summary>¿Tiene dos copias de cada gen (genética diploide, o una hija de cruza y su linaje)?</summary>
    public bool IsDiploid => alleles != null;

    /// <summary>El valor que se expresa en el gen <paramref name="g"/>.</summary>
    public Vec2 Gene(int g) => genes[g];

    /// <summary>Le pone esta genética a <paramref name="c"/> (recién creado).</summary>
    internal void ApplyTo(Creature c)
    {
        Array.Copy(genes, c.Genes, genes.Length);
        c.Alleles = (Allele[]?)alleles?.Clone();
        c.Expression = expression;
        c.BackgroundByRule = byRule;
        c.BackgroundIsSecond = second;
    }

    /// <summary>¿Es <paramref name="c"/> un clon exacto de esta genética?</summary>
    public bool IsCloneOf(Creature c) => Equals(Of(c));

    public bool Equals(Genome? other) =>
        other != null && Species == other.Species && expression == other.expression && byRule == other.byRule &&
        second == other.second && genes.AsSpan().SequenceEqual(other.genes) &&
        (alleles == null ? other.alleles == null : other.alleles != null && alleles.AsSpan().SequenceEqual(other.alleles));

    public override bool Equals(object? obj) => Equals(obj as Genome);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Species);
        foreach (var g in genes) hash.Add(g);
        return hash.ToHashCode();
    }
}
