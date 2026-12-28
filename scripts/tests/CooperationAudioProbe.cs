using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Audio;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Items.Pickups;
using Kuros.Systems.Rewards;

namespace Kuros.Tests;

public partial class AudioProbe
{
    private async Task CheckCooperationSounds()
    {
        await WaitForAudio(() => _audio.ActiveCount == 0, 3000);
        var profile = _audio.Cooperation!;
        var cues = new[] { profile.YuiAccept, profile.LeverPress, profile.LeverRelease, profile.ChestReady,
            profile.ChestExpire, profile.ChestOpen, profile.ChestDispense, profile.RewardDeliver,
            profile.CoinCredit, profile.RewardGrant };
        Check(cues.Distinct().Count() == cues.Length &&
            cues.All(c => c != null && !c.Loop && _audio.CueLibrary!.GetCue(c.CueId) == c),
            "all collaboration cues share their one-shot library entries");
        var played = new List<(string Id, Vector2? At)>();
        void Record(AudioCue cue, Vector2? at) => played.Add((cue.CueId, at));
        int Count(string id) => played.Count(c => c.Id == id);
        bool At(string id, Vector2 point) => played.Any(c => c.Id == id && c.At is { } p && p.IsEqualApprox(point));
        bool WarningPlaying() => _audio.GetChildren().OfType<AudioStreamPlayer2D>().Any(p => p.Stream == _warning.Stream);
        foreach (var route in new[] { "solo", "hold", "retrieve", "coins" })
        {
            var scene = ChallengeRoomPreview.Create(ChallengeRoomPreview.Kind.SingleLever);
            scene.PrepareTrial();
            scene.Position = new(345, -205);
            var room = scene.Trial.Room;
            var player = scene.Trial.Player;
            var yui = scene.Trial.Companion;
            var chest = scene.Trial.Chest;
            var access = chest.GetChildren().OfType<TimedChestAccess>().Single();
            var lever = access.Lever!;
            var target = chest.GetChildren().OfType<CompanionChestTarget>().Single();
            yui.GetNode<P2DialogueController>(yui.DialogueControllerPath).EnableHints = false;
            yui.FollowSpeed = 1600;
            yui.EnableFreeRoam = false;
            lever.Name = "Switch_" + route;
            chest.Name = "Dispenser_" + route;
            var production = chest.RewardProfile!;
            var entry = production.Entries.First(e => e.Rarity == RewardRarity.Common &&
                (route == "coins" ? e.Reward is CurrencyRewardDefinition : e.Reward is ExperienceRewardDefinition));
            chest.RewardProfile = new ChestRewardProfile
            {
                ProfileId = "audio", BaseRareChance = 0, PickupScene = production.PickupScene,
                CoinScene = production.CoinScene, Presentation = production.Presentation, Entries = new() { entry }
            };
            RewardPickup? cargo = null;
            int drops = 0;
            chest.DropSpawned += node => { drops++; if (node is RewardPickup item) cargo = item; };
            played.Clear();
            _audio.VoiceStarted += Record;
            try
            {
                AddChild(scene);
                await Frames(20);
                var tasks = yui.Tasks!;
                bool OrderChest() => tasks.TryCommand(target.Kind, target: target);
                async Task Reach(Func<bool> condition, string name, int limit = 360)
                {
                    for (int i = 0; i < limit && !condition(); i++) await Frames(1);
                    if (!condition()) throw new InvalidOperationException($"{route} did not reach {name}, " +
                        $"stage={tasks.Stage}, pos={yui.GlobalPosition}, sounds={string.Join(",", played.Select(p => p.Id))}");
                }
                Check(lever.CanInteract(player) && !chest.TryUnlockAndOpen(player) && played.Count == 0,
                    $"{route} loads silently and rejects locked opening");

                if (route == "solo")
                {
                    lever.ReturnSeconds = .52f;
                    lever.WarnAtSeconds = .28f;
                    // 重绑时不能保留老订阅或重复订阅。
                    access.Lever = null;
                    access.Lever = lever;
                    Input.ActionPress(lever.ActionName);
                    await Frames(6);
                    Check(lever.Held && Count("lever.press") == 1 && Count("chest.ready") == 1 &&
                        At("lever.press", lever.GlobalPosition) && At("chest.ready", chest.GlobalPosition),
                        "one lever contact and one ready tone at different world points");
                    Input.ActionRelease(lever.ActionName);
                    await Reach(() => lever.IsWarning, "first warning");
                    Check(Count("lever.release") == 1 && Count("lever.warning") == 1 && WarningPlaying(),
                        "return and warning each start once");
                    lever.Interact(player);
                    Check(!WarningPlaying() && Count("lever.press") == 2 && Count("chest.ready") == 1,
                        "repress stops the warning without replaying readiness");
                    await Reach(() => !lever.WindowOpen, "natural expiry");
                    await Frames(4);
                    Check(Count("lever.warning") == 2 && Count("chest.expire") == 1 &&
                        At("chest.expire", chest.GlobalPosition), "natural expiry clicks once at the chest");
                    lever.Interact(player);
                    player.GlobalPosition = chest.GlobalPosition + Vector2.Down * 120;
                    await Reach(() => lever.IsWarning, "final warning");
                    Check(Count("chest.ready") == 2 && chest.CanInteract(player), "a fresh cycle announces readiness again");
                    chest.Interact(player);
                    Check(!WarningPlaying() && !lever.IsEnabled && Count("chest.open") == 1 &&
                        Count("chest.dispense") == 0, "last-moment opening cancels warning before payout");
                }
                else if (route == "hold")
                {
                    var handle = lever.CompanionHandle!;
                    Check(tasks.TryCommand(handle.Kind, target: handle) && Count("yui.accept") == 1 &&
                        played.First().At == null, "one centered acknowledgement for pressing the lever");
                    await Reach(() => lever.Held, "companion holding");
                    Input.ActionPress(lever.ActionName);
                    await Frames(5);
                    Input.ActionRelease(lever.ActionName);
                    await Frames(4);
                    Check(handle.Holder == yui && Count("lever.press") == 1 && Count("chest.ready") == 1 &&
                        Count("lever.release") == 0, "overlapping operators cannot double-trigger a held lever");
                    player.GlobalPosition = chest.GlobalPosition + Vector2.Down * 120;
                    await Frames(7);
                    chest.Interact(player);
                    Check(!lever.IsEnabled && !tasks.Active && Count("lever.release") == 0,
                        "opening retires the held lever silently");
                }
                else
                {
                    Check(!OrderChest() && Count("yui.accept") == 0, "rejected delegation stays silent");
                    var skills = yui.GetNode<P2CommandController>("Commands").Skills!;
                    skills.AllowLoadoutChanges = true;
                    Check(skills.EquipSlot(0, skills.SupportSkills.Single(s =>
                        s.Handler is P2IntrusionSkillHandler).SkillId), "equip the production cracking skill");
                    Check(OrderChest() && !OrderChest() && Count("yui.accept") == 1,
                        "a duplicate chest order has no acknowledgement");
                    await Reach(() => tasks.Stage == P2TaskStage.Waiting, "waiting for authorization");
                    var id = tasks.TaskId;
                    yui.GlobalPosition = player.GlobalPosition;
                    tasks.Tick(0);
                    await Reach(() => tasks.Stage == P2TaskStage.Waiting, "waiting again");
                    Check(tasks.TaskId == id && Count("yui.accept") == 1 && Count("chest.open") == 0,
                        "repositioning is not a new order");
                    lever.Interact(player);
                }

                await Reach(() => chest.IsOpened, "dispense");
                Check(drops > 0 && !chest.TryUnlockAndOpen(player) && Count("chest.open") == 1 &&
                    Count("chest.dispense") == 1 && At("chest.open", chest.GlobalPosition) &&
                    At("chest.dispense", chest.GlobalPosition) && Count("chest.expire") == (route == "solo" ? 1 : 0),
                    $"{route} one lid and one payout, no false timeout");
                if (route == "retrieve")
                {
                    await Reach(() => cargo?.IsBeingCarried == true, "return trip");
                    tasks.Cancel();
                    await Frames(3);
                    Check(Count("reward.deliver") == 0 && Count("reward.grant") == 0 &&
                        tasks.TryCommand(P2TaskKind.Carry, target: cargo), "cancelled carry stays silent and can resume");
                    tasks.Carrier!.CarrySpeed = 1400;
                    await Reach(() => !tasks.Active, "delivery");
                    await Frames(5);
                    Check(Count("reward.deliver") == 1 && At("reward.deliver", player.GlobalPosition + tasks.Carrier.DropOffset)
                        && Count("reward.grant") == 0, "delivery is audible before claiming the reward");
                    Check(cargo!.TryClaim(player) && Count("reward.grant") == 1, "the delivered reward grants only on pickup");
                }
                else if (route == "coins")
                {
                    await Reach(() => !tasks.Active, "automatic coin pickup", 1000);
                    Check(drops > 1 && Count("coin.credit") > 0 && Count("coin.credit") <= drops &&
                        Count("reward.deliver") == 0 && Count("reward.grant") == 0,
                        "multi-coin chest uses credit feedback alone");
                }
                else if (route == "hold")
                {
                    var plain = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
                    plain.StartsLocked = false;
                    plain.Position = lever.Position;
                    plain.RewardProfile = null;
                    plain.LootTable = null;
                    var visual = plain.GetNode<AnimatedSprite2D>("Visual/AnimatedSprite2D");
                    visual.SpriteFrames = (SpriteFrames)visual.SpriteFrames.Duplicate();
                    visual.SpriteFrames.RemoveAnimation("unlock");
                    room.AddChild(plain);
                    Check(Count("chest.ready") == 1 && !plain.TryUnlockAndOpen(player) &&
                        Count("chest.open") == 2 && Count("chest.dispense") == 1,
                        "an unlocked chest without an animation never announces failed loot");
                    plain.RewardProfile = chest.RewardProfile;
                    Check(plain.TryUnlockAndOpen(player) && Count("chest.open") == 2 && Count("chest.dispense") == 2,
                        "a successful retry dispenses without replaying the lid");
                }
            }
            finally
            {
                Input.ActionRelease(lever.ActionName);
                _audio.VoiceStarted -= Record;
                scene.QueueFree();
                await Frames(5);
            }
            Check(_audio.ActiveCount == 0, $"{route} unload releases all collaboration voices");
        }
    }
}
