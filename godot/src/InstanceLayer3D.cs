using Godot;

namespace UtopiaViewer;

/// <summary>
/// Muchas copias de una malla en una sola llamada de dibujo (un MultiMesh), cada una con su posición, giro (alrededor de la
/// vertical), escala y, opcionalmente, color y un dato más (custom: con <see cref="Meshes3D.Spotted"/>, el color de las
/// manchas). Se llena de nuevo en cada cuadro (Begin, Add, End) y se sube de una vez (MultiMesh.Buffer).
/// </summary>
sealed class InstanceLayer3D
{
    readonly MultiMesh multimesh;
    readonly bool colors, custom;
    readonly int stride;
    float[] buffer;
    int count;

    /// <param name="bounds">Dónde pueden estar las copias: el MultiMesh no calcula su caja, y fuera de ella no se dibuja.</param>
    /// <param name="material">Por defecto <see cref="Meshes3D.Material"/> (colores por vértice e instancia, con luz).</param>
    /// <param name="custom">Si cada copia lleva un dato más (INSTANCE_CUSTOM en el shader).</param>
    public InstanceLayer3D(Node3D parent, Mesh mesh, bool colors, Aabb bounds, bool shadows = true, Material? material = null,
        bool custom = false)
    {
        this.colors = colors;
        this.custom = custom;
        stride = 12 + (colors ? 4 : 0) + (custom ? 4 : 0);
        buffer = new float[64 * stride];
        multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = colors,
            UseCustomData = custom,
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
    public void Add(float x, float y, float z, float angle, Vector3 scale, Color color, Color data = default)
    {
        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
        // La base gira alrededor de Y: +X va a (cos, 0, sin).
        Write(new Vector3(scale.X * cos, 0, -scale.Z * sin), new Vector3(0, scale.Y, 0), new Vector3(scale.X * sin, 0, scale.Z * cos),
            new Vector3(x, y, z), color, data);
    }

    public void Add(Vector3 at, float angle, Vector3 scale, Color color, Color data = default) =>
        Add(at.X, at.Y, at.Z, angle, scale, color, data);

    /// <summary>Una copia con cualquier transformación (por ejemplo, inclinada como el terreno).</summary>
    public void Add(Transform3D t, Color color, Color data = default) =>
        Write(t.Basis.Row0, t.Basis.Row1, t.Basis.Row2, t.Origin, color, data);

    /// <summary>Las filas de la matriz 3 × 4, el color y el dato, en el orden en que los guarda Godot.</summary>
    void Write(Vector3 row0, Vector3 row1, Vector3 row2, Vector3 origin, Color color, Color data)
    {
        if ((count + 1) * stride > buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        int k = count * stride;
        buffer[k] = row0.X; buffer[k + 1] = row0.Y; buffer[k + 2] = row0.Z; buffer[k + 3] = origin.X;
        buffer[k + 4] = row1.X; buffer[k + 5] = row1.Y; buffer[k + 6] = row1.Z; buffer[k + 7] = origin.Y;
        buffer[k + 8] = row2.X; buffer[k + 9] = row2.Y; buffer[k + 10] = row2.Z; buffer[k + 11] = origin.Z;
        k += 12;
        if (colors)
        {
            buffer[k] = color.R; buffer[k + 1] = color.G; buffer[k + 2] = color.B; buffer[k + 3] = color.A;
            k += 4;
        }
        if (custom)
        {
            buffer[k] = data.R; buffer[k + 1] = data.G; buffer[k + 2] = data.B; buffer[k + 3] = data.A;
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
