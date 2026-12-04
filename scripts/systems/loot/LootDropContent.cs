using Godot;

namespace Kuros.Systems.Loot;

/// <summary>一次掉落实例的内容。新增奖励类型时扩展此资源，抽取与死亡结算无需增加类型分支。</summary>
[GlobalClass]
public abstract partial class LootDropContent : Resource
{
    public abstract bool IsValid { get; }

    /// <summary>合法的空结果；被抽中后结束本次选择，不生成节点，也不重新抽取。</summary>
    public virtual bool IsEmpty => false;

    /// <summary>生成一份内容，成功生成一个世界实例时返回 true；空结果和生成失败返回 false。</summary>
    public abstract bool Spawn(LootSpawnContext context);
}
