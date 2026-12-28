using Godot;
using Kuros.Fx;
using Kuros.Scenes;
using System.Collections.Generic;

namespace Kuros.Environments;

/// <summary>由所属警报统一推进。自然停火后继续更新已发出的攻击，停机时立即撤销。</summary>
[GlobalClass]
public abstract partial class AlarmAttack : Node2D
{
    internal abstract void Fire(RoomScope2D scope, SamplePlayer player, RandomNumberGenerator random);
    internal virtual void Advance(float delta) { }
    internal abstract void Cancel();
    internal virtual IReadOnlyList<ExplosionEffect> Blasts => System.Array.Empty<ExplosionEffect>();

    public override void _ExitTree() => Cancel();
}
