namespace UtopiaSim;

// La granja del juego: cercas, corrales, comederos, bebederos y construcciones (el granero). Sin nada de esto (las
// configuraciones de los experimentos), la simulación es la misma de siempre.
public sealed partial class Simulation
{
    static readonly PenConfig DefaultPen = new();

    bool[,]? westFence, northFence; // tramos de cerca: el borde oeste y el norte de cada casilla (null hasta el primero)
    int fenceCount;
    int[,]? enclosureOf;            // por casilla: 0 afuera, k dentro del corral k (null si no hay corrales)
    readonly List<Enclosure> enclosures = [];
    readonly List<Feeder> feeders = [];
    readonly List<Trough> troughs = [];
    bool[,]? built;                 // casillas con una construcción: sin plantas, y ningún animal entra (null si no hay)

    PenConfig PenCfg => Config.Pen ?? DefaultPen;

    /// <summary>¿Hay algún corral?</summary>
    bool HasPens => enclosureOf != null;

    /// <summary>¿Hay algo que los animales no cruzan (cercas o construcciones)?</summary>
    bool HasWalls => fenceCount > 0 || built != null;

    /// <summary>Tramos de cerca puestos.</summary>
    public int FenceCount => fenceCount;

    /// <summary>Los corrales, por su número (el corral k es Enclosures[k - 1]).</summary>
    public IReadOnlyList<Enclosure> Enclosures => enclosures;

    public IReadOnlyList<Feeder> Feeders => feeders;
    public IReadOnlyList<Trough> Troughs => troughs;

    /// <summary>Cambia cada vez que cambian las cercas, los comederos, los bebederos o las construcciones (para dibujarlos).</summary>
    public int FarmVersion { get; private set; }

    int WrapTile(int t)
    {
        int n = Map.Size;
        return ((t % n) + n) % n;
    }

    // ------------------------------------------------------------------ cercas

    /// <summary>Todos los tramos de cerca.</summary>
    public IEnumerable<FenceEdge> Fences
    {
        get
        {
            if (westFence == null) yield break;
            int n = Map.Size;
            for (int x = 0; x < n; x++)
            {
                for (int y = 0; y < n; y++)
                {
                    if (westFence[x, y]) yield return new FenceEdge(x, y, Vertical: true);
                    if (northFence![x, y]) yield return new FenceEdge(x, y, Vertical: false);
                }
            }
        }
    }

    static FenceEdge Normalize(FenceEdge e, Simulation sim) => e with { X = sim.WrapTile(e.X), Y = sim.WrapTile(e.Y) };

    public bool HasFence(FenceEdge e)
    {
        if (westFence == null) return false;
        e = Normalize(e, this);
        return (e.Vertical ? westFence : northFence!)[e.X, e.Y];
    }

    /// <summary>El borde de casilla más cercano a (x, y) px: donde iría un tramo de cerca puesto ahí.</summary>
    public FenceEdge NearestEdge(double x, double y)
    {
        double t = Map.TileSize, fx = Map.Wrap(x) / t, fy = Map.Wrap(y) / t;
        double dx = Math.Abs(fx - Math.Round(fx)), dy = Math.Abs(fy - Math.Round(fy));
        return dx <= dy
            ? new FenceEdge(WrapTile((int)Math.Round(fx)), WrapTile((int)Math.Floor(fy)), Vertical: true)
            : new FenceEdge(WrapTile((int)Math.Floor(fx)), WrapTile((int)Math.Round(fy)), Vertical: false);
    }

    /// <summary>Los extremos del tramo (px; el segundo puede quedar en el borde derecho o de abajo del mapa, sin dar la vuelta).</summary>
    public (Vec2 A, Vec2 B) EdgeEnds(FenceEdge e)
    {
        double t = Map.TileSize, x = e.X * t, y = e.Y * t;
        return e.Vertical ? (new Vec2(x, y), new Vec2(x, y + t)) : (new Vec2(x, y), new Vec2(x + t, y));
    }

