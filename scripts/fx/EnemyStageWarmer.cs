using Godot;
using Kuros.Systems.Stage;

namespace Kuros.Fx
{
    /// <summary>
    /// 敌人资源预热器（Autoload）。每次进程串行预热一轮，酒店装配首关或后台加载房间时等待。
    /// </summary>
    public partial class EnemyStageWarmer : Node
    {
        [Export] public bool WarmOnReady { get; set; } = true;
        [Export] public Godot.Collections.Array<string> EnemySceneDirs { get; set; } = new() { "res://scenes/actors/characters" };
        /// <summary>只预热此前缀的场景（空 = 预热目录内全部 .tscn）。</summary>
        [Export] public string EnemyFilePrefix { get; set; } = "Enemy_";

        private bool _warmed;

        public override void _Ready()
        {
            if (WarmOnReady)
                CallDeferred(nameof(StartWarm));
        }

        private async void StartWarm()
        {
            if (DisplayServer.GetName() == "headless") return;
            // 先让启动场景完成首帧，避免敌人冷读阻塞标题出现。
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
            await WarmUpAllAsync();
        }

        /// <summary>预热所有敌人场景（串行，每场景渲染两帧）。重复调用安全。
        /// headless（导出/CI 工具场景）下跳过——无渲染，预热无意义且部分资源加载会抛异常。</summary>
        public async System.Threading.Tasks.Task WarmUpAllAsync()
        {
            if (_warmed) return;
            _warmed = true;
            SetProcess(false);

            if (DisplayServer.GetName() == "headless") return;

            foreach (var dir in EnemySceneDirs)
            {
                using var d = DirAccess.Open(dir);
                if (d == null) continue;

                d.ListDirBegin();
                string fileName;
                while ((fileName = d.GetNext()) != "")
                {
                    if (d.CurrentIsDir()) continue;
                    if (!fileName.EndsWith(".tscn")) continue;
                    if (!string.IsNullOrEmpty(EnemyFilePrefix) && !fileName.StartsWith(EnemyFilePrefix)) continue;

                    try
                    {
                        // 敌人可能也是房间的依赖。每次同步加载前都让后台房间请求先结束。
                        while (StageSession.BlocksEnemyWarmup)
                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        var scene = GD.Load<PackedScene>($"{dir}/{fileName}");
                        if (scene != null)
                            await WarmUpAsync(scene);
                    }
                    catch (System.Exception ex)
                    {
                        GD.PushWarning($"[EnemyStageWarmer] 预热失败（跳过）：{fileName} — {ex.Message}");
                    }
                }
                d.ListDirEnd();
            }
        }

        /// <summary>静默实例化单个敌人场景：全透明（可见但不可见）、渲染两帧后销毁。
        /// 位置使用当前相机坐标，启动时尚无相机则使用原点。</summary>
        private async System.Threading.Tasks.Task WarmUpAsync(PackedScene scene)
        {
            var instance = scene.Instantiate<Node>();
            ParticleEffectWarmer.DisableCollisions(instance);
            if (instance is Node2D n2d)
            {
                n2d.Position = GetViewport().GetCamera2D()?.GlobalPosition ?? Vector2.Zero;
                n2d.Modulate = new Color(1f, 1f, 1f, 0f); // 可见但全透明——照常提交渲染触发编译
            }
            AddChild(instance);

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            instance.QueueFree();
        }
    }
}
