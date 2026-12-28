#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Fx;
using Kuros.Items;
using Kuros.Managers;
using Kuros.Systems;
using Kuros.Systems.Inventory;

public partial class ReplicaCoreProbe
{
    private async Task GiantChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        void Pick(string suffix)
        {
            var card = manager.FindEffectById("BuildReplica_" + suffix);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card))
                && player.EffectController.GetEffect(card.EffectId) != null, $"B007 fixture selected {suffix}");
        }

        var ownerBasis = player.GlobalTransform;
        player.FlipFacing(true);
        var normalShape = player.AttackArea!.GetChildren().OfType<CollisionShape2D>().Single();
        var shapeSize = normalShape.Shape.GetRect().Size;
        var shapeScale = normalShape.GlobalScale;
        await PreviewCards(n => manager.FindEffectById($"BuildReplica_B_{n:000}")!, "giant-card", 5);
        Aim(player, Vector2.Right * 430);
        await Key();
        var ordinary = (PlayerReplica)core.Projection!;
        var origin = ordinary.GlobalPosition;
        var neighbor = Guard(room, origin + new Vector2(160, 100));
        var far = Guard(room, origin + new Vector2(310, 0));
        var beyond = Guard(room, origin + new Vector2(395, 130));
        var tooHigh = Guard(room, origin + new Vector2(172, -160));
        var ownerMiss = Guard(room, new(160, 100));
        var foreign = Guard(other, far.GlobalPosition);
        int Loss(SampleEnemy target) => target.MaxHealth - target.CurrentHealth;
        await Frames(24);
        Capture("giant-before");
        player.PerformAttackCheck();
        await Frames(14);
        Check(Loss(neighbor) == 0 && Loss(far) == 0 && Loss(beyond) == 0, "normal punches miss offset and distant lanes");
        await Key();
        Pick("B_007");
        await Key();
        var giant = (PlayerReplica)core.Projection!;
        Check(giant.GlobalPosition.DistanceTo(origin) < .05f && giant.GlobalScale.IsEqualApprox(player.GlobalScale * 1.6f),
            "B007 gives 1.6x feet at the same deployment point");
        await Frames(24);
        Capture("giant-after");
        int damage = Mathf.RoundToInt(player.AttackDamage * .5f);
        // 攻击区随骨骼移动。同帧比较完整变换，跨帧验证原始尺寸及实际命中。
        var shapeTransform = normalShape.Transform;
        player.PerformAttackCheck();
        Check(normalShape.Transform.IsEqualApprox(shapeTransform), "projecting the hit preserves the owner's bone offset");
        await Frames(14);
        Check(Loss(neighbor) == damage && Loss(far) == damage && Loss(beyond) == 0 && Loss(foreign) == 0,
            $"B007 1.6x punch extends both axes exactly once, loss {Loss(neighbor)}/{Loss(far)}/{Loss(beyond)}/{Loss(foreign)}");
        Check(player.GlobalTransform.IsEqualApprox(ownerBasis) && normalShape.GlobalScale.IsEqualApprox(shapeScale) &&
              normalShape.Shape.GetRect().Size == shapeSize && Loss(ownerMiss) == 0 && Loss(tooHigh) == 0,
            "source scale, owner miss and 160px vertical miss stay intact");
        Check(giant.ResolveSpineSprite()!.GlobalScale.Abs().IsEqualApprox(player.ResolveSpineSprite()!.GlobalScale.Abs() * 1.6f),
            "B007 skeleton is 1.6x after pose sync");
        var feedback = ReplicaFeedbackArea.LureArea(giant, player)!;
        Check(feedback.GlobalScale.IsEqualApprox(player.CombatHitArea!.GlobalScale * 1.6f),
            "B007 pass-through area grows once");
        float charge = core.Battery;
        await Frames(30);
        Check(Mathf.Abs(charge - core.Battery - .05f) < .002f, "B007 costs the original 10% per second");
        foreach (var target in new[] { neighbor, far, beyond, foreign, tooHigh, ownerMiss }) target.QueueFree();
        await Frames(5);
        Pick("B_002");
        var back = Guard(room, origin + new Vector2(-300, 100));
        await Frames(4);
        player.PerformAttackCheck();
        Check(!giant.FacingRight && player.FacingRight, "B007 mirrors the enlarged attack independently");
        await Frames(14);
        Check(Loss(back) == damage, "B002 giant rear punch has unchanged damage");
        back.QueueFree();
        await Key();
        core.State.Battery = 1;
        await GiantWeaponChecks(room, player, core, Pick);
        await Frames(12);
        core.State.Battery = 1;
        Aim(player, Vector2.Right * 460);
        var ally = await Summon(room, player, core, "Normal_guard3");
        var model = Guard(room, new(1600, 800));
        Check(ally.GlobalScale.IsEqualApprox(model.GlobalScale), "enemy model keeps its native scale with B007");
        model.QueueFree();
        await Key();
        Pick("A_005");
        Aim(player, Vector2.Left * 400);
        await Key();
        giant = (PlayerReplica)core.Projection!;
        var guard = Guard(room, giant.GlobalPosition + Vector2.Left * 420, 2);
        guard.FlipFacing(true);
        player.IgnoreHitStateOnDamage = true;
        await Frames(24);
        var mat = (ShaderMaterial)giant.VisualGroup!.Material;
        var bullet = GD.Load<PackedScene>("res://shaders/enemy_bullet.tscn").Instantiate<EnemyBullet>();
        bullet.Attacker = guard;
        bullet.Position = room.ToLocal(guard.GlobalPosition);
        int hp = player.CurrentHealth;
        int shot = bullet.Damage;
        charge = core.Battery;
        room.AddChild(bullet);
        int frames = 0;
        while (frames < 30 && mat.GetShaderParameter("disruption").AsSingle() >= 1)
        {
            await Frames();
            frames++;
        }
        Check(frames < 30 && IsInstanceValid(bullet) && !bullet.IsQueuedForDeletion() && player.CurrentHealth == hp
            && Mathf.Abs(charge - core.Battery - frames * .1f / 60 - .04f) < .002f,
            "giant disrupts while bullet continues, one A005 payment");
        await Frames(40);
        Check(player.CurrentHealth == hp - shot, "bullet through the giant hits the owner");
        guard.QueueFree();
        await Key();
        player.GlobalPosition = Vector2.Zero;
        await Frames(10);
        core.State.Battery = 1;
        Pick("B_006");
        Pick("A_006");
        Aim(player, Vector2.Right * 475);
        await Key();
        var twins = room.GetChildren().OfType<PlayerReplica>().Where(AttackContext.Live).ToArray();
        charge = core.Battery;
        await Frames(30);
        Check(twins.Length == 2 && twins.All(t => !t.Attached && t.GlobalScale.IsEqualApprox(ownerBasis.Scale * 1.6f))
            && Mathf.Abs(charge - core.Battery - .06f) < .002f, "two external giants cost 12% per second");
        Capture("giant-pair");
        await Key();
        charge = core.Battery;
        await Frames(10);
        Check(core.LingeringCount == 2 && charge == core.Battery &&
            twins.All(t => t.GlobalScale.IsEqualApprox(ownerBasis.Scale * 1.6f)), "both A006 residuals retain giant size");
        Aim(player, new(0, -100));
        await Key();
        await Frames(23);
        var attached = room.GetChildren().OfType<PlayerReplica>().Where(t => t.Attached).ToArray();
        Check(attached.Length == 2 && attached.All(t => t.GlobalScale.IsEqualApprox(ownerBasis.Scale * 1.6f) &&
              t.CollisionLayer == 0 && ReplicaFeedbackArea.LureArea(t, player) == null) && core.LingeringCount == 2,
            "B004 giants have no body or lure alongside two residual giants");
        Capture("giant-lingering");
        await Frames(60);
        Check(core.LingeringCount == 0 && twins.All(t => !IsInstanceValid(t)) && attached.All(AttackContext.Live),
            "both giants expire without removing attached layers");
        player.FlipFacing(true);
        var edge = Guard(room, new(160, 100));
        var missed = Guard(room, new(160, 160));
        await Frames(8);
        Capture("giant-attached");
        Pick("B_001");
        int follow = Mathf.RoundToInt(player.AttackDamage * .5f);
        player.PerformAttackCheck();
        await Frames(4);
        Check(Loss(edge) == follow && Loss(missed) == 0, $"giant attachment alone reaches adjacent lane, loss {Loss(edge)}");
        await Frames(12);
        Check(Loss(edge) == 2 * follow && Loss(missed) == 0, "second attached giant follows after delay");
        Check(core.State.PincerCooldown == 0, "two giant-only hits cannot trigger pincer");
        var shared = Guard(room, new(130, 0));
        shared.DamageMergeWindow = 0;
        await Frames(5);
        player.PerformAttackCheck();
        await Frames(14);
        Check(Loss(shared) == player.AttackDamage + 2 * follow && core.State.PincerCooldown > 0,
            $"joint hit triggers pincer and each layer hits once, loss {Loss(shared)}");
        shared.QueueFree();
        edge.QueueFree();
        missed.QueueFree();
        await Key();
        Check(attached.All(t => t.GlobalScale.IsEqualApprox(ownerBasis.Scale * 1.6f)), "attached residuals retain giant size");
        Aim(player, Vector2.Right * 440);
        await Key();
        giant = (PlayerReplica)core.Projection!;
        player.Reparent(other);
        await Frames(5);
        Check(!IsInstanceValid(giant) && attached.All(t => !IsInstanceValid(t)), "room unload clears giants and residuals");
        player.Reparent(room);
        await Frames(4);
        manager.RestoreBuildState(player);
        core = player.EffectController.GetEffect<ReplicaCoreEffect>()!;
        Aim(player, Vector2.Right * 440);
        await Key();
        Check(core.Projection is PlayerReplica restored && restored.GlobalScale.IsEqualApprox(ownerBasis.Scale * 1.6f),
            "B007 restores without compounding scale");
        manager.ClearBuildState();
    }

    private async Task GiantWeaponChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core, System.Action<string> pick)
    {
        var inv = player.InventoryComponent!;
        var bar = new InventoryContainer { SlotCount = inv.GetUnlockedWeaponSlots() };
        room.AddChild(bar);
        inv.SetQuickBar(bar);
        player.ConnectQuickBarSignals();
        bar.SetStack(0, new InventoryItemStack(GD.Load<ItemDefinition>("res://resources/items/Weapon_Stab_LaserPointer.tres"), 1));
        player.TrySwitchQuickBarSlot(0);
        await Frames(8);
        player.FlipFacing(true);
        Aim(player, Vector2.Up * 260);
        await Key();
        var twin = (PlayerReplica)core.Projection!;
        var near = Guard(room, twin.GlobalPosition + Vector2.Right * 460);
        var far = Guard(room, twin.GlobalPosition + Vector2.Right * 2600);
        var outside = Guard(room, twin.GlobalPosition + Vector2.Right * 3900);
        var owner = Guard(room, player.GlobalPosition + Vector2.Right * 2600);
        await Frames(8);
        var laser = player.FindChildren("*", "", true, false)
            .OfType<Kuros.Actors.Heroes.Attacks.PlayerLaserPointerAttack>().Single();
        // 空手背击会启动全局攻击冷却。按攻击键前必须等到真正允许起手。
        for (int i = 0; i < 120 && player.AttackTimer > 0; ++i) await Frames();
        Check(player.AttackTimer <= 0, "predecessor cooldown has expired");
        // 背部图标在持枪攻击时会隐藏，开火前检查其实际大小和相对脚底的位置。
        var weapon = player.ItemAttachment!.WeaponIcon!;
        var icon = twin.Weapon!;
        Check(icon.Visible && weapon.IsVisibleInTree() && icon.GlobalScale.Abs().IsEqualApprox(weapon.GlobalScale.Abs() * 1.6f)
            && (icon.GlobalPosition - twin.GlobalPosition).DistanceTo((weapon.GlobalPosition - player.GlobalPosition) * 1.6f) < .1f,
            $"giant weapon icon follows at 1.6x before firing, visibility {icon.Visible}/{weapon.IsVisibleInTree()}");
        await Key(4, "attack");
        float energy = WeaponBatteryManager.Instance.GetCharge(laser.BatterySkillId);
        Check(energy == 80, $"one laser battery cost, charge {energy}, state {player.StateMachine.CurrentState?.Name}");
        await Frames(36);
        Check(!icon.Visible && !weapon.IsVisibleInTree(), "both back icons hide while firing");
        Capture("giant-laser");
        await Frames(60);
        int Loss(SampleEnemy target) => target.MaxHealth - target.CurrentHealth;
        Check(Loss(near) == 36 && Loss(far) == 36 && Loss(outside) == 0 && Loss(owner) == 0,
            $"B007 laser scales actual hit distance, no copied skill cost, loss {Loss(near)}/{Loss(far)}/{Loss(outside)}/{Loss(owner)}");
        await Key();
        foreach (var target in new[] { near, far, outside, owner }) target.QueueFree();
        pick("B_004");
        core.State.Battery = 1;
        for (int i = 0; i < 180 && player.AttackTimer > 0; ++i) await Frames();
        Aim(player, new(0, -100));
        await Key();
        Check(core.Projection is PlayerReplica { Attached: true }, "attached laser deployed");
        var distant = Guard(room, player.GlobalPosition + Vector2.Right * 2600);
        await Frames(8);
        float before = WeaponBatteryManager.Instance.GetCharge(laser.BatterySkillId);
        await Key(4, "attack");
        Check(WeaponBatteryManager.Instance.GetCharge(laser.BatterySkillId) == before - 20, "one attached laser cost");
        await Frames(36);
        Capture("giant-attached-laser");
        await Frames(60);
        Check(Loss(distant) == 36, $"attached giant laser matches external at 2600, loss {Loss(distant)}");
        await Key();
        distant.QueueFree();
    }
}
#endif