    /// <summary>Las dos casillas que separa el tramo.</summary>
    (int X, int Y, int X2, int Y2) EdgeSides(FenceEdge e) =>
        e.Vertical ? (WrapTile(e.X - 1), e.Y, e.X, e.Y) : (e.X, WrapTile(e.Y - 1), e.X, e.Y);

    /// <summary>Por qué no se puede poner un tramo de cerca en <paramref name="e"/>, o null si se puede.</summary>
    public string? FenceProblem(FenceEdge e)
    {
        e = Normalize(e, this);
        if (HasFence(e)) return "Ahí ya hay una cerca.";
        var (a, b) = EdgeEnds(e);
        if (UnderWater(Map.Wrap((a.X + b.X) / 2), Map.Wrap((a.Y + b.Y) / 2))) return "En el agua no se pone cerca.";
        var (x1, y1, x2, y2) = EdgeSides(e);
        if (built != null && built[x1, y1] && built[x2, y2]) return "Ahí hay una construcción.";
        return null;
    }

    /// <summary>
    /// Pone un tramo de cerca en <paramref name="e"/>. Si con él se cierra un corral, sus madrigueras se tapan, sus arbustos
    /// se sacan y los animales salvajes que quedaron adentro salen, a la casilla de afuera más cercana. Entre ticks.
    /// </summary>
    public void AddFence(FenceEdge e)
    {
        if (FenceProblem(e) is { } problem) throw new InvalidOperationException(problem);
        SetFence(Normalize(e, this), true);
        FarmChanged();
    }

    /// <summary>Saca el tramo de cerca de <paramref name="e"/> (el corral que cerraba se abre). Entre ticks.</summary>
    public void RemoveFence(FenceEdge e)
    {
        if (!HasFence(e)) throw new InvalidOperationException("Ahí no hay cerca.");
        SetFence(Normalize(e, this), false);
        FarmChanged();
    }

    void SetFence(FenceEdge e, bool on)
    {
        int n = Map.Size;
        westFence ??= new bool[n, n];
        northFence ??= new bool[n, n];
        (e.Vertical ? westFence : northFence)[e.X, e.Y] = on;
        fenceCount += on ? 1 : -1;
    }

    /// <summary>¿Hay cerca (o una pared) entre las casillas vecinas a y b, para quien va de a hacia b?</summary>
    bool Blocks(int ax, int ay, int bx, int by)
    {
        if (built != null && built[bx, by] && !built[ax, ay]) return true; // no entra a una construcción
        if (westFence == null) return false;
        if (ay == by) return westFence[bx == WrapTile(ax + 1) ? bx : ax, ay];
        return northFence![ax, by == WrapTile(ay + 1) ? by : ay];
    }

    /// <summary>
    /// Cercas y construcciones: un animal que va de (oldX, oldY) a (x, y) no las cruza (se desliza a lo largo de ellas si
    /// puede). Corrige (x, y) y la velocidad; no toca al animal (ver ComputeMotion).
    /// </summary>
    void KeepWalls(double oldX, double oldY, ref double x, ref double y, ref double vx, ref double vy)
    {
        var (ox, oy) = Map.TileOf(oldX, oldY);
        var (nx, ny) = Map.TileOf(x, y);
        if (ox == nx && oy == ny) return;
        // Primero en x (en la fila de antes) y después en y (en la columna donde quedó).
        if (nx != ox && Blocks(ox, oy, nx, oy))
        {
            x = oldX;
            vx = 0;
            nx = ox;
        }
        if (ny != oy && Blocks(nx, oy, nx, ny))
        {
            y = oldY;
            vy = 0;
        }
    }

    // ------------------------------------------------------------------ corrales

