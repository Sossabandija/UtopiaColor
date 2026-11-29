using Godot;
using UtopiaSim;

namespace UtopiaViewer;

/// <summary>
/// El mundo en 3D: terreno con relieve, agua con olas, cielo con día y noche, plantas, animales y madrigueras.
/// Convención: la simulación usa (x, y) en el suelo y z hacia arriba, en px; aquí X = x, Z = y e Y = z, por
/// <see cref="UnitsPerPx"/>. El relieve se aplana (<see cref="VerticalScale"/>): con la altura del original, que llega a 8
/// casillas, los cerros quedan como murallas al lado del jugador. Lo que está sobre el suelo (un salto, una semilla que
/// vuela) mantiene su altura real sobre el suelo aplanado. El mundo es un toro: el terreno se repite en 3 × 3 copias y cada ser se pone en la copia más
/// cercana al foco (el jugador); la niebla esconde el horizonte antes de que se vea algo dos veces.
/// </summary>
public partial class World3D : Node3D
{
    /// <summary>Unidades de Godot por px de la simulación: una casilla de 140 px mide 1,4.</summary>
    public const float UnitsPerPx = 0.01f;
    /// <summary>Cuánto se aplana el relieve al dibujarlo (1 = como en la simulación).</summary>
    public const float VerticalScale = 0.4f;
    /// <summary>Cuánto se ve más allá del foco (unidades): ahí termina la niebla y más allá no se dibuja nada.</summary>
    public const float ViewUnits = 26;
    /// <summary>La cámara más lejana al foco (unidades); hasta ahí llega el agua.</summary>
    public const float MaxCameraDistance = 25;
    const int TerrainVerticesPerTile = 6;
    const int TerrainPixelsPerTile = 12;
    const float RabbitLength = 0.32f;
    const float PredatorLength = 0.55f;
    const float BurrowWidth = 0.55f;
    const float TreeHeight = 1.5f;
    /// <summary>No se dibujan los árboles a menos de esto (unidades) de la línea entre la cámara y el jugador: lo taparían.</summary>
    const float SeeThroughRadius = 0.75f;
    const float BushWidth = 0.75f;

    Simulation sim = null!;
    GeneDef? colorGene;
    double width; // px
    readonly List<MeshInstance3D> terrainCopies = [];
    MeshInstance3D water = null!;
    ShaderMaterial waterMaterial = null!;
    Godot.Environment env = null!;
    ProceduralSkyMaterial sky = null!;
    DirectionalLight3D sun = null!;
    DirectionalLight3D moon = null!;
    InstanceLayer3D stems = null!, flowers = null!, seeds = null!, markers = null!, burrows = null!;
    InstanceLayer3D? treeLayer, bushLayer; // con bosques
    List<ForestDecor.Tree> trees = [];
    InstanceLayer3D?[] animals = [];
    float[] speciesLength = [];
    double focusX, focusY, cull; // del último Sync (px)
    float frac;

    /// <summary>
    /// A qué distancia del foco está la cámara (unidades): la niebla empieza un poco más allá del foco y termina
    /// <see cref="ViewUnits"/> después, así que de lejos se ve más mundo.
    /// </summary>
    public float CameraDistance { get; set; } = 5;

    /// <summary>
    /// Desde dónde mira la cámara y a quién (unidades): los árboles que quedan entre los dos no se dibujan, para que el bosque
    /// no tape al jugador. Null = se dibujan todos.
    /// </summary>
    public (Vector3 From, Vector3 To)? SeeThrough { get; set; }

    /// <summary>Altura (unidades) del suelo dibujado en (x, y) (px).</summary>
    public float GroundY(double x, double y) => (float)(sim.Map.GroundLevel(x, y) * UnitsPerPx * VerticalScale);

    /// <summary>Altura (unidades) de la superficie del agua dibujada.</summary>
    public float WaterY => (float)(sim.Map.WaterLevelPx * UnitsPerPx * VerticalScale);

