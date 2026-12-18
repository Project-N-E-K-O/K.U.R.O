using Godot;
using System.Linq;

namespace Kuros.Companions
{
    [GlobalClass]
    public partial class P2SupportSkillDefinition : Resource
    {
        [Export] public string SkillId { get; set; } = "p2_skill_base";
        [Export] public string DisplayName { get; set; } = "P2 支援技能";
        [Export] public string Description { get; set; } = string.Empty;
        [Export(PropertyHint.Range, "0,60,0.1")] public float CooldownSeconds { get; set; } = 3.0f;
        /// <summary>玩家和同伴之间的最大施放距离，0 表示仅限制同房。</summary>
        [Export(PropertyHint.Range, "0,5000,10,or_greater")] public float CastRange { get; set; } = 600;
        [Export] public bool AllowWhileMovingTask { get; set; }
        [Export] public bool ShowInCommandWheel { get; set; } = true;
        [Export] public bool AllowDecisionBridge { get; set; }
        [Export] public bool PlayAction { get; set; }
        [Export] public PackedScene? CastEffect { get; set; }
        [Export] public bool EffectOnPlayer { get; set; } = true;
        [Export(PropertyHint.Range, "0.05,30,0.05,or_greater")] public float EffectSeconds { get; set; } = 1;
        [Export] public P2SupportSkillHandler? Handler { get; set; }

        [ExportGroup("Progression")]
        [Export] public int UnlockPrice { get; set; } = 1;
        [Export] public Godot.Collections.Array<P2SkillBranch> Branches { get; set; } = new();

        internal P2SkillBranch? FindBranch(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var matches = Branches.Where(b => b != null && b.Id == id).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal P2SupportSkillDefinition CreateSkill(string branchId)
        {
            var branch = FindBranch(branchId);
            var skill = (P2SupportSkillDefinition)Duplicate();
            skill.Branches = new();
            skill.Handler = (P2SupportSkillHandler)(branch?.OverrideHandler ?? Handler!).Duplicate();
            if (branch != null)
            {
                if (branch.Description.Length > 0) skill.Description = branch.Description;
                skill.CooldownSeconds *= branch.CooldownScale;
                skill.CastRange *= branch.RangeScale;
                skill.Handler.ScalePower(branch.PowerScale);
            }
            return skill;
        }

        public string GetSkillTypeNormalized()
        {
            return Handler?.GetHandlerTypeNormalized() ?? "unknown";
        }
    }
}
