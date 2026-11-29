using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// Los árboles de los bosques (world.forest). En la simulación el bosque es solo qué casillas lo son; los árboles son del
/// dibujo: uno o dos por casilla de bosque (un tercio con dos), en lugares fijos que salen de la casilla (siempre los mismos
/// para el mismo mapa). Los usan el mundo 2D (<see cref="WorldView"/>) y el 3D (<see cref="World3D"/>).
/// </summary>
static class ForestDecor
{
    /// <summary>Un árbol en (X, Y) (px), de tamaño Size (1 = normal) y girado Yaw (radianes).</summary>
    public readonly record struct Tree(double X, double Y, float Size, float Yaw);

    public static List<Tree> Trees(Simulation sim)
    {
        var trees = new List<Tree>();
        if (!sim.HasForest) return trees;
        double t = sim.Map.TileSize;
        for (int tx = 0; tx < sim.Map.Size; tx++)
        {
            for (int ty = 0; ty < sim.Map.Size; ty++)
            {
                if (!sim.IsForestTile(tx, ty)) continue;
                uint h = Hash((uint)tx, (uint)ty);
                int n = h % 3 == 0 ? 2 : 1; // un tercio con dos
                for (int k = 0; k < n; k++)
                {
                    h = Hash(h, (uint)k);
                    // Cada árbol en su mitad de la casilla, para que no se encimen.
                    double fx = (k + Unit(h)) / n, fy = 0.15 + 0.7 * Unit(Hash(h, 7));
                    double x = (tx + (k % 2 == 0 ? fx : fy)) * t, y = (ty + (k % 2 == 0 ? fy : fx)) * t;
                    if (sim.UnderWater(x, y)) continue;
                    trees.Add(new Tree(x, y, 0.75f + 0.35f * (float)Unit(Hash(h, 11)), (float)(Unit(Hash(h, 13)) * Math.Tau)));
                }
            }
        }
        return trees;
    }

    static double Unit(uint h) => (h & 0xFFFFFF) / (double)0x1000000;

    static uint Hash(uint a, uint b)
    {
        uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        h *= 0x297A2D39u;
        h ^= h >> 15;
        return h;
    }
}
