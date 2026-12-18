using Godot;
using System.Collections.Generic;

namespace Kuros.Companions
{
    [GlobalClass]
    public abstract partial class P2SupportSkillHandler : Resource
    {
        [Export] public string HandlerId { get; set; } = "p2_handler_base";

        public virtual string GetHandlerTypeNormalized() => "unknown";
        internal virtual void ScalePower(float scale) { }

        internal virtual bool Automatic(P2SupportExecutor executor) => false;
        internal virtual void StartAutomatic(P2SupportExecutor executor, P2SupportSkillDefinition skill)
            => executor.CastAutomatic(skill);
        internal virtual bool AutomaticOnly => false;
        internal virtual bool ManualOnly => false;
        internal virtual IEnumerable<P2SkillChoice> Choices(P2SupportExecutor executor, P2SupportSkillDefinition skill, Vector2 aim)
        {
            yield return new(skill, skill.DisplayName, aim);
        }

        internal abstract bool Apply(P2SupportExecutor executor, P2SkillChoice choice, out string detail);
    }
}
