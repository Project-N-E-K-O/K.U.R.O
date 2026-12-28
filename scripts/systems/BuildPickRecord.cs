namespace Kuros.Systems
{
    /// <summary>
    /// 按获得时间记录。普通卡失效表示已替换，黑卡失效表示备用或宿主核心未装配。
    /// </summary>
    public sealed class BuildPickRecord
    {
        public string EffectId = string.Empty;
        public int Stacks;
        public bool Active;
        /// <summary>宿主核心上次确认的黑卡槽位。备用、普通卡为 -1。换核时保留槽位。</summary>
        public int BlackSlot = -1;
    }
}
