using System.Collections.Generic;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Systems;

namespace Kuros.UI
{
    public partial class CoreHUD : Control
    {
        [Export] public MachineHeatGauge? MachinePanel { get; set; }
        [Export] public ReplicaGauge? ReplicaPanel { get; set; }
        [Export] public ThrowChargeGauge? ThrowPanel { get; set; }

        [ExportGroup("Replica")]
        [Export] public Vector2 ReplicaOffset { get; set; } = new(-610, -330);

        [ExportGroup("Throw")]
        /// <summary>相对角色的侧向间距和圆心高度，随镜头缩放。</summary>
        [Export] public Vector2 ThrowOffset { get; set; } = new(-610, -330);

        [ExportGroup("Machine")]
        /// <summary>角色局部坐标下的侧向间距和圆心高度。面板上部给满热火焰留空。</summary>
        [Export] public Vector2 MachineOffset { get; set; } = new(-610, -330);

        [ExportGroup("Follow Player")]
        /// <summary>核心面板跟随玩家显示（世界坐标 → 屏幕坐标），关闭则按场景锚点定位（默认左下角）。</summary>
        [Export] public bool FollowPlayer { get; set; } = true;
        /// <summary>跟随平滑速度（越大跟得越紧，越小越滞后；指数平滑，值越大越灵敏）。</summary>
        [Export(PropertyHint.Range, "1,30,0.5")] public float SmoothSpeed { get; set; } = 10f;

        private readonly Dictionary<string, Control?> _panelMap = new();
        private MachineCoreEffect? _boundMachineCore;
        private ThrowCoreEffect? _boundThrowCore;
        private ReplicaCoreEffect? _boundReplicaCore;
        private Control? _activePanel;
        private bool _anchorsReset;

        // 两种圆形仪表在 60% 后逐渐恢复原色，图标与文字各自控制透明度。
        internal static float GaugeOpacity(float ratio, float lowOpacity) =>
            Mathf.Lerp(lowOpacity, 1f, Mathf.SmoothStep(0.6f, 1f, ratio));

        /// <summary>玩家引用(取"当前 holding 道具"的图标;缺失时回退核心默认图标)。SamplePlayer 在全局命名空间。</summary>
        private global::SamplePlayer? _player;

        public override void _Ready()
        {
            _panelMap[BuildClassConstants.Machine] = MachinePanel;
            _panelMap[BuildClassConstants.Replica] = ReplicaPanel;
            _panelMap[BuildClassConstants.Throw] = ThrowPanel;
        }

        public void BindMachineCore(MachineCoreEffect? effect)
        {
            _boundMachineCore = effect;
            if (effect != null) MachinePanel?.UpdateHeat(effect, 0f, snap: true);
        }

        internal void BindPlayer(global::SamplePlayer? player)
        {
            _player = player;
            _anchorsReset = false;
            if (player == null) ShowFor(string.Empty);
        }

        internal void BindReplicaCore(ReplicaCoreEffect effect)
        {
            _boundReplicaCore = effect;
            ReplicaPanel?.UpdateReplica(effect, 0f, snap: true);
        }

        public void BindThrowCore(ThrowCoreEffect? effect)
        {
            _boundThrowCore = effect;
            if (effect != null && _player != null) ThrowPanel?.UpdateCharge(effect, _player);
        }

        public override void _Process(double delta)
        {
            if (!IsInstanceValid(_player) || !_player!.IsInsideTree() || _player.IsQueuedForDeletion())
            {
                if (_activePanel != null) BindPlayer(null);
                return;
            }

            // 跟随玩家：将可见核心面板定位到玩家附近（世界坐标 → 屏幕坐标）
            if (FollowPlayer)
                UpdateFollowPlayer((float)delta);

            if (ReplicaPanel?.Visible == true)
            {
                if (!IsInstanceValid(_boundReplicaCore) || !_boundReplicaCore!.IsInsideTree()
                    || _boundReplicaCore.IsQueuedForDeletion()) ShowFor(string.Empty);
                else ReplicaPanel.UpdateReplica(_boundReplicaCore, (float)delta);
            }

            if (ThrowPanel?.Visible == true)
            {
                if (!IsInstanceValid(_boundThrowCore) || !_boundThrowCore!.IsInsideTree()
                    || _boundThrowCore.IsQueuedForDeletion()) ShowFor(string.Empty);
                else ThrowPanel.UpdateCharge(_boundThrowCore, _player);
            }

            if (MachinePanel?.Visible == true)
            {
                if (!IsInstanceValid(_boundMachineCore) || !_boundMachineCore!.IsInsideTree()
                    || _boundMachineCore.IsQueuedForDeletion()) ShowFor(string.Empty);
                else MachinePanel.UpdateHeat(_boundMachineCore, (float)delta);
            }
        }

        /// <summary>
        /// 把当前可见的核心面板定位到玩家位置附近（指数平滑跟随）。
        /// 玩家世界坐标经相机转屏幕坐标 + 偏移；首次调用时把面板锚点重置为 TopLeft
        /// （手动定位模式，避免场景左下角锚点干扰）并直接定位（不插值，防止从原点飞入）。
        /// </summary>
        private void UpdateFollowPlayer(float delta)
        {
            if (_activePanel == null) return;

            var playerToHud = GetGlobalTransformWithCanvas().AffineInverse() * _player!.GetGlobalTransformWithCanvas();
            Vector2 feet = playerToHud.Origin;
            var size = _activePanel.Size * _activePanel.Scale;
            var (offset, centerY) = _activePanel switch
            {
                MachineHeatGauge heat => (MachineOffset, heat.Art.Position.Y),
                ThrowChargeGauge charge => (ThrowOffset, charge.Art.Position.Y),
                ReplicaGauge replica => (ReplicaOffset, replica.Art.Position.Y),
                _ => (Vector2.Zero, 0f)
            };
            offset *= playerToHud.Scale.Abs();
            var targetPos = feet + offset - new Vector2(size.X, centerY * _activePanel.Scale.Y);
            if (targetPos.X < 0) targetPos.X = feet.X - offset.X;
            targetPos = targetPos.Clamp(Vector2.Zero, (Size - size).Max(Vector2.Zero));
            // 切换两侧时直接定位，避免横穿角色。
            if ((_activePanel.Position.X > feet.X) != (targetPos.X > feet.X)) _anchorsReset = false;

            if (!_anchorsReset)
            {
                _anchorsReset = true;
                _activePanel.AnchorLeft = 0;
                _activePanel.AnchorTop = 0;
                _activePanel.AnchorRight = 0;
                _activePanel.AnchorBottom = 0;
                _activePanel.Position = targetPos; // 首次直接定位，避免从原点插值飞入
                return;
            }

            // 指数平滑：SmoothSpeed 越大跟得越紧；帧率无关（1 - exp(-speed × delta)）
            float t = 1f - Mathf.Exp(-SmoothSpeed * delta);
            _activePanel.Position = _activePanel.Position.Lerp(targetPos, t);
        }

        public void ShowFor(string buildClass)
        {
            _boundMachineCore = null;
            _boundThrowCore = null;
            _boundReplicaCore = null;
            _anchorsReset = false;
            HideAll();
            _activePanel = null;
            if (_panelMap.TryGetValue(buildClass, out var panel) && panel != null)
            {
                panel.Visible = true;
                _activePanel = panel;
            }
        }

        public void HideAll()
        {
            foreach (var panel in _panelMap.Values)
            {
                if (panel != null) panel.Visible = false;
            }
        }
    }
}
