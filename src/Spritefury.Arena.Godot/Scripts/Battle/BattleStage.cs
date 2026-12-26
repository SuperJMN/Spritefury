using Godot;
using Spritefury.Arena.Godot.Rendering;

namespace Spritefury.Arena.Godot.Battle;

public enum StageLayer
{
    Background,
    BetweenActors,
    FrontActors,
    SceneOverlay,
    TopOverlay,
}

/// <summary>The 800x450 battle scene: background, two actors and the effect layers between them.</summary>
public partial class BattleStage : Node2D
{
    public const float SceneWidth = 800f;
    public const float SceneHeight = 450f;

    private readonly Dictionary<StageLayer, Node2D> layers = new();
    private Node2D world = null!;
    private PackSprite background = null!;
    private Vector2 cameraOffset;
    private float cameraZoom = 1f;

    public ActorNode Player { get; private set; } = null!;

    public ActorNode Enemy { get; private set; } = null!;

    public static Vector2 SceneCenter => new(SceneWidth / 2f, SceneHeight / 2f);

    public Vector2 CameraOffset
    {
        get => cameraOffset;
        set
        {
            cameraOffset = value;
            ApplyCamera();
        }
    }

    public float CameraZoom
    {
        get => cameraZoom;
        set
        {
            cameraZoom = value;
            ApplyCamera();
        }
    }

    public override void _Ready()
    {
        world = new Node2D { Name = "World" };
        AddChild(world);

        var gradient = new Gradient
        {
            Offsets = [0f, 0.55f, 1f],
            Colors = [new Color("#7FB58C"), new Color("#D7C287"), new Color("#5E8BA7")],
        };
        world.AddChild(new TextureRect
        {
            Texture = new GradientTexture2D { Gradient = gradient, FillFrom = Vector2.Zero, FillTo = Vector2.One },
            Size = new Vector2(SceneWidth, SceneHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });

        background = new PackSprite { Fill = true, BoxSize = new Vector2(SceneWidth, SceneHeight), Position = SceneCenter };
        world.AddChild(background);

        AddLayer(StageLayer.Background);
        Enemy = new ActorNode(ActorLayoutProfile.Enemy, isPlayerSide: false) { Name = "Enemy" };
        world.AddChild(Enemy);
        AddLayer(StageLayer.BetweenActors);
        Player = new ActorNode(ActorLayoutProfile.Player, isPlayerSide: true) { Name = "Player" };
        world.AddChild(Player);
        AddLayer(StageLayer.FrontActors);
        AddLayer(StageLayer.SceneOverlay);
        AddLayer(StageLayer.TopOverlay);
    }

    public Node2D Layer(StageLayer layer) => layers[layer];

    public void SetBackground(string? path, bool animated)
    {
        background.Clip = SpriteAssets.Load(path, animated);
    }

    private void AddLayer(StageLayer layer)
    {
        var node = new Node2D { Name = layer.ToString() };
        layers[layer] = node;
        world.AddChild(node);
    }

    private void ApplyCamera()
    {
        world.Scale = new Vector2(cameraZoom, cameraZoom);
        world.Position = SceneCenter * (1f - cameraZoom) + cameraOffset;
    }
}
