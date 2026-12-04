using Godot;

namespace Kuros.Systems.Loot;

/// <summary>有权重的无掉落结果；合法参与抽取，被选中后不生成任何对象。</summary>
[GlobalClass]
public partial class NoDropLootContent : LootDropContent
{
    public override bool IsValid => true;
    public override bool IsEmpty => true;
    public override bool Spawn(LootSpawnContext context) => false;
}