    /// <summary>Altura (unidades) de algo a altura <paramref name="z"/> (px) sobre un suelo a <paramref name="ground"/> (px).</summary>
    static float HeightY(double ground, double z) => (float)((ground * VerticalScale + (z - ground)) * UnitsPerPx);

    /// <summary>
    /// El dato de manchas de <paramref name="c"/> para <see cref="Meshes3D.Spotted"/>: con codominancia, el color del otro
    /// alelo y una semilla para el dibujo (la misma siempre para el mismo animal); si no, nada.
    /// </summary>
    public static Color Spots(Creature c, GeneDef? colorGene)
    {
        if (colorGene == null || c.PatchValue(colorGene.Index) is not { } patch) return default;
        var color = Palette.FromDisk(patch);
        color.A = 0.1f + 0.9f * (float)(c.Id * 0.6180339887 % 1);
        return color;
    }

    /// <summary>Todo lo que se puede dibujar: el mapa y sus copias (para los MultiMesh, que no calculan la suya).</summary>
    public Aabb Bounds { get; private set; }

    /// <summary>Cuántos seres se dibujaron en el último cuadro.</summary>
    public int Drawn { get; private set; }

    /// <summary>
    /// Dónde se dibuja <paramref name="c"/> en este cuadro (unidades): en la copia del toro más cercana al foco y con lo que
    /// avanzó desde el último tick, como en <see cref="Sync"/>. False si queda fuera de lo que se dibuja.
    /// </summary>
    public bool Locate(Creature c, out Vector3 at)
    {
        double cx = c.X + c.Vx * frac, cy = c.Y + c.Vy * frac;
        double dx = sim.Map.Delta(cx - focusX), dy = sim.Map.Delta(cy - focusY);
        at = new Vector3((float)((focusX + dx) * UnitsPerPx), HeightY(sim.Map.GroundLevel(cx, cy), c.Z + c.Vz * frac),
            (float)((focusY + dy) * UnitsPerPx));
        return Math.Abs(dx) <= cull && Math.Abs(dy) <= cull;
    }

    /// <summary>¿Queda un árbol en (x, z) (visto desde arriba) entre la cámara y el jugador, o encima del jugador?</summary>
    static bool Blocks(float x, float z, Vector3 from, Vector3 to)
    {
        float sx = to.X - from.X, sz = to.Z - from.Z, len2 = sx * sx + sz * sz;
        if (len2 < 1e-6f) return false;
        float t = ((x - from.X) * sx + (z - from.Z) * sz) / len2;
        if (t < 0 || t > 1.08f) return false;
        float px = from.X + t * sx - x, pz = from.Z + t * sz - z;
        return px * px + pz * pz < SeeThroughRadius * SeeThroughRadius;
    }

    /// <summary>Cuánto hay que mover algo que está en (x, y) (px) para ponerlo en la copia del toro más cercana al foco (unidades).</summary>
    public Vector3 CopyOffset(double x, double y) => new(
        (float)((focusX + sim.Map.Delta(x - focusX) - x) * UnitsPerPx), 0, (float)((focusY + sim.Map.Delta(y - focusY) - y) * UnitsPerPx));

    public void SetSimulation(Simulation s)
    {
        sim = s;
        colorGene = Palette.ColorGene(sim);
        width = sim.Map.Width;
        BuildEnvironment();
        BuildTerrain();
        BuildWater();

        float w = (float)width * UnitsPerPx;
        var bounds = Bounds = new Aabb(new Vector3(-w, -20, -w), new Vector3(3 * w, 60, 3 * w));
        stems = new InstanceLayer3D(this, Meshes3D.Stem(), colors: false, bounds);
        flowers = new InstanceLayer3D(this, Meshes3D.Flower(), colors: true, bounds);
        seeds = new InstanceLayer3D(this, Meshes3D.Ball(), colors: true, bounds, shadows: false);
        markers = new InstanceLayer3D(this, Meshes3D.Ball(), colors: true, bounds, shadows: false);
        burrows = new InstanceLayer3D(this, Meshes3D.Burrow(), colors: false, bounds);
        trees = ForestDecor.Trees(sim);
        treeLayer = trees.Count > 0 ? new InstanceLayer3D(this, Meshes3D.Tree(), colors: false, bounds) : null;
        bushLayer = sim.Bushes.Count > 0 ? new InstanceLayer3D(this, Meshes3D.Bush(), colors: false, bounds) : null;
        animals = new InstanceLayer3D?[sim.Species.Count];
        speciesLength = new float[sim.Species.Count];
        foreach (var sp in sim.Species)
        {
            if (sp.IsPlant) continue;
            bool eatsPlants = sp.Config.Eats.Any(name => sim.FindSpecies(name) is { IsPlant: true });
            animals[sp.Index] = new InstanceLayer3D(this, eatsPlants ? Meshes3D.Rabbit() : Meshes3D.Predator(), colors: true, bounds,
                material: Meshes3D.Spotted, custom: true);
            speciesLength[sp.Index] = eatsPlants ? RabbitLength : PredatorLength;
        }
    }

