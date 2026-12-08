using Godot;

namespace UtopiaViewer;

/// <summary>
/// Muchas marcas 2D de la misma forma (<see cref="Square"/>, <see cref="Octagon"/> u otra malla de radio 1, que se puede
/// armar con <see cref="Build"/>, <see cref="Outline"/>, <see cref="Segment"/> y <see cref="Rings"/>), cada una con su
/// centro, su radio y su color, en una sola llamada de dibujo: un MultiMesh que se llena de nuevo en cada cuadro (Clear, Add) y se sube de una
/// vez (MultiMesh.Buffer) al dibujar (<see cref="Draw"/>, dentro de _Draw). Se pintan en el orden en que se agregaron.
///
/// Para dibujar miles de cosas por cuadro: DrawColoredPolygon, DrawCircle, DrawArc y DrawPolyline le piden a Godot un
/// buffer nuevo en la GPU en cada llamada. El mapa con "Ver todo" dibujaba así dos octágonos por animal (en el minimapa y
/// en el mapa grande) y caía a 16–28 fps; con MultiMesh, el cuadro tarda ~1 ms más que sin mapa. (DrawRect y DrawLine sin
/// suavizado no tienen ese problema.)
/// </summary>
sealed class MarkBatch2D
{
    /// <summary>La transformación 2D como la guarda Godot (x.x, y.x, 0, origen.x, x.y, y.y, 0, origen.y) y el color.</summary>
    const int Stride = 12;

    /// <summary>Cuadrado de lado 2 (de −1 a 1): con radio r, un cuadrado de lado 2r.</summary>
    public static readonly ArrayMesh Square = Build(
    [
        new(-1f, -1f), new(1f, -1f), new(1f, 1f),
        new(-1f, -1f), new(1f, 1f), new(-1f, 1f),
    ]);

    /// <summary>Octágono de radio 1 (los vértices sobre el círculo; el primero hacia +X).</summary>
    public static readonly ArrayMesh Octagon = Build(Fan(8));

    readonly MultiMesh multimesh;
    float[] buffer = new float[64 * Stride];
    int count;
    int capacity;

