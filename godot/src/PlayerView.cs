using Godot;

namespace UtopiaViewer;

/// <summary>
/// El jugador en el mundo: un círculo con una marca hacia donde mira, los conejos que lleva (puntos de su color a la espalda)
/// un anillo en el conejo que puede atrapar y otro en la planta al alcance (verde claro; dorado si tiene la cosecha madura).
/// Se dibuja en coordenadas del mundo, centrado en el jugador.
/// </summary>
public partial class PlayerView : Node2D
{
    const float Radius = 26;
    static readonly Color Body = new(0.96f, 0.78f, 0.38f);
    static readonly Color Outline = new(0.12f, 0.09f, 0.06f);
    static readonly Color Shadow = new(0f, 0f, 0f, 0.35f);
    static readonly Color CanCatch = new(1f, 1f, 1f, 0.95f);
    static readonly Color CannotCatch = new(0.6f, 0.6f, 0.6f, 0.8f);
    static readonly Color PlantRing = new(0.62f, 0.95f, 0.55f, 0.9f);
    static readonly Color RipeRing = new(1f, 0.82f, 0.25f, 0.95f);

    /// <summary>Hacia dónde mira (radianes).</summary>
    public float Facing { get; set; }
    /// <summary>1 pixel de pantalla en unidades del mundo (para que las líneas no cambien de grosor con el zoom).</summary>
    public float PixelSize { get; set; } = 1;
    /// <summary>Dónde está el conejo más cercano a su alcance, relativo al jugador (null si no hay).</summary>
    public Vector2? Target { get; set; }
    /// <summary>¿Lo puede atrapar? (no, si está dentro de su madriguera).</summary>
    public bool TargetCatchable { get; set; }
    /// <summary>Dónde está la planta más cercana a su alcance, relativo al jugador (null si no hay).</summary>
    public Vector2? PlantTarget { get; set; }
    /// <summary>¿Tiene la cosecha madura?</summary>
    public bool PlantRipe { get; set; }
    /// <summary>Colores de los conejos que lleva.</summary>
    public List<Color> Carried { get; } = [];

    public override void _Draw()
    {
        float line = 2.5f * PixelSize;
        if (Target is { } t)
        {
            var ring = TargetCatchable ? CanCatch : CannotCatch;
            DrawArc(t, 34, 0, Mathf.Tau, 40, ring, line, true);
        }
        if (PlantTarget is { } p) DrawArc(p, 24, 0, Mathf.Tau, 32, PlantRipe ? RipeRing : PlantRing, line, true);

        // Los conejos que lleva, a la espalda.
        var back = Vector2.FromAngle(Facing + Mathf.Pi);
        for (int i = 0; i < Carried.Count; i++)
        {
            float spread = (i - (Carried.Count - 1) / 2f) * 0.55f;
            var at = back.Rotated(spread) * (Radius + 6);
            DrawCircle(at, 10, Outline);
            DrawCircle(at, 10 - 1.5f * PixelSize, Carried[i]);
        }

        DrawCircle(new Vector2(4, 5), Radius, Shadow);
        DrawCircle(Vector2.Zero, Radius, Outline);
        DrawCircle(Vector2.Zero, Radius - line, Body);
        DrawCircle(Vector2.FromAngle(Facing) * (Radius - 7), 6, Outline); // hacia dónde mira
    }
}
