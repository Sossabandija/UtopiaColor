using System.Runtime.InteropServices;

namespace UtopiaSim;

/// <summary>
/// Reparte a los seres en celdas por especie, para que buscar "el más cercano" no tenga que revisar a todos. Se pone al día
/// al inicio de cada tick (<see cref="Update"/>); como en la fase de decisiones nadie se mueve, las búsquedas dan exactamente
/// el mismo resultado que revisar a todos.
/// <para>
/// Cada (especie, celda) es un tramo de un solo arreglo, con sus seres en el mismo orden relativo que en la lista de seres
/// y con espacio de sobra al final. Las plantas plantadas no se mueven más, así que al ponerla al día no se las mira: solo
/// cambian de tramo los que pasaron a otra celda, nacieron o murieron (con juego.json, unos 20 de ~3.100 por tick). Para
/// eso guarda, por cada ser de la lista y en su orden, su (especie, celda) y si está fijo (con su turno: ver
/// <see cref="PlantTurns"/>). Si la lista cambia de otra forma
/// que con nacimientos al final y muertes (<see cref="RemoveDead"/>), la simulación avisa (<see cref="Invalidate"/>) y la
/// próxima vez se arma entera (<see cref="Rebuild"/>). Con juego.json, en la primera noche de la jornada, ponerla al día
/// cuesta ~7 µs por tick; armarla entera costaba ~28 en un hilo y ~18 repartida con los ayudantes.
/// </para>
/// </summary>
internal sealed class SpatialGrid
{
    /// <summary>Espacio de sobra al final de cada tramo con alguien, al armarla entera.</summary>
    const int Slack = 2;

    readonly int n;
    readonly double cellSize;
    // Por (especie, celda) = especie · CellCount + celda: dónde empieza su tramo, cuántos tiene y cuántos le caben.
    readonly int[] cellStart, cellLength, cellCapacity;
    Creature[] pool = [];
    int poolUsed; // hasta dónde hay tramos en pool; lo que sigue está libre
    // Por cada ser de la lista, en su orden: su (especie, celda), o −1 si estaba muerto, y si es una planta plantada (no se
    // mueve más): 0 si no, y si sí, 1 + su turno (ver PlantTurns). Valen para los primeros `built`: los que se agregaron a
    // la lista después todavía no están en la grilla.
    int[] bucketOf = [];
    byte[] turnOf = [];
    int built;
    bool valid; // ¿siguen bucketOf y turnOf en el orden de la lista? Si no, la próxima vez se arma entera.
    int plantTurns = 1;
    // Los que murieron desde la última vez que se sacaron los muertos, y el menor ListOrder entre ellos.
    int deadPending;
    long firstDeadOrder = long.MaxValue;
    int[]? burrCounts;
    int[]? fixedBurrs; // con abrojos: por (especie, celda), cuántas plantas fijas tienen abrojos

    public SpatialGrid(double worldWidth, int cellsPerSide, int speciesCount)
    {
        n = cellsPerSide;
        cellSize = worldWidth / n;
        int buckets = speciesCount * n * n;
        cellStart = new int[buckets];
        cellLength = new int[buckets];
        cellCapacity = new int[buckets];
    }

    /// <summary>
    /// Si no es null, al ponerse al día la grilla cuenta aquí cuántos seres con abrojos (Burrs > 0) hay en cada (especie,
    /// celda) y anota en cada uno su GridBucket. Durante el tick es una cota: al pegarse un abrojo no se descuenta, al salir
    /// uno se suma.
    /// </summary>
    public int[]? BurrCounts
    {
        get => burrCounts;
        set
        {
            burrCounts = value;
            fixedBurrs = value == null ? null : new int[value.Length];
            valid = false;
        }
    }

    /// <summary>
    /// world.plantUpdateEvery (de 1 a 255): el turno de cada planta fija es su Id módulo esto, y en el tick t le toca a las
    /// de turno (−t) módulo esto. La física se salta a las demás sin mirarlas (<see cref="TurnOfEach"/>).
    /// </summary>
    public int PlantTurns
    {
        get => plantTurns;
        set
        {
            if (value is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(value), value, "de 1 a 255");
            plantTurns = value;
            valid = false;
        }
    }

