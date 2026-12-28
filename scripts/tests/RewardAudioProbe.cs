using System.Threading.Tasks;
using Godot;
using Kuros.Audio;
using Kuros.Companions;
using Kuros.Items.Pickups;
using Kuros.Scenes;
using Kuros.Systems.Rewards;

namespace Kuros.Tests;

public partial class AudioProbe
{
    private async Task CheckRewardSounds()
    {
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        var credit = _audio.CueLibrary!.GetCue("coin.credit")!;
        var grant = _audio.CueLibrary.GetCue("reward.grant")!;
        Check(credit != null && grant != null && _audio.Cooperation?.CoinCredit == credit
            && _audio.Cooperation?.RewardGrant == grant, "pickup cues share the production library");

        var world = new Node2D { Name = "Vault", Position = new(-215, 115) };
        AddChild(world);
        var bounds = new Rect2(-800, -500, 1600, 1000);
        world.AddChild(new RoomScope2D { Bounds = bounds });
        world.AddChild(new RoomScope2D { Bounds = bounds, Position = new(bounds.Size.X, 0) });
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Name = "Collector";
        world.AddChild(player);
        var yui = GD.Load<PackedScene>("res://scenes/actors/characters/P2.tscn").Instantiate<P2CompanionController>();
        yui.PlayerPath = new NodePath("../" + player.Name);
        yui.EnableFreeRoam = false;
        yui.GetNode<P2DialogueController>(yui.DialogueControllerPath).EnableHints = false;
        world.AddChild(yui);
        yui.Position = new(470, -35);
        var coins = GD.Load<PackedScene>("res://resources/effects/Coin.tscn");
        var rewards = GD.Load<PackedScene>("res://scenes/environments/reward_pickup.tscn");
        int credits = 0, grants = 0, balanceAtCredit = 0, collected = 0;
        void Count(AudioCue cue, Vector2? point)
        {
            if (cue == credit) { credits++; balanceAtCredit = player.GetGold(); }
            if (cue == grant) grants++;
        }
        Coin Drop(Node2D target, int amount)
        {
            var coin = coins.Instantiate<Coin>();
            coin.PickupDelay = 0;
            coin.CoinAmount = amount;
            coin.Position = target.Position;
            coin.Collected += (_, _) => ++collected;
            world.AddChild(coin);
            return coin;
        }
        RewardPickup Place(RewardDefinition reward)
        {
            var pickup = rewards.Instantiate<RewardPickup>();
            pickup.Reward = reward;
            pickup.Position = new(0, 230);
            world.AddChild(pickup);
            return pickup;
        }
        Task WaitForNextBatch(AudioCue cue)
        {
            ulong until = Time.GetTicksMsec() + (ulong)Mathf.CeilToInt(cue.MinIntervalSeconds * 1000);
            return WaitForAudio(() => _audio.ActiveCount == 0 && Time.GetTicksMsec() >= until, 3000);
        }

        _audio.VoiceStarted += Count;
        try
        {
            player.SetGold(6);
            player.AddGold(3);
            var companionCoin = Drop(yui, 2);
            var playerCoin = Drop(player, 4);
            Check(!companionCoin.TryCollect(player) && credits == 0, "wallet edits and failed collection stay silent");
            bool fromYui = companionCoin.TryCollectBy(yui, player);
            bool fromPlayer = playerCoin.TryCollect(player);
            Check(fromYui && fromPlayer && !playerCoin.TryCollect(player) && collected == 2
                && player.GetGold() == 15 && balanceAtCredit == 11 && credits == 1,
                "Yui and player credit both coins while sharing one sound after the first deposit");
            await WaitForNextBatch(credit!);
            Check(Drop(player, 1).TryCollect(player) && credits == 2 && balanceAtCredit == 16,
                "a later player coin starts a fresh credit sound");

            var failed = Place(new ChallengeProbeChoiceReward { Mode = 3 });
            Check(!failed.TryClaim(player) && !failed.IsClaimed && grants == 0, "failed grants never confirm");
            var choice = new ChallengeProbeChoiceReward();
            var interactive = Place(choice);
            Check(interactive.TryClaim(player) && !interactive.TryClaim(player) && grants == 0,
                "showing a choice does not confirm the reward");
            choice.Complete(RewardChoiceOutcome.Cancelled);
            Check(!interactive.IsClaiming && interactive.TryClaim(player), "interrupted choice can resume");
            choice.Complete(RewardChoiceOutcome.Abandoned);
            Check(interactive.IsClaimed && grants == 0, "abandonment consumes the pickup silently");
            var direct = Place(new ExperienceRewardDefinition { Amount = 5 });
            int score = player.Score;
            Check(direct.TryClaim(player) && !direct.TryClaim(player) && player.Score == score + 5 && grants == 1,
                "a direct grant plays exactly one confirmation");
            await WaitForNextBatch(grant!);

            // 正式选卡窗口先提交选择，关闭动画结束才释放暂停。确认音仍须来自原房间。
            var delayed = Place(choice);
            Check(delayed.TryClaim(player) && grants == 1, "choice waits for a real grant");
            GetTree().Paused = true;
            choice.Complete(RewardChoiceOutcome.Selected);
            Check(delayed.IsClaimed && grants == 2, "confirmed choice sounds during the selection pause");
            GetTree().Paused = false;
            await WaitForNextBatch(grant!);
            var remote = Place(choice);
            Check(remote.TryClaim(player), "remote test starts a local choice");
            GetTree().Paused = true;
            player.Position = new(bounds.Size.X, 0);
            choice.Complete(RewardChoiceOutcome.Selected);
            Check(remote.IsClaimed && grants == 2, "a paused grant from a previous room stays silent");
        }
        finally
        {
            _audio.VoiceStarted -= Count;
            GetTree().Paused = false;
            world.QueueFree();
        }
        await Frames(4);
        Check(_audio.ActiveCount == 0, "pickup room releases all voices on unload");
    }
}
