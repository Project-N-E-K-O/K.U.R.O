using Godot;
using Kuros.Core;
using Kuros.Core.Effects;

/// <summary>隔离玩法检查用的无美术玩家，不进入正式场景。</summary>
public partial class ChallengeProbePlayer : SamplePlayer
{
    public override void _Ready()
    {
        BaseMaxHealth = MaxHealth; CurrentHealth = MaxHealth; AddToGroup("player");
        typeof(GameActor).GetProperty("EffectController")!.SetValue(this, GetNode<EffectController>("EffectController"));
    }
    public override void _Process(double delta) { }
    public override void _PhysicsProcess(double delta) { }
    public override void _ExitTree() { }
    public override void _Draw() { DrawCircle(new Vector2(0,-40), 40, new Color(.2f,.8f,1)); DrawCircle(Vector2.Zero,12,Colors.White); }
}
