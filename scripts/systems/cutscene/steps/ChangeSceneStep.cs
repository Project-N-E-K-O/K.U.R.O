using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Items.World;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Utils;

namespace Kuros.Systems.Cutscene
{
    /// <summary>
    /// 切换到指定场景。此步骤执行后当前场景会被销毁，后续步骤不会执行。
    /// 可选：在切换前等待指定延迟（例如配合 FadeStep 等待淡出完成后再切换）。
    ///
    /// 使用方式：
    ///   优先消费与目标路径一致的出租车预加载请求；
    ///   无缓存时按 ScenePath 切换（ChangeSceneToFile 语义）。
    ///   DelayBeforeChange → 切换前等待的秒数（默认 0，立即切换）
    /// </summary>
    [GlobalClass]
    public partial class ChangeSceneStep : CutsceneStep
    {
        internal const string HomeTaxiReturnMeta = "home_taxi_return";
        /// <summary>场景切换必须执行，即使过场被 skip 也不跳过。</summary>
        public override bool ExecuteOnSkip => true;

        /// <summary>目标场景路径（res:// 路径或 uid）。</summary>
        [Export(PropertyHint.File, "*.tscn")] public string ScenePath { get; set; } = "";

        /// <summary>切换前等待的秒数（可配合前置 FadeStep 使用）。</summary>
        [Export(PropertyHint.Range, "0,10,0.01")] public float DelayBeforeChange { get; set; } = 0f;

        /// <summary>
        /// 切换前清理 WorldItemSpawner 缓存，防止旧场景资源在新场景中占用内存。
        /// 与 ElevatorController 行为一致，跨关卡切换时建议开启。
        /// </summary>
        [Export] public bool ClearWorldItemCache { get; set; } = true;
        /// <summary>换场前云层盖满，目标楼层或住宅桌面就绪后揭开。</summary>
        [Export] public bool UseCloudTransition { get; set; }
        /// <summary>由目标 Stage_home 消费的一次性返程请求。</summary>
        [Export] public bool ReturnHomeByTaxi { get; set; }
        /// <summary>切入 Stage_home 时显示的电脑桌面页面。None 为普通换场。</summary>
        [Export] public HomeDesktopPage OpenHomeDesktop { get; set; }
        /// <summary>显式结束当前一轮。普通换场和单纯返家保持 None。</summary>
        [Export] public RunOutcome FinishRunAs { get; set; }

        public override async Task Execute(CutsceneContext ctx)
        {
            bool enterHomeDesktop = OpenHomeDesktop != HomeDesktopPage.None;
            bool endsRun = FinishRunAs != RunOutcome.None;
            GD.Print($"[Cutscene] ChangeSceneStep 开始，ScenePath={ScenePath}, Delay={DelayBeforeChange}");

            if (DelayBeforeChange > 0f)
            {
                float elapsed = 0f;
                while (elapsed < DelayBeforeChange && !ctx.IsSkipping && !ctx.IsCancelled)
                {
                    await ctx.NextFrame();
                    if (ctx.IsCancelled) return;
                    elapsed += (float)ctx.Manager.GetProcessDeltaTime();
                }
            }

            if (ctx.IsCancelled) return;

            var tree = ctx.Manager.GetTree();

            // 优先使用 TaxiController 预加载的场景（已在内存中，切换几乎瞬间）
            string configuredPath = ScenePath.StartsWith("uid://")
                ? ResourceUid.GetIdPath(ResourceUid.TextToId(ScenePath))
                : ScenePath;
            var preloaded = TaxiController.ConsumePreloadedScene(configuredPath, out var warmup);
            if (enterHomeDesktop && configuredPath != StageHomeArrivalController.HomeScenePath)
            {
                GD.PushError("[Cutscene] OpenHomeDesktop 需要将 ScenePath 指向 Stage_home");
                return;
            }
            if (endsRun && SaveManager.Instance is { HasRunToFinish: true } saves
                && !saves.FinishRun(FinishRunAs))
            {
                GD.PushError("[Cutscene] 保存结算失败，已保留本轮记录供重试");
                return;
            }
            string destination = preloaded?.ResourcePath ?? configuredPath;
            Kuros.UI.CloudSceneTransition? cloud = null;
            if (UseCloudTransition && (preloaded != null || !string.IsNullOrEmpty(ScenePath)))
                cloud = await Kuros.UI.CloudSceneTransition.CoverAsync(tree, destination, ctx);

            // 快速上车并跳过时，让尚未完成的资源请求在云层下继续轮询，避免主线程同步抢读。
            if (warmup != null && !ctx.IsCancelled) await warmup;
            if (ctx.IsCancelled || cloud != null && (!GodotObject.IsInstanceValid(cloud) || !cloud.IsInsideTree() || cloud.IsQueuedForDeletion()))
            {
                if (GodotObject.IsInstanceValid(cloud)) cloud!.QueueFree();
                return;
            }
            cloud?.CaptureArrival(ctx);

            if (ClearWorldItemCache)
            {
                WorldItemSpawner.ClearCache();
                GD.Print("[Cutscene] ChangeSceneStep: WorldItemSpawner 缓存已清理");
            }

            DialogicUtils.CleanupPersistentState(ctx.Manager);

            if (enterHomeDesktop)
            {
                var desktopError = StageHomeArrivalController.EnterFromDesktop(tree, preloaded, OpenHomeDesktop, cloud);
                if (desktopError != Error.Ok)
                {
                    cloud?.QueueFree();
                    GD.PushError($"[Cutscene] 无法打开返家桌面：{desktopError}");
                }
                else if (endsRun) RunStateReset.AfterSceneChange();
                return;
            }

            if (ReturnHomeByTaxi && !string.IsNullOrEmpty(destination))
                tree.Root.SetMeta(HomeTaxiReturnMeta, destination);

            Error error;
            if (preloaded != null)
            {
                GD.Print($"[Cutscene] ChangeSceneStep: 使用预加载场景切换 {preloaded.ResourcePath}");
                error = tree.ChangeSceneToPacked(preloaded);
            }
            else if (!string.IsNullOrEmpty(ScenePath))
            {
                GD.Print($"[Cutscene] ChangeSceneStep: 切换到路径 {ScenePath}");
                error = tree.ChangeSceneToFile(ScenePath);
            }
            else
            {
                GD.PrintErr("[Cutscene] ChangeSceneStep: ScenePath 未设置，跳过");
                error = Error.InvalidParameter;
            }

            if (error == Error.Ok)
            {
                if (endsRun) RunStateReset.AfterSceneChange();
                if (warmup != null)
                {
                    // 直到新场景 _Ready 完成首层规划，才释放预热资源引用。
                    await tree.ToSignal(tree, SceneTree.SignalName.SceneChanged);
                    System.GC.KeepAlive(warmup);
                }
                return;
            }
            if (ReturnHomeByTaxi) tree.Root.RemoveMeta(HomeTaxiReturnMeta);
            cloud?.QueueFree();
        }
    }
}
