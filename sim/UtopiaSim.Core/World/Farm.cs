namespace UtopiaSim;

/// <summary>
/// Un tramo de cerca (juego, ver <see cref="Simulation.AddFence"/>): un borde de casilla. <see cref="Vertical"/>: el borde
/// oeste de la casilla (X, Y), entre (X - 1, Y) y (X, Y); si no, el borde norte, entre (X, Y - 1) y (X, Y).
/// </summary>
public readonly record struct FenceEdge(int X, int Y, bool Vertical);

/// <summary>
/// Un corral: casillas encerradas por cercas (y paredes de construcciones) por todos lados. Ningún animal cruza la cerca, y
/// los de adentro y los de afuera no se ven. Los de adentro beben del bebedero, comen del comedero (o las plantas de adentro
/// si se vacía), no cavan y solo crían con la pareja que eligió el jugador. Se arman de nuevo cada vez que cambian las
/// cercas (ver <see cref="Simulation.Enclosures"/>), así que su número cambia.
/// </summary>
public sealed class Enclosure
{
    internal Enclosure(int id, int tiles, int capacity)
    {
        Id = id;
        Tiles = tiles;
        Capacity = capacity;
    }

    /// <summary>Su número: 1, 2, ... (el de <see cref="Simulation.EnclosureId(double, double)"/>).</summary>
    public int Id { get; }
    /// <summary>Casillas que encierra.</summary>
    public int Tiles { get; }
    /// <summary>Con tantos animales adentro, ya no crían (pen.capacityPerTile por casilla).</summary>
    public int Capacity { get; }
    /// <summary>Animales vivos adentro al empezar el tick.</summary>
    public int Population { get; internal set; }
    public bool Full => Population >= Capacity;
}

/// <summary>Un comedero (juego): los animales de su corral que comen plantas comen de él mientras le quede comida.</summary>
public sealed class Feeder
{
    internal Feeder(double x, double y)
    {
        X = x;
        Y = y;
    }

    public double X { get; }
    public double Y { get; }
    /// <summary>Porciones que le quedan (las echa el jugador, ver <see cref="Simulation.AddFeed"/>; hasta pen.maxFeed).</summary>
    public int Feed { get; internal set; }
}

/// <summary>Un bebedero (juego): siempre tiene agua para los animales de su corral.</summary>
public sealed class Trough
{
    internal Trough(double x, double y)
    {
        X = x;
        Y = y;
    }

    public double X { get; }
    public double Y { get; }
}
