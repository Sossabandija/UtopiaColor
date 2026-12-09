namespace UtopiaSim;

/// <summary>
/// Reparte a los seres en celdas por especie, para que buscar "el más cercano" no tenga que
/// revisar a todos. Se reconstruye al inicio de cada tick; como en la fase de decisiones nadie
/// se mueve, las búsquedas dan exactamente el mismo resultado que revisar a todos.
/// </summary>
internal sealed class SpatialGrid
{
    readonly int n;
    readonly double cellSize;
    // Todos los seres ordenados por (especie, celda) en un solo arreglo, en el mismo orden relativo que la lista de seres:
    // la celda k (= especie · celdas + celda) va de start[k] a start[k + 1]. Armarlo así (contar, acumular y repartir) es
    // más barato que vaciar y llenar una lista por celda en cada tick.
    readonly int[] start;
    readonly int[] next;
    Creature[] sorted = [];
    int used; // cuántos de sorted se usaron en el último Rebuild
    int[] bucketOf = [];
    int built; // cuántos seres tenía la lista en el último Rebuild

    public SpatialGrid(double worldWidth, int cellsPerSide, int speciesCount)
    {
        n = cellsPerSide;
        cellSize = worldWidth / n;
        start = new int[speciesCount * n * n + 1];
        next = new int[speciesCount * n * n];
    }

    /// <summary>Una vacía, del mismo tamaño (para <see cref="CheckSameAsSerial"/>).</summary>
    SpatialGrid(SpatialGrid like)
    {
        n = like.n;
        cellSize = like.cellSize;
        start = new int[like.start.Length];
        next = new int[like.next.Length];
        if (like.BurrCounts != null) BurrCounts = new int[like.BucketCount];
    }

    /// <summary>
    /// Si no es null, Rebuild cuenta aquí cuántos seres con abrojos (Burrs > 0) hay en cada (especie, celda) y anota en cada
    /// uno su GridBucket. Durante el tick es una cota: al pegarse un abrojo no se descuenta, al salir uno se suma.
    /// </summary>
    public int[]? BurrCounts;

    /// <summary>Cuántas (especie, celda) hay: el largo de <see cref="BurrCounts"/>.</summary>
    public int BucketCount => next.Length;

    public void Rebuild(List<Creature> creatures)
    {
        int count = creatures.Count, cellCount = n * n;
        if (bucketOf.Length < count) bucketOf = new int[count * 2];
        Array.Clear(start);
        var burrCounts = BurrCounts;
        if (burrCounts != null) Array.Clear(burrCounts);
        for (int i = 0; i < count; i++)
        {
            var c = creatures[i];
            if (c.Dead)
            {
                bucketOf[i] = -1;
                continue;
            }
            int b = c.Species * cellCount + CellCoord(c.X) * n + CellCoord(c.Y);
            bucketOf[i] = b;
            start[b + 1]++;
            if (burrCounts != null)
            {
                c.GridBucket = b;
                if (c.Burrs > 0) burrCounts[b]++;
            }
        }
        int total = Accumulate(start);
        if (sorted.Length < total) sorted = new Creature[total * 2];
        Array.Copy(start, next, next.Length);
        for (int i = 0; i < count; i++)
            if (bucketOf[i] >= 0) sorted[next[bucketOf[i]]++] = creatures[i];
        if (used > total) Array.Clear(sorted, total, used - total); // no retener a los que ya no están
        used = total;
        built = count;
    }

    // Para el Rebuild con ayudantes: trozos de la lista que se van tomando, la lista que se reparte, qué trozos de la
    // primera pasada están listos, el puesto de cada ser dentro de su (especie, celda) y, por hilo (0 = el de la
    // simulación), la (especie, celda) de cada ser con abrojos.
    const int LocateChunk = 256, PlaceChunk = 512;
    List<Creature> shared = [];
    int sharedCount, nextChunk, counted;
    int[] chunkDone = [];
    int[] rankOf = [];
    List<int>[] burrBuckets = [];
    Action<int>? locateWorker, placeWorker;