    /// <summary>Número del corral donde está (x, y): 0 si afuera.</summary>
    public int EnclosureId(double x, double y)
    {
        if (enclosureOf == null) return 0;
        var (tx, ty) = Map.TileOf(x, y);
        return enclosureOf[tx, ty];
    }

    int EnclosureId(Creature c) => EnclosureId(c.X, c.Y);

    /// <summary>El corral donde está (x, y), o null si afuera.</summary>
    public Enclosure? EnclosureAt(double x, double y) => EnclosureId(x, y) is int id and > 0 ? enclosures[id - 1] : null;

    /// <summary>¿Está (x, y) dentro de un corral? (Falso si no hay corrales.)</summary>
    public bool InPen(double x, double y) => EnclosureId(x, y) != 0;

    bool InPen(Creature c) => InPen(c.X, c.Y);

    /// <summary>¿Están del mismo lado de las cercas (los dos afuera o en el mismo corral)? Siempre, si no hay corrales.</summary>
    bool SameSide(Creature a, Creature b) => enclosureOf == null || EnclosureId(a) == EnclosureId(b);

    /// <summary>
    /// Arma los corrales de nuevo: las casillas que se conectan sin cruzar cercas ni construcciones forman una región; la
    /// más grande es afuera y cada una de las demás, un corral.
    /// </summary>
    void ComputeEnclosures()
    {
        enclosures.Clear();
        enclosureOf = null;
        if (fenceCount == 0 && built == null) return;
        int n = Map.Size;
        var region = new int[n, n]; // 0 sin ver, -1 construcción, k ≥ 1 región k
        var sizes = new List<int> { 0 };
        var stack = new Stack<(int X, int Y)>();
        for (int sx = 0; sx < n; sx++)
        {
            for (int sy = 0; sy < n; sy++)
            {
                if (region[sx, sy] != 0) continue;
                if (built != null && built[sx, sy])
                {
                    region[sx, sy] = -1;
                    continue;
                }
                int k = sizes.Count, size = 0;
                region[sx, sy] = k;
                stack.Push((sx, sy));
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    size++;
                    int e = WrapTile(x + 1), w = WrapTile(x - 1), s = WrapTile(y + 1), no = WrapTile(y - 1);
                    Visit(x, y, e, y);
                    Visit(x, y, w, y);
                    Visit(x, y, x, s);
                    Visit(x, y, x, no);

                    void Visit(int ax, int ay, int bx, int by)
                    {
                        if (region[bx, by] != 0 || Blocks(ax, ay, bx, by)) return;
                        if (built != null && built[bx, by]) return; // la construcción no conecta (se marca al pasar por ella)
                        region[bx, by] = k;
                        stack.Push((bx, by));
                    }
                }
                sizes.Add(size);
            }
        }
        if (sizes.Count <= 2) return; // una sola región: no hay corrales

