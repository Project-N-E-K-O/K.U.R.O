#if DEBUG
using Godot;
using Kuros.Builds.Machine;
using Kuros.Managers;

/// <summary>测试用的可撤销热量修改器，可在初始化时拒绝装配以验证回滚。</summary>
public partial class BlackCardTestEffect : MachineModifyHeatCapEffect, IBlackCardEffect
{
    [Export] public bool RejectOnApply { get; set; }

    protected override void OnApply()
    {
        if (RejectOnApply) Controller.RemoveEffect(this);
        else base.OnApply();
    }
}
#endif
