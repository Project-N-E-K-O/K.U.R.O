using System.Collections.Generic;
using Godot;

namespace Kuros.Fx
{
    /// <summary>首帧绘制后逐个预热粒子。普通序列帧由所属场景或生成器加载。</summary>
    public partial class ParticleEffectWarmer : Node
    {
        [Export] public Godot.Collections.Array<PackedScene> ScenesToWarm { get; set; } = new();
        [Export] public bool WarmOnReady { get; set; } = true;

        private bool _warmed;
        private readonly Queue<PackedScene> _pending = new();
        private Node? _active;
        private int _nextFrame;

        public override void _Ready()
        {
            SetProcess(false);
            if (WarmOnReady)
                CallDeferred(MethodName.WarmUpAll);
        }

        public void WarmUpAll()
        {
            if (_warmed || DisplayServer.GetName() == "headless") return;
            _warmed = true;
            var seen = new HashSet<PackedScene>();
            foreach (var scene in ScenesToWarm)
                if (scene != null && seen.Add(scene))
                    WarmUp(scene);
        }

        /// <summary>手动预热也使用相同队列，避免在同一帧创建整批粒子。</summary>
        public void WarmUp(PackedScene scene)
        {
            if (DisplayServer.GetName() == "headless") return;
            _pending.Enqueue(scene);
            SetProcess(true);
        }

        public override void _Process(double delta)
        {
            var frame = Engine.GetFramesDrawn();
            if (frame == 0 || frame < _nextFrame) return;
            if (IsInstanceValid(_active)) _active!.QueueFree();
            _active = null;
            if (!_pending.TryDequeue(out var scene))
            {
                SetProcess(false);
                return;
            }

            var instance = scene.Instantiate<Node>();
            if (instance == null) return;
            _active = instance;
            _nextFrame = frame + 2;
            DisableCollisions(instance);
            if (instance is Node2D n2d)
            {
                n2d.Position = GetViewport().GetCamera2D()?.GlobalPosition ?? Vector2.Zero;
                n2d.Modulate = Colors.Transparent;
            }
            AddChild(instance);
            StartParticles(instance);
        }

        private static void StartParticles(Node node)
        {
            if (node is GpuParticles2D particles)
            {
                particles.Emitting = true;
                particles.Restart();
            }
            foreach (Node child in node.GetChildren(includeInternal: true))
                StartParticles(child);
        }

        internal static void DisableCollisions(Node node)
        {
            // 同时禁用形状，避免场景的 _Ready 重设碰撞层后重新参与物理检测。
            switch (node)
            {
                case CollisionObject2D collisionObject:
                    collisionObject.CollisionLayer = 0;
                    collisionObject.CollisionMask = 0;
                    break;
                case CollisionShape2D shape:
                    shape.Disabled = true;
                    break;
                case CollisionPolygon2D polygon:
                    polygon.Disabled = true;
                    break;
            }

            foreach (Node child in node.GetChildren(includeInternal: true))
                DisableCollisions(child);
        }
    }
}