    /// <summary>
    /// Pone a cada ser donde está, en la copia del toro más cercana a (<paramref name="focusX"/>, <paramref name="focusY"/>)
    /// (px). <paramref name="tickFraction"/> (0-1) es cuánto avanzó el tick siguiente: los seres se mueven con su velocidad
    /// entre un tick y otro, para que se vean fluidos a 60 cuadros por segundo con 30 ticks por segundo.
    /// </summary>
    public void Sync(double focusX, double focusY, double tickFraction)
    {
        var map = sim.Map;
        (this.focusX, this.focusY, frac) = (focusX, focusY, (float)tickFraction);
        // Más allá de la niebla no se dibuja; y nunca más allá de medio mundo (ahí empieza a verse la otra copia del toro).
        cull = Math.Min(width / 2, (ViewUnits + CameraDistance) / UnitsPerPx); // px
        env.FogDepthBegin = CameraDistance + 5;
        env.FogDepthEnd = CameraDistance + ViewUnits;
        sun.DirectionalShadowMaxDistance = CameraDistance + 20;
        stems.Begin();
        flowers.Begin();
        seeds.Begin();
        markers.Begin();
        foreach (var layer in animals) layer?.Begin();
        int drawn = 0;
        foreach (var c in sim.Creatures)
        {
            if (!Locate(c, out var at)) continue;
            var (x, y, z) = (at.X, at.Y, at.Z);
            var color = Palette.ForCreature(c, colorGene);
            drawn++;
            if (c.IsPlant)
            {
                if (!c.Landed)
                {
                    seeds.Add(x, y, z, 0, new Vector3(0.05f, 0.05f, 0.05f), color);
                    continue;
                }
                float size = (float)Math.Clamp(c.PlantSize, 0, 1);
                float h = 0.10f + 0.38f * size, d = 0.06f + 0.22f * size;
                float yaw = c.Id * 2.39996f; // cada planta girada distinto (ángulo de oro)
                stems.Add(x, y, z, yaw, new Vector3(h, h, h), Colors.White);
                flowers.Add(x, y + 0.97f * h, z, yaw, new Vector3(d, d, d), color);
                // Frutos y abrojos: bolitas alrededor de la flor.
                int fruits = Math.Min(c.Fruits, 3), burrs = Math.Min(c.Burrs, 3);
                for (int i = 0; i < fruits + burrs; i++)
                {
                    float a = yaw + i * 2.1f;
                    markers.Add(x + 0.55f * d * Mathf.Cos(a), y + 0.9f * h, z + 0.55f * d * Mathf.Sin(a), 0,
                        new Vector3(0.07f, 0.07f, 0.07f), i < fruits ? Palette.Dispersal[0] : Palette.Dispersal[2]);
                }
            }
            else if (animals[c.Species] is { } layer)
            {
                if (sim.InBurrow(c)) continue; // bajo tierra
                float len = speciesLength[c.Species], fat = (float)Math.Clamp(c.Needs[Need.Food], 0, 1); // más gordo = más lleno
                layer.Add(x, y, z, (float)c.Angle, new Vector3(len, len * (0.9f + 0.2f * fat), len * (0.75f + 0.5f * fat)), color,
                    Spots(c, colorGene));
            }
        }
        stems.End();
        flowers.End();
        seeds.End();
        markers.End();
        foreach (var layer in animals) layer?.End();
        Drawn = drawn;

        burrows.Begin();
        foreach (var b in sim.Burrows)
        {
            double dx = map.Delta(b.X - focusX), dy = map.Delta(b.Y - focusY);
            if (Math.Abs(dx) > cull || Math.Abs(dy) > cull) continue;
            burrows.Add((float)((focusX + dx) * UnitsPerPx), GroundY(b.X, b.Y), (float)((focusY + dy) * UnitsPerPx), 0,
                new Vector3(BurrowWidth, BurrowWidth, BurrowWidth), Colors.White);
        }
        burrows.End();

        // El bosque: árboles (solo dibujo) y arbustos.
        if (treeLayer != null)
        {
            treeLayer.Begin();
            foreach (var t in trees)
            {
                double dx = map.Delta(t.X - focusX), dy = map.Delta(t.Y - focusY);
                if (Math.Abs(dx) > cull || Math.Abs(dy) > cull) continue;
                float h = TreeHeight * t.Size, ux = (float)((focusX + dx) * UnitsPerPx), uz = (float)((focusY + dy) * UnitsPerPx);
                if (SeeThrough is var (from, to) && Blocks(ux, uz, from, to)) continue;
                treeLayer.Add(ux, GroundY(t.X, t.Y) - 0.05f, uz, t.Yaw, new Vector3(0.5f * h, h, 0.5f * h), Colors.White);
            }
            treeLayer.End();
        }
        if (bushLayer != null)
        {
            bushLayer.Begin();
            foreach (var b in sim.Bushes)
            {
                double dx = map.Delta(b.X - focusX), dy = map.Delta(b.Y - focusY);
                if (Math.Abs(dx) > cull || Math.Abs(dy) > cull) continue;
                bushLayer.Add((float)((focusX + dx) * UnitsPerPx), GroundY(b.X, b.Y), (float)((focusY + dy) * UnitsPerPx),
                    (float)(b.X * 0.013), new Vector3(BushWidth, BushWidth, BushWidth), Colors.White);
            }
            bushLayer.End();
        }

        // El agua sigue al foco (sus olas dependen de la posición en el mundo, así que no se nota que se mueve).
        water.Position = new Vector3((float)(focusX * UnitsPerPx), WaterY, (float)(focusY * UnitsPerPx));
        double period = sim.Config.World.WavePeriodTicks;
        waterMaterial.SetShaderParameter("phase", (float)((sim.Tick + tickFraction) % period / period * Mathf.Tau));
        UpdateSky();
    }

