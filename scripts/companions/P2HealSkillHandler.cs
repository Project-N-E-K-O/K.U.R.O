using Godot;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2HealSkillHandler : P2TreatmentHandler
{
    [Export(PropertyHint.Range, "1,500,1")] public int HealAmount { get; set; } = 30;
    [Export(PropertyHint.Range,"0,1,0.01")] public float EmergencyRatio { get; set; } = .25f;

    [Export] public PackedScene? HealEffect { get; set; }
    public override string GetHandlerTypeNormalized() => "heal";
    internal override bool AutomaticOnly => true;
    internal override void ScalePower(float scale) => HealAmount = Mathf.Max(1, Mathf.RoundToInt(HealAmount * scale));

    internal override bool Automatic(P2SupportExecutor executor) =>
        executor.Actor.CanApproachForSupport && executor.Player.CurrentHealth > 0 &&
        executor.Player.CurrentHealth < executor.Player.MaxHealth * EmergencyRatio;

    internal override bool CanContinue(P2SupportExecutor executor) =>
        executor.Player.CurrentHealth < executor.Player.MaxHealth;

    internal override bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail)
    {
        int amount = Heal(executor, Mathf.RoundToInt(HealAmount * executor.GetCurrentHealPowerMultiplier()), true, HealEffect);
        detail = $"恢复 {amount}";
        return amount > 0;
    }

    internal static int Heal(P2SupportExecutor executor, int requested, bool announce, PackedScene? effect)
    {
        var player = executor.Player;
        int amount = Mathf.Min(player.MaxHealth - player.CurrentHealth, requested);
        if (amount <= 0 || player.IsDeadOrDying || player.CurrentHealth <= 0) return 0;
        player.RestoreHealth(player.CurrentHealth + amount);
        Feedback(executor, amount, announce, effect);
        return amount;
    }

    internal static void Feedback(P2SupportExecutor executor, int amount, bool announce, PackedScene? effect)
    {
        executor.TotalHealFromSkills += amount;
        executor.Player.ShowHealingFeedback(amount, effect);
        if (announce) executor.Actor.Dialogue?.Speak(P2DialogueEvent.Healed, amount);
    }
}