    /// <summary>Cuántas (especie, celda) hay: el largo de <see cref="BurrCounts"/>.</summary>
    public int BucketCount => cellStart.Length;

    /// <summary>Cuántas veces se armó entera y cuántas se puso al día sin armarla (para los tests).</summary>
    public long Rebuilds { get; private set; }
    public long Updates { get; private set; }

    /// <summary>
    /// La lista de seres cambió de otra forma que con nacimientos al final y muertes (alguien salió o volvió al mundo, o se
    /// murió entre ticks): la próxima vez se arma entera.
    /// </summary>
    public void Invalidate() => valid = false;

    /// <summary>Pone la grilla al día con las posiciones de ahora (entera, si hace falta: ver <see cref="Invalidate"/>).</summary>
    public void Update(List<Creature> creatures)
    {
        if (!valid)
        {
            Rebuild(creatures);
            return;
        }
        Updates++;
        int count = creatures.Count, cellCount = n * n, old = built;
        Reserve(count, keep: true);
        var list = CollectionsMarshal.AsSpan(creatures);
        var burrs = burrCounts;
        if (burrs != null) Array.Copy(fixedBurrs!, burrs, burrs.Length);
        int[] buckets = bucketOf;
        byte[] turns = turnOf;
        for (int i = 0; i < count; i++)
        {
            if (i < old && turns[i] != 0) continue; // una planta plantada sigue donde estaba: ni se la mira
            var c = list[i];
            int was = i < old ? buckets[i] : -1, b = -1;
            byte turn = 0;
            if (!c.Dead)
            {
                b = c.Species * cellCount + CellCoord(c.X) * n + CellCoord(c.Y);
                if (c.IsPlant && c.Landed)
                {
                    c.GridFixed = true;
                    turn = TurnOf(c);
                }
                if (burrs != null) NoteBurrs(c, b, turn != 0, burrs);
            }
            turns[i] = turn;
            if (b != was)
            {
                if (was >= 0) Take(was, c);
                if (b >= 0) Put(b, c);
            }
            buckets[i] = b;
        }
        built = count;
    }

    /// <summary>Arma la grilla entera con la lista de ahora.</summary>
    public void Rebuild(List<Creature> creatures)
    {
        Rebuilds++;
        int count = creatures.Count, cellCount = n * n, buckets = cellStart.Length;
        Reserve(count, keep: false);
        var list = CollectionsMarshal.AsSpan(creatures);
        var burrs = burrCounts;
        if (burrs != null)
        {
            Array.Clear(burrs);
            Array.Clear(fixedBurrs!);
        }
        Array.Clear(cellLength);
        for (int i = 0; i < count; i++)
        {
            var c = list[i];
            int b = -1;
            byte turn = 0;
            if (!c.Dead)
            {
                b = c.Species * cellCount + CellCoord(c.X) * n + CellCoord(c.Y);
                if (c.IsPlant && c.Landed) turn = TurnOf(c);
                if (burrs != null) NoteBurrs(c, b, turn != 0, burrs);
                cellLength[b]++;
            }
            bucketOf[i] = b;
            turnOf[i] = turn;
            c.GridFixed = turn != 0;
        }
        // Los tramos seguidos, en orden de (especie, celda) y cada uno con espacio de sobra; después cada ser en el suyo, en
        // el orden de la lista.
        int size = 0;
        for (int b = 0; b < buckets; b++) size += CapacityFor(cellLength[b]);
        if (pool.Length < size + size / 2) pool = new Creature[size + size / 2];
        else Array.Clear(pool, 0, poolUsed);
        int at = 0;
        for (int b = 0; b < buckets; b++)
        {
            cellStart[b] = at;
            cellCapacity[b] = CapacityFor(cellLength[b]);
            at += cellCapacity[b];
            cellLength[b] = 0; // se vuelven a contar al ponerlos
        }
        poolUsed = at;
        for (int i = 0; i < count; i++)
        {
            int b = bucketOf[i];
            if (b >= 0) pool[cellStart[b] + cellLength[b]++] = list[i];
        }
        built = count;
        valid = true;
    }