    public MarkBatch2D(Mesh shape)
    {
        multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            Mesh = shape,
            // Una caja enorme: así Godot no la recalcula con cada buffer ni deja de dibujar lo que queda fuera de ella.
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e5f, -1), new Vector3(2e5f, 2e5f, 2)),
        };
    }

    public void Clear() => count = 0;

    public void Add(Vector2 center, float radius, Color color)
    {
        if ((count + 1) * Stride > buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        int k = count * Stride;
        buffer[k] = radius; buffer[k + 1] = 0; buffer[k + 2] = 0; buffer[k + 3] = center.X;
        buffer[k + 4] = 0; buffer[k + 5] = radius; buffer[k + 6] = 0; buffer[k + 7] = center.Y;
        buffer[k + 8] = color.R; buffer[k + 9] = color.G; buffer[k + 10] = color.B; buffer[k + 11] = color.A;
        count++;
    }

    /// <summary>Dibuja lo agregado en <paramref name="canvas"/> (llamar desde su _Draw).</summary>
    public void Draw(CanvasItem canvas)
    {
        if (count == 0) return;
        if (capacity != buffer.Length / Stride)
        {
            capacity = buffer.Length / Stride;
            multimesh.InstanceCount = capacity;
        }
        multimesh.Buffer = buffer;
        multimesh.VisibleInstanceCount = count;
        canvas.DrawMultimesh(multimesh, null);
    }

    static Vector2[] Fan(int segments)
    {
        var v = new Vector2[segments * 3];
        for (int i = 0; i < segments; i++)
        {
            v[i * 3] = Vector2.Zero;
            v[i * 3 + 1] = Vector2.FromAngle(Mathf.Tau * i / segments);
            v[i * 3 + 2] = Vector2.FromAngle(Mathf.Tau * (i + 1) / segments);
        }
        return v;
    }

    /// <summary>Los vértices de un polígono regular de radio 1, el primero hacia +X (para un círculo, con muchos lados).</summary>
    public static Vector2[] Regular(int sides) =>
        Enumerable.Range(0, sides).Select(i => Vector2.FromAngle(Mathf.Tau * i / sides)).ToArray();

    /// <summary>
    /// Los triángulos del borde de un polígono convexo cerrado: una franja de ancho <paramref name="width"/> centrada en sus
    /// lados, con las esquinas en punta (como DrawPolyline o DrawRect sin relleno, pero sin pedirle un buffer a la GPU).
    /// </summary>
    public static Vector2[] Outline(Vector2[] polygon, float width)
    {
        int n = polygon.Length;
        var center = polygon.Aggregate(Vector2.Zero, (a, b) => a + b) / n;
        var outer = new Vector2[n];
        var inner = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            var p = polygon[i];
            var before = OutwardNormal(polygon[(i + n - 1) % n], p, center);
            var after = OutwardNormal(p, polygon[(i + 1) % n], center);
            var miter = (before + after) / (1 + before.Dot(after)); // a width/2 de los dos lados que se juntan aquí
            outer[i] = p + miter * width / 2;
            inner[i] = p - miter * width / 2;
        }
        var triangles = new Vector2[6 * n];
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            triangles[6 * i] = outer[i];
            triangles[6 * i + 1] = outer[j];
            triangles[6 * i + 2] = inner[j];
            triangles[6 * i + 3] = outer[i];
            triangles[6 * i + 4] = inner[j];
            triangles[6 * i + 5] = inner[i];
        }
        return triangles;
    }

    /// <summary>Los dos triángulos de una línea de <paramref name="a"/> a <paramref name="b"/>, sin puntas (como DrawLine).</summary>
    public static Vector2[] Segment(Vector2 a, Vector2 b, float width)
    {
        var side = (b - a).Normalized().Orthogonal() * width / 2;
        return [a + side, b + side, b - side, a + side, b - side, a - side];
    }

    static Vector2 OutwardNormal(Vector2 a, Vector2 b, Vector2 center)
    {
        var normal = (b - a).Normalized().Orthogonal();
        return normal.Dot((a + b) / 2 - center) < 0 ? -normal : normal;
    }

    /// <summary>
    /// Anillos de radio 1 suavizados en el borde (como DrawArc con antialiased), en una sola malla y cada uno encima del
    /// anterior: de ancho Width y color Color (que se multiplica por el de cada marca), con un borde de ancho
    /// <paramref name="feather"/> que se desvanece. Los anchos van en unidades del radio: con radio r px, el ancho en px / r.
    /// </summary>
    public static ArrayMesh Rings(int sides, float feather, params (float Width, Color Color)[] rings)
    {
        var unit = Regular(sides);
        var points = new List<Vector2>();
        var colors = new List<Color>();
        void Strip(float from, Color fromColor, float to, Color toColor)
        {
            for (int i = 0; i < sides; i++)
            {
                Vector2 a = unit[i], b = unit[(i + 1) % sides];
                points.AddRange([a * from, b * from, b * to, a * from, b * to, a * to]);
                colors.AddRange([fromColor, fromColor, toColor, fromColor, toColor, toColor]);
            }
        }
        foreach (var (width, color) in rings)
        {
            var clear = color with { A = 0 };
            float inner = 1 - width / 2, outer = 1 + width / 2;
            Strip(inner - feather, clear, inner, color);
            Strip(inner, color, outer, color);
            Strip(outer, color, outer + feather, clear);
        }
        return Build(points.ToArray(), colors.ToArray());
    }

    /// <summary>Una malla con estos triángulos (cada tres vértices, uno) y, si se dan, el color de cada vértice.</summary>
    public static ArrayMesh Build(Vector2[] triangles, Color[]? colors = null)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = triangles;
        if (colors != null) arrays[(int)Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
