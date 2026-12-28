using Godot;
using System.Collections.Generic;

namespace Kuros.Companions
{
    [GlobalClass]
    public abstract partial class P2SupportSkillHandler : Resource
    {
        [Export] public string HandlerId { get; set; } = "p2_handler_base";
        /// <summary>在普通自动技能判定完毕后再检查，以免连续出手挤占治疗等动作。</summary>
        [Export] public bool EvaluateLast { get; set; }

        public virtual string GetHandlerTypeNormalized() => "unknown";
        internal virtual void ScalePower(float scale) { }

        internal virtual bool Automatic(P2SupportExecutor executor) => false;
        internal virtual void StartAutomatic(P2SupportExecutor executor, P2SupportSkillDefinition skill)
            => executor.CastAutomatic(skill);
        internal virtual bool AutomaticOnly => false;
        internal virtual bool ManualOnly => false;
        // 可延后执行的手动技能须提供无副作用的起手检查。
        internal virtual bool CanQueueManual(P2SupportExecutor executor, P2SkillChoice choice) => false;
        internal virtual IEnumerable<P2SkillChoice> Choices(P2SupportExecutor executor, P2SupportSkillDefinition skill, Vector2 aim)
        {
            yield return new(skill, skill.DisplayName, aim);
        }

        internal abstract bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail);
    }
}