    /// <summary>
    /// Saca de la lista a los muertos, y de sus celdas a los que estaban en la grilla. Los demás quedan en el mismo orden, y
    /// la grilla sigue sabiendo dónde está cada uno. Si nadie murió (<see cref="Died"/>), no hace nada; si no, empieza a
    /// buscarlos desde el que murió primero en la lista, sin mirar a los de antes: la lista está siempre en el orden de
    /// ListOrder (cada uno entra al final con uno mayor).
    /// </summary>
    public void RemoveDead(List<Creature> creatures)
    {
        if (deadPending == 0) return;
        long firstOrder = firstDeadOrder;
        deadPending = 0;
        firstDeadOrder = long.MaxValue;
        var list = CollectionsMarshal.AsSpan(creatures);
        int first = FirstWithOrder(list, firstOrder);
        while (first < list.Length && !list[first].Dead) first++;
        if (first == list.Length) return; // murieron fuera de la lista (atrapados o sacados)
        int w = first, kept = Math.Min(first, built);
        for (int i = first; i < list.Length; i++)
        {
            var c = list[i];
            if (c.Dead)
            {
                if (valid && i < built && bucketOf[i] >= 0) Take(bucketOf[i], c);
                continue;
            }
            if (i < built)
            {
                bucketOf[w] = bucketOf[i];
                turnOf[w] = turnOf[i];
                kept++;
            }
            list[w++] = c;
        }
        list[w..].Clear(); // no retener a los muertos
        CollectionsMarshal.SetCount(creatures, w);
        built = kept;
    }

