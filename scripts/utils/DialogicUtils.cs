using Godot;

namespace Kuros.Utils
{
    /// <summary>
    /// Dialogic 生命周期管理工具。
    /// 在 ChangeSceneToFile/Packed 之前调用 CleanupPersistentState() 以清除跨场景泄漏的 Node 引用。
    /// </summary>
    public static class DialogicUtils
    {
        public static Node? Bridge(Node context) => context.GetNodeOrNull<Node>("/root/DialogicBridge");

        public static long Play(Node bridge, string path, string label = "", string style = "",
            string character = "", Node? anchor = null, Callable finished = default)
        {
            using Variant target = anchor == null ? default : Variant.From(anchor);
            return bridge.Call("play_timeline", path, label, style, character, target, finished).AsInt64();
        }

        public static void RequestEnd(Node? bridge, long playback)
        {
            if (playback != 0 && GodotObject.IsInstanceValid(bridge) && bridge!.IsInsideTree())
                bridge.Call("request_end", playback);
        }

        /// <summary>
        /// 清理 Dialogic 跨场景持久化状态，防止旧场景的 Node 引用泄漏到新创建的 Layout 中。
        /// </summary>
        public static void CleanupPersistentState(Node context)
        {
            var bridge = Bridge(context);
            if (bridge != null)
            {
                bridge.Call("reset_playback");
                return;
            }

            var dialogic = context.GetNodeOrNull("/root/Dialogic");
            if (dialogic != null && GodotObject.IsInstanceValid(dialogic) && dialogic.HasMethod("clear"))
                dialogic.Call("clear", 0); // FULL_CLEAR
        }
    }
}
