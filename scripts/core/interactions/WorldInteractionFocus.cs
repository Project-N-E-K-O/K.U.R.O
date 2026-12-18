using System;
using Godot;
using Kuros.Managers;
using Kuros.UI;
using Kuros.Systems.Cutscene;

namespace Kuros.Core.Interactions;

/// <summary>复用来源实际范围/距离，统一世界说明焦点和每帧动作消费；不执行任何业务。</summary>
public static class WorldInteractionFocus
{
    public const string Group = "world_interaction_sources";
    private static ulong _consumedFrame = ulong.MaxValue;
    private static string _consumedAction = "";
    private static readonly System.Collections.Generic.Dictionary<GameActor,Node> Reservations = new();
    public static bool Reserved(GameActor actor) => Reservations.TryGetValue(actor,out var owner) && Valid(owner);
    public static bool Reserve(GameActor actor,Node owner)
    {
        if (Reserved(actor) && Reservations[actor]!=owner) return false;
        Reservations[actor] = owner;
        InteractionBubblePresenter.For(actor)?.Close(true);
        return true;
    }
    public static void Release(GameActor actor,Node owner)
    {
        if (Reservations.TryGetValue(actor,out var current) && current==owner) Reservations.Remove(actor);
    }
    public static bool Valid(Node? node) => GodotObject.IsInstanceValid(node) && node!.IsInsideTree() && !node.IsQueuedForDeletion();
    public static bool Suspended(Node context) => context.GetTree().Paused || PauseManager.Instance?.IsPaused == true
        || DialogueManager.Instance?.IsDialogueActive == true || BuildSelectionManager.Instance?.IsSelectionActive == true
        || (context.GetTree().GetFirstNodeInGroup("cutscene_manager") is CutsceneManager cm && cm.IsPlaying);
    // SkillWindow是常驻技能栏，显示不阻止世界交互；技能详情由原PauseManager暂停。
    public static bool EventBelongsToFocusedAction(Node context, InputEvent input)
    {
        foreach(var node in context.GetTree().GetNodesInGroup(Group))
            if(node.GetViewport()==context.GetViewport() && node is IWorldInteractionSource s && s.FindInteractionPlayer() is {} actor)
            { var focus=Resolve(actor);return focus!=null && input.IsActionPressed(focus.ActionName); }
        return false;
    }

    public static IWorldInteractionSource? Resolve(GameActor actor)
    {
        if (!Valid(actor) || Suspended(actor) || Reserved(actor)) return null;
        var pinned = InteractionBubblePresenter.For(actor)?.PinnedSource;
        if (pinned != null && Valid(pinned.InteractionNode) && pinned.IsInteractionAvailable(actor)
            && pinned.HasInteractionBubble(actor)) return pinned;
        IWorldInteractionSource? best = null; float distance = float.PositiveInfinity;
        foreach (var node in actor.GetTree().GetNodesInGroup(Group))
        {
            if (node is not IWorldInteractionSource source || !Valid(node) || node.GetViewport() != actor.GetViewport()
                || !source.IsInteractionAvailable(actor)) continue;
            float candidate = actor.GlobalPosition.DistanceSquaredTo(source.InteractionPosition);
            if (candidate < distance || candidate == distance && node.GetInstanceId() < best!.InteractionNode.GetInstanceId())
            { best = source; distance = candidate; }
        }
        return best;
    }

    public static bool IsConsumed(string action) => _consumedFrame == Engine.GetProcessFrames() && _consumedAction == action;
    public static void Consume(string action) { _consumedFrame = Engine.GetProcessFrames(); _consumedAction = action; }
    public static bool BlocksWorldInput(Node context, string action) => IsConsumed(action)
        || context is GameActor actor && Reserved(actor)
        || InteractionBubblePresenter.For(context)?.OwnsAction(action) == true;
}
