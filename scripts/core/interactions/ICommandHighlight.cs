namespace Kuros.Core.Interactions;

/// <summary>指令层只通知选中状态，目标自行合并玩家靠近等高亮来源。</summary>
public interface ICommandHighlight
{
    void SetCommandHighlighted(bool highlighted);
}
