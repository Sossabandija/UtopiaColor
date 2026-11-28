namespace UtopiaSim;

/// <summary>Clase de suelo de una casilla (world.fertility).</summary>
public enum Soil { Sterile, Cultivable, Fertile }

/// <summary>
/// La malla de suelo de world.fertility: un ruido periódico propio (manchas de unas 1/noiseFrequency casillas), cortado
/// para que, entre las casillas de tierra, una fracción exacta sea fértil, otra estéril y el resto cultivable. Las casillas
/// de agua usan los mismos cortes.
/// </summary>
internal static class SoilMap
{
    public static Soil[,] Generate(int size, FertilityConfig cfg, Rng rng, Func<int, int, bool> isLand)
    {
        var noise = new TileableNoise(rng);
        int period = Math.Max(1, (int)Math.Round(size * cfg.NoiseFrequency));
        double scale = (double)period / size;
        var values = new double[size, size];
        var land = new List<double>();
        var all = new List<double>();
        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y < size; y++)
            {
                double v = noise.Fbm((x + 0.5) * scale, (y + 0.5) * scale, period, cfg.NoiseOctaves, 0.5);
                values[x, y] = v;
                all.Add(v);
                if (isLand(x, y)) land.Add(v);
            }
        }
        var sorted = land.Count > 0 ? land : all;
        sorted.Sort();
        int sterileCount = (int)Math.Round(cfg.Sterile * sorted.Count);
        int fertileCount = (int)Math.Round(cfg.Fertile * sorted.Count);
        // Estéril: las sterileCount más bajas; fértil: las fertileCount más altas.
        double sterileBelow = sterileCount > 0 ? sterileCount < sorted.Count ? sorted[sterileCount] : double.PositiveInfinity : double.NegativeInfinity;
        double fertileFrom = fertileCount > 0 ? sorted[Math.Max(0, sorted.Count - fertileCount)] : double.PositiveInfinity;

        var soil = new Soil[size, size];
        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y < size; y++)
            {
                double v = values[x, y];
                soil[x, y] = v >= fertileFrom ? Soil.Fertile : v < sterileBelow ? Soil.Sterile : Soil.Cultivable;
            }
        }
        return soil;
    }
}
