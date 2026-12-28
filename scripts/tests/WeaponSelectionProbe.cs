using System;
using System.Linq;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Actors.Heroes.States;
using Kuros.Items;
using Kuros.Systems.Inventory;

/// <summary>用真实角色验证首帧恢复、快捷栏切换、移除再装备及专属攻击模板。</summary>
public partial class WeaponSelectionProbe : Node2D
{
    public override async void _Ready()
    {
        try
        {
            var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<MainCharacter>();
            AddChild(player);
            var inventory = player.InventoryComponent!;
            var bar = new InventoryContainer { SlotCount = inventory.GetUnlockedWeaponSlots() };
            AddChild(bar);
            inventory.SetQuickBar(bar);
            player.ConnectQuickBarSignals();
            inventory.UnlockWeaponSlot();
            inventory.UnlockWeaponSlot();
            var attack = player.StateMachine.GetChildren().OfType<PlayerAttackState>().Single();
            var umbrella = GD.Load<ItemDefinition>("res://resources/items/Weapon_Stab_umbrella.tres");
            var disco = GD.Load<ItemDefinition>("res://resources/items/Weapon_Brawl_DiscoBall.tres");

            // 必须在角色的延迟初始化之前恢复选中武器，背包保持为空。
            bar.TryAddItemToSlot(umbrella, 1, 3);
            bar.TryAddItemToSlot(disco, 1, 4);
            player.TrySwitchQuickBarSlot(3);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CheckSelection(umbrella);
            player.TrySwitchQuickBarSlot(4);
            CheckSelection(disco);
            if (!bar.TryExtractFromSlot(4, 1, out var removed) || removed == null)
                throw new InvalidOperationException("无法移除选中的武器");
            CheckSelection(null);
            bar.TryAddItemToSlot(removed.Item, 1, 4);
            CheckSelection(disco);

            // 模拟 Inspector 留下空效果槽，不修改共享物品资源。
            var copy = (ItemDefinition)umbrella.Duplicate(true);
            copy.EffectEntries.Add(null!);
            inventory.Backpack.TryAddItemToSlot(copy, 1, 0);
            if (!inventory.TryEquipWeaponFromBackpack(0) || !inventory.TryUnequipWeaponToBackpack())
                throw new InvalidOperationException("含空效果槽的武器无法正常装卸");
            CheckSelection(disco);
            GD.Print("[WeaponSelectionProbe] PASS");
            GetTree().Quit();

            void CheckSelection(ItemDefinition? expected)
            {
                var skill = player.WeaponSkillController!.GetPrimarySkillDefinition();
                var definition = expected ?? inventory.UnarmedWeaponDefinition!;
                int matches = attack.AttackTemplates.Count(t => t.HasWeaponRequirement && t.IsWeaponRequirementSatisfied());
                if (player.LeftHandItem != expected || inventory.GetActiveCombatWeaponDefinition() != expected
                    || skill == null || !definition.GetWeaponSkillDefinitions().Contains(skill)
                    || matches != (expected == null ? 0 : 1))
                    throw new InvalidOperationException($"预期 {definition.ItemId}，当前技能 {skill?.SkillId}，匹配模板数 {matches}");
            }
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
