using Godot;
using Kuros.Core;
using Kuros.Core.Interactions;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.Systems.Loot;

namespace Kuros.Builds.BuildCore;

/// <summary>一颗落地核心。气泡的确认身份绑定当前实例，不接受已换页或飞行中的请求。</summary>
[GlobalClass]
public partial class CorePickupZone : WorldActionInteractable
{
    [Export] public Node2D Visual { get; set; } = null!;
    [Export] public ShaderMaterial? FocusOutline { get; set; }
    [ExportGroup("Landing Bounce")]
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public float BounceHeight { get; set; } = 22;
    [Export(PropertyHint.Range, "1,40,0.1,or_greater")] public float BounceSpeed { get; set; } = 15;
    [Export(PropertyHint.Range, "0.1,30,0.1,or_greater")] public float BounceDamping { get; set; } = 7;
    internal BuildCoreDefinition Definition { get; private set; } = null!;
    private CoreParcel _source = null!;
    private Vector2 _rest;
    private float _bounceTime;
    private bool _bouncing;
    private bool _outlined;
    private Material? _normalMaterial;

    internal void Configure(CoreParcel source, BuildCoreDefinition definition, LootDropPresentation presentation,
        LootDropMotionPlan plan)
    {
        Definition = definition;
        _source = source;
        _normalMaterial = Visual.Material;
        var art = definition.OrbScene?.Instantiate();
        if (art is Node2D drawing) Visual.AddChild(drawing);
        else
        {
            art?.Free();
            var sprite = new Sprite2D { Texture = definition.Icon ?? source.FallbackIcon };
            if (sprite.Texture != null)
                sprite.Scale = Vector2.One * source.IconSize / Mathf.Max(1, Mathf.Max(sprite.Texture.GetWidth(), sprite.Texture.GetHeight()));
            Visual.AddChild(sprite);
        }
        if (presentation.Animate)
        {
            _rest = Visual.Position;
            _bouncing = plan.Height > 0 && BounceHeight > 0;
            LootDropMotion.Prepare(this, presentation, plan);
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (FocusOutline != null && _outlined != HasInteractionFocus)
        {
            _outlined = HasInteractionFocus;
            Visual.Material = _outlined ? FocusOutline : _normalMaterial;
        }
        if (!_bouncing || LootDropMotion.IsInFlight(this)) return;

        // 触地后只移动外观，阴影、交互范围和气泡锚点留在落点。
        _bounceTime += (float)delta;
        float amplitude = BounceHeight * Mathf.Exp(-_bounceTime * Mathf.Max(0.1f, BounceDamping));
        if (amplitude < 0.1f)
        {
            Visual.Position = _rest;
            _bouncing = false;
            return;
        }
        Visual.Position = _rest + Vector2.Up * (amplitude * Mathf.Abs(Mathf.Sin(_bounceTime * BounceSpeed)));
    }

    public override bool AutoOpenBubble => true;
    public override bool HasInteractionBubble(GameActor actor) => Definition != null && IsEnabled;
    protected override string GetPrompt(GameActor actor) => "[{KEY}]";
    protected override bool CanActivate(GameActor actor) =>
        actor is SamplePlayer player && WorldInteractionFocus.Valid(_source) && _source.Owns(this)
        && BuildSelectionManager.Instance?.CanEquipCore(player, Definition) == true;

    public override InteractionBubbleData DescribeBubble(GameActor actor)
    {
        bool can = CanActivate(actor);
        string reason = !Definition.Equippable ? Definition.LockedReason : !can ? "暂时无法装配" : "";
        return new(Definition.DisplayName, Definition.Description,
            BuildSelectionManager.Instance?.SelectedCore == null ? "装配" : "替换", can, reason, this, ShowAction:can);
    }

    private bool Take(GameActor actor) => CanActivate(actor) && IsInteractionAvailable(actor)
        && _source.TrySwap(this, (SamplePlayer)actor);

    public override bool ConfirmBubble(GameActor actor, InteractionBubbleData expected) =>
        ReferenceEquals(expected.Identity, this) && Take(actor);
    protected override void PerformAction(GameActor actor) => Take(actor);
}
