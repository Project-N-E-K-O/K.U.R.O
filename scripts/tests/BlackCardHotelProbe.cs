#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems.Stage;

// 使用正式酒店的规划、装配和卸载。只模拟电脑授权，不测试走门或桌面操作。
public partial class BlackCardHotelProbe : Node
{
    private int _checks;

    private void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        GD.Print($"[BlackCardHotel] PASS {message}");
        _checks++;
    }

    public override async void _Ready()
    {
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        var build = BuildSelectionManager.Instance;
        var originalPool = build.BlackCardPool;
        BattleSceneManager? hotel = null;
        int exit = 1;
        try
        {
            build.ResetForNewRun();
            build.BlackCardPool = new();
            BlackCardProbe.AddTestCards(build);
            hotel = GD.Load<PackedScene>("res://scenes/Stage_hotel.tscn").Instantiate<BattleSceneManager>();
            await CheckFloors(hotel, build);
            exit = 0;
        }
        catch (Exception error) { GD.PushError($"[BlackCardHotel] FAIL {error}"); }
        finally
        {
            if (IsInstanceValid(hotel)) hotel!.QueueFree();
            build.ResetForNewRun();
            build.BlackCardPool = originalPool;
            for (int i = 0; i < 5; i++) await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (exit == 0) GD.Print($"[BlackCardHotel] COMPLETE {_checks} checks");
            tree.Quit(exit);
        }
    }

    private async Task CheckFloors(BattleSceneManager hotel, BuildSelectionManager build)
    {
        var generator = hotel.GetNode<StageGeneratorManager>("StageGeneratorManager");
        var stages = hotel.GetNode<StageSession>("StageSession");
        var c = stages.AllConfigs.Single(config => config.StageId == "stage_2a");
        var d = stages.AllConfigs.Single(config => config.StageId == "stage_3a");
        stages.StartStage = c;
        generator.RandomSeed = 4959;
        var player = (SamplePlayer)hotel.Player;
        BlackCardTestSource? source = null;
        Exception? failure = null;
        generator.StageGenerationFailed += () => failure = new InvalidOperationException("酒店楼层装配失败");
        generator.StageGenerated += () =>
        {
            try
            {
                // 在首个物理帧前移到本次真实隐藏房的落点，避开首房的自动过场和战斗。
                var paths = generator.Catalog!.Rooms.Where(room => room.FloorTheme == stages.CurrentConfig!.FloorTheme
                    && room.LayoutKind == RoomLayoutKind.Grid && room.RoomType == RoomType.Hidden)
                    .Select(room => room.ScenePath).ToHashSet();
                var hidden = hotel.FindChildren("*", owned: false).OfType<GridRoomContent>()
                    .Single(room => paths.Contains(room.SceneFilePath));
                player.GlobalPosition = hidden.GetHiddenPortalAnchors().First().GetArrivalPosition();
                source = new BlackCardTestSource();
                hidden.AddChild(source);
            }
            catch (Exception error) { failure = error; }
        };

        async Task Arrive(StageConfig config)
        {
            var previous = source;
            source = null;
            if (!hotel.IsInsideTree()) AddChild(hotel);
            else stages.GoToStage(config);
            for (int i = 0; i < 360 && source == null && failure == null; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (failure != null) throw failure;
            if (source == null) throw new TimeoutException($"酒店未完成装配 {config.StageId}");
            for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Check(stages.CurrentConfig == config && !IsInstanceValid(previous)
                && BuildSelectionManager.Instance == build && hotel.Player == player && player.IsInsideTree()
                && RoomScope2D.TryResolveMember(player, out var room) && room != null
                && room.GetParent().IsAncestorOf(source), $"{config.StageId} 同一玩家到达新隐藏房，旧终端已卸载");
        }

        BlackCardSession Open()
        {
            if (!build.TryOpenBlackCards(player, source!, out var session, out var reason) || session == null)
                throw new InvalidOperationException($"本层电脑未能开启 {reason}");
            return session;
        }

        await Arrive(c);
        Check(build.EquipCore(player, build.CorePool.Single(core => core.BuildClass == "Machine")), "装配机械核心");
        var interrupted = Open();
        var offered = interrupted.Options.ToArray();
        Check(!interrupted.Claimed && offered.Length == 2 && offered[0].EffectId != offered[1].EffectId,
            "首访 C 层展示两张不同候选");

        // 不主动关闭，换层卸载必须解除旧终端的独占状态。
        await Arrive(d);
        Check(!build.IsSelectionActive && !interrupted.TryClaim(offered[0], out _) && build.PickHistory.Count == 0,
            "未领取时换层解除占用，旧提交不发卡");
        var firstD = Open();
        Check(!firstD.Claimed && firstD.Options.Count == 2, "D 层有独立领取机会");
        // 有交集就优先领走 C 层的一张，折返时应只补空缺位置。
        var cardD = firstD.Options.FirstOrDefault(card => offered.Contains(card)) ?? firstD.Options[0];
        Check(firstD.TryClaim(cardD, out var errorD), $"D 层首次领取 {errorD}");
        var effectD = player.EffectController.GetEffect(cardD.EffectId);
        Check(firstD.Claimed && effectD != null, "D 层奖励已生效");
        firstD.Close();

        await Arrive(c);
        var secondC = Open();
        var returned = secondC.Options.ToArray();
        Check(!secondC.Claimed && returned.Length == 2 && returned.All(card => card.EffectId != cardD.EffectId)
            && returned[0].EffectId != returned[1].EffectId
            && offered.Zip(returned).All(pair => pair.First == cardD || pair.First == pair.Second),
            "重装 C 层保留未冲突候选及其位置，排除 D 层已领取卡");
        var cardC = offered.First(card => card.EffectId != cardD.EffectId);
        Check(!interrupted.TryClaim(cardC, out _), "返回同一层仍拒绝旧会话提交有效候选");
        interrupted.Close();
        Check(secondC.TryClaim(cardC, out var errorC), $"旧会话关闭不影响新会话领取 {errorC}");
        var effectC = player.EffectController.GetEffect(cardC.EffectId);
        secondC.Close();

        await Arrive(d);
        var secondD = Open();
        Check(secondD.Claimed && secondD.Options.Count == 0 && !secondD.TryClaim(cardD, out _),
            "D 层重建后仍显示已领取且不能重领");
        secondD.Close();
        var ids = new[] { cardD.EffectId, cardC.EffectId };
        Check(build.PickHistory.Select(record => record.EffectId).SequenceEqual(ids)
            && build.PickHistory.All(record => record.Active && record.Stacks == 1)
            && ids.All(id => build.PickedEffectIds.TryGetValue(id, out int stacks) && stacks == 1),
            "D、C 各保留一份生效记录且顺序正确");
        Check(IsInstanceValid(effectD) && IsInstanceValid(effectC)
            && player.EffectController.GetEffect(cardD.EffectId) == effectD
            && player.EffectController.GetEffect(cardC.EffectId) == effectC,
            "两张卡的运行实例跨层保留");
    }
}
#endif
