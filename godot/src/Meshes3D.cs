using Godot;

namespace UtopiaViewer;

/// <summary>
/// Las formas del juego en 3D, armadas con primitivas de Godot (esferas, cajas y cilindros, como el original en Processing).
/// Cada malla lleva colores por vértice: con <see cref="Material"/>, lo blanco toma el color de la instancia del MultiMesh
/// (el color del ser) y lo oscuro queda oscuro (ojos, narices).
/// Medidas: los animales miden 1 de largo y miran hacia +X; todas las formas tienen la base en y = 0.
/// </summary>
static class Meshes3D
{
    static readonly Color White = Colors.White;
    static readonly Color Black = new(0.03f, 0.03f, 0.03f);

    internal static readonly SphereMesh Sphere = new() { Radius = 0.5f, Height = 1, RadialSegments = 14, Rings = 7 };
    internal static readonly BoxMesh Box = new() { Size = Vector3.One };
    internal static readonly CylinderMesh Cylinder = new() { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 10, Rings = 1 };
    internal static readonly CylinderMesh Cone = new() { TopRadius = 0, BottomRadius = 0.5f, Height = 1, RadialSegments = 10, Rings = 1 };

    /// <summary>
    /// Material para estas mallas: el color por vértice (multiplicado por el de la instancia) es el color del objeto.
    /// Los colores están en sRGB, como en el resto del visor.
    /// </summary>
    public static readonly StandardMaterial3D Material = new()
    {
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
        Roughness = 0.85f,
    };

    /// <summary>Como <see cref="Material"/> pero sin luz ni sombra: marcas que se tienen que ver siempre igual (anillos, líneas).</summary>
    /// <summary>
    /// Como <see cref="Material"/>, con manchas (codominancia): en las partes de pelaje (UV.x = 1) pinta el color de
    /// INSTANCE_CUSTOM (rgb) con un ruido fijo en el cuerpo; su alfa es la semilla del dibujo (0 = sin manchas).
    /// </summary>
    public static readonly ShaderMaterial Spotted = new()
    {
        Shader = new Shader
        {
            Code = """
                shader_type spatial;

                varying vec3 body_pos;
                varying vec4 spot;

                vec3 to_linear(vec3 c) {
                    return mix(pow((c + vec3(0.055)) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045)));
                }

                float hash(vec3 p) {
                    p = fract(p * 0.3183099 + 0.1);
                    p *= 17.0;
                    return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
                }

                float noise(vec3 x) {
                    vec3 i = floor(x);
                    vec3 f = fract(x);
                    f = f * f * (3.0 - 2.0 * f);
                    return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
                               mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
                }

                void vertex() {
                    body_pos = VERTEX; // en el cuerpo: las manchas se mueven con el animal
                    spot = INSTANCE_CUSTOM;
                }

                void fragment() {
                    float mask = 0.0;
                    if (spot.a > 0.0 && UV.x > 0.5)
                        mask = smoothstep(0.50, 0.55, noise(body_pos * 7.0 + vec3(spot.a * 97.0)));
                    ALBEDO = mix(to_linear(COLOR.rgb), to_linear(spot.rgb), mask);
                    ROUGHNESS = 0.85;
                }
                """,
        },
    };

