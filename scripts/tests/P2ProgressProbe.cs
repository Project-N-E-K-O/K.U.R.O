using System;
using System.Linq;
using Kuros.Systems.Inventory;
using Kuros.Items;
using Godot;
using Kuros.Companions;
using Kuros.Controllers;
using Kuros.Managers;
using Kuros.Scenes;
using Kuros.Systems;
using Kuros.Systems.Stage;
using Kuros.Systems.Challenges;
using Kuros.UI;
using System.Threading.Tasks;

public partial class P2ProgressProbe : Node2D
{
    private int _count;
    private SaveManager Saves => SaveManager.Instance!;
    private GameSaveData Data => Saves.CurrentGameData!;
    private P2Progress State => P2Progress.Read(Data);
    private P2ProgressionRules _rules = null!;
    private void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _count++;
    }

    public override async void _Ready()
    {
        try
        {
            Check(ProjectSettings.GlobalizePath("user://").Replace('\\','/').Contains("/.godot/p2-check/",
                StringComparison.OrdinalIgnoreCase), "Isolated saves required. Run RunP2Checks.ps1 -Progress.");
            _rules = GD.Load<P2ProgressionRules>("res://resources/companions/Progression.tres");
            if (OS.GetCmdlineUserArgs().Contains("--reload-home"))
            {
                Saves.SetCurrentGameData(Saves.LoadGame(0));
                Check(State.CanBuy && State.Unlocked.Count == 4, "reload station save");
                await Home();
            }
            else
            {
                Settlement();
                GuardRetirement();
                Purchases();
                await EquipmentSlots();
                await Station();
            }
            GD.Print($"[P2Probe] COMPLETE {_count} checks");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }

    private async Task EquipmentSlots()
    {
        var original = Data;
        Check(Saves.NewGame(2), "equipment fixture");
        Data.CycleCount = 1;
        Check(Saves.EditCompanion(Data, p => { p.Credit(100); return true; }), "equipment funds");
        var world = new Node2D { Name = "EquipmentFixture", Position = new(123, -222), Scale = new(.75f,.75f) };
        AddChild(world);
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Name = "Solo";
        world.AddChild(player);
        var inventory = player.InventoryComponent!;
        var bar = new InventoryContainer { Name = "RenamedBar", SlotCount = 5 };
        world.AddChild(bar);
        inventory.SetQuickBar(bar);
        player.ConnectQuickBarSignals();
        var hud = GD.Load<PackedScene>("res://scenes/ui/hud/QuickBarPanel.tscn").Instantiate<QuickBarPanel>();
        var layer = new CanvasLayer();
        world.AddChild(layer);
        layer.AddChild(hud);
        hud.SetQuickBarContainer(bar);
        hud.ConnectPlayer(player);
        var window = GD.Load<PackedScene>("res://scenes/ui/windows/InventoryWindow.tscn").Instantiate<InventoryWindow>();
        world.AddChild(window);
        window.SetInventoryContainer(inventory.Backpack, bar);
        var panels = hud.GetNode<HBoxContainer>("QuickBarContainer").GetChildren().OfType<Panel>().ToArray();
        void Capacity(int expected)
        {
            Check(inventory.GetUnlockedWeaponSlots() == expected && bar.Slots.Count == expected &&
                panels.Count(p => p.Visible) == expected &&
                window.QuickBarContainer.GetChildren().OfType<ItemSlot>().Count(p => p.Visible) == expected && !player.TrySwitchQuickBarSlot(expected), $"capacity {expected}");
        }
        var item = GD.Load<ItemDefinition>("res://resources/items/Weapon_Throw_Briefcase.tres");
        for (int n = 0; n <= 5; n++)
        {
            if (n > 0)
            {
                bool Buy(P2Progress p) => p.Unlock(_rules, _rules.Skills[n-1].SkillId);
#if DEBUG
                if (n == 5)
                {
                    Saves.BeginRun(_rules);
                    Check(!Saves.EditCompanion(Data, Buy) && Saves.DebugEditCompanion(Data, Buy), "mid-run debug unlock");
                    Saves.ResetRunState();
                }
                else
#endif
                    Check(Saves.EditCompanion(Data, Buy), "live rewards");
            }
            int count = 3 + (n + 1) / 2;
            Capacity(count);
            int index = count - 1;
            var stack = new InventoryItemStack(item, 1) { ThrowCooldownRemaining = 7 };
            bar.SetStack(index, stack);
            player._UnhandledInput(new InputEventKey { Keycode = (Key)((int)Key.Key1 + index), Pressed = true });
            Check(player.LeftHandSlotIndex == index && player.LeftHandItem == item, "mapped hotkey");
            hud.UpdateHandSlotHighlight(index);
            if (n > 0) inventory.ReservedQuickBarSlots.Add(index);
            inventory.UnlockWeaponSlot();
            Capacity(count + 1);
            int moved = n == 0 ? index : index + 1;
            Check(bar.GetStack(3) == null && bar.GetStack(moved) == stack && inventory.SelectedQuickBarSlot == moved &&
                player.LeftHandSlotIndex == moved && player.LeftHandItem == item && stack.ThrowCooldownRemaining == 7, "insert before permanent");
            if (n > 0)
            {
                Check(inventory.ReservedQuickBarSlots.SetEquals(new[] { moved }), "reservation shifted");
                inventory.ReservedQuickBarSlots.Clear();
                Check(panels[moved].GetNode<TextureRect>("SlotFrame").Texture == hud.SelectedFrameTexture, "highlight shifted");
                hud.UpdateHandSlotHighlight(-1);
                Check(panels[moved].GetNode<TextureRect>("SlotFrame").SelfModulate.IsEqualApprox(hud.PermanentTint)
                    && panels[3].GetNode<TextureRect>("SlotFrame").SelfModulate == Colors.White, "permanent tint only");
            }
            inventory.UnlockWeaponSlot();
            inventory.UnlockWeaponSlot();
            Capacity(count + 2);
            if (n > 0)
            {
                Check(player.LeftHandSlotIndex == count + 1 && inventory.GetSelectedQuickBarStack() == stack, "second shift");
                hud._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true });
                Check(player.LeftHandSlotIndex == 0, "wheel wraps forward");
                hud._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = true });
                Check(player.LeftHandSlotIndex == count + 1, "wheel wraps backward");
            }
            if (n == 5)
            {
                player._UnhandledInput(new InputEventKey { Keycode = Key.Key7, Pressed = true });
                Check(player.LeftHandSlotIndex == 6, "seventh key");
                player._UnhandledInput(new InputEventKey { Keycode = Key.Key8, Pressed = true });
                Check(player.LeftHandSlotIndex == 7, "eighth key");
                inventory._Process(1);
                Check(stack.ThrowCooldownRemaining == 6, "cooldown ticks in eighth slot");
                hud.UpdateHandSlotHighlight(player.VisualQuickBarSlot);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Check(panels.All(p => GetViewportRect().Encloses(p.GetGlobalRect())), "eight visible slots fit viewport");
                if (DisplayServer.GetName() != "headless")
                {
                    RenderingServer.ForceDraw(false);
                    using var image = GetViewport().GetTexture().GetImage();
                    image.SavePng("res://.godot/p2-check/equipment.png");
                }
            }
            inventory.ResetWeaponSlots();
            Capacity(count);
            Check(bar.GetStack(index) == stack && player.LeftHandSlotIndex == index, "reset retains permanent gear");
            bar.SetStack(index, null);
        }
        inventory.UnlockWeaponSlot();
        bar.SetStack(6, new InventoryItemStack(item,1) { ThrowCooldownRemaining = 4 });
        player.TrySwitchQuickBarSlot(6);
        var snapshot = InventoryTransitData.CaptureFrom(inventory);
        inventory.ResetWeaponSlots();
        snapshot.RestoreTo(inventory,player);
        Capacity(7);
        Check(player.LeftHandSlotIndex == 6 && bar.GetStack(6)?.ThrowCooldownRemaining == 4, "transit cooldown");
        var expand = GD.Load<PackedScene>("res://scenes/builds/normal/BackpackExpandEffect.tscn")
            .Instantiate<Kuros.Builds.Normal.BackpackExpandEffect>();
        player.ApplyEffect(expand);
        Capacity(7);
        expand.Refresh(1);
        Capacity(8);
        inventory.ResetWeaponSlots();
        Saves.SetCurrentGameData(Saves.LoadGame(2));
        Capacity(6);
        Saves.SetCurrentGameData(original);
        Capacity(5);
        world.Free();
    }

    private async Task Station()
    {
        var home = GD.Load<PackedScene>("res://scenes/Stage_home.tscn").Instantiate();
        var partner = home.GetNode<P2CompanionController>("World/P2");
        var action = partner.GetNode<P2HomeInteraction>("CompanionManagement");
        var provider = partner.GetNode<Kuros.Systems.AI.GameStateProvider>("GameStateProvider");
        var loadout = home.GetNode<P2LoadoutController>("CompanionLoadoutController");
        Check(action.Companion == partner && loadout.HomeInteraction == action &&
            loadout.Executor == partner.Tasks!.Skills, "home binding");
        home.RemoveChild(loadout);
        partner.GetParent().RemoveChild(partner);
        partner.Name = "TravelPartner";
        home.Free();
        var room = GD.Load<PackedScene>("res://scenes/levels/A_begin.tscn").Instantiate<Node2D>();
        room.Position = new(300, 120);
        room.Name = "HomeFixture";
        AddChild(room);
        RoomScope2D.Attach(room, new Rect2(room.Position - new Vector2(2000,1100), new Vector2(4000,2200)));
        var anchor = room.GetNode<Marker2D>("YuiHomeAnchor");
        anchor.Name = "RestHere";
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Position = room.GlobalPosition + new Vector2(-370,-220);
        AddChild(player);
        AddChild(partner);
        AddChild(loadout);
        var camera = new Camera2D { Position = room.GlobalPosition + new Vector2(-250,-230), Zoom = new(.65f,.65f) };
        AddChild(camera);
        async Task Frames(int count)
        {
            while (count-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        await Frames(170);
        for (int i = 0; i < 300 && !action.Reminder!.Visible; i++) await Frames(1);
        await Frames(10);
        var bubble = action.Reminder!;
        var rect = bubble.Get("bubble_rect").AsRect2();
        Check(bubble.Get("node_to_point_at").AsGodotObject() == partner.Dialogue!.HintAnchor
            && bubble.Modulate.A > 0 && rect.Size.X > rect.Size.Y
            && bubble.Get("text").As<RichTextLabel>().GetParsedText() == "...", "home reminder layout and dialogue anchor");
        var previousId = action.ReminderSnapshot()!["reminder_id"].AsString();
        var dialogue = partner.Dialogue!;
        dialogue.Speak(P2DialogueEvent.Combat);
        dialogue.PushHintDirect("不得插播");
        dialogue.PushHintUrgent("ready");
        await Frames(5);
        Check(!dialogue.IsShowingHint && bubble.IsVisibleInTree(), "reminder excludes normal, AI and urgent hints");
        Check(partner.GlobalPosition.DistanceTo(anchor.GlobalPosition) < 1 && partner.Tasks!.CanCommand && action.AtStation, "home station accepts commands");
        Check(action.Reminder!.IsVisibleInTree() && provider.GetAiInputJson().Contains("home_reminder")
            && provider.GetAiPromptText().Contains("affordable_skills"), "home reminder and AI");
        if (DisplayServer.GetName() != "headless")
        {
            RenderingServer.ForceDraw(false);
            using var image = GetViewport().GetTexture().GetImage();
            image.SavePng("res://.godot/p2-check/home-reminder.png");
        }
        player.GlobalPosition = anchor.GlobalPosition + new Vector2(145, 0);
        await Frames(25);
        var hint = action.GetNode<Label>("HintLabel");
        Check(action.CanInteract(player) && hint.IsVisibleInTree(), "station offers management with key hint");
        if (DisplayServer.GetName() != "headless")
        {
            RenderingServer.ForceDraw(false);
            using var image = GetViewport().GetTexture().GetImage();
            image.SavePng("res://.godot/p2-check/station-key.png");
        }
        action.Interact(player);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var refuse = action.Panel!.FindChildren("*","Button",true,false).OfType<Button>().Single(b => b.Text.Contains("不再提醒"));
        refuse.EmitSignal(Button.SignalName.Pressed);
        await Frames(5);
        Check(!action.Reminder.Visible && !action.ReminderSnapshot()!["should_remind"].AsBool()
            && action.CanInteract(player), "decline preserves access");
        player.GlobalPosition = room.GlobalPosition + new Vector2(2300,0);
        await Frames(6);
        Check(!partner.IsStationed && action.ReminderSnapshot() == null, "leaving station");
        player.GlobalPosition = room.GlobalPosition;
        await Frames(6);
        for (int i = 0; i < 360 && !action.Reminder.Visible; i++) await Frames(1);
        Check(action.Reminder.Visible, "new visit re-arms reminder");
        var currentId = action.ReminderSnapshot()!["reminder_id"].AsString();
        Check(!provider.DeclineHomeReminder(previousId) && provider.DeclineHomeReminder(currentId)
            && !action.Reminder.Visible && !provider.DeclineHomeReminder(currentId), "external decline matches visit");
        await Frames(5);
        Check(!dialogue.IsShowingHint, "no delayed hints after decline");
        dialogue.Speak(P2DialogueEvent.Ready);
        Check(dialogue.IsShowingHint, "ordinary hints resume after decline");
        dialogue.CancelActiveHint();
        var tasks = partner.Tasks!;
        var skills = tasks.Skills!;
        var commands = partner.GetNode<P2CommandController>("Commands");
        Check(!Saves.HasRunToFinish && skills.EquippedSupportSkillId == "", "no expedition at home");
        var originalSave = Data;
        Saves.SetCurrentGameData(Saves.LoadGame(1));
        Check(skills.GetSlot(0)?.Handler is P2HealSkillHandler, "slot change loads saved healing");
        Saves.SetCurrentGameData(Saves.LoadGame(2));
        var flight = _rules.Skills.Single(o => o.Handler is P2FlightSkillHandler);
        // 装备栏测试可能已在该存档解锁飞行支援，准备方案时不重复购买。
        Check(skills.GetSlot(0) == null && Saves.EditCompanion(Data,p=>(p.Unlocked.ContainsKey(flight.SkillId) || p.Unlock(_rules,flight.SkillId))
            && p.Select(_rules,1) && p.Equip(_rules,2,flight.SkillId) && p.Select(_rules,0)), "prepare second preset");
        player.GlobalPosition = anchor.GlobalPosition + Vector2.Right * 140;
        await Frames(6);
        action.Interact(player);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        action.Panel!.FindChildren("*","Button",true,false).OfType<Button>()
            .Single(b => b.Text == _rules.PresetNames[1]).EmitSignal(Button.SignalName.Pressed);
        action.Panel.Close();
        await Frames(5);
        Check(skills.GetSlot(2)?.Handler is P2FlightSkillHandler && !Saves.HasRunToFinish, "management close equips home flight");
        player.GlobalPosition = room.GlobalPosition;
        async Task Wheel(Label? option, Label current)
        {
            commands.VirtualCursor = GetViewport().GetVisibleRect().GetCenter();
            Input.ActionPress(commands.ActionName);
            await Frames(32);
            Check(commands.Menu.Visible && current.IsVisibleInTree(), "home wheel " + current.Text);
            if (option != null) commands.VirtualCursor = option.GetGlobalRect().GetCenter();
            await Frames(3);
            float outer = commands.DefaultDotRadius + 2;
            Check(commands.DefaultDotCenter is { } dot
                && Mathf.IsEqualApprox(dot.X, current.GetRect().GetCenter().X)
                && dot.DistanceTo(commands.Menu.Size / 2) + outer < commands.Menu.Size.X / 2
                && commands.Menu.GetChildren().OfType<Label>().Where(l => l.Visible)
                    .All(l => !l.GetRect().Grow(outer).HasPoint(dot)),
                "default dot clears all buttons while hovering " + current.Text);
            Input.ActionRelease(commands.ActionName);
            await Frames(4);
        }
        await Wheel(commands.Skill, commands.Move);
        for (int i=0; i<180 && !player.InCompanionFlight; i++) await Frames(1);
        Check(player.InCompanionFlight && !partner.IsStationed, "flight departs station");
        await Wheel(commands.Recall, commands.Skill);
        await Frames(105);
        Check(!player.InCompanionFlight && partner.Flight == null && !tasks.Active && action.AtStation &&
            partner.GlobalPosition.DistanceTo(anchor.GlobalPosition) < 1 && skills.GetSupportSkillCooldownRemainingSeconds(flight.SkillId) > 0,
            "wheel recall lands and returns to anchor without clearing cooldown");
        await Wheel(null, commands.Recall);
        action.ReturnAfterTask = false;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition,room.GlobalPosition), "hold away from home anchor");
        await Frames(95);
        Check(tasks.Stage == P2TaskStage.Holding && !partner.IsStationed && !action.Reminder.Visible, "station does not override hold");
        Check(tasks.TryCommand(P2TaskKind.Recall), "explicit recall overrides disabled automatic return");
        await Frames(100);
        Check(action.AtStation && !tasks.Active, "recalled to renamed anchor");
        action.ReturnAfterTask = true;
        action.ReturnDelay = .2f;
        Check(tasks.TryCommand(P2TaskKind.MoveTo,room.GlobalPosition), "one-shot home order");
        await Frames(150);
        Check(action.AtStation && !tasks.Active, "automatic return after completed order");
        partner.GlobalPosition = room.GlobalPosition;
        Check(tasks.TryCommand(P2TaskKind.Recall), "recall before room exit");
        player.GlobalPosition = room.GlobalPosition + Vector2.Right * 2300;
        await Frames(4);
        Check(!tasks.Active && !partner.IsStationed, "room exit cancels home recall");
        player.GlobalPosition = room.GlobalPosition;
        await Frames(3);
        partner.GlobalPosition = room.GlobalPosition;
        Check(tasks.TryCommand(P2TaskKind.Recall), "recall before anchor unload");
        room.RemoveChild(anchor);
        await Frames(3);
        Check(!tasks.Active && !partner.IsStationed && !action.InStationRoom, "anchor unload cancels recall");
        Check(!action.IsInteractionAvailable(player) && !hint.IsVisibleInTree(), "unloaded anchor releases focus");
        room.AddChild(anchor);
        await Frames(100);
        Check(action.AtStation, "station restored after remount");
        Saves.SetCurrentGameData(originalSave);
        Check(skills.EquippedSupportSkillId == "", "return to empty save removes previous skills");
        Saves.BeginRun(_rules);
        var before = State.Balance;
        var enemyScene = GD.Load<PackedScene>("res://scenes/actors/characters/Enemy_B1_thin.tscn");
        foreach (string mode in new[] { "player", "cleanup", "normal", "debug", "no_credit" })
        {
            var enemy = enemyScene.Instantiate<SampleEnemy>();
            Check(enemy.GrantsCompanionStar, "elite configured");
            enemy.LootTable = null;
            enemy.ScoreValue = 0;
            enemy.GrantsScore = mode != "debug";
            enemy.GrantsCompanionStar = mode != "normal";
            AddChild(enemy);
            if (mode == "cleanup") enemy.DefeatForRoomCompletion(true, true);
            else enemy.TakeDamage(enemy.MaxHealth * 2, attacker: mode == "no_credit" ? null : player, bypassMergeWindow: true);
            enemy.FinalizeDeath();
            enemy.FinalizeDeath();
        }
        Check(Saves.FinishRun(RunOutcome.NotCleared) && State.Balance == before + 1, "only one player elite kill");
        Saves.ResetRunState();
#if DEBUG
        var debug = UIManager.Instance.GetChildren().OfType<DebugPanel>().Single();
        var zones = new CameraZoneManager { TargetCamera = camera, Player = player };
        AddChild(zones);
        zones.RegisterZone("renamed", new Rect2(-3000,-2000,6000,4000), .65f);
        zones.SwitchToZone("renamed", true, 0);
        void Press(string id) => debug._Input(InputMap.ActionGetEvents("kuro_debug_"+id).OfType<InputEventKey>()
            .Select(k=>new InputEventKey{Keycode=k.Keycode,Pressed=true}).Single());
        Press("panel");
        await Frames(6);
        Check(!GetTree().Paused && debug.GetChildren().OfType<PanelContainer>().Single().Visible, "live debug bar");
        var buttons = debug.FindChildren("*","Button",true,false).OfType<Button>().ToArray();
        void Click(string label) => buttons.First(b=>b.Text==label).EmitSignal(Button.SignalName.Pressed);
        var field = debug.FindChildren("*","SpinBox",true,false).OfType<SpinBox>().First(box => box.IsVisibleInTree()).GetLineEdit();
        field.GrabFocus();
        Press("panel");
        Check(field.HasFocus() && field.IsVisibleInTree(), "text fields suppress shortcuts");
        field.ReleaseFocus();
        var clearKey = InputMap.ActionGetEvents("kuro_debug_clear").OfType<InputEventKey>().Single().Keycode;
        Click(OS.GetKeycodeString(clearKey));
        debug._Input(new InputEventKey{Keycode=Key.F12,Pressed=true});
        Check(InputMap.ActionGetEvents("kuro_debug_clear").OfType<InputEventKey>().Single().Keycode==Key.F12, "rebound clear");
        Click(OS.GetKeycodeString(Key.F12));
        debug._Input(new InputEventKey{Keycode=clearKey,Pressed=true});
        Click("快速通关");
        await Frames(8);
        Check(player.CurrentHealth==9999 && player.MaxHealth==9999 && player.TestPower==100 && !player.TestInvincible, "quick preset");
        var movement = debug.FindChildren("*","Label",true,false).OfType<Label>().Single(l=>l.Text=="玩家移速倍率").GetParent();
        var speedInput = movement.GetChildren().OfType<SpinBox>().Single();
        float originalSpeed = player.Speed;
        speedInput.GetLineEdit().GrabFocus();
        speedInput.GetLineEdit().Text = "2.5";
        movement.GetChildren().OfType<Button>().Single().EmitSignal(Button.SignalName.Pressed);
        Check(player.Speed == originalSpeed && player.MovementBaseSpeed == originalSpeed * 2.5f,
            $"movement multiplier preserves base speed ({speedInput.Value}, {player.TestMoveMultiplier}, {player.Speed}, {originalSpeed})");
        Check(State.Balance==100 && P2Progress.Read(Saves.LoadGame(0)!).Balance==100, "saved stars");
        Check(camera.Zoom.X==.25f, "zoom override");
        if (DisplayServer.GetName() != "headless")
        {
            RenderingServer.ForceDraw(false);
            using var image = GetViewport().GetTexture().GetImage();
            image.SavePng("res://.godot/p2-check/debug-bar.png");
        }
        zones.RegisterZone("next",new Rect2(-3000,-2000,6000,4000),.45f);
        zones.SwitchToZone("next",true,0);
        Check(camera.Zoom.X==.25f, "zoom survives zone change");
        Saves.BeginRun(_rules);
        Click("技能管理");
        await Frames(4);
        var livePanel = partner.FindChildren("*","",true,false).OfType<P2HomePanel>().Single(x=>x.Visible);
        var tab = livePanel.FindChildren("*","Button",true,false).OfType<Button>().First(x=>x.Text==_rules.PresetNames[1]);
        tab.EmitSignal(Button.SignalName.Pressed);
        await Frames(4);
        livePanel.Close();
        await Frames(4);
        Check(State.Selected==1 && partner.FindChildren("*","",true,false).OfType<P2SupportExecutor>().Single().GetSlot(2)!=null, "live skill changes");
        Check(Saves.DebugEditCompanion(Data,p=>p.Select(_rules,0)), "restore active preset");
        var neighbor = new Node2D { Position = new(5000,300) };
        AddChild(neighbor);
        RoomScope2D.Attach(neighbor,new Rect2(4000,-700,2000,2000));
        SampleEnemy Spawn(bool boss, Vector2 pos)
        {
            var enemy=enemyScene.Instantiate<SampleEnemy>();
            enemy.Position=pos;
            enemy.LootTable=null;
            enemy.ScoreValue=0;
            enemy.IsBoss=boss;
            enemy.GrantsCompanionStar=boss;
            enemy.MaxHealth=400;
            AddChild(enemy);
            return enemy;
        }
        var normal=Spawn(false,room.GlobalPosition+new Vector2(1900,0));
        var elite=Spawn(true,room.GlobalPosition);
        var other=Spawn(false,neighbor.GlobalPosition);
        var nextWave=Spawn(false,neighbor.GlobalPosition);
        normal.HealthChanged += (_,_)=>nextWave.GlobalPosition=room.GlobalPosition;
        Press("clear");
        Check(!nextWave.IsDeadOrDying && nextWave.GlobalPosition==room.GlobalPosition, "new arrivals excluded from snapshot");
        Check(normal.IsDeadOrDying && !other.IsDeadOrDying && !elite.IsDeadOrDying, "room and rank isolation");
        elite.ActiveImmunities=Kuros.Core.ImmunityFlags.NonThrowableDamage;
        Press("quarter");
        Check(elite.CurrentHealth==400, "respects immunity");
        elite.ActiveImmunities=0;
        Press("quarter");
        Check(elite.CurrentHealth==300, "quarter ignores multiplier");
        for(int i=0;i<3;i++) Press("quarter");
        Check(elite.IsDeadOrDying && !other.IsDeadOrDying, "fourth press kills");
        Check(Saves.FinishRun(RunOutcome.NotCleared) && State.Balance==101, "debug elite credits run");
        Saves.ResetRunState();
        Click("恢复临时参数");
        Check(player.MovementBaseSpeed == player.Speed && speedInput.Value == 1, "reset movement and input");
        Check(player.TestPower==1 && player.MaxHealth==player.NaturalMaxHealth && camera.Zoom.X==.45f, "reset temporary overrides");
        foreach(var target in new Node[]{normal,elite,other,nextWave,neighbor,zones}) if(IsInstanceValid(target)) target.Free();
        GD.Print("[P2Probe] Debug bar passed");
#endif
        loadout.Free();
        partner.Free();
        room.Free();
        player.Free();
        camera.Free();
        await Frames(8);
        GD.Print("[P2Probe] Station and elite passed");
    }

    private async Task Home()
    {
        var hotel = GD.Load<PackedScene>("res://scenes/Stage_hotel.tscn").Instantiate();
        var session = hotel.GetNode<StageSession>("StageSession");
        Check(session.Progression == _rules && session.CompanionSkills != null &&
            session.ProgressPlayer != null, "hotel references");
        var partner = hotel.GetNode<P2CompanionController>("World/P2");
        partner.Name = "RenamedPartner";
        var executor = session.CompanionSkills!;
        var preset = State;
        Check(preset.Select(_rules, 1), "load saved alternative");
        executor.ApplyRunLoadout(_rules, preset);
        var equipped = executor.GetSlot(2);
        hotel.GetNode<StageGeneratorManager>("StageGeneratorManager").ClearWorldRemnants();
        Check(equipped != null && !partner.IsQueuedForDeletion() && session.CompanionSkills == executor &&
            executor.GetSlot(2) == equipped && executor.AvailableSlots == State.Slots, "renamed companion survives floor cleanup");
        hotel.Free();
        var home = GD.Load<PackedScene>("res://scenes/Stage_home.tscn").Instantiate();
        var action = home.GetNode<P2HomeInteraction>("World/P2/CompanionManagement");
        Check(action.Rules == _rules && action.Panel != null, "home references");
        var world = new Node2D { Name = "Renamed", Position = new(360,320) };
        AddChild(world);
        RoomScope2D.Attach(world, new Rect2(world.Position - Vector2.One * 900, Vector2.One * 1800));
        var resident = action.Companion!;
        resident.GetParent().RemoveChild(resident);
        home.Free();
        action.Name = "Workshop";
        var player = GD.Load<PackedScene>("res://scenes/actors/characters/main_character.tscn").Instantiate<SamplePlayer>();
        player.Position = world.Position + Vector2.Right * 145;
        AddChild(player);
        resident.FollowOffset = new Vector2(120, 0);
        resident.PlayerPath = player.GetPath();
        world.AddChild(resident);
        async Task Frames(int n = 4)
        {
            for (int i=0; i<n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await Frames(8);
        var panel = action.Panel!;
        Check(action.GetNode<Area2D>("InteractArea").OverlapsBody(player) && !action.IsInteractionAvailable(player)
            && !action.CanInteract(player) && !action.GetNode<Label>("HintLabel").IsVisibleInTree(),
            "nearby companion without station does not claim interaction");
        action.Interact(player);
        Check(!panel.Visible && !GetTree().Paused, "direct interaction cannot bypass missing station");
        var station = new Marker2D { Name = "NewStation", Position = resident.Position };
        world.AddChild(station);
        station.AddToGroup(action.StationGroup);
        await Frames(12);
        var menu = GD.Load<PackedScene>("res://scenes/ui/menus/BattleMenu.tscn").Instantiate<BattleMenu>();
        AddChild(menu);
        menu.OpenMenu();
        Check(menu.ReturnButton.Visible && menu.ReturnButton.Text == "返回标题", "return to title at home");
        menu.CloseMenu();
        Check(action.FindInteractionPlayer() == player && action.CanInteract(player), "proximity");
        action.Interact(player);
        await Frames();
        Check(panel.Visible && GetTree().Paused && P2HomePanel.IsOpenFor(this), "opens and pauses");
        Button Find(string name) => panel.FindChildren("*","Button",true,false).OfType<Button>()
            .First(b => b.Text.Contains(name) && !b.Disabled);
        Find("装入槽").EmitSignal(Button.SignalName.Pressed);
        await Frames();
        Check(State.SkillAt(0) == _rules.Skills.First().SkillId, "UI equip");
        Find("解锁").EmitSignal(Button.SignalName.Pressed);
        await Frames();
        Check(State.Unlocked.Count == 5 && State.PermanentSlots == 3, "UI purchase");
        var shield = _rules.Skills[1];
        var branch = shield.Branches.First();
        int stars = State.Balance;
        Find(branch.Title).EmitSignal(Button.SignalName.Pressed);
        await Frames();
        Check(State.Form(shield.SkillId) == branch.Id && State.Balance == stars - branch.Price, "UI buys branch");
        Find("基础").EmitSignal(Button.SignalName.Pressed);
        await Frames();
        Check(State.Form(shield.SkillId) == "" && State.Balance == stars - branch.Price, "UI restores base for free");
        if (DisplayServer.GetName() != "headless")
        {
            RenderingServer.ForceDraw(false);
            using var image = GetViewport().GetTexture().GetImage();
            image.SavePng("res://.godot/p2-check/progress.png");
        }
        Input.ParseInputEvent(new InputEventAction { Action = "ui_cancel", Pressed = true });
        await Frames();
        Check(!panel.Visible && !menu.IsOpen && !GetTree().Paused, "single cancel");
#if DEBUG
        Check(Saves.NewGame(1) && !State.CanBuy, "fresh home before debut");
        var debug = UIManager.Instance.GetChildren().OfType<DebugPanel>().Single();
        var definition = _rules.Skills.First();
        Check(debug.Stars(definition.UnlockPrice), "debug grant before debut");
        Saves.SetCurrentGameData(Saves.LoadGame(1));
        Check(!Data.HasCompletedRun && State.CanBuy && P2HomeInteraction.Describe(State,_rules) != null, "pre-debut home reminder after reload");
        action.Interact(player);
        await Frames();
        Find("解锁").EmitSignal(Button.SignalName.Pressed);
        await Frames();
        var purchased = P2Progress.Read(Saves.LoadGame(1)!);
        Check(purchased.Balance == 0 && purchased.CanBuy && purchased.Unlocked.ContainsKey(definition.SkillId)
            && !Data.HasCompletedRun, "ordinary home UI spends debug stars without a fake run");
        panel.Close();
        Saves.SetCurrentGameData(Saves.LoadGame(0));
        await Frames();
#endif
        action.Interact(player);
        await Frames();
        Check(panel.Visible, "reopened");
        world.Free();
        await Frames();
        Check(!GetTree().Paused && !P2HomePanel.IsOpenFor(this), "unload releases pause");
        Saves.BeginRun(_rules);
        menu.OpenMenu();
        Check(menu.ReturnButton.Visible && menu.ReturnButton.Text == "放弃本局并回家", "abandon available during run");
        menu.CloseMenu();
        menu.Free();
        player.Free();
        Saves.ResetRunState();
        await Frames();
        GD.Print("[P2Probe] Home passed");
    }

    private void Settlement()
    {
        Check(Saves.NewGame(0) && !State.CanBuy && State.Slots == 3 && State.SkillAt(0) == "", "initial");
        var first = GD.Load<StageConfig>("res://resources/stages/stage_1a.tres");
        var exit = GD.Load<StageConfig>("res://resources/stages/stage_exitA.tres");
        var hidden = new StageConfig { Floor = 8, IsHiddenFloor = true };
        void End(int amount, bool died = false, bool clear = false)
        {
            var before = State.Balance;
            int deaths = Data.CycleCount, wins = Data.ClearCount;
            Check(Saves.FinishRun(clear ? RunOutcome.Cleared : RunOutcome.NotCleared, died), "commit");
            Check(Saves.FinishRun(RunOutcome.Cleared) && State.Balance == before + amount, "amount or duplicate");
            Check(Data.CycleCount == deaths + (died ? 1 : 0) && Data.ClearCount == wins + (clear ? 1 : 0), "counters");
            Check(Saves.LoadGame(0)!.ReadRunHistory().Last() is { } r && r.Growth == amount && r.Died == died, "history");
            Saves.ResetRunState();
        }
        Saves.BeginRun(_rules);
        Check(Saves.ActiveRun!.EnterFloor(first), "first room required");
        End(0);
        Check(State.CanBuy, "debut");
        var parent = new Node2D { Position = new(302, -990), Scale = new(2, 2) };
        AddChild(parent);
        var player = new Node2D();
        parent.AddChild(player);
        var rooms = new[] { new Node2D { Name = "A" }, new Node2D { Name = "B", Position = new(300,0) } };
        foreach (var room in rooms)
        {
            parent.AddChild(room);
            RoomScope2D.Attach(room, new Rect2(room.Position - new Vector2(50,50), new Vector2(100,100)));
            room.AddChild(new WaveSpawnManager { Name = "Renamed" });
        }
        void Clear(Node room) => room.GetChild(0).EmitSignal(WaveSpawnManager.SignalName.AllWavesCleared);
        var challenge = new ChallengeRoomController();
        rooms[0].AddChild(challenge);
        Saves.BeginRun(_rules);
        var run = Saves.ActiveRun!;
        run.EnterFloor(first);
        using (new FirstFloorProgress(run, player, new[] { ((Node)rooms[0], RoomType.Challenge), ((Node)rooms[1], RoomType.Combat) }))
        {
            challenge.EmitSignal(ChallengeRoomController.SignalName.ChallengeFailed, "failed");
            Clear(rooms[0]);
            Clear(rooms[1]);
        }
        player.Position = rooms[1].Position;
        Clear(rooms[1]);
        End(0);
        Saves.BeginRun(_rules);
        Saves.ActiveRun!.EnterFloor(first);
        using (new FirstFloorProgress(Saves.ActiveRun!, player, new[] { ((Node)rooms[1], RoomType.Combat) }))
            Clear(rooms[1]);
        End(0);
        player.Position = rooms[0].Position;
        Saves.BeginRun(_rules);
        Saves.ActiveRun!.EnterFloor(first);
        using (new FirstFloorProgress(Saves.ActiveRun!, player, new[] { ((Node)rooms[0], RoomType.Challenge) }))
            challenge.EmitSignal(ChallengeRoomController.SignalName.ChallengeSucceeded);
        End(0);
        parent.Free();
        foreach (bool died in new[] { false, true })
        {
            Saves.BeginRun(_rules);
            Saves.ActiveRun!.EnterFloor(new StageConfig { Floor = 3 });
            Saves.ActiveRun!.EnterFloor(new StageConfig { Floor = 2 });
            Saves.ActiveRun!.EnterFloor(hidden);
            Saves.ActiveRun!.RecordEliteDefeat();
            End(1, died);
        }
        Saves.BeginRun(_rules);
        Saves.ActiveRun!.EnterFloor(new StageConfig { Floor = 4 });
        Saves.ActiveRun!.EnterFloor(exit);
        End(0, clear: true);
        Saves.BeginRun(_rules);
        Saves.ActiveRun!.DisableProgress();
        Saves.ActiveRun!.RecordEliteDefeat();
        Saves.ActiveRun!.EnterFloor(exit);
        End(0);
        // 用无效测试槽让保存返回失败，恢复槽号后应仍然提交冻结的同一笔结算。
        int previous = State.Balance;
        Saves.BeginRun(_rules);
        Saves.ActiveRun!.EnterFloor(new StageConfig { Floor = 2 });
        for (int i=0; i<24; i++) Saves.ActiveRun!.RecordEliteDefeat();
        Data.SlotIndex = -1;
        Check(!Saves.FinishRun(RunOutcome.NotCleared) && State.Balance == previous, "failed commit");
        Data.SlotIndex = 0;
        End(24);
        GD.Print("[P2Probe] Settlement passed");
    }

    private void GuardRetirement()
    {
        // 直接构造旧版存档，避免依赖已退役的技能资源。治疗与挡伤曾共用 boost / quick 分支名。
        const string guard = "support_guard", heal = "support_heal";
        var skills = new Godot.Collections.Dictionary { [heal] = "", [guard] = "" };
        var branches = new Godot.Collections.Dictionary { ["12:support_healboost"] = "boost" };
        var old = new GameSaveData { SlotIndex = 2, CycleCount = 1, HighScore = 987, Companion = new() {
            ["version"] = 2, ["points"] = 17, ["preset"] = 1, ["permanent_slots"] = 1,
            ["skills"] = skills, ["branches"] = branches,
            ["forms"] = new Godot.Collections.Dictionary {
                ["0/support_guard"] = "boost", ["1/support_guard"] = "quick", ["1/support_heal"] = "boost" },
            ["loadout"] = new Godot.Collections.Dictionary {
                ["0/1"] = guard, ["1/0"] = guard, ["1/2"] = heal, ["2/2"] = guard }
        }};
        Check(P2Progress.Read(old).Balance == 19, "guard base refund ignores preset selections");
        branches["13:support_guardquick"] = "quick";
        Check(P2Progress.Read(old).Balance == 23, "guard single branch refund");
        branches["13:support_guardboost"] = "boost";
        Check(Saves.SaveGame(2, old), "save v2 guard fixture");
        var preview = Saves.LoadGame(2)!;
        Check(P2Progress.Read(preview).NeedsMigration && preview.Companion["points"].AsInt32() == 17 &&
            Saves.LoadGame(2)!.Companion["points"].AsInt32() == 17, "preview leaves guard save untouched");
        preview.SlotIndex = -1;
        Saves.SetCurrentGameData(preview);
        Check(State.NeedsMigration && State.Balance == 27 && Data.Companion["points"].AsInt32() == 17 &&
            Data.Companion["skills"].AsGodotDictionary().ContainsKey(guard), "failed guard migration can retry");
        preview.SlotIndex = 2;
        Saves.SetCurrentGameData(preview);
        Saves.SetCurrentGameData(Saves.LoadGame(2));
        var restored = State;
        Check(!restored.NeedsMigration && restored.Balance == 27 && restored.Unlocked.Count == 1 &&
            restored.Selected == 1 && restored.Form(heal) == "boost" && restored.SkillAt(2) == heal &&
            restored.PermanentSlots == 1 && Data.HighScore == 987 && Data.HasCompletedRun,
            "guard refund once, preserve healing branch, selected preset and player progress");
        Check(Data.Companion["branches"].AsGodotDictionary().Count == 1 &&
            Data.Companion["forms"].AsGodotDictionary().Count == 1 &&
            Data.Companion["loadout"].AsGodotDictionary().Count == 1 && restored.SkillAt(0) == "" &&
            restored.Select(_rules, 0) && restored.SkillAt(1) == "" && restored.Select(_rules, 2) && restored.SkillAt(2) == "",
            "all guard branches, forms and equipped slots removed across presets");
        Check(restored.Unlock(_rules, "support_shield") && restored.PermanentSlots == 1 &&
            restored.Unlock(_rules, "support_taunt") && restored.PermanentSlots == 2,
            "only remaining skills count toward future equipment rewards");
        old.Companion["permanent_slots"] = 3;
        Check(P2Progress.Read(old).PermanentSlots == 3, "already awarded permanent slots are retained");
        skills.Remove(guard);
        var stale = P2Progress.Read(old);
        Check(stale.NeedsMigration && stale.Balance == 17 &&
            !P2Progress.Read(new GameSaveData { Companion = stale.Encode() }).NeedsMigration,
            "orphaned guard records are cleaned without a refund");
        GD.Print("[P2Probe] Guard retirement passed");
    }

    private void Purchases()
    {
        Check(Saves.NewGame(2), "migration fixture");
        Data.CycleCount = 1;
        Data.HighScore = 456;
        Data.Companion = new() { ["points"] = 17, ["preset"] = 2,
            ["skills"] = new Godot.Collections.Dictionary { ["old"] = "boost" },
            ["loadout"] = new Godot.Collections.Dictionary { ["2/0"] = "old" } };
        Data.SlotIndex = -1;
        Saves.SetCurrentGameData(Data);
        Check(State.NeedsMigration && Data.Companion["preset"].AsInt32() == 2, "migration write failure keeps legacy record");
        Data.SlotIndex = 2;
        Check(Saves.SaveGame(2, Data), "legacy save");
        Saves.SetCurrentGameData(Saves.LoadGame(2));
        Check(!P2Progress.Read(Saves.LoadGame(2)!).NeedsMigration && State.Balance == 17 && Data.HasCompletedRun &&
            Data.HighScore == 456 && State.Unlocked.Count == 0 && State.Selected == 0 && State.SkillAt(0) == "", "migration");
        Check(_rules.Skills.Select(s => (s.SkillId, s.Branches.Count)).SequenceEqual(new[]
            {
                ("support_heal", 2), ("support_shield", 2), ("support_taunt", 2),
                ("support_intrusion", 2), ("support_flight", 1), ("support_throw", 2)
            }),
            "catalog and branch counts");
        // 用独立进度核对资源定价，避免调价后住宅与读档回归被旧价表挡住。
        var catalog = P2Progress.Read(new GameSaveData { CycleCount = 1, Companion = new P2Progress().Encode() });
        foreach (var skill in _rules.Skills)
        {
            catalog.Credit(skill.UnlockPrice);
            Check(catalog.Unlock(_rules, skill.SkillId) && catalog.Balance == 0, $"unlock price {skill.SkillId}");
            foreach (var branch in skill.Branches)
            {
                catalog.Credit(branch.Price);
                Check(catalog.BuyBranch(_rules, skill.SkillId, branch.Id) && catalog.Balance == 0
                    && catalog.Owns(skill.SkillId, branch.Id), $"branch price {skill.SkillId}/{branch.Id}");
            }
        }
        var throwSkill = _rules.Skills.Single(s => s.Handler is P2ThrowSkillHandler);
        var intrusion = _rules.Skills.Single(s => s.Handler is P2IntrusionSkillHandler);
        Check(catalog.Form(intrusion.SkillId) == "map" && catalog.Equip(_rules, 1, intrusion.SkillId),
            "map cracking is a separate equippable branch");
        string throwId = throwSkill.SkillId;
        Check(catalog.Form(throwId) == "thrown" && catalog.Equip(_rules, 0, throwId),
            "second throw branch can be purchased and equipped");
        var restored = P2Progress.Read(new GameSaveData { CycleCount = 1, Companion = catalog.Encode() });
        var throwExecutor = new P2SupportExecutor();
        throwExecutor.ApplyRunLoadout(_rules, restored);
        Check(throwExecutor.GetSlot(1)?.Handler is P2IntrusionSkillHandler { AllowMapReveal: true, AllowChallengeRefresh: false }
            && restored.SwitchForm(_rules, intrusion.SkillId, "boost"), "map cracking survives reload independently of refresh");
        Check(throwExecutor.GetSlot(0) is { Handler: P2ThrownSkillHandler { Item.IsFurniture: true } } equippedThrow
            && equippedThrow.CooldownSeconds == throwSkill.CooldownSeconds && restored.SwitchForm(_rules, throwId, "counter"),
            "saved thrown form resolves to the companion furniture and preserves counter ownership");
        throwExecutor.ApplyRunLoadout(_rules, restored);
        Check(throwExecutor.GetSlot(0)?.Handler is P2ThrowSkillHandler { CounterOnly: true },
            "switching away from thrown restores the counter handler");
        Check(throwExecutor.GetSlot(1)?.Handler is P2IntrusionSkillHandler { AllowMapReveal: false, AllowChallengeRefresh: true },
            "existing refresh ownership is preserved without map access");
        throwExecutor.Free();
        var first = _rules.Skills.First().SkillId;
        Check(Saves.EditCompanion(Data,p=>p.Unlock(_rules,first) && p.Equip(_rules,2,first)), "post migration");
        Saves.SetCurrentGameData(Saves.LoadGame(2));
        Check(State.SkillAt(2) == first && State.PermanentSlots == 1, "migration once");
        Check(Saves.NewGame(1), "independent save");
        bool Edit(Func<P2Progress,bool> edit) => Saves.EditCompanion(Data, edit);
        var definition = _rules.Skills.First();
        string id = definition.SkillId;
        var duplicate = (P2SupportSkillDefinition)definition.Duplicate();
        duplicate.SkillId = id.ToUpperInvariant();
        duplicate.Branches = new() { definition.Branches[0], definition.Branches[0] };
        var ambiguous = new P2ProgressionRules { Skills = new() { definition, duplicate } };
        Check(ambiguous.Find(id) == null && duplicate.FindBranch("boost") == null
            && definition.FindBranch("missing") == null, "reject ambiguous or missing definitions");
        Check(!Edit(p=>p.Unlock(_rules,id)), "locked before debut");
        var isolated = new P2Progress();
        isolated.Credit(100);
        var paid = P2Progress.Read(new GameSaveData { CycleCount = 1, Companion = isolated.Encode() });
        Check(!paid.BuyBranch(_rules,id,definition.Branches[0].Id) && paid.Balance == 100, "branch requires base");
        var second = _rules.Skills[1];
        Check(paid.Unlock(_rules,id) && paid.Unlock(_rules,second.SkillId)
            && paid.BuyBranch(_rules,id,definition.Branches[0].Id)
            && !paid.Owns(second.SkillId,definition.Branches[0].Id)
            && !paid.SwitchForm(_rules,id,definition.Branches[1].Id)
            && paid.PermanentSlots == 1, "ownership scoped by skill, no free switch to unpaid form");
        Saves.BeginRun(_rules);
        Check(!Edit(p=>p.Select(_rules,1)), "no edits on expedition");
        Saves.ActiveRun!.EnterFloor(new StageConfig { Floor = 2 });
        Saves.ActiveRun!.RecordEliteDefeat();
        Check(Saves.FinishRun(RunOutcome.NotCleared), "funds");
        Saves.ResetRunState();
        Check(State.Slots == 3 && State.Balance == 1, "first star");
        Data.SlotIndex = -1;
        int retained = State.Balance;
        Check(!Edit(p=>p.Unlock(_rules,id)) && State.Balance == retained && State.Unlocked.Count == 0, "failed purchase");
        Data.SlotIndex = 1;
        Check(Edit(p=>p.Unlock(_rules,id)) && !Edit(p=>p.Unlock(_rules,id)), "buy once");
        Check(P2HomeInteraction.Describe(State,_rules)?["unassigned"].AsStringArray().Contains(id) == true,
            "empty slot with available skill");
        Check(Edit(p=>p.Equip(_rules,0,id)) && P2HomeInteraction.Describe(State,_rules) == null, "no reminder when equipped and broke");
        Check(!Edit(p=>p.BuyBranch(_rules,id,definition.Branches[0].Id)) && State.Balance == 0, "insufficient stars");
        var old = Data;
        Saves.SetCurrentGameData(Saves.LoadGame(0));
        Check(!Saves.EditCompanion(old,p=>p.Select(_rules,1)) && !State.Unlocked.ContainsKey(id), "slot isolation");
        Check(State.Slots == 3, "three initial slots");
        Check(Edit(p=>p.Unlock(_rules,id)) && Edit(p=>p.Equip(_rules,0,id)) &&
            !Edit(p=>p.Equip(_rules,1,id)), "no duplicates");
        foreach (var more in _rules.Skills.Skip(1).Take(3))
        {
            int balance = State.Balance;
            Check(Edit(p=>p.Unlock(_rules,more.SkillId)) &&
                State.Balance == balance - more.UnlockPrice &&
                State.Slots == 3 && State.PermanentSlots == (State.Unlocked.Count < 3 ? 1 : 2), "automatic free slot threshold");
        }
        int before = State.Balance;
        Check(Edit(p=>p.BuyBranch(_rules,id,definition.Branches[0].Id)), "upgrade");
        var executor = new P2SupportExecutor();
        executor.ApplyRunLoadout(_rules,State);
        static bool HalfHealth(P2ReviveSkillHandler handler)
        {
            var effect = handler.RevivalScene?.Instantiate();
            bool valid = effect is Kuros.Core.Effects.RevivalEffect { HealthRatio: .5f };
            effect?.Free();
            return valid;
        }
        Check(executor.AvailableSlots == 3 && executor.GetSlot(0)!.Handler is P2ReviveSkillHandler revive && HalfHealth(revive)
            && definition.Handler is P2HealSkillHandler { HealAmount: 30 }, "independent runtime copy");
        Check(Edit(p=>p.Select(_rules,1)) && State.SkillAt(0) == "" &&
            Edit(p=>p.Equip(_rules,2,id)) && Edit(p=>p.BuyBranch(_rules,id,definition.Branches[1].Id)), "preset and switch");
        Saves.SetCurrentGameData(Saves.LoadGame(0));
        Check(State.Slots == 3 && State.Selected == 1 && State.SkillAt(2) == id &&
            State.Balance == before - definition.Branches[0].Price - definition.Branches[1].Price && State.Form(id) == definition.Branches[1].Id && Edit(p=>p.Select(_rules,0)) && State.SkillAt(0) == id, "reload and free change");
        executor.ApplyRunLoadout(_rules,State);
        Check(State.Form(id) == definition.Branches[0].Id && executor.GetSlot(0)!.CooldownSeconds == definition.CooldownSeconds * definition.Branches[0].CooldownScale && !executor.EquipSlot(1,id), "cooldown and lock");
        int left = State.Balance;
        Check(!Edit(p=>p.BuyBranch(_rules,id,definition.Branches[1].Id)) &&
            Edit(p=>p.SwitchForm(_rules,id,definition.Branches[1].Id)) &&
            Edit(p=>p.SwitchForm(_rules,id,"")) && State.Form(id) == "" && State.Balance == left, "free owned forms");
        executor.Free();
        Check(Edit(p=>p.Equip(_rules,0,"")) && State.Unlocked.ContainsKey(id), "unequip");
        foreach (var item in _rules.Skills)
        {
            var enhanced = item.CreateSkill(item.Branches[0].Id);
            Check(enhanced.Branches.Count == 0 && enhanced.Handler != item.Branches[0].OverrideHandler
                && enhanced.Handler != item.Handler && enhanced.Handler switch {
                P2ReviveSkillHandler h => HalfHealth(h),
                P2ShieldSkillHandler s => s.Charges == 1 && s.ShockDamage == 10 && s.IdleSeconds == 5 && enhanced.CooldownSeconds == item.CooldownSeconds,
                P2DecoySkillHandler d => item.Branches[0].OverrideHandler is P2DecoySkillHandler source
                    && Mathf.IsEqualApprox(d.Duration, source.Duration * item.Branches[0].PowerScale)
                    && d.FlashRadius == source.FlashRadius && d.StunSeconds == source.StunSeconds,
                P2IntrusionSkillHandler i => i.AllowChallengeRefresh,
                P2FlightSkillHandler flight => flight.RescueOnFall,
                P2ThrowSkillHandler throwing => throwing.CounterOnly && throwing.EvaluateLast && enhanced.CooldownSeconds == item.CooldownSeconds,
                _ => false }, "skill enhancement");
        }
        GD.Print("[P2Probe] Purchases passed");
    }
}
