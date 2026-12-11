namespace UtopiaSim;

/// <summary>
/// Un ser vivo: planta o animal. Los visores solo deberían leerlo; la simulación es quien lo modifica.
/// </summary>
public sealed class Creature
{
    internal Creature(int id, SpeciesDef species, Vec2[] genes)
    {
        Id = id;
        Def = species;
        Genes = genes;
    }

    public int Id { get; }
    public SpeciesDef Def { get; }
    public int Species => Def.Index;
    public bool IsPlant => Def.IsPlant;

    /// <summary>Valor de cada gen (índice = <see cref="GeneDef.Index"/>). Con genética diploide, el valor que se expresa.</summary>
    public Vec2[] Genes { get; }

    /// <summary>
    /// Con genética diploide: los dos alelos de cada gen, en [2 × gen] (de la madre) y [2 × gen + 1] (del padre).
    /// Null si la especie no es diploide.
    /// </summary>
    public Allele[]? Alleles { get; internal set; }

    /// <summary>Con genética diploide: cómo se expresan sus alelos (lo decide su especie o su gen de expresión).</summary>
    public Expression Expression { get; internal set; }

    /// <summary>
    /// Genes (un bit por gen) cuyo fondo no lo decidió la dominancia sino diploid.codominanceBackground, y de ésos, en cuáles
    /// el fondo es el segundo alelo.
    /// </summary>
    internal ulong BackgroundByRule, BackgroundIsSecond;

    /// <summary>
    /// Índice (0 o 1) del alelo del gen <paramref name="g"/> que la selección no ve (con codominancia, el de las manchas),
    /// o -1: sin genética diploide, con dominancia incompleta (se ven los dos, promediados) o si dominan igual.
    /// </summary>
    public int HiddenAllele(int g)
    {
        if (Alleles is not { } al || Averaged(g)) return -1;
        if (g < 64 && (BackgroundByRule >> g & 1) != 0) return (BackgroundIsSecond >> g & 1) != 0 ? 0 : 1;
        return Allele.Hidden(al[2 * g], al[2 * g + 1]);
    }

    /// <summary>
    /// Genética diploide: ¿expresa el gen <paramref name="g"/> el promedio de sus dos alelos (dominancia incompleta, del
    /// individuo o de ese gen: diploid.incompleteGenes)?
    /// </summary>
    public bool Averaged(int g) => Alleles != null && (Expression == Expression.Incomplete || Def.IsIncompleteGene(g));

    /// <summary>Con codominancia: el valor de sus manchas en el gen <paramref name="g"/> (el alelo que no es el fondo), o null.</summary>
    public Vec2? PatchValue(int g) =>
        Expression == Expression.Codominance && HiddenAllele(g) is >= 0 and var h ? Alleles![2 * g + h].Value : null;

    // --- Estado físico (unidades del original: px y px/tick) ---
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Z { get; internal set; }
    /// <summary>Hacia dónde mira, en radianes.</summary>
    public double Angle { get; internal set; }
    public double Vx { get; internal set; }
    public double Vy { get; internal set; }
    public double Vz { get; internal set; }

    // --- Planta ---
    /// <summary>Tamaño de la planta: parte en 0, suelta semilla al llegar a 1 y baja a 0.5.</summary>
    public double PlantSize { get; internal set; }
    /// <summary>False mientras la semilla vuela.</summary>
    public bool Landed { get; internal set; }
    /// <summary>
    /// Está en el lugar de cruza de su surco (no en uno de los comunes): no cuenta para <see cref="Simulation.PlantCapacity"/>
    /// sino para <see cref="Simulation.CrossSlots"/>. Si el jugador la saca, deja de estarlo.
    /// </summary>
    public bool InCrossSlot { get; internal set; }
    /// <summary>Qué tan bien crece a su altura, una vez plantada (no se mueve más). NaN = todavía no se calcula.</summary>
    internal double HeightFactorCache = double.NaN;
    /// <summary>Cómo llegó esta semilla a donde está (cayó de su madre, viento, estómago o abrojo).</summary>
    public SeedOrigin Origin { get; internal set; }
    /// <summary>Frutos colgando (endozoocoria).</summary>
    public int Fruits { get; internal set; }
    /// <summary>Abrojos esperando a que pase un animal (epizoocoria).</summary>
    public int Burrs { get; internal set; }
    /// <summary>Velocidad de vuelo de la semilla (viento), en veces la normal. También al rebotar.</summary>
    internal double SeedSpeedFactor = 1;