    public static readonly StandardMaterial3D Unshaded = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
    };

    /// <summary>Conejo (los que comen plantas): cuerpo redondo, orejas largas y cola blanca.</summary>
    public static ArrayMesh Rabbit() => new Builder()
        .Add(Sphere, T(new(-0.02f, 0.38f, 0), new(1.0f, 0.70f, 0.68f)), White, spots: true) // cuerpo
        .Add(Sphere, T(new(0.40f, 0.68f, 0), new(0.48f, 0.44f, 0.42f)), White, spots: true) // cabeza
        .Add(Sphere, T(new(0.30f, 1.02f, 0.10f), new(0.12f, 0.50f, 0.18f), Basis.FromEuler(new(0.18f, 0, 0.35f))), White, spots: true) // orejas
        .Add(Sphere, T(new(0.30f, 1.02f, -0.10f), new(0.12f, 0.50f, 0.18f), Basis.FromEuler(new(-0.18f, 0, 0.35f))), White, spots: true)
        .Add(Sphere, T(new(0.56f, 0.74f, 0.12f), new(0.09f, 0.09f, 0.09f)), Black) // ojos
        .Add(Sphere, T(new(0.56f, 0.74f, -0.12f), new(0.09f, 0.09f, 0.09f)), Black)
        .Add(Sphere, T(new(0.64f, 0.66f, 0), new(0.07f, 0.06f, 0.07f)), new Color(0.25f, 0.12f, 0.12f)) // nariz
        .Add(Sphere, T(new(-0.50f, 0.44f, 0), new(0.22f, 0.22f, 0.22f)), White, spots: true) // cola
        .Add(Sphere, T(new(0.28f, 0.04f, 0.12f), new(0.16f, 0.08f, 0.10f)), new Color(0.85f, 0.85f, 0.85f)) // patas
        .Add(Sphere, T(new(0.28f, 0.04f, -0.12f), new(0.16f, 0.08f, 0.10f)), new Color(0.85f, 0.85f, 0.85f))
        .Add(Sphere, T(new(-0.22f, 0.05f, 0.20f), new(0.34f, 0.10f, 0.14f)), new Color(0.85f, 0.85f, 0.85f))
        .Add(Sphere, T(new(-0.22f, 0.05f, -0.20f), new(0.34f, 0.10f, 0.14f)), new Color(0.85f, 0.85f, 0.85f))
        .Build();

    /// <summary>Depredador (los que comen animales): cuerpo largo sobre cuatro patas, hocico, orejas en punta y cola.</summary>
    public static ArrayMesh Predator()
    {
        var b = new Builder()
            .Add(Sphere, T(new(0, 0.55f, 0), new(0.95f, 0.42f, 0.40f)), White, spots: true) // cuerpo
            .Add(Sphere, T(new(0.50f, 0.78f, 0), new(0.36f, 0.32f, 0.32f)), White, spots: true) // cabeza
            .Add(Cone, T(new(0.74f, 0.74f, 0), new(0.18f, 0.30f, 0.18f), new Basis(Vector3.Back, -Mathf.Pi / 2)), new Color(0.9f, 0.9f, 0.9f)) // hocico
            .Add(Sphere, T(new(0.89f, 0.74f, 0), new(0.06f, 0.06f, 0.06f)), Black) // nariz
            .Add(Cone, T(new(0.45f, 0.98f, 0.09f), new(0.12f, 0.18f, 0.08f)), White, spots: true) // orejas
            .Add(Cone, T(new(0.45f, 0.98f, -0.09f), new(0.12f, 0.18f, 0.08f)), White, spots: true)
            .Add(Sphere, T(new(0.63f, 0.83f, 0.085f), new(0.06f, 0.06f, 0.06f)), Black) // ojos
            .Add(Sphere, T(new(0.63f, 0.83f, -0.085f), new(0.06f, 0.06f, 0.06f)), Black)
            .Add(Sphere, T(new(-0.62f, 0.60f, 0), new(0.55f, 0.16f, 0.16f), new Basis(Vector3.Back, 0.35f)), White, spots: true); // cola
        var leg = new Vector3(0.10f, 0.42f, 0.10f);
        var legColor = new Color(0.45f, 0.45f, 0.45f);
        foreach (float x in new[] { 0.28f, -0.28f })
            foreach (float z in new[] { 0.12f, -0.12f })
                b.Add(Box, T(new(x, 0.21f, z), leg), legColor);
        return b.Build();
    }

    /// <summary>Tallo de una planta, con dos hojas (mide 1 de alto; la flor va arriba).</summary>
    public static ArrayMesh Stem()
    {
        var green = new Color(0.30f, 0.52f, 0.22f);
        var leaf = new Color(0.36f, 0.62f, 0.26f);
        return new Builder()
            .Add(Cylinder, T(new(0, 0.5f, 0), new(0.07f, 1, 0.07f)), green)
            .Add(Sphere, T(new(0.14f, 0.38f, 0), new(0.32f, 0.05f, 0.14f), new Basis(Vector3.Back, 0.35f)), leaf)
            .Add(Sphere, T(new(-0.14f, 0.56f, 0), new(0.32f, 0.05f, 0.14f), new Basis(Vector3.Back, -0.35f)), leaf)
            .Build();
    }

    /// <summary>Flor: un centro y seis pétalos, del color del gen de la planta (mide 1 de ancho).</summary>
    public static ArrayMesh Flower()
    {
        var b = new Builder().Add(Sphere, T(new(0, 0, 0), new(0.42f, 0.32f, 0.42f)), new Color(0.72f, 0.72f, 0.72f));
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.Tau / 6;
            var rot = new Basis(Vector3.Up, -a) * new Basis(Vector3.Back, 0.28f);
            b.Add(Sphere, T(new(0.30f * Mathf.Cos(a), 0.02f, 0.30f * Mathf.Sin(a)), new(0.50f, 0.10f, 0.28f), rot), White);
        }
        return b.Build();
    }

    /// <summary>Un anillo plano de diámetro 1 en el suelo (centrado en el origen).</summary>
    public static ArrayMesh Ring() => new Builder()
        .Add(new TorusMesh { InnerRadius = 0.42f, OuterRadius = 0.5f, Rings = 40, RingSegments = 6 }, T(Vector3.Zero, new(1, 0.5f, 1)), White)
        .Build();

    /// <summary>Una caja de 1 × 1 × 1 centrada en el origen (líneas y marcas).</summary>
    public static ArrayMesh Cube() => new Builder().Add(Box, T(Vector3.Zero, Vector3.One), White).Build();

    /// <summary>Una esfera de diámetro 1 centrada en el origen (semillas, frutos y abrojos).</summary>
    public static ArrayMesh Ball() => new Builder().Add(Sphere, T(Vector3.Zero, Vector3.One), White).Build();

    /// <summary>Madriguera: un montículo de tierra con un hoyo oscuro (mide 1 de ancho).</summary>
    public static ArrayMesh Burrow() => new Builder()
        .Add(Sphere, T(Vector3.Zero, new(1, 0.30f, 1)), new Color(0.45f, 0.34f, 0.22f))
        .Add(Cylinder, T(new(0, 0.14f, 0), new(0.42f, 0.03f, 0.42f)), new Color(0.05f, 0.035f, 0.02f))
        .Build();

    /// <summary>Árbol del bosque: un tronco y una copa de pino en tres pisos (~1,9 de alto y ~1 de ancho).</summary>
    public static ArrayMesh Tree()
    {
        var bark = new Color(0.36f, 0.25f, 0.15f);
        var dark = new Color(0.13f, 0.32f, 0.14f);
        var mid = new Color(0.17f, 0.40f, 0.17f);
        return new Builder()
            .Add(Cylinder, T(new(0, 0.30f, 0), new(0.16f, 0.60f, 0.16f)), bark)
            .Add(Cone, T(new(0, 0.80f, 0), new(1.00f, 0.75f, 1.00f)), dark)
            .Add(Cone, T(new(0, 1.20f, 0), new(0.80f, 0.65f, 0.80f)), mid)
            .Add(Cone, T(new(0, 1.58f, 0), new(0.55f, 0.60f, 0.55f)), dark)
            .Build();
    }

    /// <summary>Arbusto: tres matas redondas (~1 de ancho y ~0,5 de alto).</summary>
    public static ArrayMesh Bush()
    {
        var leaf = new Color(0.30f, 0.52f, 0.20f);
        var dark = new Color(0.22f, 0.42f, 0.15f);
        return new Builder()
            .Add(Sphere, T(new(0, 0.22f, 0), new(0.70f, 0.50f, 0.70f)), leaf)
            .Add(Sphere, T(new(0.26f, 0.16f, 0.14f), new(0.48f, 0.36f, 0.48f)), dark)
            .Add(Sphere, T(new(-0.22f, 0.15f, -0.18f), new(0.50f, 0.34f, 0.46f)), dark)
            .Build();
    }

    /// <summary>Cueva de hibernación: una roca grande (~1,8 de ancho y ~1 de alto) con la entrada oscura hacia +Z.</summary>
    public static ArrayMesh Cave()
    {
        var rock = new Color(0.46f, 0.44f, 0.42f);
        var light = new Color(0.55f, 0.53f, 0.50f);
        return new Builder()
            .Add(Sphere, T(new(0, 0.30f, 0), new(1.8f, 1.2f, 1.5f)), rock)
            .Add(Sphere, T(new(0.45f, 0.55f, -0.25f), new(0.9f, 0.8f, 0.8f)), light)
            .Add(Sphere, T(new(-0.55f, 0.35f, -0.2f), new(0.7f, 0.6f, 0.7f)), light)
            .Add(Sphere, T(new(0, 0.28f, 0.62f), new(0.55f, 0.50f, 0.30f)), new Color(0.04f, 0.04f, 0.05f)) // la entrada
            .Build();
    }

    /// <summary>El jugador (mide ~1,2 de alto y mira hacia +X): sombrero de paja, camisa azul y un canasto a la espalda.</summary>
    public static ArrayMesh Player()
    {
        var skin = new Color(0.95f, 0.78f, 0.62f);
        var shirt = new Color(0.30f, 0.50f, 0.75f);
        var pants = new Color(0.25f, 0.22f, 0.30f);
        var straw = new Color(0.96f, 0.78f, 0.38f);
        return new Builder()
            .Add(Box, T(new(0, 0.21f, 0.09f), new(0.13f, 0.42f, 0.13f)), pants) // piernas
            .Add(Box, T(new(0, 0.21f, -0.09f), new(0.13f, 0.42f, 0.13f)), pants)
            .Add(Sphere, T(new(0, 0.64f, 0), new(0.32f, 0.50f, 0.40f)), shirt) // cuerpo
            .Add(Sphere, T(new(0.02f, 0.62f, 0.23f), new(0.11f, 0.42f, 0.11f)), shirt) // brazos
            .Add(Sphere, T(new(0.02f, 0.62f, -0.23f), new(0.11f, 0.42f, 0.11f)), shirt)
            .Add(Sphere, T(new(0, 1.0f, 0), new(0.28f, 0.28f, 0.28f)), skin) // cabeza
            .Add(Sphere, T(new(0.14f, 0.98f, 0), new(0.07f, 0.07f, 0.07f)), skin) // nariz
            .Add(Sphere, T(new(0.12f, 1.04f, 0.065f), new(0.045f, 0.045f, 0.045f)), Black) // ojos
            .Add(Sphere, T(new(0.12f, 1.04f, -0.065f), new(0.045f, 0.045f, 0.045f)), Black)
            .Add(Cylinder, T(new(0, 1.11f, 0), new(0.52f, 0.03f, 0.52f)), straw) // sombrero
            .Add(Cylinder, T(new(0, 1.18f, 0), new(0.27f, 0.14f, 0.27f)), straw)
            .Add(Box, T(new(-0.25f, 0.60f, 0), new(0.16f, 0.26f, 0.44f)), new Color(0.55f, 0.38f, 0.20f)) // canasto
            .Build();
    }

    /// <summary>
    /// La transformación que estira una caja de 1 × 1 × 1 (<see cref="Box"/>) de <paramref name="from"/> a
    /// <paramref name="to"/>, con sección <paramref name="height"/> × <paramref name="width"/>: travesaños y líneas.
    /// </summary>
    public static Transform3D Segment(Vector3 from, Vector3 to, float height, float width)
    {
        var d = to - from;
        float length = d.Length();
        var along = d / length;
        var side = along.Cross(Vector3.Up).Normalized();
        var up = side.Cross(along).Normalized();
        return new Transform3D(new Basis(along * length, up * height, side * width), (from + to) / 2);
    }

    internal static Transform3D T(Vector3 position, Vector3 scale, Basis? rotation = null) =>
        new((rotation ?? Basis.Identity) * Basis.FromScale(scale), position);

    /// <summary>Junta primitivas, cada una con su transformación y su color, en una sola malla.</summary>
    internal sealed class Builder
    {
        readonly List<Vector3> vertices = [];
        readonly List<Vector2> uvs = [];
        readonly List<Vector3> normals = [];
        readonly List<Color> colors = [];
        readonly List<int> indices = [];

        /// <param name="spots">Si esta parte puede tener manchas (pelaje: no ojos ni nariz); va en UV.x para <see cref="Spotted"/>.</param>
        public Builder Add(PrimitiveMesh mesh, Transform3D t, Color color, bool spots = false)
        {
            var arrays = mesh.GetMeshArrays();
            var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var idx = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            int start = vertices.Count;
            var normalBasis = t.Basis.Inverse().Transposed(); // con escala no uniforme, las normales van con la inversa
            for (int i = 0; i < v.Length; i++)
            {
                vertices.Add(t * v[i]);
                normals.Add((normalBasis * n[i]).Normalized());
                colors.Add(color);
                uvs.Add(new Vector2(spots ? 1 : 0, 0));
            }
            if (idx.Length == 0) idx = Enumerable.Range(0, v.Length).ToArray();
            foreach (int i in idx) indices.Add(start + i);
            return this;
        }

        public ArrayMesh Build()
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