        int outside = 1;
        for (int k = 2; k < sizes.Count; k++)
            if (sizes[k] > sizes[outside]) outside = k;
        var id = new int[sizes.Count];
        for (int k = 1; k < sizes.Count; k++)
        {
            if (k == outside) continue;
            id[k] = enclosures.Count + 1;
            enclosures.Add(new Enclosure(id[k], sizes[k], sizes[k] * PenCfg.CapacityPerTile));
        }
        enclosureOf = new int[n, n];
        for (int x = 0; x < n; x++)
            for (int y = 0; y < n; y++)
                enclosureOf[x, y] = region[x, y] > 0 ? id[region[x, y]] : 0;
    }

    /// <summary>Cambiaron las cercas o las construcciones: rearma los corrales y deja en orden lo que quedó adentro.</summary>
    void FarmChanged()
    {
        ComputeEnclosures();
        FarmVersion++;
        if (enclosureOf != null) Settle(InPen);
        CountPens();
        ListChanged();
    }

    /// <summary>
    /// En los lugares <paramref name="closed"/> no quedan madrigueras (se tapan) ni arbustos, y los animales salvajes que
    /// estaban ahí salen a la casilla de afuera más cercana.
    /// </summary>
    void Settle(Func<double, double, bool> closed)
    {
        foreach (var list in burrows)
        {
            if (list == null) continue;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var b = list[i];
                if (!closed(b.X, b.Y)) continue;
                foreach (var c in creatures)
                {
                    if (c.Burrow != b) continue;
                    if (c.SleepPlace == SleepPlace.Burrow) StopSleeping(c, keepBurrow: false);
                    else LeaveBurrow(c);
                }
                RemoveBurrow(list, i);
            }
        }
        for (int i = bushes.Count - 1; i >= 0; i--)
        {
            var b = bushes[i];
            if (!closed(b.X, b.Y)) continue;
            foreach (var c in creatures)
            {
                if (c.Bush == b && c.HidingInBush) StopHiding(c);
                else if (c.Bush == b) StopSleeping(c, keepBurrow: false);
                if (c.PatrolBush == b) c.PatrolBush = null;
            }
            bushes.RemoveAt(i);
        }
        foreach (var c in creatures)
            if (!c.IsPlant && !c.Dead && (IsBuilt(c.X, c.Y) || (!c.Domesticated && InPen(c)))) MoveOut(c);
    }

    /// <summary>
    /// Lleva a <paramref name="c"/> a la casilla más cercana que está afuera de los corrales, en tierra y sin construcción:
    /// a un cuarto de casilla de su borde, del lado por donde venía.
    /// </summary>
    void MoveOut(Creature c)
    {
        int n = Map.Size;
        var (sx, sy) = Map.TileOf(c.X, c.Y);
        var seen = new bool[n, n];
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue((sx, sy));
        seen[sx, sy] = true;
        double t = Map.TileSize;
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            double cx = (x + 0.5) * t, cy = (y + 0.5) * t;
            if (!IsBuilt(cx, cy) && !InPen(cx, cy) && !UnderWater(cx, cy))
            {
                double dx = Math.Clamp(Map.Delta(c.X - cx), -0.25 * t, 0.25 * t), dy = Math.Clamp(Map.Delta(c.Y - cy), -0.25 * t, 0.25 * t);
                c.X = Map.Wrap(cx + dx);
                c.Y = Map.Wrap(cy + dy);
                c.Z = Map.GroundLevel(c.X, c.Y);
                (c.Vx, c.Vy) = (0, 0);
                return;
            }
            foreach (var (nx, ny) in new[] { (WrapTile(x + 1), y), (WrapTile(x - 1), y), (x, WrapTile(y + 1)), (x, WrapTile(y - 1)) })
            {
                if (seen[nx, ny]) continue;
                seen[nx, ny] = true;
                queue.Enqueue((nx, ny));
            }
        }
    }

    /// <summary>Cuenta los animales de cada corral (al empezar el tick).</summary>
    void CountPens()
    {
        if (enclosures.Count == 0) return;
        foreach (var e in enclosures) e.Population = 0;
        foreach (var c in creatures)
            if (!c.IsPlant && !c.Dead && EnclosureId(c) is int id and > 0) enclosures[id - 1].Population++;
    }

    /// <summary>Animales vivos en el corral <paramref name="id"/>, o en todos si es 0.</summary>
    public int PenPopulation(int id = 0)
    {
        if (enclosureOf == null) return 0;
        int count = 0;
        foreach (var c in creatures)
        {
            if (c.IsPlant || c.Dead) continue;
            int at = EnclosureId(c);
            if (at != 0 && (id == 0 || at == id)) count++;
        }
        return count;
    }

    // ------------------------------------------------------------------ comederos y bebederos

    /// <summary>A qué distancia (px) del comedero o del bebedero se alcanza a comer o a beber.</summary>
    double PenReachPx => 0.4 * Map.TileSize;

    /// <summary>Por qué no se puede poner un comedero o un bebedero en (x, y), o null si se puede.</summary>
    public string? FeederProblem(double x, double y)
    {
        x = Map.Wrap(x);
        y = Map.Wrap(y);
        if (UnderWater(x, y)) return "En el agua no.";
        if (!InPen(x, y)) return "Tiene que ir dentro de un corral (cercado por todos lados).";
        double room = 0.5 * Map.TileSize;
        foreach (var f in feeders)
            if (Map.LoopDistance(x, y, f.X, f.Y) < room) return "Ahí ya hay un comedero.";
        foreach (var t in troughs)
            if (Map.LoopDistance(x, y, t.X, t.Y) < room) return "Ahí ya hay un bebedero.";
        return null;
    }

    /// <summary>Pone un comedero en (x, y), dentro de un corral, con <paramref name="feed"/> porciones (hasta pen.maxFeed).</summary>
    public Feeder PlaceFeeder(double x, double y, int feed = 0)
    {
        if (FeederProblem(x, y) is { } problem) throw new InvalidOperationException(problem);
        var f = new Feeder(Map.Wrap(x), Map.Wrap(y)) { Feed = Math.Clamp(feed, 0, PenCfg.MaxFeed) };
        feeders.Add(f);
        FarmVersion++;
        return f;
    }

    /// <summary>Pone un bebedero en (x, y), dentro de un corral.</summary>
    public Trough PlaceTrough(double x, double y)
    {
        if (FeederProblem(x, y) is { } problem) throw new InvalidOperationException(problem);
        var t = new Trough(Map.Wrap(x), Map.Wrap(y));
        troughs.Add(t);
        FarmVersion++;
        return t;
    }

    /// <summary>Saca el comedero (con lo que le quedaba).</summary>
    public void RemoveFeeder(Feeder f)
    {
        if (!feeders.Remove(f)) throw new InvalidOperationException("Ese comedero no está puesto.");
        FarmVersion++;
    }

    public void RemoveTrough(Trough t)
    {
        if (!troughs.Remove(t)) throw new InvalidOperationException("Ese bebedero no está puesto.");
        FarmVersion++;
    }

    /// <summary>El jugador echa <paramref name="portions"/> porciones al comedero (hasta pen.maxFeed).</summary>
    public void AddFeed(Feeder f, int portions) => f.Feed = Math.Clamp(f.Feed + portions, 0, PenCfg.MaxFeed);

    /// <summary>Porciones que caben en un comedero (pen.maxFeed).</summary>
    public int MaxFeed => PenCfg.MaxFeed;

    /// <summary>¿Come del comedero? Los que comen plantas.</summary>
    bool EatsFeed(Creature c)
    {
        foreach (int s in foodSpecies[c.Species])
            if (Species[s].IsPlant) return true;
        return false;
    }

    /// <summary>El comedero con comida más cercano en su corral (null si no hay).</summary>
    Feeder? NearestFeeder(Creature c)
    {
        int id = EnclosureId(c);
        Feeder? best = null;
        double bestD = double.MaxValue;
        foreach (var f in feeders)
        {
            if (f.Feed <= 0 || EnclosureId(f.X, f.Y) != id) continue;
            double d = Map.LoopDistance(c.X, c.Y, f.X, f.Y);
            if (d < bestD) (bestD, best) = (d, f);
        }
        return best;
    }

    /// <summary>El bebedero más cercano en su corral (null si no hay).</summary>
    Trough? NearestTrough(Creature c)
    {
        int id = EnclosureId(c);
        Trough? best = null;
        double bestD = double.MaxValue;
        foreach (var t in troughs)
        {
            if (EnclosureId(t.X, t.Y) != id) continue;
            double d = Map.LoopDistance(c.X, c.Y, t.X, t.Y);
            if (d < bestD) (bestD, best) = (d, t);
        }
        return best;
    }

    /// <summary>¿Alcanza a beber de un bebedero de su corral?</summary>
    bool AtTrough(Creature c) => NearestTrough(c) is { } t && Map.LoopDistance(c.X, c.Y, t.X, t.Y) <= PenReachPx;

    /// <summary>
    /// Junto a un comedero con comida, come una porción (como una comida: puede quedar digiriendo), si le cabe entera: casi
    /// lleno, espera (si no, desperdiciaba una porción por tick).
    /// </summary>
    void EatFeed(Creature c)
    {
        double calories = PenCfg.FeedCalories;
        if (c.Needs[Need.Food] > 1 - calories) return;
        if (!InPen(c) || NearestFeeder(c) is not { } f || Map.LoopDistance(c.X, c.Y, f.X, f.Y) > PenReachPx) return;
        f.Feed--;
        c.Needs[Need.Food] = Math.Min(1, c.Needs[Need.Food] + calories);
        c.LastMealTick = Tick;
        c.Meals++;
        double digest = c.Def.Config.DigestDays;
        if (digest > 0) c.DigestUntil = Tick + (long)Math.Round(digest * calories * Config.World.TicksPerDay);
    }

    // ------------------------------------------------------------------ parejas

    /// <summary>¿Por qué no se puede emparejar a <paramref name="a"/> con <paramref name="b"/>? Null = sí se puede.</summary>
    public string? PairProblem(Creature a, Creature b)
    {
        if (!HasPens) return "Primero haz un corral.";
        if (a == b) return "Es el mismo animal.";
        if (a.IsPlant || b.IsPlant || a.Species != b.Species) return "Tienen que ser de la misma especie.";
        if (a.Dead || b.Dead || a.Captured || b.Captured || !InPen(a) || EnclosureId(a) != EnclosureId(b))
            return "Los dos tienen que estar en el mismo corral.";
        return null;
    }

    /// <summary>
    /// El jugador elige que <paramref name="a"/> y <paramref name="b"/> (en el mismo corral) sean pareja: dentro de un corral
    /// solo crían con su pareja, y quien no tiene no cría. Las parejas que tenían antes se deshacen. Se llama entre ticks.
    /// </summary>
    public void Pair(Creature a, Creature b)
    {
        if (PairProblem(a, b) is { } problem) throw new InvalidOperationException(problem);
        if (a.Partner == b) return;
        Unpair(a);
        Unpair(b);
        a.Partner = b;
        b.Partner = a;
    }

    /// <summary>Deshace la pareja de <paramref name="c"/> (si tiene): ninguno de los dos cría en un corral.</summary>
    public void Unpair(Creature c)
    {
        if (c.Partner is not { } p) return;
        p.Partner = null;
        c.Partner = null;
    }

    /// <summary>
    /// ¿Puede criar? Afuera, sí; en un corral, solo si su pareja también está ahí, el corral no está lleno y tiene la comida
    /// que pide pen.breedMinFood.
    /// </summary>
    bool CanBreedInPen(Creature c) =>
        EnclosureId(c) is not (int id and > 0) ||
        (!enclosures[id - 1].Full && PartnerHere(c) && c.Needs[Need.Food] >= PenCfg.BreedMinFood);

    /// <summary>¿Su pareja está en su mismo corral (viva y no la lleva el jugador)?</summary>
    bool PartnerHere(Creature c) =>
        c.Partner is { Dead: false, Captured: false } p && EnclosureId(p) is int id and > 0 && id == EnclosureId(c);

    // ------------------------------------------------------------------ construcciones

    /// <summary>¿Hay una construcción en (x, y)?</summary>
    public bool IsBuilt(double x, double y)
    {
        if (built == null) return false;
        var (tx, ty) = Map.TileOf(x, y);
        return built[tx, ty];
    }

    /// <summary>Por qué no se puede construir en las casillas [tx, tx + w) × [ty, ty + h), o null si se puede (en tierra).</summary>
    public string? BuildProblem(int tx, int ty, int w, int h)
    {
        double t = Map.TileSize;
        const int samples = 4; // por lado de cada casilla
        for (int i = 0; i < w * samples; i++)
            for (int j = 0; j < h * samples; j++)
                if (UnderWater(Map.Wrap((tx + (i + 0.5) / samples) * t), Map.Wrap((ty + (j + 0.5) / samples) * t)))
                    return "Hay agua ahí.";
        for (int i = 0; i < w; i++)
            for (int j = 0; j < h; j++)
                if (built != null && built[WrapTile(tx + i), WrapTile(ty + j)]) return "Ya hay una construcción ahí.";
        return null;
    }

    /// <summary>
    /// Pone una construcción (el granero) en las casillas [tx, tx + w) × [ty, ty + h): sus plantas, surcos, madrigueras y
    /// arbustos se sacan, los animales salen, y ahí ya no crece nada ni entra ningún animal. Entre ticks.
    /// </summary>
    public void Build(int tx, int ty, int w, int h)
    {
        if (BuildProblem(tx, ty, w, h) is { } problem) throw new InvalidOperationException(problem);
        int n = Map.Size;
        built ??= new bool[n, n];
        for (int i = 0; i < w; i++)
            for (int j = 0; j < h; j++)
                built[WrapTile(tx + i), WrapTile(ty + j)] = true;
        foreach (var plant in creatures.Where(c => c.IsPlant && IsBuilt(c.X, c.Y)).ToList()) TakePlant(plant);
        for (int i = 0; i < w; i++)
            for (int j = 0; j < h; j++)
                ClearFurrow(WrapTile(tx + i), WrapTile(ty + j));
        Settle(IsBuilt);
        FarmChanged();
    }

    // ------------------------------------------------------------------ el corral de antes (pruebas y --auto-pen)

    /// <summary>
    /// Por qué no se puede hacer el corral de <see cref="BuildPen"/> con centro en la casilla (tx, ty), o null si se puede:
    /// tiene que ser en tierra, sin construcciones.
    /// </summary>
    public string? PenProblem(int tx, int ty)
    {
        int side = PenCfg.SizeTiles;
        return BuildProblem(tx - side / 2, ty - side / 2, side, side) is { } problem
            ? problem == "Hay agua ahí." ? "Hay agua donde iría el corral." : "Hay una construcción donde iría el corral."
            : null;
    }

    /// <summary>
    /// Un corral cuadrado de pen.sizeTiles casillas de lado con centro en la casilla (tx, ty), con un comedero (con
    /// pen.startFeed porciones) y un bebedero junto al centro: lo que antes era el corral del juego. Gratis: para las pruebas
    /// y --auto-pen. Entre ticks.
    /// </summary>
    public Enclosure BuildPen(int tx, int ty)
    {
        if (PenProblem(tx, ty) is { } problem) throw new InvalidOperationException(problem);
        var cfg = PenCfg;
        int side = cfg.SizeTiles, x0 = tx - side / 2, y0 = ty - side / 2;
        for (int i = 0; i < side; i++)
        {
            foreach (var e in new[]
                     {
                         new FenceEdge(x0 + i, y0, false), new FenceEdge(x0 + i, y0 + side, false),
                         new FenceEdge(x0, y0 + i, true), new FenceEdge(x0 + side, y0 + i, true),
                     })
            {
                var edge = Normalize(e, this);
                if (!HasFence(edge)) SetFence(edge, true);
            }
        }
        FarmChanged();
        double t = Map.TileSize, cx = Map.Wrap((x0 + side / 2.0) * t), cy = Map.Wrap((y0 + side / 2.0) * t);
        PlaceFeeder(cx - 0.5 * t, cy, cfg.StartFeed);
        PlaceTrough(cx + 0.5 * t, cy);
        return EnclosureAt(cx, cy)!;
    }
}
