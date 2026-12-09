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
        for (int b = 1; b < start.Length; b++) start[b] += start[b - 1];
        int total = start[^1];
        if (sorted.Length < total) sorted = new Creature[total * 2];
        Array.Copy(start, next, next.Length);
        for (int i = 0; i < count; i++)
            if (bucketOf[i] >= 0) sorted[next[bucketOf[i]]++] = creatures[i];
        if (used > total) Array.Clear(sorted, total, used - total); // no retener a los que ya no están
        used = total;
        built = count;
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
