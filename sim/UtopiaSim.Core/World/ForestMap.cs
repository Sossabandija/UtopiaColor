namespace UtopiaSim;

/// <summary>
/// Los bosques de world.forest: un ruido periódico propio (manchas de unas 1/noiseFrequency casillas), cortado para que
/// sea bosque exactamente la fracción fraction de las casillas de tierra (las de valor más alto). El agua nunca es bosque.
/// </summary>
internal static class ForestMap
{
    public static bool[,] Generate(int size, ForestConfig cfg, Rng rng, Func<int, int, bool> isLand)
    {
        var noise = new TileableNoise(rng);
        int period = Math.Max(1, (int)Math.Round(size * cfg.NoiseFrequency));
        double scale = (double)period / size;
        var values = new double[size, size];
        var land = new List<double>();
        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y < size; y++)
            {
                double v = noise.Fbm((x + 0.5) * scale, (y + 0.5) * scale, period, cfg.NoiseOctaves, 0.5);
                values[x, y] = v;
                if (isLand(x, y)) land.Add(v);
            }
        }
        land.Sort();
        int count = (int)Math.Round(cfg.Fraction * land.Count);
        double from = count > 0 ? land[land.Count - count] : double.PositiveInfinity;
        var forest = new bool[size, size];
        for (int x = 0; x < size; x++)
            for (int y = 0; y < size; y++)
                forest[x, y] = values[x, y] >= from && isLand(x, y);
        return forest;
    }
}
