namespace UtopiaSim;

/// <summary>
/// El corral del jugador (juego, ver <see cref="Simulation.BuildPen"/>): un cuadrado de casillas cercado, con un comedero y un
/// bebedero al centro. Los animales no cruzan la cerca, y los de adentro y los de afuera no se ven.
/// </summary>
public sealed class Pen
{
    internal Pen(double centerX, double centerY, double halfSide, Vec2 feeder, Vec2 trough, PenConfig config)
    {
        CenterX = centerX;
        CenterY = centerY;
        HalfSide = halfSide;
        Feeder = feeder;
        Trough = trough;
        Config = config;
    }

    /// <summary>Centro del corral (px).</summary>
    public double CenterX { get; }
    public double CenterY { get; }
    /// <summary>Mitad del lado (px).</summary>
    public double HalfSide { get; }
    /// <summary>Dónde está el comedero (px).</summary>
    public Vec2 Feeder { get; }
    /// <summary>Dónde está el bebedero (px): siempre tiene agua.</summary>
    public Vec2 Trough { get; }
    public PenConfig Config { get; }
    /// <summary>Porciones de comida en el comedero (las llena el jugador, ver <see cref="Simulation.AddFeed"/>).</summary>
    public int Feed { get; internal set; }
}