    /// <summary>
    /// Lo mismo que <see cref="Rebuild(List{Creature})"/>, repartido con <paramref name="helpers"/>. Primero, este hilo
    /// y los ayudantes van tomando trozos de la lista y le anotan a cada ser su (especie, celda); mientras, este hilo
    /// cuenta, en el orden de la lista y a medida que los trozos están, cuántos hay en cada celda y qué puesto tiene
    /// cada uno en la suya. Después, entre todos, ponen a cada uno en su lugar: donde empieza su celda más su puesto.
    /// Así queda todo en el mismo orden que en un solo hilo. Con juego.json, en la primera noche de la jornada baja de
    /// ~30 a ~15 µs por tick. Devuelve false si a los ayudantes los estaba usando otra simulación: entonces lo hizo
    /// todo este hilo.
    /// </summary>
    public bool Rebuild(List<Creature> creatures, HelperThreads helpers)
    {
        if (!helpers.TryAcquire())
        {
            Rebuild(creatures);
            return false;
        }
        int count = creatures.Count, chunks = (count + LocateChunk - 1) / LocateChunk;
        if (bucketOf.Length < count) bucketOf = new int[count * 2];
        if (rankOf.Length < bucketOf.Length) rankOf = new int[bucketOf.Length];
        if (chunkDone.Length < chunks) chunkDone = new int[chunks * 2];
        Array.Clear(chunkDone, 0, chunks);
        if (burrBuckets.Length != helpers.Count + 1)
            burrBuckets = Enumerable.Range(0, helpers.Count + 1).Select(_ => new List<int>()).ToArray();
        foreach (var list in burrBuckets) list.Clear(); // antes de despertarlos: uno que despierta tarde no borra nada
        Array.Clear(start);
        shared = creatures;
        sharedCount = count;
        nextChunk = -1;
        counted = 0;
        helpers.Start(locateWorker ??= helper => LocateChunks(burrBuckets[helper + 1], main: false));
        try
        {
            LocateChunks(burrBuckets[0], main: true);
        }
        finally
        {
            helpers.Finish(); // los trozos que faltan ya están (si un ayudante falló, lanza su error)
        }
        while (counted < chunks) CountChunk(counted++);

        int total = Accumulate(start);
        if (BurrCounts is { } burrCounts)
        {
            Array.Clear(burrCounts);
            foreach (var list in burrBuckets)
                foreach (int b in list) burrCounts[b]++;
        }
        if (sorted.Length < total) sorted = new Creature[total * 2];

        nextChunk = -1;
        bool together = helpers.TryAcquire(); // casi siempre: solo otra simulación se los pudo llevar entremedio
        if (together) helpers.Start(placeWorker ??= _ => PlaceChunks());
        try
        {
            PlaceChunks();
        }
        finally
        {
            if (together) helpers.Finish();
        }
        if (used > total) Array.Clear(sorted, total, used - total); // no retener a los que ya no están
        used = total;
        built = count;
        return true;
    }

    /// <summary>
    /// De cuántos hay en cada celda (los de la celda b, en counts[b + 1]) a dónde empieza cada una; devuelve el total.
    /// Con juego.json tarda ~1 µs por tick; dentro del Rebuild con ayudantes, que tiene try/finally, tardaba ~6.
    /// </summary>
    static int Accumulate(int[] counts)
    {
        int total = 0;
        for (int b = 1; b < counts.Length; b++)
        {
            total += counts[b];
            counts[b] = total;
        }
        return total;
    }

    /// <summary>
    /// Toma trozos de la lista hasta que no quedan y le anota a cada ser su (especie, celda). Si es el hilo de la
    /// simulación (<paramref name="main"/>), entre trozo y trozo cuenta los que ya están, en orden.
    /// </summary>
    void LocateChunks(List<int> burrs, bool main)
    {
        int chunks = (sharedCount + LocateChunk - 1) / LocateChunk;
        for (int k = Interlocked.Increment(ref nextChunk); k < chunks; k = Interlocked.Increment(ref nextChunk))
        {
            Locate(k, burrs);
            Volatile.Write(ref chunkDone[k], 1);
            if (main)
                while (counted < chunks && Volatile.Read(ref chunkDone[counted]) == 1) CountChunk(counted++);
        }
    }

