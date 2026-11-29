namespace UtopiaSim;

/// <summary>Cómo se expresan los dos alelos de un gen (genética diploide).</summary>
public enum Expression
{
    /// <summary>Dominancia completa: se expresa el alelo más dominante; el otro queda oculto (recesivo).</summary>
    Dominance,

    /// <summary>Dominancia incompleta: se expresa el promedio de los dos (rojo y blanco dan rosado).</summary>
    Incomplete,

    /// <summary>
    /// Codominancia: se ven los dos, el más dominante de fondo y el otro como manchas. Para comer y ser comido cuenta el
    /// fondo, igual que con dominancia completa: las manchas solo se ven.
    /// </summary>
    Codominance,
}

/// <summary>
/// Un alelo de un gen (genética diploide): su valor en la forma del gen y su dominancia (0 a 1).
/// De los dos alelos de un gen se expresa el más dominante.
/// </summary>
public readonly record struct Allele(Vec2 Value, double Dominance)
{
    /// <summary>
    /// El valor que se expresa con dominancia completa (y de fondo con codominancia): el del alelo más dominante, o el punto
    /// medio si dominan igual.
    /// </summary>
    public static Vec2 Express(TraitSpace space, Allele a, Allele b) =>
        a.Dominance > b.Dominance ? a.Value
        : b.Dominance > a.Dominance ? b.Value
        : space.Blend(a.Value, b.Value);

    /// <summary>El valor que se expresa según <paramref name="mode"/>: con dominancia incompleta, el promedio.</summary>
    public static Vec2 Express(TraitSpace space, Allele a, Allele b, Expression mode) =>
        mode == Expression.Incomplete ? space.Blend(a.Value, b.Value) : Express(space, a, b);

    /// <summary>Índice (0 o 1) del alelo oculto, o -1 si dominan igual (ninguno queda oculto).</summary>
    public static int Hidden(Allele a, Allele b) =>
        a.Dominance > b.Dominance ? 1 : b.Dominance > a.Dominance ? 0 : -1;
}
