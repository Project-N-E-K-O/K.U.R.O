using System;
using Godot;

namespace Kuros.Core.Interactions;

/// <summary>一次说明的只读展示快照；Identity用于确认时核对原业务实例。</summary>
public sealed record InteractionBubbleData(string Title, string Description, string ActionText,
    bool CanConfirm, string Reason = "", object? Identity = null,
    bool ShowAction = true, bool EmphasizeTitle = false);

/// <summary>世界说明来源。范围、资格和业务留在来源中，UI只消费数据并请求确认。</summary>
public interface IWorldInteractionSource
{
    Node InteractionNode { get; }
    string ActionName { get; }
    GameActor? FindInteractionPlayer();
    bool IsInteractionAvailable(GameActor actor);
    Vector2 InteractionPosition { get; }
    bool HasInteractionBubble(GameActor actor);
    bool AutoOpenBubble { get; }
    Node2D BubbleAnchor { get; }
    PackedScene? BubbleScene { get; }
    InteractionBubbleData DescribeBubble(GameActor actor);
    bool ConfirmBubble(GameActor actor, InteractionBubbleData expected);
    void RetractWorldHint(Action completed);
}
