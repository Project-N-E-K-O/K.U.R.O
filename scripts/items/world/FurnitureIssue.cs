namespace Kuros.Items.World;

/// <summary>一次出货的身份。只沿原件的拾取、放下和投掷流程传递，房间卸载后不可复用。</summary>
internal sealed class FurnitureIssue
{
    internal RigidBodyWorldItemEntity? Entity { get; private set; }
    internal SamplePlayer? Holder { get; private set; }
    internal bool Closed { get; set; }
    internal bool CanDeploy => !Closed && Entity == null && Holder is { } player
        && Godot.GodotObject.IsInstanceValid(player) && player.InventoryComponent?.FurnitureSlotStack?.Issue != this;

    internal void Deploy(RigidBodyWorldItemEntity entity)
    {
        Entity = entity;
        Holder = null;
        entity.KeepAfterLanding = true;
        entity.KeepThrowLimit = 0;
    }

    internal void Hold(SamplePlayer player)
    {
        Entity = null;
        Holder = player;
    }
}
