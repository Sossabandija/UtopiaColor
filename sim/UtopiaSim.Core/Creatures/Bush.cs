namespace UtopiaSim;

/// <summary>
/// Un arbusto (world.forest): un sitio fijo del mapa donde duermen hasta <see cref="Capacity"/> animales (species.sleep).
/// El cupo lo ocupan los que duermen en él y los que van hacia él. No protege de nada.
/// </summary>
public sealed class Bush
{
    internal Bush(double x, double y, int capacity, bool inForest)
    {
        X = x;
        Y = y;
        Capacity = capacity;
        InForest = inForest;
    }

    public double X { get; }
    public double Y { get; }
    public int Capacity { get; }
    /// <summary>Está en una casilla de bosque.</summary>
    public bool InForest { get; }
    /// <summary>Cuántos lo reclamaron para dormir: los que duermen en él y los que van en camino.</summary>
    public int Claims { get; internal set; }
    public bool HasRoom => Claims < Capacity;
    /// <summary>Con dilatedPatrol: el paso (Simulation.Steps) en que lo revisó un cazador por última vez. long.MinValue = nunca.</summary>
    public long CheckedStep { get; internal set; } = long.MinValue;
}