    // ------------------------------------------------------------------ terreno y agua

    /// <summary>
    /// Una malla de la altura del terreno (la misma interpolación de WorldMap.GroundLevel, con varios vértices por casilla)
    /// pintada con una textura de los colores del original, el suelo y la arena bajo el agua. Se repite en 3 × 3 copias.
    /// </summary>
    void BuildTerrain()
    {
        var map = sim.Map;
        int n = map.Size * TerrainVerticesPerTile;
        double step = width / n;
        var vertices = new Vector3[(n + 1) * (n + 1)];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        for (int j = 0; j <= n; j++)
        {
            for (int i = 0; i <= n; i++)
            {
                double x = i * step, y = j * step;
                double h = map.GroundLevel(x, y);
                double dhdx = (map.GroundLevel(x + step, y) - map.GroundLevel(x - step, y)) / (2 * step);
                double dhdy = (map.GroundLevel(x, y + step) - map.GroundLevel(x, y - step)) / (2 * step);
                int k = j * (n + 1) + i;
                vertices[k] = new Vector3((float)(x * UnitsPerPx), (float)(h * UnitsPerPx * VerticalScale), (float)(y * UnitsPerPx));
                normals[k] = new Vector3((float)-dhdx * VerticalScale, 1, (float)-dhdy * VerticalScale).Normalized();
                uvs[k] = new Vector2((float)i / n, (float)j / n);
            }
        }
        var indices = new int[n * n * 6];
        int t = 0;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                // En Godot las caras de frente van en el sentido del reloj (vistas desde arriba: X a la derecha, Z abajo).
                indices[t++] = a; indices[t++] = b; indices[t++] = d;
                indices[t++] = a; indices[t++] = d; indices[t++] = c;
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        int res = map.Size * TerrainPixelsPerTile;
        double px = width / res;
        var img = Image.CreateEmpty(res, res, false, Image.Format.Rgb8);
        for (int j = 0; j < res; j++)
            for (int i = 0; i < res; i++)
                img.SetPixel(i, j, TerrainColor((i + 0.5) * px, (j + 0.5) * px));
        img.GenerateMipmaps();
        var material = new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            Roughness = 1,
        };
        mesh.SurfaceSetMaterial(0, material);

