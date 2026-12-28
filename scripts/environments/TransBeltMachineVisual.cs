using Godot;
using Kuros.Core.Interactions;
using Kuros.Items.World;

namespace Kuros.Environments;

/// <summary>只驱动机身材质。每个口独立蓄力及回弹，阴影、出口与物理形状保持静止。</summary>
[GlobalClass]
public partial class TransBeltMachineVisual : Sprite2D
{
    [Export] public TransBeltMachine? PortA { get; set; }
    [Export] public TransBeltMachine? PortB { get; set; }
    [Export(PropertyHint.Range, "0.05,0.6,0.01,suffix:s")] public float AnticipationSeconds { get; set; } = 0.20f;
    [Export(PropertyHint.Range, "0.1,1,0.01,suffix:s")] public float ReboundSeconds { get; set; } = 0.38f;
    /// <summary>沿口朝外的方向预查家具。只影响动画，不扩大实际吞货范围。</summary>
    [Export(PropertyHint.Range, "0,400,5,suffix:px")] public float IntakeLookahead { get; set; } = 120;

    private sealed class Pulse
    {
        public bool Intake;
        public RigidBodyWorldItemEntity? Previous;
        public float Distance;
        public float Charge;
        public float Recovery = 1;
        public Vector4 Mouth;

        public void Reset()
        {
            Previous = null;
            Charge = 0;
            Recovery = 1;
        }
    }

    private readonly Pulse _a = new(), _b = new();
    private double _clock;

    public override void _Ready() => ProcessPhysicsPriority = 10;

    public override void _PhysicsProcess(double delta)
    {
        if (Material is not ShaderMaterial material || Texture == null) return;
        bool running = Running(PortA) || Running(PortB);
        if (running) _clock += delta;
        float a = AnimatePort(PortA, _a, (float)delta);
        float b = AnimatePort(PortB, _b, (float)delta);
        if (a != 0) material.SetShaderParameter("mouth_a", _a.Mouth);
        if (b != 0) material.SetShaderParameter("mouth_b", _b.Mouth);
        // 回弹量可以为负，吞吐模式与动画幅度分别传给材质。
        if (a != 0 || b != 0)
            material.SetShaderParameter("intake_ports", new Vector2(_a.Intake ? 1 : 0, _b.Intake ? 1 : 0));
        material.SetShaderParameter("drive", new Vector4((float)_clock, running ? 1 : 0, a, b));
    }

    private static bool Running(TransBeltMachine? port) =>
        WorldInteractionFocus.Valid(port) && port!.CanProcess() && port.IsPhysicsProcessing() && port.Running;

    private float AnimatePort(TransBeltMachine? port, Pulse pulse, float delta)
    {
        if (port == null || !Running(port))
        {
            pulse.Reset();
            return 0;
        }
        bool intake = port.RunningMode == TransBeltMachine.PortMode.Intake;
        if (pulse.Intake != intake)
        {
            pulse.Reset();
            pulse.Intake = intake;
        }
        Node2D? point = intake ? port.IntakeShape : port.SpawnPoint;
        if (!WorldInteractionFocus.Valid(point)) return 0;

        // 最近的外沿只决定朝向。保留口在贴图内的实际位置，供背面上盖和侧向双口定位。
        var rect = GetRect();
        var uv = (ToLocal(point!.GlobalPosition) - rect.Position) / rect.Size;
        var offset = uv - Vector2.One * 0.5f;
        Vector2 normal = Mathf.Abs(offset.X) > Mathf.Abs(offset.Y)
            ? new Vector2(Mathf.Sign(offset.X), 0) : new Vector2(0, Mathf.Sign(offset.Y));
        pulse.Mouth = new Vector4(uv.X, uv.Y, normal.X, normal.Y);

        float lead = Mathf.Max(AnticipationSeconds, 0.01f);
        if (port.Acted)
        {
            pulse.Previous = null;
            pulse.Charge = 0;
            pulse.Recovery = 0;
        }
        else
        {
            pulse.Recovery = Mathf.Min(1, pulse.Recovery + delta / Mathf.Max(ReboundSeconds, 0.01f));
            if (intake)
            {
                bool approaching = Approaching(port, pulse, GlobalTransform.BasisXform(normal), point.GlobalPosition);
                pulse.Charge = Mathf.MoveToward(pulse.Charge, approaching ? 1 : 0, delta / lead);
            }
            else
            {
                pulse.Previous = null;
                lead = Mathf.Min(lead, (float)port.IntervalSeconds);
                pulse.Charge = port.Remaining < lead && port.CanPrepareDispense()
                    ? 1 - (float)port.Remaining / lead : 0;
            }
        }
        float t = pulse.Recovery;
        float bounce = Mathf.Cos(t * Mathf.Tau * 1.35f) * (1 - t) * (1 - t);
        return Mathf.Lerp(bounce, 1, Mathf.SmoothStep(0, 1, pulse.Charge));
    }

    private bool Approaching(TransBeltMachine port, Pulse pulse, Vector2 outward, Vector2 origin)
    {
        RigidBodyWorldItemEntity? nearest = null;
        float distance = float.PositiveInfinity;
        if (IntakeLookahead > 0)
        {
            foreach (var item in port.IntakeCandidates(outward * IntakeLookahead))
            {
                if (!item.CanIntake) continue;
                float d = (item.PlatformGroundPosition - origin).Dot(outward);
                if (d <= 0 || d >= distance) continue;
                nearest = item;
                distance = d;
            }
        }
        bool approaching = nearest != null && nearest == pulse.Previous && distance < pulse.Distance - 0.001f;
        pulse.Previous = nearest;
        pulse.Distance = distance;
        return approaching;
    }
}