    /// <summary>El primero de la lista con ListOrder de a lo menos <paramref name="order"/> (o el largo, si no hay).</summary>
    static int FirstWithOrder(ReadOnlySpan<Creature> list, long order)
    {
        int lo = 0, hi = list.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (list[mid].ListOrder < order) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>
    /// Murió <paramref name="c"/>: la próxima vez <see cref="RemoveDead"/> lo saca de la lista, y si era una planta fija con
    /// abrojos, sus abrojos dejan de contarse.
    /// </summary>
    public void Died(Creature c)
    {
        deadPending++;
        if (c.ListOrder < firstDeadOrder) firstDeadOrder = c.ListOrder;
        if (c.GridFixed && c.Burrs > 0 && fixedBurrs != null) fixedBurrs[c.GridBucket]--;
        c.GridFixed = false;
    }

    /// <summary>Cambiaron los abrojos de <paramref name="plant"/>, que antes tenía <paramref name="before"/>.</summary>
    public void BurrsChanged(Creature plant, int before)
    {
        if (!plant.GridFixed || fixedBurrs == null) return;
        if (before == 0 && plant.Burrs > 0) fixedBurrs[plant.GridBucket]++;
        else if (before > 0 && plant.Burrs == 0) fixedBurrs[plant.GridBucket]--;
    }

    byte TurnOf(Creature c) => (byte)(1 + c.Id % plantTurns);

    void NoteBurrs(Creature c, int b, bool fixd, int[] burrs)
    {
        if (c.GridBucket != b) c.GridBucket = b; // si no cambió, no la escribe (así no lo saca de otro caché)
        if (c.Burrs <= 0) return;
        burrs[b]++;
        if (fixd) fixedBurrs![b]++;
    }

    void Reserve(int count, bool keep)
    {
        if (bucketOf.Length >= count) return;
        if (keep)
        {
            Array.Resize(ref bucketOf, count * 2);
            Array.Resize(ref turnOf, count * 2);
        }
        else
        {
            bucketOf = new int[count * 2];
            turnOf = new byte[count * 2];
        }
    }

    static int CapacityFor(int length) => length == 0 ? 0 : length + Slack;

    /// <summary>Pone a <paramref name="c"/> en el tramo <paramref name="b"/>, en su lugar según el orden de la lista.</summary>
    void Put(int b, Creature c)
    {
        int length = cellLength[b];
        if (length == cellCapacity[b]) Grow(b);
        var items = pool;
        int first = cellStart[b], k = first + length;
        long order = c.ListOrder;
        for (; k > first && items[k - 1].ListOrder > order; k--) items[k] = items[k - 1];
        items[k] = c;
        cellLength[b] = length + 1;
    }

    /// <summary>Saca a <paramref name="c"/> del tramo <paramref name="b"/>; los que siguen se corren uno.</summary>
    void Take(int b, Creature c)
    {
        int first = cellStart[b], last = first + cellLength[b] - 1;
        int k = Array.IndexOf(pool, c, first, last - first + 1);
        if (k < 0) throw new InvalidOperationException($"{c} no estaba en su celda de la grilla.");
        Array.Copy(pool, k + 1, pool, k, last - k);
        pool[last] = null!;
        cellLength[b]--;
    }

    /// <summary>El tramo <paramref name="b"/> está lleno: pasa al final, con el doble de espacio (si no cabe, se rearman todos).</summary>
    void Grow(int b)
    {
        int length = cellLength[b], capacity = Math.Max(4, 2 * length);
        if (poolUsed + capacity > pool.Length)
        {
            Relay(b);
            return;
        }
        Array.Copy(pool, cellStart[b], pool, poolUsed, length);
        Array.Clear(pool, cellStart[b], length);
        cellStart[b] = poolUsed;
        cellCapacity[b] = capacity;
        poolUsed += capacity;
    }

    /// <summary>Vuelve a poner los tramos seguidos en un arreglo nuevo, cada uno con espacio de sobra (y uno más en <paramref name="growing"/>).</summary>
    void Relay(int growing)
    {
        int buckets = cellStart.Length, size = 0;
        for (int b = 0; b < buckets; b++) size += CapacityFor(cellLength[b] + (b == growing ? 1 : 0));
        var fresh = new Creature[size + size / 2];
        int at = 0;
        for (int b = 0; b < buckets; b++)
        {
            int length = cellLength[b];
            if (length > 0) Array.Copy(pool, cellStart[b], fresh, at, length);
            cellStart[b] = at;
            cellCapacity[b] = CapacityFor(length + (b == growing ? 1 : 0));
            at += cellCapacity[b];
        }
        pool = fresh;
        poolUsed = at;
    }

    /// <summary>
    /// Para los tests: lanza si la grilla no quedó igual que armándola entera en otra (las celdas con los seres en el mismo
    /// orden, la celda de cada ser, cuáles están fijos y con qué turno, y los abrojos), o si la lista no está en el orden de
    /// ListOrder. Justo después de <see cref="Update"/>.
    /// </summary>
    internal void CheckSameAsRebuilt(List<Creature> creatures)
    {
        for (int i = 0; i < built; i++) // antes de que la otra grilla se lo anote
        {
            var c = creatures[i];
            if ((turnOf[i] != 0) != c.GridFixed || (burrCounts != null && bucketOf[i] >= 0 && c.GridBucket != bucketOf[i]))
                throw new InvalidOperationException($"La grilla no le anotó bien su celda al ser {i} ({c}).");
            if (i > 0 && creatures[i - 1].ListOrder >= c.ListOrder)
                throw new InvalidOperationException($"La lista no está en el orden de ListOrder en el ser {i} ({c}).");
        }
        var whole = new SpatialGrid(cellSize * n, n, cellStart.Length / (n * n)) { PlantTurns = plantTurns };
        if (burrCounts != null) whole.BurrCounts = new int[burrCounts.Length];
        whole.Rebuild(creatures);
        bool same = built == whole.built && BucketOfEach.SequenceEqual(whole.BucketOfEach)
            && turnOf.AsSpan(0, built).SequenceEqual(whole.turnOf.AsSpan(0, built))
            && (burrCounts == null
                || (burrCounts.AsSpan().SequenceEqual(whole.burrCounts) && fixedBurrs.AsSpan().SequenceEqual(whole.fixedBurrs)));
        for (int b = 0; same && b < cellStart.Length; b++)
            same = Cell(b).SequenceEqual(whole.Cell(b));
        if (!same) throw new InvalidOperationException("La grilla puesta al día no quedó igual que armándola entera.");
    }

    /// <summary>
    /// De cada ser de la lista de la última vez que se puso al día, en su orden: su (especie, celda), como especie ·
    /// CellCount + celda, o −1 si estaba muerto. Sirve para encontrar a algunos sin tocar a cada uno.
    /// </summary>
    public ReadOnlySpan<int> BucketOfEach => new(bucketOf, 0, built);

    /// <summary>
    /// De cada ser de la lista de la última vez que se puso al día, en su orden: 0 si no era una planta fija, y si lo era,
    /// 1 + su turno (<see cref="PlantTurns"/>).
    /// </summary>
    public ReadOnlySpan<byte> TurnOfEach => new(turnOf, 0, built);

    public ReadOnlySpan<Creature> Cell(int species, int index) => Cell(species * n * n + index);

    ReadOnlySpan<Creature> Cell(int b) => new(pool, cellStart[b], cellLength[b]);

    public double CellSize => cellSize;

    public int CellCount => n * n;

    /// <summary>
    /// Cuántos anillos de celdas alrededor hay que revisar para cubrir <paramref name="radius"/>,
    /// o -1 si el radio cubre el mundo entero (entonces hay que revisar todas las celdas una vez).
    /// </summary>
    public int RingsFor(double radius)
    {
        int k = (int)Math.Ceiling(radius / cellSize);
        return 2 * k + 1 >= n ? -1 : k;
    }

    /// <summary>
    /// Celdas a exactamente <paramref name="ring"/> celdas de distancia (en anillo cuadrado) de la celda de (x, y).
    /// Todo ser en el anillo r está al menos a (r − 1)·CellSize de (x, y).
    /// </summary>
    public void CollectRing(double x, double y, int ring, List<int> output)
    {
        output.Clear();
        int cx = CellCoord(x), cy = CellCoord(y);
        if (ring == 0)
        {
            output.Add(cx * n + cy);
            return;
        }
        for (int d = -ring; d <= ring; d++)
        {
            output.Add(MathUtil.Mod(cx + d, n) * n + MathUtil.Mod(cy - ring, n));
            output.Add(MathUtil.Mod(cx + d, n) * n + MathUtil.Mod(cy + ring, n));
        }
        for (int d = -ring + 1; d <= ring - 1; d++)
        {
            output.Add(MathUtil.Mod(cx - ring, n) * n + MathUtil.Mod(cy + d, n));
            output.Add(MathUtil.Mod(cx + ring, n) * n + MathUtil.Mod(cy + d, n));
        }
    }

    /// <summary>
    /// Celdas que tocan el cuadrado de lado 2·<paramref name="radius"/> centrado en (x, y), sobre el toro.
    /// Con un radio menor que una celda son de 1 a 4: sirve para "¿qué toco?" sin revisar anillos completos.
    /// </summary>
    public void CollectOverlapping(double x, double y, double radius, List<int> output)
    {
        output.Clear();
        int x0 = (int)Math.Floor((x - radius) / cellSize), x1 = (int)Math.Floor((x + radius) / cellSize);
        int y0 = (int)Math.Floor((y - radius) / cellSize), y1 = (int)Math.Floor((y + radius) / cellSize);
        for (int i = x0; i <= x1; i++)
        {
            for (int j = y0; j <= y1; j++)
            {
                int index = MathUtil.Mod(i, n) * n + MathUtil.Mod(j, n);
                if (!output.Contains(index)) output.Add(index);
            }
        }
    }

    /// <summary>
    /// Lo mismo, en el mismo orden, en <paramref name="output"/>: devuelve cuántas celdas anotó, o -1 si no caben. No usa
    /// nada compartido, así que sirve en otro hilo.
    /// </summary>
    public int CollectOverlapping(double x, double y, double radius, Span<int> output)
    {
        int count = 0;
        int x0 = (int)Math.Floor((x - radius) / cellSize), x1 = (int)Math.Floor((x + radius) / cellSize);
        int y0 = (int)Math.Floor((y - radius) / cellSize), y1 = (int)Math.Floor((y + radius) / cellSize);
        for (int i = x0; i <= x1; i++)
        {
            for (int j = y0; j <= y1; j++)
            {
                int index = MathUtil.Mod(i, n) * n + MathUtil.Mod(j, n);
                if (output[..count].Contains(index)) continue;
                if (count == output.Length) return -1;
                output[count++] = index;
            }
        }
        return count;
    }

    int CellCoord(double v)
    {
        int i = (int)(v / cellSize);
        return i < 0 ? 0 : (i >= n ? n - 1 : i);
    }
}