    // --- Animal ---
    /// <summary>Necesidades (ver <see cref="Need"/>). Solo lectura para los visores.</summary>
    public double[] Needs { get; } = new double[Need.Count];
    /// <summary>Necesidad que está atendiendo (-1 = ninguna todavía).</summary>
    public int TopNeed { get; internal set; } = -1;
    public Intent Intent { get; internal set; }
    public TargetKind TargetKind { get; internal set; }
    public Creature? TargetCreature { get; internal set; }
    public Vec2 TargetPoint { get; internal set; }
    public Creature? Predator { get; internal set; }
    /// <summary>Lo que lo amenaza es el jugador del juego (fearsPlayer), no un depredador: huye de él.</summary>
    public bool ThreatIsPlayer { get; internal set; }
    public Creature? RecentChild { get; internal set; }
    /// <summary>Semillas que lleva en el estómago (pasarán intactas).</summary>
    public int SeedsInGut => Gut?.Sum(p => p.Seeds) ?? 0;
    /// <summary>Abrojos pegados.</summary>
    public int BurrsCarried => CarriedBurrs?.Count ?? 0;
    internal List<SeedPacket>? Gut;
    internal List<SeedPacket>? CarriedBurrs;
    internal int TickBucket;
    /// <summary>(Especie, celda) de la grilla la última vez que se puso al día, con abrojos en juego; -1 si nació después.</summary>
    internal int GridBucket = -1;
    /// <summary>Planta plantada que la grilla ya tiene fija en su celda: al ponerla al día no la mira (ver SpatialGrid).</summary>
    internal bool GridFixed;
    /// <summary>Crece con cada ser que entra a la lista de seres: en cada celda de la grilla quedan en este orden, el de la lista.</summary>
    internal long ListOrder;
    /// <summary>
    /// Con Simulation.UseHelperThreads: el tick en que se le encargaron sus búsquedas a un ayudante y en que este terminó
    /// (-1: nunca), el depredador más cercano y, si solo come plantas, la mejor comida, lo que rinde y desde cuánto se buscó.
    /// </summary>
    internal long SearchScheduled = -1, SearchTick = -1;
    internal Creature? PrePredator, PreMeal;
    internal double PreMealValue, PreMealFloor;
    /// <summary>Qué hace al deambular hasta su próximo turno: 0 quieto, 1 avanzar, 2 y 3 girar, 4 hacia la comida que recuerda, 5 hacia su rumbo (wanderGene).</summary>
    internal int WanderAction = -1;
    /// <summary>Con species.breedCooldownDays: desde qué tick puede volver a criar.</summary>
    public long BreedReadyTick { get; internal set; }
    /// <summary>Con species.foodMemory: dónde vio comida por última vez (px).</summary>
    public Vec2 FoodMemory { get; internal set; }
    /// <summary>Con species.foodMemory: en qué tick vio esa comida; -1 = no recuerda nada.</summary>
    public long FoodMemoryTick { get; internal set; } = -1;

