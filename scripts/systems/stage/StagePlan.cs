using Godot;
using System.Collections.Generic;
using System.Linq;
using Kuros.Scenes;

namespace Kuros.Systems.Stage
{
    public sealed record StagePlan(StageConfig Config, IReadOnlyList<RoomType> RoomTypes, IReadOnlyList<string> RoomPaths,
        IReadOnlyList<Texture2D?> RoomIcons, IReadOnlyList<string> RoomNames)
    {
        internal GridFloorGenerator? GridLayout { get; init; }
        public readonly record struct PreviewRoom(string Text, Texture2D? Icon, RoomType? Type);

        public IEnumerable<PreviewRoom> GetElevatorPreview()
        {
            if (Config.IsHiddenFloor)
            {
                // 隐藏楼层连房型也不提供，避免补上默认图标后泄露路线。
                yield return new PreviewRoom("？？？", null, null);
                yield break;
            }

            int core = -1;
            for (int i = 0; i < RoomTypes.Count; i++)
                if (RoomTypes[i] == RoomType.BossCore)
                {
                    core = i;
                    break;
                }

            if (core >= 0)
            {
                yield return PreviewAt(core);
                yield break;
            }

            for (int i = 0; i < RoomTypes.Count; i++)
                yield return PreviewAt(i);
        }

        private PreviewRoom PreviewAt(int index)
        {
            var type = RoomTypes[index];
            var label = string.IsNullOrWhiteSpace(RoomNames[index]) ? DescribeRoomType(type) : RoomNames[index];
            return new PreviewRoom(label, RoomIcons[index], type);
        }

        public string DescribeRoute() => string.Join(" → ", GetElevatorPreview().Select(room => room.Text));

        internal static string DescribeRoomType(RoomType type) => type.Normalize() switch
        {
            RoomType.Begin => "入口",
            RoomType.Combat => "战斗",
            RoomType.Challenge => "挑战",
            RoomType.Boss => "Boss",
            RoomType.End => "终点",
            RoomType.BossWingLeft => "Boss 左翼",
            RoomType.BossCore => "Boss 中枢",
            RoomType.BossWingRight => "Boss 右翼",
            RoomType.Hidden => "？？？",
            RoomType.Shop => "商店",
            RoomType.Healing => "治疗",
            _ => type.ToString()
        };
    }
}
