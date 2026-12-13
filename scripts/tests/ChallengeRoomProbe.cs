using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Kuros.Controllers;
using Kuros.Core;
using Kuros.Core.Effects;
using Kuros.Core.Events;
using Kuros.Environments;
using Kuros.Fx;
using Kuros.Items.Pickups;
using Kuros.Items.World;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.Systems.Challenges;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;
using Kuros.Systems.Shop;
using Kuros.UI;

/// <summary>隔离挑战、宝箱、奖励与交易检查；运行时使用单独的用户数据目录。</summary>
public partial class ChallengeRoomProbe : Node2D
{
    private int _checks;
    private ChallengeProbePlayer _player=null!;
    private Node2D _world=null!;
    private BuildSelectionManager _build=null!;
    private bool _isolated;
    private static readonly BindingFlags PrivateMembers=BindingFlags.NonPublic|BindingFlags.Instance;
    public override void _EnterTree()
    {
        GD.Print("[ChallengeProbe] entering isolated scene");
        _isolated=OS.GetEnvironment("APPDATA").Replace('\\','/').Contains("/.godot/challenge-check/",StringComparison.OrdinalIgnoreCase);
        if(!_isolated) return;
        ProcessMode=ProcessModeEnum.Always;
        if(GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is {} e) e.EnemySceneDirs=new();
        if(GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is {} p) p.ScenesToWarm=new();
        if(GetNodeOrNull<CanvasLayer>("/root/CrtOverlay") is {} c) c.Hide();
    }
    public override async void _Ready()
    {
        if(!_isolated) { GD.PushError("Run via scripts/tests/RunChallengeChecks.ps1 to protect normal save data.");GetTree().Quit(1);return; }
        try
        {
            GD.Print("[ChallengeProbe] initializing player");
            _world=new Node2D{Name="World",YSortEnabled=true,ProcessMode=ProcessModeEnum.Pausable}; AddChild(_world);
            _player=new ChallengeProbePlayer{Name="Player",MaxHealth=500,CollisionLayer=4,CollisionMask=0};
            _player.AddChild(new EffectController{Name="EffectController"});
            _player.AddChild(new CollisionShape2D{Shape=new CircleShape2D{Radius=30}});
            _world.AddChild(_player);
            _build=BuildSelectionManager.Instance; _build.ResetForNewRun(); _build.DefaultBuildClass="Normal"; _build.ThresholdCurve=null;
            _build.EffectPool.Clear();
            for(int i=0;i<12;i++) _build.EffectPool.Add(new BuildEffectDefinition{EffectId="probe_"+i,DisplayName="Test "+i,
                BuildClass="Normal",Rarity=i<4?BuildRarity.Common:i<8?BuildRarity.Rare:BuildRarity.Epic,MaxStacks=2});
            GD.Print("[ChallengeProbe] awaiting player binding");
            await Frames(2);
            if(OS.GetCmdlineUserArgs().Contains("--corridor-gates-only"))
            {
                await CorridorGateRules();await AuthoredTraversalRoomRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--challenge-texts-only"))
            {
                await ChallengeTextRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--challenge-hud-only"))
            {
                await ChallengeHUDRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--room-completion-only"))
            {
                await RoomCompletionRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--combat-triggers-only"))
            {
                await CombatTriggerIsolationRules();await BattleBoundaryAdmissionRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--real-player-chest-only"))
            {
                await RealPlayerChestRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--spawn-variants-only"))
            {
                await SpawnVariantRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--chest-visuals-only"))
            {
                await StandaloneChestRules();await ChestVisualRules();await ChestAccessRules();await BubbleRules();_build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            if(OS.GetCmdlineUserArgs().Contains("--capture")) { await Capture(); GetTree().Quit(); return; }
            if(OS.GetCmdlineUserArgs().Contains("--rewards-only"))
            {
                Resources(); Coupons(); await RewardClaims(); await BuildConsumables(); await RewardSystemRules(false);
                await Chest(); await ChestAccessRules(); await ChestVisualRules();
                _build.ResetForNewRun();await Frames(4);
                GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks");GetTree().Quit();return;
            }
            bool objectivesOnly=OS.GetCmdlineUserArgs().Contains("--objectives-only");
            StateRules(); await WaveConfigurationRules();
            if(!objectivesOnly) { Resources(); Coupons(); await RewardClaims(); await BuildConsumables(); await RewardSystemRules(); }
            foreach(var kind in Enum.GetValues<ChallengeObjectiveKind>()) await RoomFlow(kind,false);
            await RoomFlow(ChallengeObjectiveKind.ClearWaves,false,baseWaveCount:1);
            await RoomFlow(ChallengeObjectiveKind.ClearWaves,false,baseWaveCount:3,extraWaveCount:1);
            await RoomFlow(ChallengeObjectiveKind.ClearWaves,false,mixedExtra:true);
            await RoomFlow(ChallengeObjectiveKind.DamageLimit,true);
            await RoomFlow(ChallengeObjectiveKind.TimedClear,true);
            await RoomFlow(ChallengeObjectiveKind.PreserveFurniture,true);
            await RoomFlow(ChallengeObjectiveKind.PreserveFurniture,false,roomNumber:2);
            await RoomFlow(ChallengeObjectiveKind.PreserveFurniture,true,roomNumber:2,furnitureRatio:.9f);
            await RoomFlow(ChallengeObjectiveKind.Counters,true);
            if(!objectivesOnly) { await Chest(); await ChestAccessRules(); await ChestVisualRules(); }
            _build.ResetForNewRun(); await Frames(4);
            GD.Print($"[ChallengeProbe] COMPLETE {_checks} checks"); GetTree().Quit();
        }
        catch(Exception error) { GD.PushError("[ChallengeProbe] FAIL "+error); GetTree().Paused=false; GetTree().Quit(1); }
    }
    private void Check(bool condition,string message)
    { if(!condition) throw new Exception(message); _checks++; GD.Print("[ChallengeProbe] PASS "+message); }
    private static ChallengeDefinition Definition(ChallengeObjectiveKind kind) => new(){ChallengeId="test",DisplayName="Test challenge",Objective=kind,
        TargetCount=kind==ChallengeObjectiveKind.Counters?5:3,TimeLimit=kind==ChallengeObjectiveKind.TimedClear?90:0};
    private void StateRules()
    {
        foreach(var kind in Enum.GetValues<ChallengeObjectiveKind>())
        {
            var run=new ChallengeRun(Definition(kind)); Check(run.Start(3) && !run.Start(3),kind+" cannot start twice");
            if(kind==ChallengeObjectiveKind.Counters) for(int i=0;i<5;i++) run.RecordCounter();
            if(kind==ChallengeObjectiveKind.External) Check(!run.CompleteExternal("wrong") && run.CompleteExternal("puzzle_complete"),"external objective requires matching ID");
            else Check(run.CompleteWaves(3),kind+" success path");
            Check(!run.Start() && !run.CompleteWaves(3),kind+" terminal state cannot reward twice");
        }
        DamageLimitRules(); TimeLimitRules(); FurnitureProtectionRules();
        var timed=Definition(ChallengeObjectiveKind.TimedClear); timed.TimeLimit=1;
        var clock=new ChallengeRun(timed); clock.Start(); clock.Tick(0); Check(clock.Elapsed==0,"zero/paused time does not advance");
        clock.Tick(1); Check(clock.State==ChallengeState.Running && !clock.CompleteWaves(3),"deadline records time and fails only after clearing");
        foreach(var kind in new[]{ChallengeObjectiveKind.Counters,ChallengeObjectiveKind.PreserveFurniture})
        {var run=new ChallengeRun(Definition(kind));run.Start(3);Check(!run.CompleteWaves(2),kind+" insufficient objective fails");}
    }
    private void FurnitureProtectionRules()
    {
        var source=GD.Load<ChallengeDefinition>("res://resources/challenges/ProtectFurniture.tres");
        Check(source.IsValid && Math.Abs(source.FurniturePreserveRatio-.7f)<.0001f,
            "furniture protection resource defaults to configurable 70 percent");
        foreach(var (count,ratio,required) in new[]{(21,.7f,15),(23,.7f,17),(22,.7f,16),(10,.7f,7),
            (30,.7f,21),(5,.8f,4),(23,.9f,21),(23,1f,23),(1,.01f,1)})
        {
            var definition=(ChallengeDefinition)source.Duplicate();definition.FurniturePreserveRatio=ratio;
            var run=new ChallengeRun(definition);
            Check(run.Start(count) && run.FurnitureStartCount==count && run.Definition.TargetCount==required,
                $"{count} furniture at ratio {ratio}: ceiling target is {required}");
            Check(!run.Start(1) && run.Definition.TargetCount==required,
                "running furniture target cannot shrink when furniture count changes");
            Check(run.CompleteWaves(required) && !new ChallengeRun(definition).CompleteWaves(required),
                "exact furniture threshold succeeds only after a started run clears");
            var failed=new ChallengeRun(definition);failed.Start(count);
            Check(!failed.CompleteWaves(required-1) && failed.State==ChallengeState.Failed,
                "one furniture below the rounded threshold fails on clearing");
            Check(definition.TargetCount==source.TargetCount && definition.GetDescription(count).Contains($"至少保留{required}件")
                && !definition.GetDescription(count).Contains('%') && !run.Definition.Description.Contains('%'),
                "shared configuration stays unchanged and both descriptions show counts instead of percentages");
        }
        foreach(float invalidRatio in new[]{0f,-.1f,1.01f,float.NaN,float.PositiveInfinity})
        {
            var invalid=Definition(ChallengeObjectiveKind.PreserveFurniture);invalid.FurniturePreserveRatio=invalidRatio;
            Check(!invalid.IsValid && !new ChallengeRun(invalid).Start(23),"invalid preservation ratio cannot start");
        }
        var empty=new ChallengeRun(source);
        Check(!empty.Start(0) && empty.State==ChallengeState.Ready && empty.Start(23),
            "empty room does not create a free objective or consume the unstarted attempt");
        var settings=new ChallengeSettings{DifficultyTier=3,TargetCountBonusPerTier=20};
        var scaled=settings.Scale(source);var scaledRun=new ChallengeRun(scaled);scaledRun.Start(23);
        Check(scaledRun.Definition.TargetCount==17 && scaled.FurniturePreserveRatio==source.FurniturePreserveRatio
            && settings.Scale(Definition(ChallengeObjectiveKind.Counters)).TargetCount==65,
            "counter tier bonuses do not alter furniture ratio or add hidden furniture requirements");
        var combo=new ChallengeRun(new[]{source,Definition(ChallengeObjectiveKind.DamageLimit)},2);
        Check(combo.Start(23) && combo.CompleteWaves(17) && combo.CompletedObjectives==2,
            "furniture ratio resolves inside multi-objective challenges without changing the other term");
    }
    private void DamageLimitRules()
    {
        foreach(int limit in new[]{3,2,1,0})
        {
            var definition=Definition(ChallengeObjectiveKind.DamageLimit);definition.MaxDamageHits=limit;
            var run=new ChallengeRun(definition);
            run.RecordDamage(100);run.Start();run.RecordDamage(0);run.RecordDamage(-1);
            Check(run.DamageHitCount==0 && run.DamageReceived==0,$"limit {limit}: inactive, zero and negative damage do not count");
            for(int i=0;i<limit;i++)run.RecordDamage(100);
            Check(run.DamageHitCount==limit && run.DamageReceived==100L*limit && run.CompleteWaves(3),$"limit {limit}: exactly the allowed number succeeds regardless of damage amount");
            run.RecordDamage(1);Check(run.DamageHitCount==limit,$"limit {limit}: completed result cannot change");
            run=new ChallengeRun(definition);run.Start();
            for(int i=0;i<=limit;i++)run.RecordDamage(1);
            Check(run.State==ChallengeState.Running && run.Results.Count==0,$"limit {limit}: exceeding hit count does not end combat early");
            Check(!run.CompleteWaves(3) && run.State==ChallengeState.Failed && !run.Start(),$"limit {limit}: one hit over the inclusive limit fails only after clearing and cannot retry");
        }
        var invalid=Definition(ChallengeObjectiveKind.DamageLimit);invalid.MaxDamageHits=-1;
        Check(!invalid.IsValid && !new ChallengeRun(invalid).Start(),"negative damage hit limit is invalid");
        var authored=GD.Load<ChallengeDefinition>("res://resources/challenges/DamageLimit.tres");
        Check(authored.Objective==ChallengeObjectiveKind.DamageLimit && authored.MaxDamageHits==3 && authored.IsValid,
            "renamed damage-limit resource retains objective number 1 and defaults to three hits");
    }
    private void TimeLimitRules()
    {
        foreach(var kind in Enum.GetValues<ChallengeObjectiveKind>().Where(k=>k!=ChallengeObjectiveKind.TimedClear))
        {
            foreach(float ignoredLimit in new[]{0f,90f})
            {
                var definition=Definition(kind);definition.TimeLimit=ignoredLimit;
                var run=new ChallengeRun(definition);run.Start(3);run.Tick(3600);
                for(int i=0;i<5;i++)run.RecordCounter();
                Check(kind==ChallengeObjectiveKind.External?run.CompleteExternal("puzzle_complete"):run.CompleteWaves(3),
                    $"{kind}: TimeLimit={ignoredLimit} imposes no deadline even after an hour");
            }
        }
        var timed=Definition(ChallengeObjectiveKind.TimedClear);timed.TimeLimit=0;
        Check(!timed.IsValid && !new ChallengeRun(timed).Start(),"TimedClear requires positive seconds; zero does not create an unlimited timed objective");
        var settings=new ChallengeSettings{DifficultyTier=2,TimeLimitScalePerTier=.5f};
        Check(settings.Scale(Definition(ChallengeObjectiveKind.DamageLimit)).TimeLimit==0,"difficulty scaling leaves non-timed objectives unlimited");
        foreach(string name in new[]{"DamageLimit","ExtraWaves","ProtectFurniture","Counters","Puzzle","TimedClear"})
        {
            var definition=GD.Load<ChallengeDefinition>($"res://resources/challenges/{name}.tres");
            Check(definition.IsValid && (definition.Objective==ChallengeObjectiveKind.TimedClear?definition.TimeLimit>0:definition.TimeLimit==0),
                name+": authored resource has an explicit deadline only for TimedClear");
        }
    }
    private void Resources()
    {
        var table=GD.Load<LootDropTable>("res://resources/loot/ChallengeChestDrops.tres"); var pool=table.GetPools().Single();
        Check(pool.Entries.Length==15 && pool.Entries.All(e=>e.IsValid),"all 15 chest-only reward entries load and are valid");
        Check(pool.Entries.Sum(e=>e.EffectiveWeight)==100,"authored rarity weights total 70 common / 30 rare");
        int rare=0; var rng=new RandomNumberGenerator{Seed=20261204};
        for(int i=0;i<5000;i++) if(pool.PickOne(rng)!.EffectiveWeight==6) rare++;
        Check(rare>1300 && rare<1700,$"5000 chest draws: rare={rare}");
        var catalog=GD.Load<ShopCatalog>("res://resources/shop/DefaultShopCatalog.tres");
        Check(catalog.Pools[1].Offers.Count==8 && catalog.Pools[1].Offers.All(o=>o.Product is BuildServiceRewardDefinition),"default shop remains eight services without chest-only rewards");
        Check(GD.Load<PackedScene>("res://scenes/tests/Stage_challenge_test.tscn")!=null,"dedicated Stage_test challenge wrapper loads");
        int score=_player.Score;
        Check(!GD.Load<BuildServiceRewardDefinition>("res://resources/rewards/Build_UpgradeRandom.tres").TryGrant(_player,out _)
            && _player.Score==score,"shared upgrade cannot silently substitute another reward");
    }
    private ShopOfferInstance Offer(RewardDefinition reward,int price=10) => new ShopOfferDefinition{OfferId="probe",Product=reward,BasePrice=price}.Resolve(new RandomNumberGenerator())!;
    private void Coupons()
    {
        _player.SetGold(100); _player.AddShopCoupon(.8f);
        var offer=Offer(new ExperienceRewardDefinition{Amount=1});
        var result=ShopPurchaseService.TryPurchase(offer,_player);
        Check(result.Success && result.Price==8 && _player.GetGold()==92 && _player.ShopCouponCount==0,"10 gold at 80 percent costs exactly 8, coupon consumed once");
        _player.AddShopCoupon(.8f); _player.SetGold(0);
        Check(ShopPurchaseService.TryPurchase(Offer(new ExperienceRewardDefinition()),_player).Status==ShopPurchaseStatus.InsufficientGold
            && _player.ShopCouponCount==1,"insufficient funds preserve coupon");
        _player.SetGold(100); var choice=new ChallengeProbeChoiceReward(); offer=Offer(choice);
        choice=(ChallengeProbeChoiceReward)offer.Product;
        ShopPurchaseResult? complete=null;
        Check(ShopPurchaseService.TryPurchase(offer,_player,completed:r=>complete=r).Status==ShopPurchaseStatus.Pending && _player.GetGold()==92,"choice reserves coupon and prepays before showing candidates");
        choice.Complete(RewardChoiceOutcome.Cancelled);
        Check(complete?.Status==ShopPurchaseStatus.Cancelled && _player.GetGold()==100 && _player.ShopCouponCount==1 && !offer.IsSoldOut,"system cancellation restores coupon, money and stock");
        ShopPurchaseService.TryPurchase(offer,_player); choice.Complete(RewardChoiceOutcome.Abandoned);
        Check(_player.GetGold()==92 && _player.ShopCouponCount==0 && offer.IsSoldOut,"abandoning paid choice consumes coupon and stock");
        _player.AddShopCoupon(.8f); _player.SetGold(100);
        result=ShopPurchaseService.TryPurchase(Offer(new ChallengeProbeChoiceReward{Mode=3}),_player);
        Check(result.Status==ShopPurchaseStatus.GrantFailed && _player.GetGold()==100 && _player.ShopCouponCount==1,"failed synchronous grant restores coupon and money");
        result=ShopPurchaseService.TryPurchase(Offer(new ChallengeProbeChoiceReward{Mode=1}),_player);
        Check(result.Status==ShopPurchaseStatus.RewardUnavailable && _player.GetGold()==100 && _player.ShopCouponCount==1,"failed choice opening restores coupon");
        result=ShopPurchaseService.TryPurchase(Offer(new ExperienceRewardDefinition{Amount=1},13),_player);
        Check(result.Success && result.Price==11,"non-integer discount rounds up correctly");
    }
    private async Task RewardClaims()
    {
        var scene=GD.Load<PackedScene>("res://scenes/environments/reward_pickup.tscn");
        var pickup=scene.Instantiate<RewardPickup>(); pickup.Reward=new ExperienceRewardDefinition{Amount=5}; _world.AddChild(pickup);
        int before=_player.Score;
        Check(pickup.TryClaim(_player) && !pickup.TryClaim(_player) && _player.Score==before+5,"world reward grants once and then disappears"); await Frames(2);
        var choice=new ChallengeProbeChoiceReward(); pickup=scene.Instantiate<RewardPickup>();pickup.Reward=choice;_world.AddChild(pickup);
        Check(pickup.TryClaim(_player) && !pickup.TryClaim(_player),"pending reward blocks repeated interaction");
        choice.Complete(RewardChoiceOutcome.Cancelled);
        Check(!pickup.IsClaimed && !pickup.IsClaiming && ReferenceEquals(pickup.Reward,choice),"system interruption retains same reward snapshot");
        pickup.TryClaim(_player);choice.Complete(RewardChoiceOutcome.Abandoned);
        Check(pickup.IsClaimed && !pickup.TryClaim(_player),"abandoning free chest choice consumes it without reroll");await Frames(2);
    }
    private object? HiddenCall(object target,string name,params object[] args) => target.GetType().GetMethod(name,PrivateMembers)!.Invoke(target,args);
    private BuildSelectionWindow Window() => (BuildSelectionWindow)typeof(BuildSelectionManager).GetField("_activeWindow",PrivateMembers)!.GetValue(_build)!;
    private async Task BuildConsumables()
    {
        _build.FreeRerollCount=0; _build.CardsPerSelection=3; _player.SetGold(1000);
        Check(new BuildConsumableRewardDefinition{Amount=2}.TryGrant(_player,out _),"free-reroll reward uses manager balance");
        Check(new BuildConsumableRewardDefinition{Kind=BuildConsumableKind.ExtraOptions,Amount=2}.TryGrant(_player,out _),"extra-option reward queues one upgrade bonus");
        HiddenCall(_build,"TriggerSelection"); await Delay(.8);
        var window=Window();
        Check(((System.Collections.ICollection)typeof(BuildSelectionWindow).GetField("_options",PrivateMembers)!.GetValue(window)!).Count==5
            && _build.PendingExtraOptionRewards==0,"next upgrade shows five candidates but consumes only one bonus");
        var provider=typeof(BuildSelectionWindow).GetField("_rerollProvider",PrivateMembers)!; var original=provider.GetValue(window);
        provider.SetValue(window,new Func<System.Collections.Generic.ICollection<string>,System.Collections.Generic.List<BuildEffectDefinition>>(_=>new()));
        HiddenCall(window,"OnRefreshClicked");Check(_build.ConsumableFreeRerolls==2,"unsuccessful refresh does not consume token"); provider.SetValue(window,original);
        HiddenCall(window,"OnRefreshClicked"); await Delay(.8);
        Check(_build.ConsumableFreeRerolls==1 && _player.GetGold()==1000,"first successful refresh consumes one token only");
        HiddenCall(window,"OnRefreshClicked"); await Delay(.8);
        Check(_build.ConsumableFreeRerolls==0 && (int)HiddenCall(window,"GetNextRerollCost")! == 10,"token refreshes do not increase paid refresh price");
        Check(((System.Collections.ICollection)typeof(BuildSelectionWindow).GetField("_options",PrivateMembers)!.GetValue(window)!).Count==5,"refresh keeps the extra candidate count");
        window.SkipButton!.EmitSignal(BaseButton.SignalName.Pressed); await Delay(.3);
        HiddenCall(_build,"TriggerSelection");await Delay(.8);window=Window();
        Check(((System.Collections.ICollection)typeof(BuildSelectionWindow).GetField("_options",PrivateMembers)!.GetValue(window)!).Count==3,"extra candidates are not permanent");
        window.SkipButton!.EmitSignal(BaseButton.SignalName.Pressed);await Delay(.3);
    }
    private async Task WaveConfigurationRules()
    {
        var scene=GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_01.tscn");
        var room=scene.Instantiate<Node2D>();var controller=room.GetNode<ChallengeRoomController>("Challenge");
        var waves=room.GetNode<WaveSpawnManager>("WaveSpawnManager");
        Check(controller.BaseWaves.Count>0 && controller.ExtraWaveTemplates.Count>0 && waves.WavePaths.Count==0,
            "authored room keeps base/extra wave templates with one configuration owner");
        var authored=controller.BaseWaves.Concat(controller.ExtraWaveTemplates)
            .SelectMany(w=>w.SpawnerPaths.Select(path=>waves.GetNode<EnemySpawnManager>(path))).ToArray();
        Check(authored.Distinct().Count()>=3 && authored.All(s=>s.SpawnCount>0 && s.GetConfiguredEnemyScenes().Count>0),
            "authored per-wave spawners retain the scene's current enemy pools and counts");
        room.Free();

        var extra=Definition(ChallengeObjectiveKind.ClearWaves);extra.ExtraWaves=2;
        var other=Definition(ChallengeObjectiveKind.DamageLimit);other.ExtraWaves=1;
        var settings=new ChallengeSettings{MaximumObjectives=2,SingleObjectiveWeight=0,TwoObjectiveWeight=1,ThreeObjectiveWeight=0,MinimumSecondsPerWave=0};
        var rng=new RandomNumberGenerator{Seed=37};
        Check(ChallengeObjectiveSelector.Select(new[]{extra,other},settings,2,rng,out _,extraWaveCapacity:2)==null
            && ChallengeObjectiveSelector.Select(new[]{extra,other},settings,2,rng,out _,extraWaveCapacity:3)?.Count==2,
            "combined objectives require enough independent extra templates for their summed extra waves");

        room=scene.Instantiate<Node2D>();controller=room.GetNode<ChallengeRoomController>("Challenge");
        waves=room.GetNode<WaveSpawnManager>("WaveSpawnManager");controller.Definitions=new(){extra};
        controller.ExtraWaveTemplates=new(controller.ExtraWaveTemplates.Take(1));
        _world.AddChild(room);await Frames(3);
        Check(controller.Run==null && !controller.StartChallenge(_player) && !waves.IsRunning && controller.ConfigurationError.Length>0,
            "insufficient extra templates cannot start or silently repeat the base waves");
        room.QueueFree();await Frames(4);

        room=scene.Instantiate<Node2D>();controller=room.GetNode<ChallengeRoomController>("Challenge");
        controller.Definitions=new(){extra,Definition(ChallengeObjectiveKind.DamageLimit)};
        controller.Settings=new ChallengeSettings{MaximumObjectives=1};
        controller.ExtraWaveTemplates=new(){new WaveSpawnEntry{SpawnerPaths=new(){new NodePath("../MissingSpawner")}}};
        _world.AddChild(room);await Frames(3);
        Check(controller.Run?.Definition.Objective==ChallengeObjectiveKind.DamageLimit,
            "invalid unused extra templates exclude only the extra-wave objective, not common challenges");
        room.QueueFree();await Frames(4);

        room=scene.Instantiate<Node2D>();controller=room.GetNode<ChallengeRoomController>("Challenge");
        waves=room.GetNode<WaveSpawnManager>("WaveSpawnManager");controller.Definitions=new(){extra};
        while(controller.ExtraWaveTemplates.Count<extra.ExtraWaves)
            controller.ExtraWaveTemplates.Add((WaveSpawnEntry)controller.ExtraWaveTemplates[0].Duplicate());
        _world.AddChild(room);_player.GlobalPosition=new Vector2(-1750,-300);await Frames(3);
        controller.ExtraWaveTemplates=new();
        Check(!controller.StartChallenge(_player) && controller.Run?.State==ChallengeState.Ready && !waves.IsRunning
            && controller.ConfigurationError.Contains("额外波次"),"start revalidates changed extra templates before consuming the attempt");
        room.QueueFree();await Frames(4);
    }
    private async Task RoomFlow(ChallengeObjectiveKind kind,bool fail,int baseWaveCount=2,int extraWaveCount=2,bool mixedExtra=false,
        int roomNumber=1,float furnitureRatio=.7f)
    {
        var scene=GD.Load<PackedScene>($"res://scenes/newlevels/C_challenge_{roomNumber:00}.tscn");
        var room=scene.Instantiate<Node2D>();room.ProcessMode=ProcessModeEnum.Pausable;
        var controller=room.GetNode<ChallengeRoomController>("Challenge");
        var definition=Definition(kind); if(kind==ChallengeObjectiveKind.ClearWaves) definition.ExtraWaves=extraWaveCount;
        var authoredSpawners=room.GetChildren().OfType<EnemySpawnManager>().ToArray();
        WaveSpawnEntry ProbeWave(params EnemySpawnManager[] managers) => new(){SpawnerPaths=new(managers.Select(s=>new NodePath("../"+s.Name)))};
        controller.BaseWaves=new(Enumerable.Range(0,baseWaveCount).Select(i=>ProbeWave(authoredSpawners[i%2])));
        controller.ExtraWaveTemplates=new(){ProbeWave(authoredSpawners[2]),ProbeWave(authoredSpawners[3])};
        if(mixedExtra)controller.ExtraWaveTemplates[0].SpawnerPaths.Add(new NodePath("../"+authoredSpawners[3].Name));
        definition.FurniturePreserveRatio=furnitureRatio;
        if(kind==ChallengeObjectiveKind.TimedClear && fail) definition.TimeLimit=.001f;
        controller.Definitions=new(){definition};
        controller.Settings=new ChallengeSettings { MinimumSecondsPerWave=0 };
        var waves=room.GetNode<WaveSpawnManager>("WaveSpawnManager");waves.PollInterval=.01f;waves.WaveClearDelay=0;waves.LogWaveEvents=false;
        bool arenaEnded=false;room.GetNode<Kuros.Managers.BattleArena>("BattleArena").BattleEnded+=()=>arenaEnded=true;
        var blank=new PackedScene();var fx=new Node2D();blank.Pack(fx);fx.Free();
        var actual=new System.Collections.Generic.Dictionary<(int Wave,string Spawner),int>();
        var started=new System.Collections.Generic.List<int>();waves.WaveStarted+=i=>started.Add(i);
        int spawned=0; bool damageSent=false;
        for(int spawnerIndex=0;spawnerIndex<authoredSpawners.Length;spawnerIndex++)
        {
        var spawner=authoredSpawners[spawnerIndex];
        spawner.EnemyScenes=new(){GD.Load<PackedScene>("res://scenes/tests/ChallengeProbeEnemy.tscn")};
        spawner.SpawnCount=spawnerIndex+3;
        spawner.ObstacleCheckMask=0;spawner.EnemyAppearDelay=.02f;
        spawner.SpawnBackEffectScene=blank;spawner.SpawnFrontEffectScene=blank;
        spawner.EnemySpawned += (enemy,index) => Callable.From(()=>
        {
            if(!GodotObject.IsInstanceValid(enemy)) return;
            spawned++;
            var key=(controller.CurrentWave,spawner.Name.ToString());actual[key]=actual.GetValueOrDefault(key)+1;
            if(kind==ChallengeObjectiveKind.Counters && !fail)
            {
                int before=controller.Run!.CounterCount;
                CombatChallengeEvents.ReportCounter((GameActor)enemy,null);
                CombatChallengeEvents.ReportCounter(_player,_player);
                Check(controller.Run.CounterCount==before,"foreign target or non-player source cannot count toward counters");
                CombatChallengeEvents.ReportCounter((GameActor)enemy,_player);
            }
            if(kind==ChallengeObjectiveKind.DamageLimit && !damageSent)
            {
                damageSent=true;int hits=definition.MaxDamageHits+(fail?1:0);
                for(int i=0;i<hits;i++)_player.TakeDamage(1,bypassMergeWindow:true);
                Check(controller.Run!.DamageHitCount==hits && controller.Run.State==ChallengeState.Running,
                    $"actual player damage records {hits} hits and waits for all waves");
            }
            enemy.QueueFree();
        }).CallDeferred();
        }
        var plan=kind==ChallengeObjectiveKind.External?Array.Empty<WaveSpawnEntry>():controller.BaseWaves.Concat(controller.ExtraWaveTemplates.Take(definition.ExtraWaves)).ToArray();
        var expected=plan.SelectMany((w,i)=>w.SpawnerPaths.Distinct().Select(path=>(Wave:i+1,Spawner:waves.GetNode<EnemySpawnManager>(path))))
            .ToDictionary(e=>(e.Wave,e.Spawner.Name.ToString()),e=>e.Spawner.SpawnCount);
        _world.AddChild(room);_player.GlobalPosition=new Vector2(-1750,-300);await Frames(3);
        Check(controller.Run?.Definition.Objective==kind,$"{kind}/{fail} selects fixed viable definition");
        int furnitureBeforeStart=controller.CountFurniture();
        if(kind==ChallengeObjectiveKind.PreserveFurniture)
            Check(controller.StatusText.Contains($"至少保留{definition.GetRequiredFurnitureCount(furnitureBeforeStart)}件")
                && !controller.StatusText.Contains('%'),"ready challenge description previews a concrete room-specific furniture count");
        var chest=room.GetNode<RewardChest>("RewardChest");Check(!chest.TryOpen(_player),"challenge chest starts locked");
        Check(controller.StartChallenge(_player) && !controller.StartChallenge(_player),"challenge starts only once");
        if(kind==ChallengeObjectiveKind.PreserveFurniture)
        {
            int target=definition.GetRequiredFurnitureCount(furnitureBeforeStart);
            Check(controller.Run!.FurnitureStartCount==furnitureBeforeStart && controller.Run.Definition.TargetCount==target,
                $"C_challenge_{roomNumber:00} snapshots {furnitureBeforeStart} furniture and requires {target}");
            int removeCount=furnitureBeforeStart-target+(fail?1:0);
            foreach(var item in room.FindChildren("*","",true,false).OfType<RigidBodyWorldItemEntity>()
                .Where(item=>item.ItemDefinition?.IsFurniture==true && controller.ContainsWorldPoint(item.PlatformGroundPosition))
                .Take(removeCount)) item.QueueFree();
            await Frames(1);
            Check(controller.Run.Definition.TargetCount==target && controller.Run.State==ChallengeState.Running
                && controller.StatusText.Contains($"至少保留{target}件") && !controller.StatusText.Contains('%'),
                "furniture loss leaves the numeric HUD threshold fixed and does not settle combat early");
        }
        if(kind==ChallengeObjectiveKind.External)
        {
            controller.CompleteExternalObjective("wrong");Check(controller.Run!.State==ChallengeState.Running && spawned==0,"puzzle does not spawn enemies or accept wrong signal");
            controller.CompleteExternalObjective("puzzle_complete");
        }
        for(int i=0;i<350 && (waves.IsRunning || controller.Run!.State==ChallengeState.Running);i++) await Delay(.01);
        Check(controller.Run!.State==(fail?ChallengeState.Failed:ChallengeState.Succeeded),$"{kind}/{fail} terminal result");
        Check(chest.IsUnlocked==!fail,$"{kind}/{fail} chest unlock follows objective result");
        Check(!waves.IsRunning && !controller.CombatActive,"success or failure finishes combat without stuck wave lock");
        if(kind!=ChallengeObjectiveKind.External)
        {
            for(int wait=0;wait<30 && !arenaEnded;wait++)await Delay(.05);
            Check(arenaEnded,"actual BattleArena boundaries are removed after clearing");
        }
        Check(started.SequenceEqual(Enumerable.Range(0,plan.Length)) && actual.Count==expected.Count
            && expected.All(e=>actual.GetValueOrDefault(e.Key)==e.Value) && spawned==expected.Values.Sum(),
            $"{kind}: {baseWaveCount} base + {definition.ExtraWaves} extra waves preserve per-wave spawner counts and order (mixed={mixedExtra})");
        if(kind!=ChallengeObjectiveKind.External)Check(controller.TotalWaves==plan.Length,"HUD total counts base and extra waves rather than spawners");
        Check(!controller.StartChallenge(_player),"finished challenge cannot farm waves again");
        if(!fail)
        {
            for(int i=0;i<200 && !chest.IsOpened;i++)await Delay(.02);
            Check(chest.IsOpened && chest.SelectedReward!=null,
                $"{kind}: completed combat or puzzle actually opens the chest and resolves a reward after its animation");
        }
        if(fail) Check(chest.TryUnlockAndOpen(_player) && controller.Run.State==ChallengeState.Failed && !controller.StartChallenge(_player),
            "after failed combat has cleared, an external unlock can open the reward without resetting the failed challenge");
        room.QueueFree();await Frames(4);
    }
    private async Task Chest()
    {
        var table=GD.Load<LootDropTable>("res://resources/loot/ChallengeChestDrops.tres");
        var coins=table.GetPools().Single().Entries.Last();
        var chest=GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
        chest.RewardProfile=null; chest.LootTable=new LootDropTable{Pools=new[]{new LootDropPool{Entries=new[]{coins},
            Presentation=GD.Load<LootDropPresentation>("res://resources/loot/ChestDropPresentation.tres")}}};chest.Position=new Vector2(600,0);_world.AddChild(chest);
        chest.Unlock();_player.GlobalPosition=Vector2.Zero;
        Check(chest.TryOpen(_player) && !chest.TryOpen(_player) && !chest.IsEnabled,"unlocked chest opens once and then yields interaction focus");
        var spawned=_world.GetChildren().OfType<Coin>().ToArray();
        Check(spawned.Length>=10 && spawned.Length<=20 && spawned.All(c=>c.CoinAmount==1 && LootDropMotion.IsInFlight(c)),"coin reward generates real independent parabolic pickups");
        double flightTime=spawned.Max(c=> { var p=c.GetNode<LootDropMotion>("LootDropMotion").Plan;return p.Duration+p.StartDelay; });
        await Delay(flightTime+.2);
        Check(spawned.All(c=>GodotObject.IsInstanceValid(c) && !LootDropMotion.IsInFlight(c)),"all coins finish flight before automatic pickup");
        foreach(var coin in spawned) coin.QueueFree();chest.QueueFree();await Frames(3);
    }
    private async Task Capture()
    {
        var room=GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_01.tscn").Instantiate<Node2D>();
        room.GetNode<ChallengeRoomController>("Challenge").Definitions=new(){GD.Load<ChallengeDefinition>("res://resources/challenges/Puzzle.tres")};
        _world.AddChild(room);_player.Position=new Vector2(-1750,-300);
        var camera=new Camera2D{Position=new Vector2(0,350),Zoom=new Vector2(.28f,.28f)};_world.AddChild(camera);
        await Delay(.5);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/challenge-check/room_ready.png");
        var controller=room.GetNode<ChallengeRoomController>("Challenge");controller.StartChallenge(_player);controller.CompleteExternalObjective("puzzle_complete");
        _player.Position=new Vector2(0,-200);await Delay(.3);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/challenge-check/chest_unlocked.png");
        GD.Print("[ChallengeProbe] captured ready/unlocked views");
    }
    private async Task Frames(int count) {for(int i=0;i<count;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
    private async Task Delay(double time) => await ToSignal(GetTree().CreateTimer(time),SceneTreeTimer.SignalName.Timeout);
}
