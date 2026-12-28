using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Managers;
using Kuros.Systems.Challenges;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;
using Kuros.Systems.Shop;
using Kuros.Systems.Stage;
using Kuros.Tools;

public partial class ChallengeRoomProbe
{
    private async Task RewardSystemRules(bool includeGridPlanning=true)
    {
        MultiObjectiveRules(); SubtypeRules();
        if(includeGridPlanning) GridPlanningRules();
        ProbabilityRules(); CsvRules();
        await DynamicShopRules(); await FrozenChestRules();
        _build.ResetForNewRun(); await Frames(2);
    }
    private void MultiObjectiveRules()
    {
        var terms = new[] { Definition(ChallengeObjectiveKind.DamageLimit), Definition(ChallengeObjectiveKind.TimedClear), Definition(ChallengeObjectiveKind.Counters) };
        terms[0].MaxDamageHits = 0;
        terms[1].TimeLimit = 1;
        var run = new ChallengeRun(terms); run.Start(); run.RecordDamage(1); run.Tick(2);
        for(int i=0;i<5;i++)run.RecordCounter();
        Check(run.State==ChallengeState.Running && run.Results.Count==0,"multiple objectives never settle on hit, timeout or reaching counter target");
        Check(run.CompleteWaves(3) && run.CompletedObjectives==1 && run.Results.Count==3,"clear evaluates every term and uses configurable success threshold");
        Check(!run.Start() && !run.CompleteWaves(3),"multi-objective result cannot retry or reward twice");
        run=new ChallengeRun(terms,2);run.Start();run.RecordDamage(1);run.Tick(2);for(int i=0;i<5;i++)run.RecordCounter();
        Check(!run.CompleteWaves(3) && run.CompletedObjectives==1,"higher required completion count is enforced");
        var settings=new ChallengeSettings{MaximumObjectives=3,SingleObjectiveWeight=0,TwoObjectiveWeight=0,ThreeObjectiveWeight=1,MinimumSecondsPerWave=0};
        var rng=new RandomNumberGenerator{Seed=381};
        var selected=ChallengeObjectiveSelector.Select(terms,settings,2,rng,out _);
        Check(selected?.Count==3 && selected.Select(d=>d.Objective).Distinct().Count()==3,"forced three-term profile respects cap and uniqueness");
        settings.MaximumObjectives=2;
        Check(ChallengeObjectiveSelector.Select(terms,settings,2,rng,out _)==null,"infeasible requested count is reported instead of silently changing weights");
        var extra=Definition(ChallengeObjectiveKind.ClearWaves);extra.ExtraWaves=2;var timed=Definition(ChallengeObjectiveKind.TimedClear);timed.TimeLimit=45;
        settings=new(){MaximumObjectives=2,SingleObjectiveWeight=0,TwoObjectiveWeight=1,MinimumSecondsPerWave=15};
        Check(ChallengeObjectiveSelector.Select(new[]{extra,timed},settings,2,rng,out _)==null,"extra-wave and time-budget incompatibility is filtered");
        settings=new(){DifficultyTier=2,TargetCountBonusPerTier=2,TimeLimitScalePerTier=.5f};
        Check(settings.Scale(terms[2]).TargetCount==9 && Math.Abs(settings.Scale(terms[1]).TimeLimit-.25)<.001 && terms[2].TargetCount==5,"difficulty scales snapshots without mutating shared goal resources");
    }
    private void SubtypeRules()
    {
        var rooms=new List<RoomDefinition>{new(){RoomType=RoomType.Challenge,ChallengeKind=ChallengeKind.Combat,ScenePath="combat"}};
        for(int i=0;i<10;i++)rooms.Add(new(){RoomType=RoomType.Challenge,ChallengeKind=ChallengeKind.Puzzle,ScenePath="puzzle"+i});
        var config=new StageConfig{CombatChallengeWeight=60,PuzzleChallengeWeight=40};var random=new RandomNumberGenerator{Seed=72};int combat=0;
        for(int i=0;i<5000;i++)if(ChallengeRoomSelection.PickKind(rooms,config,random)==ChallengeKind.Combat)combat++;
        Check(combat>2800 && combat<3200,"one combat and ten puzzle scenes still follow 60/40 subtype weights");
        config.PuzzleChallengeWeight=0;
        Check(Enumerable.Range(0,100).All(_=>ChallengeRoomSelection.PickKind(rooms,config,random)==ChallengeKind.Combat),"zero subtype weight excludes that subtype");
        config.CombatChallengeWeight=0;
        Check(ChallengeRoomSelection.PickKind(rooms,config,random)==null,"missing positive-weight subtype fails explicitly");
    }
    private void ProbabilityRules()
    {
        var profile=GD.Load<ChestRewardProfile>("res://resources/rewards/challenge_chest_profile.tres");
        Check(profile.Validate(out _) && profile.Catalog!.Validate(out _) && profile.Entries.Count==15,"unified catalog and new fifteen-entry chest profile load");
        Check(profile.Entries.All(entry=>ReferenceEquals(entry.Reward,profile.Catalog!.Find(entry.Reward!.RewardId))),"chest entries reference the shared reward definitions");
        var invalidProfile=(ChestRewardProfile)profile.Duplicate();
        invalidProfile.Entries=new(){new(){EntryId="missing_reward"}};
        Check(!invalidProfile.Validate(out var entryError) && entryError.Contains("missing_reward") && entryError.Contains("Reward"),
            "invalid entry diagnostics identify the exact missing reward reference");
        invalidProfile.Entries=new(profile.Entries);invalidProfile.BaseRareChance=2;
        Check(!invalidProfile.Validate(out var probabilityError) && probabilityError.Contains("BaseRareChance"),
            "invalid probability diagnostics identify the field instead of blaming challenge completion");
        invalidProfile.BaseRareChance=profile.BaseRareChance;invalidProfile.CoinScene=null;
        Check(!invalidProfile.Validate(out var sceneError) && sceneError.Contains("CoinScene"),"missing coin scene has a distinct diagnostic");
        var fallback = profile.Entries.First(e => e.Rarity == RewardRarity.Common && e.Reward is ExperienceRewardDefinition).Reward;
        var fallbackEntry = new ChestRewardEntry { EntryId="fallback_probe", Reward=profile.Catalog!.Find("build_upgraderandom"),
            Fallback=fallback,UnavailablePolicy=UnavailableRewardPolicy.UseFallback };
        Check(ReferenceEquals(fallbackEntry.Applicable(_player), fallback),"chest source can configure a fallback without cloning the upgrade definition");
        var copy=(ChestRewardProfile)profile.Duplicate();copy.Entries=new(profile.Entries);
        for(int i=0;i<12;i++)copy.Entries.Add(new(){EntryId="extra_"+i,Reward=profile.CommonFallback,Rarity=RewardRarity.Common,WeightWithinRarity=50});
        var random=new RandomNumberGenerator{Seed=1773};int rare=0;
        for(int i=0;i<5000;i++)
        {
            if(!copy.TrySelect(_player,new(0,1),random,out var selected,out var error))throw new Exception(error);
            if(selected!.Rarity==RewardRarity.Rare)rare++;
        }
        Check(rare>1300 && rare<1700,"adding many high-weight common rewards does not change the 70/30 tier split");
        Check(Math.Abs(profile.RareChance(new(0,3))-.5)<.001 && profile.RareChance(new(3,3))>profile.RareChance(new(0,3)),"completion and explicit difficulty bonuses share one rarity calculation");
        copy.RarityMode=RewardRarityMode.Fixed;
        foreach(float chance in new[]{0f,1f})
        {
            copy.BaseRareChance=chance;
            Check(Enumerable.Range(0,100).All(iteration=>copy.TrySelect(_player,new(99,3),random,out var selection,out _)
                && selection!.Rarity==(chance==0?RewardRarity.Common:RewardRarity.Rare)),"fixed "+chance+" probability ignores all bonuses");
        }
        copy.Entries=new(){new(){EntryId="full_health",Reward=new HealthRewardDefinition(),Rarity=RewardRarity.Rare}};
        copy.RareFallback=null;
        Check(!copy.TrySelect(_player,new(),random,out _,out _),"empty eligible rare tier cannot silently fall back to common");
    }
    private void GridPlanningRules()
    {
        string folder="res://.godot/challenge-check/plan-rooms";
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(folder));
        var catalog=(RoomCatalog)GD.Load<RoomCatalog>("res://resources/stages/hotel_room_catalog.tres").Duplicate();
        catalog.Rooms=new(catalog.Rooms);
        for(int i=0;i<10;i++)
        {
            string path=folder+"/puzzle_"+i+".tscn";
            File.WriteAllText(ProjectSettings.GlobalizePath(path),"[gd_scene load_steps=2 format=3]\n[ext_resource type=\"PackedScene\" path=\"res://scenes/newlevels/C_challenge_01.tscn\" id=\"base\"]\n[node name=\"PuzzleProbe\" instance=ExtResource(\"base\")]\n");
            catalog.Rooms.Add(new(){FloorTheme="C",LayoutKind=RoomLayoutKind.Grid,RoomType=RoomType.Challenge,ChallengeKind=ChallengeKind.Puzzle,ScenePath=path});
        }
        var config=(StageConfig)GD.Load<StageConfig>("res://resources/stages/stage_2a.tres").Duplicate();
        config.ChallengeSettings=new(){DifficultyTier=4};
        config.MiddleRoomRules=new(){new(){RoomType=RoomType.Challenge,MinCount=2},new(){RoomType=RoomType.Combat},new(){RoomType=RoomType.Shop},new(){RoomType=RoomType.Healing}};
        var generator=new StageGeneratorManager{Name="PlanningGenerator",Catalog=catalog,RandomSeed=317};
        var zones=new CameraZoneManager{Name="CameraZoneManager"};AddChild(zones);AddChild(generator);
        string previous=_player.Name;_player.Name="MainCharacter";
        _player.GetChildren().OfType<CollisionShape2D>().First().Name="CollisionShape2D";
        try
        {
            foreach(var kind in new[]{ChallengeKind.Combat,ChallengeKind.Puzzle})
            {
                config.CombatChallengeWeight=kind==ChallengeKind.Combat?1:0;config.PuzzleChallengeWeight=kind==ChallengeKind.Puzzle?1:0;
                var plan=generator.CreatePlan(config);
                Check(plan?.GridLayout!=null,"formal hotel grid planner produces a concrete subtype plan");
                var challenges=plan!.GridLayout!.PlannedMiddleRooms.Where(d=>d.RoomType==RoomType.Challenge).ToArray();
                Check(challenges.Length>=2 && challenges.All(d=>d.ChallengeKind==kind),"formal grid meets the floor minimum and uses the configured subtype despite scene-count imbalance");
                Check(challenges.All(d=>plan.RoomPaths.Contains(d.ScenePath)),"main and branch challenge scenes are retained in plan load paths");
                Check(plan.RoomTypes.SequenceEqual(plan.GridLayout.MainRouteDefinitions.Select(d=>d.RoomType)),"only main-route rooms appear in the grid preview");
            }
            config.CombatChallengeWeight=config.PuzzleChallengeWeight=0;
            config.MiddleRoomRules[0].MinCount=0;
            var withoutChallenges=generator.CreatePlan(config);
            Check(withoutChallenges?.GridLayout!=null && withoutChallenges.GridLayout.PlannedMiddleRooms.All(d=>d.RoomType!=RoomType.Challenge),"disabled challenge subtypes are excluded before room-type planning");
            var room=GD.Load<PackedScene>("res://scenes/newlevels/C_challenge_01.tscn").Instantiate<Node2D>();
            ChallengeRoomSelection.ConfigureContext(room,config.ChallengeSettings);
            Check(room.GetNode<ChallengeRoomController>("Challenge").Settings.DifficultyTier==4
                && GD.Load<ChallengeSettings>("res://resources/challenges/default_challenge_settings.tres").DifficultyTier==0,"floor passes a context snapshot without rewriting the shared room configuration");
            room.Free();
        }
        finally { _player.Name=previous;generator.QueueFree();zones.QueueFree(); }
    }
    private static void SaveFixture(Resource resource,string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProjectSettings.GlobalizePath(path))!);
        resource.TakeOverPath(path);
        if(ResourceSaver.Save(resource,path)!=Error.Ok)throw new Exception("Cannot save fixture: "+path);
    }
    private void CsvRules()
    {
        string root="res://.godot/challenge-check/csv-fixture";
        var exp=new ExperienceRewardDefinition{RewardId="fixture_exp",Amount=123,DisplayName="测试奖励",DescriptionTemplate="获得{Amount}经验，\"引号\"\n下一行"};
        var currency=new CurrencyRewardDefinition{RewardId="fixture_coins",MinimumAmount=10,MaximumAmount=20};
        SaveFixture(exp,root+"/exp.tres");SaveFixture(currency,root+"/currency.tres");
        Check(ResourceSaver.SetUid(root+"/exp.tres",123456789)==Error.Ok,"CSV fixture includes a persistent resource UID");
        var catalog=new RewardCatalog{Rewards=new(){exp,currency}};SaveFixture(catalog,root+"/catalog.tres");
        var offer=new ShopOfferDefinition{OfferId="fixture_offer",Product=exp,BasePrice=10};SaveFixture(offer,root+"/offers/one.tres");
        var shop=new ShopCatalog{Rewards=catalog,Pools=new(){new(){PoolId="services",Offers=new(){offer}}}};SaveFixture(shop,root+"/shop.tres");
        var profile=new ChestRewardProfile{ProfileId="fixture",PoolId="fixture",Catalog=catalog,RarityMode=RewardRarityMode.Fixed,BaseRareChance=1,
            Entries=new(){new(){EntryId="exp",Reward=exp},new(){EntryId="coins",Reward=currency,Rarity=RewardRarity.Rare}},
            CommonFallback=currency,RareFallback=currency,Presentation=GD.Load<LootDropPresentation>("res://resources/loot/ChestDropPresentation.tres"),
            PickupScene=GD.Load<PackedScene>("res://scenes/environments/reward_pickup.tscn"),CoinScene=GD.Load<PackedScene>("res://resources/effects/Coin.tscn")};
        SaveFixture(profile,root+"/profile.tres");
        var tool=new RewardCatalogCsv{CatalogPath=root+"/catalog.tres",ShopPath=root+"/shop.tres"};string data=root+"/data";
        Check(tool.ExportData(data),"reward CSV exports all four tables: "+tool.LastError);
        Check(tool.ImportData(data,true),"exported four-table graph validates before writes: "+tool.LastError);
        long uid=ResourceLoader.GetResourceUid(root+"/exp.tres");
        Check(tool.ImportData(data),"reward CSV roundtrip commits a validated resource graph: "+tool.LastError);
        var restored=ResourceLoader.Load<ExperienceRewardDefinition>(root+"/exp.tres","",ResourceLoader.CacheMode.Ignore);
        Check(restored.Amount==123 && restored.DescriptionTemplate==exp.DescriptionTemplate && ResourceLoader.GetResourceUid(root+"/exp.tres")==uid,"roundtrip preserves numeric type, multiline Chinese, quotes and UID");
        var restoredProfile=ResourceLoader.Load<ChestRewardProfile>(root+"/profile.tres","",ResourceLoader.CacheMode.Ignore);
        Check(restoredProfile.BaseRareChance==1 && restoredProfile.RarityMode==RewardRarityMode.Fixed,"100 percent fixed rarity survives CSV roundtrip");
        string offers=ProjectSettings.GlobalizePath(data+"/shop_offers.csv");string good=File.ReadAllText(offers);
        string before=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(ProjectSettings.GlobalizePath(root+"/exp.tres"))));
        File.WriteAllText(offers,good.Replace("fixture_exp","missing_reward"));
        Check(!tool.ImportData(data) && tool.LastError.Contains("Unknown RewardId"),"unknown CSV foreign key rejects the complete import");
        string after=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(ProjectSettings.GlobalizePath(root+"/exp.tres"))));
        Check(before==after,"failed CSV validation leaves existing resource bytes unchanged");File.WriteAllText(offers,good);
        string tiers=ProjectSettings.GlobalizePath(data+"/chest_profiles.csv");string valid=File.ReadAllText(tiers);
        File.WriteAllText(tiers,valid.Replace(",Fixed,0,100,",",Fixed,0,99,"));
        Check(!tool.ImportData(data,true),"invalid percentage totals reject import");File.WriteAllText(tiers,valid);
        Check(RewardCatalogCsv.Parse("A,B\r\n\"x,y\",\"line1\nline2\"\r\n")[1][1]=="line1\nline2","CSV parser supports quoted commas and embedded newlines");
    }
    private async Task DynamicShopRules()
    {
        _build.ResetForNewRun();await Frames(2);_player.SetGold(100);
        var upgrade=GD.Load<BuildServiceRewardDefinition>("res://resources/rewards/Build_UpgradeRandom.tres");
        var inventory=new ShopInventoryController{Name="ProbeInventory",Catalog=new ShopCatalog{Offers=new(){new(){OfferId="upgrade",Product=upgrade,Stock=2,BasePrice=15}},OfferCount=1}};
        _world.AddChild(inventory);
        var display=GD.Load<PackedScene>("res://scenes/environments/shop_room_display.tscn").Instantiate<ShopRoomDisplay>();
        display.InventoryPath=new NodePath("../ProbeInventory");display.Position=new Vector2(100000,12000);_world.AddChild(display);
        _player.GlobalPosition=display.Products[0].InteractionPosition;await Frames(3);
        var product=display.Products[0];var offer=product.Offer;
        Check(!display.CanPurchaseFocused && product.Visible && display.PurchaseLockReason.Length>0,"ineligible upgrade remains visible and locked with a reason");
        await Delay(.4);
        var bubble=Kuros.UI.InteractionBubblePresenter.For(display)!;
        Check(bubble.Source==display && bubble.View.IsOpen && bubble.View.ConfirmButton.Disabled
            && !display.GetNode<Control>("Overlay/Info").Visible,"ineligible shop product keeps a readable bubble with a disabled purchase button, without the duplicate legacy panel");
        int gold=_player.GetGold();Check(!display.TryPurchaseFocused(_player).Success && _player.GetGold()==gold && offer.RemainingStock==2,"locked purchase spends neither money nor stock");
        HiddenCall(_build,"ApplyEffectBonuses",_build.EffectPool[0]);await Frames(3);
        Check(display.CanPurchaseFocused && ReferenceEquals(offer,display.Products[0].Offer),"new card unlocks the same offer without leaving its interaction range");
        await Delay(.3);
        Check(!bubble.View.ConfirmButton.Disabled,"the same shop bubble unlocks after eligibility changes without leaving the range");
        int checks=display.EligibilityCheckCount;await Frames(12);
        Check(display.EligibilityCheckCount==checks,"idle display reuses eligibility cache across frames");
        _player.SetGold(0);await Frames(3);
        Check(!display.CanPurchaseFocused && display.PurchaseLockReason=="金币不足" && display.EligibilityCheckCount==checks,"gold change updates affordability without scanning the card pool");
        _player.SetGold(100);_player.AddShopCoupon(.8f);await Frames(3);
        Check(display.CanPurchaseFocused && display.EligibilityCheckCount==checks,"funds and coupon changes restore interaction using cached reward eligibility");
        var random=new Random(913);typeof(BuildSelectionManager).GetField("_rng",PrivateMembers)!.SetValue(_build,random);
        for(int i=0;i<20;i++){_build.CanUseReward(BuildServiceKind.ReplaceOne,_player,out _);_build.CanUseReward(BuildServiceKind.ReplaceAll,_player,out _);}
        Check(random.Next()==new Random(913).Next(),"replacement availability queries do not consume gameplay RNG");
        Check(bubble.TryConfirm(bubble.SessionVersion) && offer.RemainingStock==1 && _player.GetGold()==88,"bubble purchase rechecks latest state and applies coupon once");await Frames(3);
        Check(!display.CanPurchaseFocused && product.Visible && offer.RemainingStock==1,"upgrading last eligible card locks remaining stock instead of substituting a reward");
        HiddenCall(_build,"ApplyEffectBonuses",_build.EffectPool[1]);await Frames(3);
        Check(display.CanPurchaseFocused,"later eligible card unlocks remaining stock again");
        _build.ResetBuildState();await Frames(3);
        Check(!display.CanPurchaseFocused && offer.RemainingStock==1,"explicit build reset invalidates the focused offer cache");
        display.QueueFree();inventory.QueueFree();await Frames(3);
        HiddenCall(_build,"ApplyEffectBonuses",_build.EffectPool[2]);
        _build.ResetForNewRun();await Frames(2);
    }
    private async Task FrozenChestRules()
    {
        var chest=GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
        var profile=(ChestRewardProfile)GD.Load<ChestRewardProfile>("res://resources/rewards/challenge_chest_profile.tres").Duplicate();
        profile.RarityMode=RewardRarityMode.Fixed;profile.BaseRareChance=0;
        profile.Entries=new(){new(){EntryId="fixed_exp",Reward=new ExperienceRewardDefinition{RewardId="fixed_exp",Amount=77}}};
        var blank=new PackedScene();var node=new Node2D();blank.Pack(node);node.Free();profile.PickupScene=blank;
        chest.RewardProfile=profile;_world.AddChild(chest);chest.Unlock();
        Check(!chest.TryOpen(_player) && chest.SelectedReward!=null && !chest.IsOpened,"failed world spawn keeps a resolved reward snapshot");
        var selected=chest.SelectedReward;profile.PickupScene=GD.Load<PackedScene>("res://scenes/environments/reward_pickup.tscn");
        Check(chest.TryOpen(_player) && ReferenceEquals(selected,chest.SelectedReward) && !chest.TryOpen(_player),"retry spawns the same reward and chest still opens only once");
        chest.QueueFree();await Frames(3);
    }
}
