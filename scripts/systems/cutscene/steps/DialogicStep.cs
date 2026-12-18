using System.Threading.Tasks;
using Godot;
using Kuros.Utils;

namespace Kuros.Systems.Cutscene
{
    /// <summary>
    /// 在过场序列中播放一段 Dialogic Timeline。
    ///
    /// 使用方式：
    ///   TimelinePath → "res://dialogic/timeline/xxx.dtl"（或 Timeline 名称）
    ///   CharacterPath → （可选）角色资源路径，用于气泡对话框定位
    ///   BubbleAnchorPath → 气泡锚点节点路径（配合 CharacterPath 使用）
    ///
    /// 行为：
    ///   - Execute() 启动 Timeline，并按播放编号等待结束
    ///   - 跳过和超时只结束本步骤启动的对白
    /// </summary>
    [GlobalClass]
    public partial class DialogicStep : CutsceneStep
    {
        [Export(PropertyHint.File, "*.dtl")] public string TimelinePath { get; set; } = "";

        /// <summary>
        /// Dialogic 样式名称（在 Dialogic 编辑器 → Styles 中设置的名字）。
        /// 留空则使用项目默认样式（通常是全屏 VN 对话框，会遮住游戏画面）。
        /// 过场对话推荐填 "textbubble_A" 以使用世界空间气泡，不遮挡角色。
        /// </summary>
        [Export] public string StyleName { get; set; } = "textbubble_A";

        /// <summary>
        /// （可选）角色资源路径（.dch），填写后气泡对话框会跟随 BubbleAnchorPath 节点显示。
        /// </summary>
        [Export(PropertyHint.File, "*.dch")] public string CharacterPath { get; set; } = "";

        /// <summary>
        /// 气泡对话框锚点的绝对节点路径（需从场景根可访问）。
        /// 例如："/root/BattleScene/NPC/Marker2D"
        /// </summary>
        [Export] public NodePath BubbleAnchorPath { get; set; } = new NodePath();

        /// <summary>
        /// true（默认）：阻塞执行，等待 timeline_ended 后才执行下一步。
        /// false：启动 Timeline 后立即返回，对话在后台继续，过场序列继续推进。
        /// </summary>
        [Export] public bool WaitForCompletion { get; set; } = true;

        /// <summary>
        /// 定时结束（秒）：0 = 不超时。大于 0 时，Timeline 启动后超过此时长（无论玩家是否看完文本）
        /// 请求结束本次对话，继续后续过场步骤。用于防止过长对话卡住流程。
        /// </summary>
        [Export(PropertyHint.Range, "0,120,0.5")] public float TimeoutSeconds { get; set; } = 0f;

        public override async Task Execute(CutsceneContext ctx)
        {
            if (string.IsNullOrEmpty(TimelinePath))
            {
                GD.PushError("[DialogicStep] TimelinePath 未设置！");
                return;
            }

            if (ctx.IsSkipping)
            {
                GD.Print("[DialogicStep] 跳过（IsSkipping）");
                return;
            }

            if (ctx.IsCancelled) return;
            var bridge = DialogicUtils.Bridge(ctx.Manager);
            if (bridge == null)
            {
                GD.PushError("[DialogicStep] 找不到 DialogicBridge autoload。");
                return;
            }

            var anchor = BubbleAnchorPath.IsEmpty ? null : ctx.Manager.GetNodeOrNull<Node2D>(BubbleAnchorPath);
            if (!BubbleAnchorPath.IsEmpty && anchor == null)
                GD.PushWarning($"[DialogicStep] 找不到气泡锚点节点：{BubbleAnchorPath}");

            var playback = DialogicUtils.Play(bridge, TimelinePath, style: StyleName,
                character: CharacterPath, anchor: anchor);
            if (playback == 0) return;

            if (!WaitForCompletion)
            {
                if (TimeoutSeconds > 0f)
                    ctx.Tree.CreateTimer(TimeoutSeconds).Timeout += () => DialogicUtils.RequestEnd(bridge, playback);
                return;
            }

            ulong startMs = Time.GetTicksMsec();
            while (GodotObject.IsInstanceValid(bridge) && bridge.Get("active_id").AsInt64() == playback)
            {
                if (ctx.IsCancelled || ctx.IsSkipping ||
                    (TimeoutSeconds > 0f && Time.GetTicksMsec() - startMs >= TimeoutSeconds * 1000f))
                {
                    DialogicUtils.RequestEnd(bridge, playback);
                    return;
                }
                await ctx.NextFrame();
            }
        }
    }
}