        float w = (float)width * UnitsPerPx;
        for (int cx = -1; cx <= 1; cx++)
        {
            for (int cy = -1; cy <= 1; cy++)
            {
                var copy = new MeshInstance3D { Mesh = mesh, Position = new Vector3(cx * w, 0, cy * w) };
                AddChild(copy);
                terrainCopies.Add(copy);
            }
        }
    }

    Color TerrainColor(double x, double y)
    {
        var map = sim.Map;
        double ground = map.GroundLevel(x, y);
        var c = Palette.Ground(ground / map.TileSize / sim.Config.World.ElevationFactor);
        if (ground < map.WaterLevelPx)
        {
            c = c.Darkened(0.35f); // fondo del agua
        }
        else
        {
            var (tx, ty) = map.TileOf(x, y);
            if (sim.Config.World.Fertility != null)
            {
                c = sim.SoilOf(tx, ty) switch
                {
                    Soil.Fertile => c.Lerp(new Color(0.16f, 0.40f, 0.10f), 0.35f),
                    Soil.Sterile => c.Lerp(new Color(0.82f, 0.78f, 0.70f), 0.45f),
                    _ => c,
                };
            }
            if (sim.IsForestTile(tx, ty)) c = c.Lerp(Palette.ForestFloor, 0.5f); // bosque: suelo verde oscuro
        }
        // Un poco más apagado que el original: el color de los seres es lo que tiene que resaltar.
        float luma = 0.3f * c.R + 0.59f * c.G + 0.11f * c.B;
        c = new Color(luma, luma, luma).Lerp(c, 0.75f);
        // Un grano fijo (±5%) para que el suelo no parezca plástico.
        uint hash = (uint)(x * 7.31) * 73856093u ^ (uint)(y * 7.31) * 19349663u;
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;
        float grain = 0.8f * (0.95f + 0.1f * (hash & 1023) / 1023f);
        return new Color(c.R * grain, c.G * grain, c.B * grain);
    }

    /// <summary>Un plano de agua transparente; las olas son las del original (WorldMap.WaterLevel), en la luz.</summary>
    void BuildWater()
    {
        var shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode blend_mix, depth_draw_opaque, cull_disabled;

                uniform vec3 water_color : source_color = vec3(0.16, 0.40, 0.78);
                uniform float alpha = 0.72;
                uniform float phase = 0.0;      // tick * tau / wavePeriodTicks
                uniform float wave_k = 1.0;     // 1 / (world.size * escala): la frecuencia de las olas en unidades del mundo
                uniform float wave_slope = 0.5; // amplitud * frecuencia: cuánto se inclina la superficie

                varying vec3 world_pos;

                void vertex() {
                    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
                }

                void fragment() {
                    // h = A sin((3x + 2y) / size + fase), como en el original: la normal sale de su derivada. Encima, una ola
                    // cruzada más chica (solo se ve) para que no queden franjas tan parejas.
                    float c = cos((3.0 * world_pos.x + 2.0 * world_pos.z) * wave_k + phase) * wave_slope;
                    float c2 = cos((-2.0 * world_pos.x + 3.0 * world_pos.z) * 1.7 * wave_k + 1.6 * phase) * 0.5 * wave_slope;
                    vec3 n = normalize(vec3(-3.0 * c + 2.0 * c2, 1.0, -2.0 * c - 3.0 * c2));
                    NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
                    ALBEDO = water_color;
                    ROUGHNESS = 0.12;
                    SPECULAR = 0.6;
                    ALPHA = alpha;
                }
                """,
        };
        var wc = sim.Config.World;
        float waveK = 1f / (wc.Size * UnitsPerPx);
        waterMaterial = new ShaderMaterial { Shader = shader };
        waterMaterial.SetShaderParameter("wave_k", waveK);
        waterMaterial.SetShaderParameter("wave_slope", 0.4f * (float)(wc.WaveSizePx * UnitsPerPx) * waveK); // más suave que la real
        float size = 2 * (ViewUnits + MaxCameraDistance) + 10;
        water = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(size, size) },
            MaterialOverride = waterMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(water);
    }

    // ------------------------------------------------------------------ cielo y luz

    void BuildEnvironment()
    {
        sky = new ProceduralSkyMaterial();
        env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogDensity = 1,
            FogSkyAffect = 0,
        };
        AddChild(new WorldEnvironment { Environment = env });
        sun = new DirectionalLight3D
        {
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            ShadowBlur = 1.5f,
        };
        AddChild(sun);
        moon = new DirectionalLight3D { LightColor = new Color(0.55f, 0.65f, 1f), SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly };
        moon.Transform = new Transform3D(Basis.LookingAt(new Vector3(-0.3f, -0.85f, 0.45f), Vector3.Up), Vector3.Zero);
        AddChild(moon);
    }

    /// <summary>
    /// El sol sale a las 6 por el este (+X), pasa alto al mediodía y se pone a las 18 por el oeste, como la luz del día de
    /// la simulación (Simulation.Daylight); de noche alumbra una luna azulada. El cielo, la niebla y la luz ambiente
    /// siguen la hora, con un poco de rojo al amanecer y al atardecer.
    /// </summary>
    void UpdateSky()
    {
        double hour = sim.Day % 1 * Mathf.Tau;
        float elevation = (float)-Math.Cos(hour); // seno de la altura del sol: 1 a mediodía, -1 a medianoche
        float light = (float)sim.Daylight;
        var toSun = new Vector3((float)Math.Sin(hour), elevation, 0.35f).Normalized();
        sun.Transform = new Transform3D(Basis.LookingAt(-toSun, Vector3.Up), Vector3.Zero);
        float sunUp = Mathf.Clamp(elevation * 4, 0, 1);
        sun.LightEnergy = 1.25f * sunUp;
        sun.Visible = sunUp > 0;
        sun.LightColor = new Color(1f, 0.62f, 0.38f).Lerp(new Color(1f, 0.97f, 0.92f), Mathf.Clamp(elevation * 2, 0, 1));
        moon.LightEnergy = 0.35f * Mathf.Clamp(-elevation * 4, 0, 1);
        moon.Visible = moon.LightEnergy > 0;

        float glow = Mathf.Pow(4 * light * (1 - light), 4); // amanecer y atardecer
        var top = new Color(0.02f, 0.03f, 0.08f).Lerp(new Color(0.24f, 0.46f, 0.82f), light);
        var horizon = new Color(0.05f, 0.06f, 0.12f).Lerp(new Color(0.64f, 0.75f, 0.88f), light)
            .Lerp(new Color(0.95f, 0.55f, 0.35f), 0.5f * glow);
        sky.SkyTopColor = top;
        sky.SkyHorizonColor = horizon;
        sky.GroundHorizonColor = horizon;
        sky.GroundBottomColor = horizon.Darkened(0.4f);
        env.FogLightColor = horizon;
        env.AmbientLightColor = new Color(0.16f, 0.19f, 0.32f).Lerp(new Color(0.55f, 0.58f, 0.64f), light);
        env.AmbientLightEnergy = 1;
    }
}
