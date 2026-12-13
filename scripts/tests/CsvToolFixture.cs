using System;
using Godot;
using Kuros.Items;
using Kuros.Items.Weapons;
using Kuros.Systems.Loot;
using Kuros.Systems.Rewards;
using Kuros.Systems.Shop;
using Kuros.Systems.Stage;

/// <summary>仅在隔离的最小项目中创建/验证CSV往返样本，不写正式资源。</summary>
[Tool]
public partial class CsvToolFixture : RefCounted
{
    private static void Guard()
    {
        if (ProjectSettings.GetSetting("application/config/name").AsString() != "KurosCsvCheck"
            || !ProjectSettings.GlobalizePath("res://").Replace('\\', '/').Contains("/.godot/csv-check/project-"))
            throw new InvalidOperationException("CSV fixtures require the isolated project created by RunCsvChecks.ps1.");
    }
    private static void Save(Resource resource, string path)
    {
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(path.GetBaseDir()));
        if (ResourceSaver.Save(resource, path) != Error.Ok) throw new Exception("Cannot save fixture: " + path);
        resource.TakeOverPath(path);
    }
    public void Create()
    {
        Guard();
        var node = new Node2D(); var empty = new PackedScene(); empty.Pack(node); node.Free();
        Save(empty, "res://scenes/empty.tscn");
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("res://scenes/actors/characters"));
        using (var file = FileAccess.Open("res://scenes/actors/characters/CsvProbe.tscn", FileAccess.ModeFlags.Write))
            file.StoreString("[gd_scene format=3]\n[node name=\"Character\" type=\"Node2D\"]\nSpeed = 100.0\nMaxHealth = 500\n");
        var item = new ItemDefinition { ItemId = "csv_item", DisplayName = "原物品" };
        Save(item, "res://resources/items/CsvProbe.tres");
        Save(new WeaponSkillDefinition { SkillId = "csv_skill", DisplayName = "原技能" }, "res://resources/items/skills/CsvProbe.tres");
        Save(new LootDropTable { Entries = new[] { new LootDropEntry { Item = item, DropChance = .5f } } }, "res://resources/loot/CsvProbe.tres");
        Save(new RoomCatalog { Rooms = new() { new RoomDefinition { FloorTheme = "C", ScenePath = "res://scenes/empty.tscn",
            RoomType = RoomType.Combat, LayoutKind = RoomLayoutKind.Grid, ElevatorPreviewName = "原房间" } } },
            "res://resources/stages/hotel_room_catalog.tres");
        var reward = new ExperienceRewardDefinition { RewardId = "csv_exp", DisplayName = "原奖励", Amount = 500 };
        Save(reward, "res://resources/rewards/CsvProbe.tres");
        var catalog = new RewardCatalog { Rewards = new() { reward } }; Save(catalog, "res://resources/rewards/default_reward_catalog.tres");
        var offer = new ShopOfferDefinition { OfferId = "csv_offer", Product = reward, BasePrice = 10 };
        Save(offer, "res://resources/shop/offers/CsvProbe.tres");
        Save(new ShopCatalog { Rewards = catalog, Pools = new() { new ShopOfferPool { PoolId = "csv_shop", Offers = new() { offer } } } },
            "res://resources/shop/DefaultShopCatalog.tres");
        Save(new ChestRewardProfile { ProfileId = "csv_chest", PoolId = "csv_pool", Catalog = catalog,
            PickupScene = empty, CoinScene = empty, CommonFallback = reward, RareFallback = reward,
            Entries = new() { new ChestRewardEntry { EntryId = "csv_common", Reward = reward },
                new ChestRewardEntry { EntryId = "csv_rare", Reward = reward, Rarity = RewardRarity.Rare } } },
            "res://resources/rewards/CsvChest.tres");
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("res://data"));
        using (var texts = FileAccess.Open("res://data/challenge_texts.csv", FileAccess.ModeFlags.Write)) texts.StoreString("Key,en\nkeep,KEEP_UNCHANGED\n");
        GD.Print("[CsvFixture] Created isolated resources.");
    }
    public void VerifyAll()
    {
        Guard();
        void Check(bool value, string message) { if (!value) throw new Exception(message); GD.Print("[CsvFixture] PASS " + message); }
        Check(GD.Load<ItemDefinition>("res://resources/items/CsvProbe.tres").DisplayName == "更新物品", "item table applied");
        Check(GD.Load<WeaponSkillDefinition>("res://resources/items/skills/CsvProbe.tres").DisplayName == "更新技能", "skill table applied");
        Check(Math.Abs(GD.Load<LootDropTable>("res://resources/loot/CsvProbe.tres").Entries[0].DropChance - .25f) < .00001f, "loot table applied");
        using var character = FileAccess.Open("res://scenes/actors/characters/CsvProbe.tscn", FileAccess.ModeFlags.Read);
        Check(character.GetAsText().Contains("Speed = 0.0"), "character zero speed remains a float literal");
        Check(GD.Load<RoomCatalog>("res://resources/stages/hotel_room_catalog.tres").Rooms[0].ElevatorPreviewName == "更新房间", "all import includes the room catalog");
        Check(GD.Load<ExperienceRewardDefinition>("res://resources/rewards/CsvProbe.tres").Amount == 750, "reward definition applied");
        Check(GD.Load<ShopCatalog>("res://resources/shop/DefaultShopCatalog.tres").Pools[0].Offers[0].BasePrice == 17, "shop offer applied");
        var profile = GD.Load<ChestRewardProfile>("res://resources/rewards/CsvChest.tres");
        Check(profile.Entries[0].WeightWithinRarity == 3 && Math.Abs(profile.BaseRareChance - .6f) < .00001f, "chest entries and rarity profile both applied");
        using var texts = FileAccess.Open("res://data/challenge_texts.csv", FileAccess.ModeFlags.Read);
        Check(texts.GetAsText() == "Key,en\nkeep,KEEP_UNCHANGED\n", "direct-read challenge texts excluded from CSV operations");
        GD.Print("[CsvFixture] COMPLETE 9 checks");
    }
}
