using Godot;

namespace UtopiaViewer;

/// <summary>
/// Muchas copias de una malla en una sola llamada de dibujo (un MultiMesh), cada una con su posición, giro (alrededor de la
/// vertical), escala y, opcionalmente, color. Se llena de nuevo en cada cuadro (Begin, Add, End) y se sube de una vez
/// (MultiMesh.Buffer).
/// </summary>
sealed class InstanceLayer3D
{
    readonly MultiMesh multimesh;
    readonly bool colors;
    readonly int stride;
    float[] buffer;
    int count;

    /// <param name="bounds">Dónde pueden estar las copias: el MultiMesh no calcula su caja, y fuera de ella no se dibuja.</param>
    /// <param name="material">Por defecto <see cref="Meshes3D.Material"/> (colores por vértice e instancia, con luz).</param>
    public InstanceLayer3D(Node3D parent, Mesh mesh, bool colors, Aabb bounds, bool shadows = true, Material? material = null)
    {
        this.colors = colors;
        stride = colors ? 16 : 12;
        buffer = new float[64 * stride];
        multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = colors,
            Mesh = mesh,
            CustomAabb = bounds,
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = multimesh,
            MaterialOverride = material ?? Meshes3D.Material,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    public void Begin() => count = 0;

    /// <summary>
    /// Una copia en (x, y, z), mirando hacia <paramref name="angle"/> (radianes, como Creature.Angle: 0 = +X, π/2 = +Z) y
    /// escalada por <paramref name="scale"/> en sus ejes (largo, alto, ancho).
    /// </summary>
    public void Add(float x, float y, float z, float angle, Vector3 scale, Color color)
    {
        if ((count + 1) * stride > buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
        int k = count * stride;
        // Filas de la matriz 3 × 4 (la base gira alrededor de Y: +X va a (cos, 0, sin)), como las guarda Godot.
        buffer[k] = scale.X * cos; buffer[k + 1] = 0; buffer[k + 2] = -scale.Z * sin; buffer[k + 3] = x;
        buffer[k + 4] = 0; buffer[k + 5] = scale.Y; buffer[k + 6] = 0; buffer[k + 7] = y;
        buffer[k + 8] = scale.X * sin; buffer[k + 9] = 0; buffer[k + 10] = scale.Z * cos; buffer[k + 11] = z;
        if (colors)
        {
            buffer[k + 12] = color.R; buffer[k + 13] = color.G; buffer[k + 14] = color.B; buffer[k + 15] = color.A;
        }
        count++;
    }

    public void Add(Vector3 at, float angle, Vector3 scale, Color color) => Add(at.X, at.Y, at.Z, angle, scale, color);

    /// <summary>Una copia con cualquier transformación (por ejemplo, inclinada como el terreno).</summary>
    public void Add(Transform3D t, Color color)
    {
        if ((count + 1) * stride > buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        int k = count * stride;
        var b = t.Basis;
        buffer[k] = b.Row0.X; buffer[k + 1] = b.Row0.Y; buffer[k + 2] = b.Row0.Z; buffer[k + 3] = t.Origin.X;
        buffer[k + 4] = b.Row1.X; buffer[k + 5] = b.Row1.Y; buffer[k + 6] = b.Row1.Z; buffer[k + 7] = t.Origin.Y;
        buffer[k + 8] = b.Row2.X; buffer[k + 9] = b.Row2.Y; buffer[k + 10] = b.Row2.Z; buffer[k + 11] = t.Origin.Z;
        if (colors)
        {
            buffer[k + 12] = color.R; buffer[k + 13] = color.G; buffer[k + 14] = color.B; buffer[k + 15] = color.A;
        }
        count++;
    }

    public void End()
    {
        int capacity = buffer.Length / stride;
        if (multimesh.InstanceCount != capacity) multimesh.InstanceCount = capacity;
        multimesh.Buffer = buffer;
        multimesh.VisibleInstanceCount = count;
    }
}
