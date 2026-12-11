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
    /// <summary>Un prisma de 1 × 1 × 1: un triángulo en XY (la punta arriba) estirado a lo largo de Z (los frontones del granero).</summary>
    internal static readonly PrismMesh Prism = new() { Size = Vector3.One };
    /// <summary>Un cilindro más angosto arriba (tallos).</summary>
    static readonly CylinderMesh Taper = new() { TopRadius = 0.3f, BottomRadius = 0.5f, Height = 1, RadialSegments = 8, Rings = 1 };
    static readonly SphereMesh SmallSphere = new() { Radius = 0.5f, Height = 1, RadialSegments = 8, Rings = 4 };

    // Verdes de las plantas (las partes que no llevan el color del gen).
    static readonly Color StemGreen = new(0.30f, 0.52f, 0.22f);
    static readonly Color LeafGreen = new(0.36f, 0.62f, 0.26f);
    static readonly Color LeafDark = new(0.25f, 0.49f, 0.19f);
    static readonly Color LeafLight = new(0.45f, 0.70f, 0.30f);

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
    /// INSTANCE_CUSTOM (rgb) con un ruido fijo en el cuerpo; su alfa es la semilla del dibujo (0 = sin manchas). Con el alfa
    /// del color de la instancia menor que 1, se desvanece con un tramado (un conejo escondido en un arbusto).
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
                    // Desvaneciéndose (alfa de la instancia menor que 1): descarta esa fracción de los píxeles con un tramado
                    // fijo en la pantalla, así sigue siendo opaco (sin ordenar transparencias).
                    if (COLOR.a < 0.999 && fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715)))) >= COLOR.a)
                        discard;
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

    /// <summary>
    /// Una hoja: un elipsoide plano de <paramref name="length"/> × <paramref name="width"/> que sale del eje vertical a la altura
    /// <paramref name="y"/>, hacia el ángulo <paramref name="yaw"/> (0 = +X, π/2 = +Z) y levantada <paramref name="lift"/> radianes.
    /// </summary>
    static Transform3D Leaf(float yaw, float lift, float length, float width, float y, float thickness = 0.04f)
    {
        var rot = new Basis(Vector3.Up, -yaw) * new Basis(Vector3.Back, lift);
        return T(new Vector3(0, y, 0) + rot * new Vector3(length / 2, 0, 0), new(length, thickness, width), rot);
    }

    /// <summary>Tallo de una planta, más delgado arriba, con tres hojas alternadas (mide 1 de alto; la flor va arriba).</summary>
    public static ArrayMesh Stem() => new Builder()
        .Add(Taper, T(new(0, 0.5f, 0), new(0.075f, 1, 0.075f)), StemGreen)
        .Add(Sphere, Leaf(0.0f, 0.45f, 0.38f, 0.15f, 0.26f), LeafGreen)
        .Add(Sphere, Leaf(2.4f, 0.40f, 0.34f, 0.14f, 0.45f), LeafDark)
        .Add(Sphere, Leaf(4.5f, 0.55f, 0.26f, 0.11f, 0.62f), LeafLight)
        .Build();

    /// <summary>
    /// Flor: ocho pétalos un poco levantados y un centro, del color del gen de la planta (el centro más oscuro), sobre un
    /// cáliz (mide 1 de ancho).
    /// </summary>
    public static ArrayMesh Flower()
    {
        var b = new Builder();
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Tau / 8;
            float lift = i % 2 == 0 ? 0.30f : 0.42f; // dos vueltas de pétalos
            var rot = new Basis(Vector3.Up, -a) * new Basis(Vector3.Back, lift);
            b.Add(Sphere, T(new(0.25f * Mathf.Cos(a), 0.03f + 0.02f * (i % 2), 0.25f * Mathf.Sin(a)), new(0.46f, 0.07f, 0.24f), rot), White);
        }
        b.Add(Sphere, T(new(0, 0.07f, 0), new(0.30f, 0.20f, 0.30f)), new Color(0.50f, 0.50f, 0.50f));
        for (int i = 0; i < 5; i++) // estambres
        {
            float a = i * Mathf.Tau / 5 + 0.3f;
            b.Add(SmallSphere, T(new(0.07f * Mathf.Cos(a), 0.15f, 0.07f * Mathf.Sin(a)), new(0.05f, 0.05f, 0.05f)), new Color(0.85f, 0.85f, 0.85f));
        }
        return b.Build();
    }

    // ------------------------------------------------------------------ plantas según cómo dispersan y su cosecha

    /// <summary>
    /// Mata de frutilla: cinco hojas de tres hojuelas en tallitos que salen del centro (mide ~1 de ancho y ~0,5 de alto). La
    /// flor y las frutillas van aparte (llevan color).
    /// </summary>
    public static ArrayMesh StrawberryLeaves()
    {
        var b = new Builder();
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5 + 0.3f;
            var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            var tip = dir * 0.26f + new Vector3(0, 0.32f + 0.05f * (i % 2), 0);
            b.Add(Box, Segment(Vector3.Zero, tip, 0.025f, 0.025f), StemGreen);
            for (int k = -1; k <= 1; k++)
            {
                float la = a + k * 0.85f;
                var rot = new Basis(Vector3.Up, -la) * new Basis(Vector3.Back, 0.2f);
                var at = tip + new Vector3(Mathf.Cos(la), 0, Mathf.Sin(la)) * 0.11f;
                b.Add(Sphere, T(at, new(0.22f, 0.035f, 0.16f), rot), k == 0 ? LeafDark : LeafGreen);
            }
        }
        return b.Build();
    }

    /// <summary>Frutilla: un corazón con la punta hacia abajo y semillitas (mide 1 de alto, centrada en el origen; del color de la instancia).</summary>
    public static ArrayMesh Strawberry()
    {
        var down = new Basis(Vector3.Right, Mathf.Pi);
        var b = new Builder()
            .Add(Sphere, T(new(0, 0.18f, 0), new(0.80f, 0.64f, 0.80f)), White)
            .Add(Cone, T(new(0, -0.18f, 0), new(0.78f, 0.62f, 0.78f), down), White);
        for (int i = 0; i < 8; i++) // semillitas
        {
            float a = i * Mathf.Tau / 8 + (i % 2) * 0.4f, y = i % 2 == 0 ? 0.12f : -0.08f, r = i % 2 == 0 ? 0.38f : 0.30f;
            b.Add(SmallSphere, T(new(r * Mathf.Cos(a), y, r * Mathf.Sin(a)), new(0.07f, 0.07f, 0.07f)), new Color(0.95f, 0.95f, 0.55f));
        }
        return b.Build();
    }

    /// <summary>Mata de pasto: hojas delgadas que se abren desde el centro (mide ~1 de alto y ~0,6 de ancho).</summary>
    public static ArrayMesh GrassTuft()
    {
        var b = new Builder();
        for (int i = 0; i < 9; i++)
        {
            float a = i * 2.39996f, tilt = 0.22f + 0.12f * (i % 3), h = 0.65f + 0.35f * (i * 37 % 5) / 4f;
            var rot = new Basis(Vector3.Up, -a) * new Basis(Vector3.Back, -tilt);
            b.Add(Cone, T(rot * new Vector3(0, h / 2, 0), new(0.07f, h, 0.03f), rot), i % 3 == 0 ? LeafDark : i % 3 == 1 ? LeafGreen : LeafLight);
        }
        return b.Build();
    }

    /// <summary>
    /// Espiga: un tallo y, arriba, granos en dos hileras con barbas (mide 1 de alto; del color de la instancia: el del gen o,
    /// al madurar, el del trigo). El tallo es un poco más oscuro.
    /// </summary>
    public static ArrayMesh Spike()
    {
        var stalk = new Color(0.62f, 0.62f, 0.62f);
        var b = new Builder().Add(Cylinder, T(new(0, 0.34f, 0), new(0.022f, 0.68f, 0.022f)), stalk);
        // Granos en cuatro hileras (de a dos, alternadas), más chicos hacia la punta, y una barba larga en cada uno.
        for (int i = 0; i < 10; i++)
        {
            float y = 0.66f + i * 0.030f, shrink = 1 - 0.045f * i;
            for (int k = 0; k < 2; k++)
            {
                float a = (i % 2) * 0.8f + k * Mathf.Pi, cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                var rot = new Basis(Vector3.Up, -a) * new Basis(Vector3.Back, -0.35f);
                b.Add(SmallSphere, T(new(0.022f * cos, y, 0.022f * sin), new(0.045f * shrink, 0.072f * shrink, 0.04f * shrink), rot), White);
                if (i % 2 == 0)
                    b.Add(Cone, T(new(0.035f * cos, y + 0.08f, 0.035f * sin), new(0.008f, 0.15f, 0.008f), rot), new Color(0.9f, 0.9f, 0.9f));
            }
        }
        b.Add(Cone, T(new(0, 0.99f, 0), new(0.03f, 0.07f, 0.03f)), White);
        return b.Build();
    }

    /// <summary>
    /// Diente de león sin la bola: una roseta de hojas dentadas a ras del suelo (~1 de ancho) y el tallo hueco que sube hasta
    /// 1 de alto (la bola de semillas va aparte, arriba).
    /// </summary>
    public static ArrayMesh DandelionLeaves()
    {
        var b = new Builder().Add(Cylinder, T(new(0, 0.5f, 0), new(0.035f, 1, 0.035f)), StemGreen);
        for (int i = 0; i < 7; i++)
        {
            float a = i * Mathf.Tau / 7 + 0.2f;
            // Tres lóbulos a lo largo de la hoja, alternados hacia los lados: el borde dentado.
            for (int k = 0; k < 3; k++)
            {
                float r = 0.10f + 0.13f * k, offset = (k % 2 == 0 ? 0.12f : -0.12f) * (1 - 0.3f * k);
                var rot = new Basis(Vector3.Up, -(a + offset)) * new Basis(Vector3.Back, 0.12f);
                var at = new Vector3(r * Mathf.Cos(a + offset * 0.6f), 0.02f + 0.02f * k, r * Mathf.Sin(a + offset * 0.6f));
                b.Add(Sphere, T(at, new(0.20f - 0.03f * k, 0.03f, 0.10f - 0.015f * k), rot), k == 1 ? LeafDark : LeafGreen);
            }
        }
        return b.Build();
    }

    /// <summary>
    /// La bola de semillas del diente de león: un centro y varillas finas hacia todos lados, cada una con su plumita (mide 1
    /// de ancho, centrada en el origen).
    /// </summary>
    public static ArrayMesh Puff()
    {
        var b = new Builder()
            .Add(Sphere, T(Vector3.Zero, new(0.40f, 0.40f, 0.40f)), new Color(0.80f, 0.80f, 0.80f))
            .Add(SmallSphere, T(Vector3.Zero, new(0.18f, 0.18f, 0.18f)), new Color(0.50f, 0.50f, 0.50f));
        // Varillas en una espiral de Fibonacci sobre la esfera (la de abajo queda tapada por el tallo).
        const int n = 48;
        for (int i = 0; i < n; i++)
        {
            float y = 1 - 2 * (i + 0.5f) / n, r = Mathf.Sqrt(1 - y * y), a = i * 2.39996f;
            var dir = new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a));
            b.Add(Box, Segment(dir * 0.18f, dir * 0.44f, 0.012f, 0.012f), new Color(0.95f, 0.95f, 0.95f));
            b.Add(SmallSphere, T(dir * 0.46f, new(0.075f, 0.075f, 0.075f)), White);
        }
        return b.Build();
    }

    /// <summary>
    /// Hortaliza: dos hojas anchas y onduladas (como de lechuga o acelga) que salen del suelo hacia lados opuestos, con su
    /// nervio (mide ~1 de ancho; del color de la instancia, un verde que crece y se aviva al madurar).
    /// </summary>
    public static ArrayMesh VegetableLeaves()
    {
        var b = new Builder();
        foreach (float yaw in new[] { 0f, Mathf.Pi })
        {
            b.Add(Sphere, Leaf(yaw, 0.38f, 0.50f, 0.40f, 0.02f, 0.07f), new Color(0.82f, 0.82f, 0.82f));
            // El borde ondulado: lóbulos más claros a los lados y en la punta.
            foreach (float side in new[] { -0.32f, 0.32f })
                b.Add(Sphere, Leaf(yaw + side, 0.44f, 0.42f, 0.22f, 0.04f, 0.06f), new Color(0.92f, 0.92f, 0.92f));
            b.Add(Sphere, Leaf(yaw, 0.50f, 0.56f, 0.18f, 0.05f, 0.05f), White);
            b.Add(Box, Leaf(yaw, 0.42f, 0.44f, 0.035f, 0.05f, 0.03f), new Color(1f, 1f, 0.85f)); // nervio, más claro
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

    /// <summary>
    /// El granero (2 × 2 casillas: ~2,6 de lado y ~2,5 de alto, con la base en y = 0 al centro): paredes rojas con esquinas
    /// blancas, techo a dos aguas, y al frente (+Z, el sur) un portón con su cruz blanca y la ventana del pajar. Los cimientos
    /// bajan bajo el suelo, para que no quede en el aire en una pendiente.
    /// </summary>
    public static ArrayMesh Barn()
    {
        var red = new Color(0.66f, 0.17f, 0.13f);
        var darkRed = new Color(0.48f, 0.11f, 0.09f);
        var trim = new Color(0.93f, 0.91f, 0.86f);
        var roof = new Color(0.32f, 0.27f, 0.26f);
        var stone = new Color(0.50f, 0.48f, 0.45f);
        var dark = new Color(0.16f, 0.10f, 0.07f);
        const float w = 2.5f, wall = 1.5f, gable = 0.9f, front = w / 2 + 0.01f;
        float slope = Mathf.Atan2(gable, w / 2), slab = Mathf.Sqrt(w * w / 4 + gable * gable) + 0.22f;
        var b = new Builder()
            .Add(Box, T(new(0, -0.25f, 0), new(w + 0.12f, 0.7f, w + 0.12f)), stone)            // cimientos
            .Add(Box, T(new(0, wall / 2, 0), new(w, wall, w)), red)                             // paredes
            .Add(Prism, T(new(0, wall + gable / 2, 0), new(w, gable, w)), red)                  // frontones
            .Add(Box, T(new(w / 4 + 0.05f, wall + gable / 2 + 0.04f, 0), new(slab, 0.08f, w + 0.3f),
                new Basis(Vector3.Back, -slope)), roof)                                         // techo
            .Add(Box, T(new(-w / 4 - 0.05f, wall + gable / 2 + 0.04f, 0), new(slab, 0.08f, w + 0.3f),
                new Basis(Vector3.Back, slope)), roof);
        foreach (var (cx, cz) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })          // esquinas blancas
            b.Add(Box, T(new(cx * w / 2, wall / 2, cz * w / 2), new(0.1f, wall, 0.1f)), trim);
        b.Add(Box, T(new(0, wall, front), new(w, 0.08f, 0.03f)), trim);                         // alero del frente
        // El portón: dos hojas con marco y una cruz blanca.
        const float doorW = 1.1f, doorH = 1.15f;
        b.Add(Box, T(new(0, doorH / 2, front), new(doorW, doorH, 0.04f)), darkRed);
        float z = front + 0.02f;
        foreach (float x in new[] { -doorW / 2, 0, doorW / 2 })                                // marco y el medio
            b.Add(Box, T(new(x, doorH / 2, z), new(0.07f, doorH, 0.02f)), trim);
        b.Add(Box, T(new(0, doorH, z), new(doorW + 0.07f, 0.07f, 0.02f)), trim);
        foreach (float side in new[] { -1f, 1f })                                               // la cruz de cada hoja
        {
            float x0 = side * doorW / 2;
            b.Add(Box, Segment(new(x0, 0, z), new(0, doorH, z), 0.07f, 0.02f), trim);
            b.Add(Box, Segment(new(0, 0, z), new(x0, doorH, z), 0.07f, 0.02f), trim);
        }
        // La ventana del pajar, en el frontón.
        b.Add(Box, T(new(0, wall + 0.32f, front), new(0.46f, 0.36f, 0.04f)), dark);
        b.Add(Box, T(new(0, wall + 0.32f, front + 0.01f), new(0.54f, 0.06f, 0.03f)), trim);
        b.Add(Box, T(new(0, wall + 0.32f, front + 0.01f), new(0.06f, 0.44f, 0.03f)), trim);
        return b.Build();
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
