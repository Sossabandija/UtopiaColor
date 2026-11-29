using Godot;

namespace UtopiaViewer;

/// <summary>
/// La pantalla del juego, la misma en 2D y en 3D: arriba la hora y la ayuda de los controles, abajo a la izquierda el
/// corral y los conejos que lleva (un cuadrado de su color por cada uno), y al centro el aviso de <see cref="GameSession"/>.
/// Con <see cref="ScreenshotPath"/> guarda una captura a los ~2,5 s (alcanza a medir los cuadros por segundo), escribe
/// cómo está el juego y cierra.
/// </summary>
public partial class GameHud : CanvasLayer
{
    const int ScreenshotFrames = 150;

    public GameSession Session { get; set; } = null!;
    /// <summary>La ayuda de los controles de la vista (se le agregan los cuadros por segundo).</summary>
    public string Help { get; set; } = "";
    public string? ScreenshotPath { get; set; }
    /// <summary>Algo más que escribir al guardar la captura (por ejemplo, cuántos seres se dibujaron).</summary>
    public Func<string>? ExtraStats { get; set; }

    Label clockLabel = null!;
    Label helpLabel = null!;
    Label promptLabel = null!;
    Label bagLabel = null!;
    Label penLabel = null!;
    HBoxContainer bagRow = null!;
    int screenshotCountdown = -1;

    public override void _Ready()
    {
        var top = Panel(this, new Vector2(16, 16));
        var topColumn = new VBoxContainer();
        top.AddChild(topColumn);
        clockLabel = MakeLabel("", 17, Colors.White);
        topColumn.AddChild(clockLabel);
        helpLabel = MakeLabel("", 13, Palette.TextDim);
        topColumn.AddChild(helpLabel);

        var bottom = Panel(this, new Vector2(16, 0));
        bottom.AnchorTop = bottom.AnchorBottom = 1;
        bottom.GrowVertical = Control.GrowDirection.Begin;
        bottom.OffsetTop = bottom.OffsetBottom = -16;
        var bagColumn = new VBoxContainer();
        bottom.AddChild(bagColumn);
        penLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(penLabel);
        bagLabel = MakeLabel("", 15, Colors.White);
        bagColumn.AddChild(bagLabel);
        bagRow = new HBoxContainer();
        bagRow.AddThemeConstantOverride("separation", 6);
        bagColumn.AddChild(bagRow);

        promptLabel = MakeLabel("", 18, Colors.White);
        promptLabel.AddThemeConstantOverride("outline_size", 6);
        promptLabel.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        promptLabel.HorizontalAlignment = HorizontalAlignment.Center;
        promptLabel.AnchorLeft = 0;
        promptLabel.AnchorRight = 1;
        promptLabel.AnchorTop = promptLabel.AnchorBottom = 1;
        promptLabel.OffsetTop = promptLabel.OffsetBottom = -110;
        AddChild(promptLabel);

        Session.BagChanged += RefreshBag;
        RefreshBag();
        if (ScreenshotPath != null) screenshotCountdown = ScreenshotFrames;
    }

    public override void _ExitTree() => Session.BagChanged -= RefreshBag;

    public override void _Process(double delta)
    {
        clockLabel.Text = Session.ClockText;
        helpLabel.Text = $"{Help}  ·  {Engine.GetFramesPerSecond():0} fps";
        penLabel.Text = Session.PenText;
        promptLabel.Text = Session.Prompt;
        if (screenshotCountdown > 0 && --screenshotCountdown == 0) SaveScreenshotAndQuit();
    }

    /// <summary>La bolsa: cuántos lleva y un cuadrado del color de cada uno.</summary>
    void RefreshBag()
    {
        foreach (var child in bagRow.GetChildren()) child.QueueFree();
        foreach (var rabbit in Session.Bag)
        {
            var swatch = new Panel { CustomMinimumSize = new Vector2(30, 30) };
            swatch.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = Palette.ForCreature(rabbit, Session.ColorGene),
                BorderColor = new Color(0, 0, 0, 0.8f),
                BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
                CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
            });
            // Con codominancia, una mancha del otro color en la esquina.
            if (Session.ColorGene is { } gene && rabbit.PatchValue(gene.Index) is { } patch)
                swatch.AddChild(new ColorRect { Color = Palette.FromDisk(patch), Position = new Vector2(15, 15), Size = new Vector2(11, 11) });
            bagRow.AddChild(swatch);
        }
        bagLabel.Text = Session.BagText;
    }

    void SaveScreenshotAndQuit()
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(ScreenshotPath!);
        GD.Print(error == Error.Ok ? $"Captura guardada en {ScreenshotPath}" : $"No pude guardar la captura: {error}");
        Session.PrintStats();
        if (ExtraStats != null) GD.Print(ExtraStats());
        GetTree().Quit();
    }

    static PanelContainer Panel(Node parent, Vector2 at)
    {
        var panel = new PanelContainer { Position = at };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Palette.PanelBg,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8,
        });
        parent.AddChild(panel);
        return panel;
    }

    static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