    // --- Vida y ficha ---
    public bool Dead { get; internal set; }
    /// <summary>Lo lleva el jugador (<see cref="Simulation.Capture"/>): está fuera del mundo hasta que lo suelte.</summary>
    public bool Captured { get; internal set; }
    /// <summary>Es del jugador: lo soltó en su corral o nació ahí. No le teme al jugador.</summary>
    public bool Domesticated { get; internal set; }
    /// <summary>
    /// Su pareja en el corral, la que eligió el jugador (<see cref="Simulation.Pair"/>): dentro del corral solo cría con ella.
    /// Null = ninguna. Se deshace si uno muere o lo sueltan fuera del corral.
    /// </summary>
    public Creature? Partner { get; internal set; }
    public DeathCause? CauseOfDeath { get; internal set; }
    public string Name { get; internal set; } = "";
    public int Generation { get; internal set; }
    public long BirthTick { get; internal set; }
    public int? ParentA { get; internal set; }
    public int? ParentB { get; internal set; }
    public int Children { get; internal set; }
    public int Meals { get; internal set; }
    public int Drinks { get; internal set; }
    public long LastMealTick { get; internal set; } = long.MinValue;
    /// <summary>Con epigenética: valor del gen epigenético en lo último que comió (null = aún no come).</summary>
    public Vec2? LastMealGene { get; internal set; }
    /// <summary>
    /// Con epigenética no heredable: el gen epigenético tal como lo heredó, antes de correrlo hacia lo que comió su madre.
    /// Es lo que pasa a sus crías. Null = no se corrió (el gen es el heredado).
    /// </summary>
    public Vec2? EpigeneticBase { get; internal set; }
    /// <summary>Con saciedad (digestDays): hasta este tick no busca comida.</summary>
    public long DigestUntil { get; internal set; } = long.MinValue;
    /// <summary>Con territorialidad: después de una caza fallida, hasta este tick no busca comida.</summary>
    public long HuntCooldownUntil { get; internal set; } = long.MinValue;
    /// <summary>Con territorialidad de cría: hay demasiados rivales cerca para buscar pareja (se revisa cada tickBucketCount ticks).</summary>
    public bool TooCrowdedToBreed { get; internal set; }
    /// <summary>Con madrigueras: la que reclamó al huir (está dentro o va hacia ella). Null = ninguna.</summary>
    public Burrow? Burrow { get; internal set; }
    /// <summary>Con hibernación: la cueva que reclamó (duerme en ella o va hacia ella). Null = ninguna.</summary>
    public Cave? Cave { get; internal set; }
    /// <summary>Duerme en su cueva: está fuera del mundo (no se mueve ni gasta sus necesidades), pero sigue contando en la población.</summary>
    public bool Hibernating { get; internal set; }
    /// <summary>
    /// Con species.sleep: dónde va a dormir o duerme. None = no está durmiendo; Open = se durmió donde estaba (no había
    /// dónde, o no aguantó hasta llegar).
    /// </summary>
    public SleepPlace SleepPlace { get; internal set; }
    /// <summary>Con species.sleep: duerme (llegó o no aguantó más); se queda quieto hasta que otra necesidad pese más.</summary>
    public bool Asleep { get; internal set; }
    /// <summary>
    /// Con species.sleep: el arbusto que reclamó para dormir (duerme en él o va hacia él); con dilatedHide, también el que
    /// reclamó para esconderse (<see cref="HidingInBush"/>). Null = ninguno.
    /// </summary>
    public Bush? Bush { get; internal set; }
    /// <summary>Con dilatedHide: se esconde en su arbusto (<see cref="Bush"/>; está en él o va hacia él), despierto.</summary>
    public bool HidingInBush { get; internal set; }
    /// <summary>
    /// Desde qué paso (Simulation.Steps) está quieto en su arbusto, escondido o durmiendo, o desde que un cazador lo revisó
    /// (dilatedPatrol). -1 = no está quieto en uno. Con dilatedHide, sus relojes corren desde aquí.
    /// </summary>
    public long BushSince { get; internal set; } = -1;
    /// <summary>Con dilatedPatrol: el arbusto que va a revisar. Null = ninguno.</summary>
    public Bush? PatrolBush { get; internal set; }
    /// <summary>Con species.sleep: la cueva que reclamó para dormir esta noche (no es hibernar). Null = ninguna.</summary>
    public Cave? SleepCave { get; internal set; }
    /// <summary>Cavando una madriguera (dormido o al huir): ticks que lleva (0 = no está cavando).</summary>
    public int DigTicks { get; internal set; }
    /// <summary>Se detuvo a cavar una madriguera de emergencia mientras huye (burrows.dig.fleeDigDays).</summary>
    public bool FleeDigging { get; internal set; }
    internal double DigX, DigY;
    /// <summary>Con cobertura: la planta grande que reclamó para esconderse (está en ella o va hacia ella). Null = ninguna.</summary>
    public Creature? CoverPlant { get; internal set; }
    /// <summary>Planta: cuántos animales la reclamaron para esconderse.</summary>
    public int CoverClaims { get; internal set; }
    public long LastSeedTick { get; internal set; } = long.MinValue;
    /// <summary>Planta: cuándo soltó su primera semilla (desde ahí es adulta). long.MinValue = aún no.</summary>
    public long FirstSeedTick { get; internal set; } = long.MinValue;
    /// <summary>Planta con cosecha: cuándo la cosechó el jugador por última vez (las frutillas vuelven a madurar). long.MinValue = nunca.</summary>
    public long LastHarvestTick { get; internal set; } = long.MinValue;

    // Casilla donde se cuenta (solo plantas, para el límite por casilla).
    internal int TileX, TileY;

    public override string ToString() =>
        $"#{Id} {Def.Name}{(Name.Length > 0 ? " " + Name : "")} ({X:0},{Y:0}){(Dead ? " muerto" : "")}";
}

/// <summary>Cómo llegó una semilla a donde está.</summary>
public enum SeedOrigin
{
    /// <summary>Cayó cerca de su madre (semilla normal, o un fruto/abrojo que nadie se llevó).</summary>
    Parent,
    Wind,
    /// <summary>Pasó por el estómago de un animal que se comió el fruto.</summary>
    Gut,
    /// <summary>La soltó un animal que llevaba pegado un abrojo.</summary>
    Burr,
}

/// <summary>Semillas que un animal lleva en el estómago o en un abrojo pegado.</summary>
internal sealed class SeedPacket(Creature parent, int seeds, long nextTick)
{
    /// <summary>La planta madre (puede haber muerto; sus genes siguen sirviendo).</summary>
    public Creature Parent { get; } = parent;
    public int Seeds { get; set; } = seeds;
    /// <summary>Estómago: cuándo salen todas. Abrojo: cuándo cae la próxima.</summary>
    public long NextTick { get; set; } = nextTick;
}