    void Locate(int chunk, List<int> burrs)
    {
        var list = shared;
        int[] buckets = bucketOf;
        int cellCount = n * n, end = Math.Min(sharedCount, (chunk + 1) * LocateChunk);
        bool withBurrs = BurrCounts != null;
        for (int i = chunk * LocateChunk; i < end; i++)
        {
            var c = list[i];
            if (c.Dead)
            {
                buckets[i] = -1;
                continue;
            }
            int b = c.Species * cellCount + CellCoord(c.X) * n + CellCoord(c.Y);
            buckets[i] = b;
            if (withBurrs)
            {
                if (c.GridBucket != b) c.GridBucket = b; // si no cambió, no la escribe (así no lo saca de otro caché)
                if (c.Burrs > 0) burrs.Add(b);
            }
        }
    }

    /// <summary>
    /// Solo en el hilo de la simulación, y en orden: el puesto de un ser es cuántos de su celda hay antes en la lista.
    /// </summary>
    void CountChunk(int chunk)
    {
        int[] buckets = bucketOf, ranks = rankOf, counts = start;
        int end = Math.Min(sharedCount, (chunk + 1) * LocateChunk);
        for (int i = chunk * LocateChunk; i < end; i++)
        {
            int b = buckets[i];
            if (b >= 0) ranks[i] = counts[b + 1]++;
        }
    }

    void PlaceChunks()
    {
        var list = shared;
        var places = sorted;
        int[] buckets = bucketOf, ranks = rankOf, starts = start;
        int count = sharedCount, chunks = (count + PlaceChunk - 1) / PlaceChunk;
        for (int k = Interlocked.Increment(ref nextChunk); k < chunks; k = Interlocked.Increment(ref nextChunk))
        {
            int end = Math.Min(count, (k + 1) * PlaceChunk);
            for (int i = k * PlaceChunk; i < end; i++)
            {
                int b = buckets[i];
                if (b >= 0) places[starts[b] + ranks[i]] = list[i];
            }
        }
    }

    /// <summary>
    /// Para los tests: lanza si no quedó todo igual que con <see cref="Rebuild(List{Creature})"/>, que se corre aparte
    /// en otra grilla: las celdas (con los seres en el mismo orden), la celda de cada ser y los abrojos.
    /// </summary>
    internal void CheckSameAsSerial(List<Creature> creatures)
    {
        if (BurrCounts != null) // antes de que la otra grilla se las anote
            for (int i = 0; i < built; i++)
                if (bucketOf[i] >= 0 && creatures[i].GridBucket != bucketOf[i])
                    throw new InvalidOperationException($"La grilla repartida no le anotó su celda al ser {i}.");
        var serial = new SpatialGrid(this);
        serial.Rebuild(creatures);
        bool same = used == serial.used && start.AsSpan().SequenceEqual(serial.start)
            && BucketOfEach.SequenceEqual(serial.BucketOfEach)
            && (BurrCounts == null || BurrCounts.AsSpan().SequenceEqual(serial.BurrCounts!));
        for (int i = 0; same && i < sorted.Length; i++)
            same = ReferenceEquals(sorted[i], i < used ? serial.sorted[i] : null); // después de used, nadie
        if (!same) throw new InvalidOperationException("La grilla repartida no quedó igual que en un solo hilo.");
    }

    /// <summary>
    /// De cada ser de la lista del último Rebuild, en su orden: su (especie, celda), como especie · CellCount + celda, o −1
    /// si estaba muerto. Sirve para encontrar a algunos sin tocar a cada uno.
    /// </summary>
    public ReadOnlySpan<int> BucketOfEach => new(bucketOf, 0, built);

    public ReadOnlySpan<Creature> Cell(int species, int index)
    {
        int b = species * n * n + index;
        return new ReadOnlySpan<Creature>(sorted, start[b], start[b + 1] - start[b]);
    }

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
