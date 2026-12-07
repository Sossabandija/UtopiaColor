namespace UtopiaSim;

/// <summary>
/// Una cueva donde hibernan los de una especie (species.hibernation): un sitio fijo del mapa con cupo para
/// <see cref="Capacity"/>. El cupo lo ocupan los que duermen adentro y los que van en camino. Los que duermen salen del
/// mundo (nadie los ve, no se mueven ni gastan sus necesidades), pero siguen contando en la población.
/// </summary>
public sealed class Cave
{
    internal readonly List<Creature> sleepers = [];

    internal Cave(int species, double x, double y, int capacity, int hibernateCapacity, SleepPlace kind = SleepPlace.Cave)
    {
        Species = species;
        X = x;
        Y = y;
        Capacity = capacity;
        HibernateCapacity = hibernateCapacity;
        Kind = kind;
    }

    public int Species { get; }
    /// <summary>
    /// Cave: una cueva del mapa. Burrow o Bush: una madriguera o un arbusto donde hibernan en este invierno
    /// (hibernation.places; <see cref="Simulation.Dens"/>).
    /// </summary>
    public SleepPlace Kind { get; }
    public double X { get; }
    public double Y { get; }
    public int Capacity { get; }
    /// <summary>Cuántos pueden hibernar en ella (hibernation.hibernateCapacity; si no, <see cref="Capacity"/>).</summary>
    public int HibernateCapacity { get; }
    /// <summary>Cuántos la reclamaron para hibernar: los que duermen adentro y los que van en camino.</summary>
    public int Claims { get; internal set; }
    /// <summary>¿Queda cupo para hibernar?</summary>
    public bool HasRoom => Claims < HibernateCapacity;
    /// <summary>
    /// Con species.sleep: cuántos la reclamaron para dormir de noche (duermen en la entrada, en el mundo, o van hacia ella).
    /// Comparten el cupo con los que hibernan, pero hibernar tiene prioridad.
    /// </summary>
    public int NightClaims { get; internal set; }
    /// <summary>¿Queda cupo para dormir una noche?</summary>
    public bool HasRoomToSleep => Claims + NightClaims < Capacity;
    /// <summary>Los que duermen adentro (hibernando).</summary>
    public IReadOnlyList<Creature> Sleepers => sleepers;
}
