namespace UtopiaSim;

/// <summary>
/// Una cueva donde hibernan los de una especie (species.hibernation): un sitio fijo del mapa con cupo para
/// <see cref="Capacity"/>. El cupo lo ocupan los que duermen adentro y los que van en camino. Los que duermen salen del
/// mundo (nadie los ve, no se mueven ni gastan sus necesidades), pero siguen contando en la población.
/// </summary>
public sealed class Cave
{
    internal readonly List<Creature> sleepers = [];

    internal Cave(int species, double x, double y, int capacity)
    {
        Species = species;
        X = x;
        Y = y;
        Capacity = capacity;
    }

    public int Species { get; }
    public double X { get; }
    public double Y { get; }
    public int Capacity { get; }
    /// <summary>Cuántos la reclamaron: los que duermen adentro y los que van en camino.</summary>
    public int Claims { get; internal set; }
    public bool HasRoom => Claims < Capacity;
    /// <summary>Los que duermen adentro.</summary>
    public IReadOnlyList<Creature> Sleepers => sleepers;
}
