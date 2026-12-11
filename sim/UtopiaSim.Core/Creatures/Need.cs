namespace UtopiaSim;

/// <summary>
/// Necesidades de un animal. Cada una va de 1 (satisfecha) a 0 (urgente);
/// en cada tick el animal atiende la más baja.
/// La de comida es además su peso: es lo que entrega al ser comido.
/// </summary>
public static class Need
{
    public const int Food = 0;
    public const int Water = 1;
    public const int Mate = 2;
    public const int Rest = 3;
    public const int Safety = 4;
    public const int Care = 5;
    public const int Count = 6;

    public static readonly string[] Names = ["hambre", "sed", "pareja", "sueño", "huir", "cuidar crías"];
}

/// <summary>Lo que un animal "aprieta" este tick (el equivalente a las teclas del original).</summary>
[Flags]
public enum Intent
{
    None = 0,
    Forward = 1,
    Back = 2,
    /// <summary>Moverse de lado, hacia ángulo − 90°.</summary>
    StrafeNeg = 4,
    /// <summary>Moverse de lado, hacia ángulo + 90°.</summary>
    StrafePos = 8,
    Jump = 16,
    /// <summary>Girar disminuyendo el ángulo.</summary>
    TurnNeg = 32,
    /// <summary>Girar aumentando el ángulo.</summary>
    TurnPos = 64,
    Wander = 128,
}

/// <summary>Refuge: un punto de su zona de refugio, hacia donde huye.</summary>
/// <summary>Player: huye del jugador del juego (ver <see cref="Simulation.SetPlayer"/>). Feeder: va al comedero del corral.</summary>
/// <summary>Cave: va a hibernar a su cueva (species.hibernation). Sleep: va a dormir a su lugar (species.sleep).</summary>
/// <summary>Explore: va de excursión a un punto lejano (species.explore).</summary>
/// <summary>Bush: va a un arbusto, a esconderse (dilatedHide) o a revisarlo (dilatedPatrol).</summary>
public enum TargetKind { None, Creature, Water, Refuge, Player, Feeder, Cave, Sleep, Explore, Bush }

/// <summary>
/// Starved hambre, Dehydrated sed, Eaten comido, Crowded semilla que cayó en una casilla llena,
/// Seedling brote que murió antes de establecerse (ver <see cref="SeedlingConfig"/>),
/// Drowned semilla que cayó bajo el agua (con plant.drownInWater),
/// Withered planta que sobraba en su casilla cuando una estación empezó a admitir menos (ver <see cref="SeasonsConfig"/>),
/// OldAge planta que murió de vieja (ver <see cref="PlantOldAgeConfig"/>), Trampled planta chica que pisó un animal (ver
/// <see cref="TrampleConfig"/>), Displaced brote al que una semilla le quitó el lugar (ver <see cref="ReplaceSproutsConfig"/>).
/// Las nuevas van al final, para no cambiar el orden de los CSV.
/// </summary>
public enum DeathCause { Starved, Dehydrated, Eaten, Crowded, Seedling, Drowned, Withered, OldAge, Trampled, Displaced }

/// <summary>Qué come un animal de una presa: nada, la presa entera (la mata) o un fruto (la planta sigue viva).</summary>
public enum MealKind { None, Whole, Fruit }
