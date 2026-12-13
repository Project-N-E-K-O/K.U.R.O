using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Fx;
using Kuros.Managers;
using Kuros.UI;
using Kuros.Core.Effects;
using Kuros.Core.Interactions;
using Kuros.Environments;
using Kuros.Systems.Cutscene;
using Kuros.Utils;

/// <summary>通用显示契约和真实 GPU 镂空检查；只使用隔离的设置目录。</summary>
public partial class KeyHintProbe : Node
{
    private int _checks;
    private Control _board = null!;
    private SubViewport _view = null!;
    private bool _staticPopSubscribed;
    private readonly System.Collections.Generic.HashSet<ulong> _staticPopHints = new();
    private void Check(bool ok, string label)
    { if (!ok) throw new InvalidOperationException(label); _checks++; GD.Print("[KeyHintProbe] PASS " + label); }
    public override void _EnterTree()
    {
        if (GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is { } e) e.EnemySceneDirs = new();
        if (GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is { } p) p.ScenesToWarm = new();
    }
    public override async void _Ready()
    {
        try
        {
            if (!OS.GetEnvironment("APPDATA").Replace('\\', '/').Contains("/.godot/key-hint-check/"))
                throw new InvalidOperationException("Use RunKeyHintChecks.ps1 to isolate settings.");
            if (OS.GetCmdlineUserArgs().Contains("--skip-hud-home-only"))
            {
                await HomeSkipHudLayoutRules();
                GD.Print($"[KeyHintProbe] COMPLETE {_checks} checks"); GetTree().Quit(); return;
            }
            _view = new SubViewport { Size = new Vector2I(960, 640), TransparentBg = true,
                Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            AddChild(_view); _board = new Control { Size = new Vector2(960, 640) }; _view.AddChild(_board);
            await SkipHudLayoutRules();
            GetTree().NodeAdded += OnContractNodeAdded;
            _staticPopSubscribed = true;
            var source = LabelAt("[E]", new Vector2(24, 24), new Vector2(140, 140), 64);
            var adapter = KeyHintPresenter.Attach(source, true)!;
            var longKey = KeyHintPresenter.Attach(LabelAt("Shift", new Vector2(240, 24), new Vector2(240, 140), 48), true)!;
            var mouse = KeyHintPresenter.Attach(LabelAt("鼠标右键", new Vector2(530, 24), new Vector2(140, 140), 48), true)!;
            var paragraph = KeyHintPresenter.Attach(LabelAt("按 [Space] 继续 / [Esc] 跳过", new Vector2(24, 240), new Vector2(850, 80), 28))!;
            await Frames(5);
            float originalLongStroke = longKey.Display.GlyphStrokeRatio;
            Check(source.Text == "[E]" && adapter.Display.Badges.Count == 1, "Label keeps original Text contract and displays one badge");
            Check(longKey.Display.Badges.Single().Size.X > longKey.Display.Badges.Single().Size.Y, "long key becomes capsule without tiny text");
            Check(mouse.Display.Badges.Single().IsMouseGlyph, "mouse binding uses cutout mouse icon");
            Check(adapter.Display.GlyphFillAlpha == 100 && Mathf.IsEqualApprox(
                ((ShaderMaterial)adapter.Display.Badges.Single().GetNode<CanvasGroup>("Cutout").Material).GetShaderParameter("glyph_fill_alpha").AsSingle(), 100 / 255f),
                "default glyph fill uses black alpha 100 of 255");
            Check(paragraph.Display.Badges.Count == 2, "multiple keys remain separate from description");
            int builds = adapter.Display.RebuildCount; await Frames(4);
            Check(adapter.Display.RebuildCount == builds, "unchanged visible hint does not rebuild each frame");
            var originalBadge = adapter.Display.Badges.Single(); var originalSize = originalBadge.Size;
            adapter.Display.GlyphStrokeRatio = 0; await Frames(2);
            Check(originalBadge.GetNode<KeyHintGlyph>("Cutout/Glyph").GlyphStrokeRatio == 0
                && adapter.Display.Badges.Single() == originalBadge && adapter.Display.RebuildCount == builds,
                "zero stroke is allowed and runtime edits redraw without rebuilding the hint");
            Check(Mathf.IsEqualApprox(longKey.Display.Badges.Single().GetNode<KeyHintGlyph>("Cutout/Glyph").GlyphStrokeRatio,
                originalLongStroke), "stroke customization stays local to its hint instance");
            adapter.Display.GlyphStrokeRatio = .12f; source.Text = "[F]"; await Frames(3);
            Check(Mathf.IsEqualApprox(adapter.Display.Badges.Single().GetNode<KeyHintGlyph>("Cutout/Glyph").GlyphStrokeRatio, .12f),
                "custom stroke survives key text rebuilds");
            adapter.Display.GlyphStrokeRatio = KeyHintGlyph.MaxStrokeRatio; await Frames(2);
            Check(Mathf.IsEqualApprox(adapter.Display.Badges.Single().GetNode<KeyHintGlyph>("Cutout/Glyph").GlyphStrokeRatio, .3f),
                "expanded 0.3 stroke reaches the glyph through the real display component");
            adapter.Display.GlyphStrokeRatio = KeyHintGlyph.DefaultStrokeRatio; source.Text = "[E]"; await Frames(3);
            Check(adapter.Display.Badges.Single().Size == originalSize, "stroke customization preserves badge layout dimensions");
            Check(KeyHintPresenter.Attach(source) == adapter, "repeated attachment does not duplicate display");
            var settings = GameSettingsManager.Instance!; int old = settings.GetActionKeycode("interact");
            var live = KeyHintPresenter.Attach(LabelAt("E", new Vector2(24, 380), new Vector2(200, 90), 32), true, "interact")!;
            settings.SetActionBinding("interact", (int)Key.F); await Frames(3);
            Check(live.Display.Badges.Single().KeyText == "F", "action badge updates after rebinding");
            var pending = KeyHintPresenter.Attach(LabelAt("G", new Vector2(270, 380), new Vector2(200, 90), 32), true)!;
            await Frames(3);
            Check(pending.Display.Badges.Single().KeyText == "G" && settings.GetActionKeyDisplayName("interact") == "F", "settings candidate remains literal until confirmed");
            var candidateLabel = pending.GetParent<Label>();
            candidateLabel.AddThemeColorOverride("font_color", Colors.Red); await Frames(2);
            Check(pending.Display.EffectivePlateColor == Colors.Red && adapter.Display.EffectivePlateColor == Colors.White,
                "conflict tint is preserved without changing another badge instance");
            candidateLabel.RemoveThemeColorOverride("font_color"); await Frames(2);
            Check(pending.Display.EffectivePlateColor == Colors.White, "clearing conflict restores white plate");
            settings.SetActionBinding("interact", old);
            var button = new Button { Text = "TAB", Position = new Vector2(540, 380), Size = new Vector2(160, 90) };
            _board.AddChild(button); int pressed = 0; button.Pressed += () => pressed++;
            var buttonHint = KeyHintPresenter.Attach(button, true)!; await Frames(3);
            button.EmitSignal(BaseButton.SignalName.Pressed);
            Check(pressed == 1 && button.MouseFilter == Control.MouseFilterEnum.Stop
                && buttonHint.Display.MouseFilter == Control.MouseFilterEnum.Ignore, "button retains click signal and mouse ownership");
            button.Disabled = true; await Frames(2);
            Check(buttonHint.Display.Modulate.A < .6f, "disabled key button keeps visible disabled feedback");
            button.Disabled = false;
            source.Text = "[F]"; await Frames(3);
            Check(adapter.Display.Badges.Single().KeyText == "F", "compatibility display follows source Text changes");
            source.Hide(); source.Text = "[G]"; await Frames(2); source.Show(); await Frames(3);
            Check(adapter.Display.Badges.Single().KeyText == "G", "hidden source refreshes when shown again");
            var holder = new Control { Position = new Vector2(1200, 0), Size = new Vector2(400, 400) }; _board.AddChild(holder);
            source.Reparent(holder); source.Reparent(_board); source.Position = new Vector2(24, 24);
            source.Text = "[E]"; await Frames(4);
            Check(adapter.Display.Badges.Single().KeyText == "E", "reparented label retains visibility and text subscriptions");
            var prose = KeyHintPresenter.Attach(LabelAt("[伤害提升] 不应变为按键", new Vector2(1200, 0), new Vector2(400, 80), 20))!;
            await Frames(2); Check(prose.Display.Badges.Count == 0, "ordinary bracketed descriptions stay plain text");
            var fallback = KeyHintPresenter.Attach(LabelAt("[action:unconfigured_probe_action] / [鼠标键8]",
                new Vector2(1200, 0), new Vector2(500, 80), 20))!;
            var unsupported = new RichTextLabel(); _board.AddChild(unsupported);
            await Frames(2);
            Check(fallback.Display.Badges.Count == 2 && fallback.Display.Badges[0].KeyText == "?",
                "unknown action falls back safely and extra mouse buttons remain badges");
            Check(KeyHintPresenter.Attach(unsupported) == null, "unrelated rich text is not modified by label adapter");
            unsupported.QueueFree();
            var previousPause = GetTree().Paused; GetTree().Paused = true;
            settings.SetActionBinding("interact", (int)Key.H);
            Check(live.Display.Badges.Single().KeyText == "H", "binding event updates badge even while game is paused");
            GetTree().Paused = previousPause; settings.SetActionBinding("interact", old);
            await InstanceContracts();
            await KeyButtonContracts(OS.GetCmdlineUserArgs().Contains("--render"));
            await SceneContracts();
            await WorldInteractionFeedbackContracts();
            await PopVisibilityContracts();
            if (OS.GetCmdlineUserArgs().Contains("--render"))
            {
                adapter.Display.GlyphFillAlpha = 0;
                source.Text = "[E]"; await Frames(3);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var image = _view.GetTexture().GetImage();
                var bounds = adapter.Display.Badges.Single().GetGlobalRect();
                var (white, holes) = CountGlyphPixels(image, bounds);
                Check(white > 200 && holes > 100, $"GPU produces white plate and true transparent glyph (white={white}, holes={holes})");
                image.SavePng("res://.godot/key-hint-check/alpha.png");
                adapter.Display.GlyphStrokeRatio = 0; await Frames(3);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                int thinHoles = CountGlyphPixels(_view.GetTexture().GetImage(), bounds).Holes;
                adapter.Display.GlyphStrokeRatio = .12f; await Frames(3);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var thick = CountGlyphPixels(_view.GetTexture().GetImage(), bounds);
                Check(thick.Holes > thinHoles + 100 && thick.White > 0,
                    $"GPU cutout grows with configured stroke (thin={thinHoles}, thick={thick.Holes})");
                adapter.Display.GlyphStrokeRatio = .15f; await Frames(3);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                int previousLimitHoles = CountGlyphPixels(_view.GetTexture().GetImage(), bounds).Holes;
                adapter.Display.GlyphStrokeRatio = KeyHintGlyph.MaxStrokeRatio; await Frames(3);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                int expandedHoles = CountGlyphPixels(_view.GetTexture().GetImage(), bounds).Holes;
                Check(expandedHoles > previousLimitHoles + 100,
                    $"GPU text cutout keeps growing past 0.15 (0.15={previousLimitHoles}, 0.3={expandedHoles})");
                adapter.Display.GlyphStrokeRatio = KeyHintGlyph.DefaultStrokeRatio;
                await GlyphFillRendering(adapter.Display);
                var background = new ColorRect { Size = _board.Size, Color = new Color("#40515a"), MouseFilter = Control.MouseFilterEnum.Ignore };
                _board.AddChild(background); _board.MoveChild(background, 0);
                await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                _view.GetTexture().GetImage().SavePng("res://.godot/key-hint-check/preview.png");
                await MouseStrokeReadability();
                await WorldZoomRendering();
            }
            GD.Print($"[KeyHintProbe] COMPLETE {_checks} checks"); GetTree().Quit();
        }
        catch (Exception e) { GD.PushError("[KeyHintProbe] FAIL " + e); GetTree().Quit(1); }
    }
    private Label LabelAt(string text, Vector2 position, Vector2 size, int fontSize)
    {
        var label = new Label { Text = text, Position = position, Size = size,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", fontSize); _board.AddChild(label); return label;
    }
    private async Task KeyButtonContracts(bool rendered)
    {
        var key=GD.Load<PackedScene>("res://scenes/ui/components/InteractionKeyButton.tscn").Instantiate<InteractionKeyButton>();
        key.Position=new Vector2(760,500);key.ActionMode=BaseButton.ActionModeEnum.Press;_board.AddChild(key);
        var hint=key.GetNode<InteractionKeyHint>("Content/KeyHintDisplay");
        var settings=GameSettingsManager.Instance;int original=settings.GetActionKeycode("interact");int clicks=0;
        key.Pressed+=()=>clicks++;
        void Move(Vector2 point)=>_view.PushInput(new InputEventMouseMotion{Position=point,GlobalPosition=point});
        void Click(bool pressed,Vector2 point)=>_view.PushInput(new InputEventMouseButton{Position=point,GlobalPosition=point,ButtonIndex=MouseButton.Left,Pressed=pressed});
        async Task<(int Light,int Dark)> Pixels()
        {
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            var image=_view.GetTexture().GetImage();var rect=hint.Badges.Single().GetGlobalRect();int light=0,dark=0;
            for(int y=(int)rect.Position.Y;y<(int)rect.End.Y;y++)for(int x=(int)rect.Position.X;x<(int)rect.End.X;x++)
            { var c=image.GetPixel(x,y);if(c.A<.8f)continue;if(c.R>.8f&&c.G>.8f&&c.B>.8f)light++;if(c.R<.12f&&c.G<.12f&&c.B<.12f)dark++; }
            return(light,dark);
        }
        try
        {
            Move(Vector2.Zero);await Frames(4);
            Check(key.Text=="" && key.Icon==null && hint.GlyphColor==Colors.White && hint.PlateColor==key.NormalPlateColor,
                "clickable key uses one black badge with a white glyph and no extra action text or texture");
            var normal=rendered?await Pixels():default;
            settings.SetActionBinding("interact",(int)Key.F);await Frames(3);
            Check(hint.Badges.Single().KeyText=="F","clickable key follows the actual rebound interaction action");
            var center=key.GetGlobalRect().GetCenter();Move(center);await Frames(3);
            Check(key.GetDrawMode()==BaseButton.DrawMode.Hover && hint.PlateColor==key.HoverPlateColor,"mouse hover updates the clickable badge palette");
            key.FocusMode=Control.FocusModeEnum.None; // 气泡中的实际配置：不接受默认ui_accept，但仍能点击。
            Click(true,center);Click(false,center);await Frames(3);
            Check(clicks==1 && !key.HasFocus(),"real mouse input invokes the unfocusable bubble-style badge exactly once");
            key.ToggleMode=true;key.SetPressedNoSignal(true);Move(Vector2.Zero);await Frames(3);
            Check(key.GetDrawMode()==BaseButton.DrawMode.Pressed && hint.GlyphColor==Colors.Black && hint.PlateColor==key.PressedPlateColor,
                "pressed badge reverses to a light plate and black glyph");
            if(rendered)
            { var pressed=await Pixels();Check(normal.Dark>normal.Light && pressed.Light>pressed.Dark && pressed.Light>normal.Light,
                "GPU renders independent black/white palettes and reverses them when pressed"); }
            Move(center);await Frames(3);
            Check(key.GetDrawMode()==BaseButton.DrawMode.HoverPressed && hint.PlateColor==key.HoverPressedPlateColor,"hover-pressed uses its separate palette");
            key.Disabled=true;await Frames(3);Click(true,center);Click(false,center);await Frames(2);
            Check(key.GetDrawMode()==BaseButton.DrawMode.Disabled && clicks==1 && hint.PlateColor.A<.5f,
                "disabled badge rejects real mouse clicks and displays a faded palette");
        }
        finally { settings.SetActionBinding("interact",original);key.QueueFree(); }
        await Frames(3);
    }
    private async Task Frames(int count)
    { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    private void OnContractNodeAdded(Node node)
    {
        // 布局、物理范围和GPU取样检查使用静止尺寸；弹出时序在独立用例中显式启用。
        if (node is InteractionKeyHint hint && GodotObject.IsInstanceValid(_view) && _view.IsAncestorOf(node)
            && _staticPopHints.Add(hint.GetInstanceId()))
            hint.EnablePopAnimation = false;
    }

    public override void _ExitTree()
    {
        if (_staticPopSubscribed) GetTree().NodeAdded -= OnContractNodeAdded;
    }

    private async Task Seconds(double seconds)
    { await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout); await Frames(2); }

    private async Task PopVisibilityContracts()
    {
        var holder = new Control { Position = new Vector2(1100, 200), Size = new Vector2(240, 160),
            Scale = new Vector2(1.4f, .8f), Rotation = .12f, ZIndex = 3 };
        _board.AddChild(holder);
        var host = new Label { Position = new Vector2(30, 20), Size = new Vector2(56, 88), ZIndex = 10, Text = "[E]" };
        var display = InteractionKeyHint.Create(); display.Name = "KeyHintDisplay";
        display.AnchorLeft = display.AnchorRight = display.AnchorTop = display.AnchorBottom = .5f;
        display.OffsetLeft = display.OffsetTop = -70; display.OffsetRight = display.OffsetBottom = 70;
        display.KeySize = 140; host.AddChild(display); holder.AddChild(host);
        var presenter = KeyHintPresenter.Attach(host)!; await Frames(3);
        host.Hide();
        display.EnablePopAnimation = true;
        display.ShowRiseSeconds = display.ShowSettleSeconds = .03f;
        display.HideRiseSeconds = .04f; display.HideFallSeconds = .08f;
        host.Show();
        Check(display.Scale.X < 1, "authored hint starts its show pop when the source becomes visible");
        await Seconds(.12);
        var anchors = new Vector4(display.AnchorLeft, display.AnchorTop, display.AnchorRight, display.AnchorBottom);
        var rect = display.GetRect(); var global = display.GetGlobalTransform(); var size = display.Size;
        host.Hide();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(!host.Visible && display.IsVisibleInTree() && display.GetParent() is Node2D,
            "authored hint remains renderable outside the hidden Label during its exit pop");
        var during=display.GetGlobalTransform();
        // 等待一帧后Tween已经从中心缩放，原点/基向量长度会变化；中心、朝向和非均匀比例必须保持。
        Check((during*(size*.5f)).DistanceTo(global*(size*.5f)) < .01f
            && during.X.Normalized().DistanceTo(global.X.Normalized()) < .001f
            && during.Y.Normalized().DistanceTo(global.Y.Normalized()) < .001f
            && Mathf.IsEqualApprox(during.X.Length()/global.X.Length(),during.Y.Length()/global.Y.Length()),
            "detaching an exit pop preserves position, rotation and nonuniform parent scale");
        await Seconds(.2);
        Check(display.GetParent() == host && !display.IsVisibleInTree() && display.Size == size && display.GetRect() == rect
            && new Vector4(display.AnchorLeft, display.AnchorTop, display.AnchorRight, display.AnchorBottom) == anchors,
            "finished exit pop restores the authored parent, anchors and 140-pixel layout");
        host.Show(); await Seconds(.12); host.Hide(); await Seconds(.02); host.Show();
        await Seconds(.22);
        Check(host.Visible && display.GetParent() == host && display.IsVisibleInTree()
            && Mathf.IsEqualApprox(display.Scale.X, 1) && host.GetNode<KeyHintPresenter>("KeyHintPresenter") == presenter,
            "re-entering during an exit pop cancels stale completion and keeps the same visible component");
        holder.Hide();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(display.IsVisibleInTree() && !holder.IsAncestorOf(display),
            "hiding an ancestor container also leaves the exit pop in the same visible canvas");
        await Seconds(.2);
        Check(display.GetParent() == host && !display.IsVisibleInTree() && display.GetRect() == rect,
            "ancestor exit pop restores the original hidden subtree without changing its layout");
        holder.Show(); await Seconds(.12); holder.Hide(); holder.QueueFree(); await Frames(3);
        Check(!GodotObject.IsInstanceValid(display), "unloading a host during an exit pop cleans the detached display");

        var fallback = LabelAt("[F]", new Vector2(1100, 450), new Vector2(120, 80), 36);
        var adapter = KeyHintPresenter.Attach(fallback, true)!; await Frames(3);
        fallback.Hide(); adapter.Display.EnablePopAnimation = true;
        adapter.Display.ShowRiseSeconds = adapter.Display.ShowSettleSeconds = .01f;
        adapter.Display.HideRiseSeconds = adapter.Display.HideFallSeconds = .02f;
        fallback.Show(); await Seconds(.08); fallback.Hide();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(adapter.Display.IsVisibleInTree(), "runtime-created compatibility hint also plays a visible exit pop");
        await Seconds(.1);
        Check(adapter.Display.GetParent() == adapter && !adapter.Display.IsVisibleInTree(),
            "compatibility exit pop returns to its own presenter instead of an authored Label child");
        fallback.QueueFree(); await Frames(2);
    }

    private async Task PhysicsFrames(int count = 4)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await Frames(2);
    }

    private ChallengeProbePlayer FeedbackPlayer(string name, Vector2 position)
    {
        var player = new ChallengeProbePlayer { Name = name, Position = position, CollisionLayer = 4, CollisionMask = 0 };
        player.AddChild(new EffectController { Name = "EffectController" });
        player.AddChild(new CollisionShape2D { Name = "Feet", Shape = new CircleShape2D { Radius = 8 } });
        foreach (string areaName in new[] { "GrabArea", "HitArea" })
        {
            var area = new Area2D { Name = areaName, CollisionLayer = 4, CollisionMask = 0 };
            area.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 700 } });
            player.AddChild(area);
        }
        return player;
    }

    private async Task WorldInteractionFeedbackContracts()
    {
        foreach (string path in new[] { "res://scenes/actors/etc/EnemySpawnConsole.tscn",
            "res://scenes/loading/Loading_elevator.tscn", "res://scenes/environments/taxiSign.tscn",
            "res://scenes/environments/homeTable.tscn" })
        {
            var world = new Node2D { Name = "FeedbackWorld", Position = new Vector2(18000, 18000) };
            _view.AddChild(world);
            var scene = GD.Load<PackedScene>(path).Instantiate();
            if (scene is EnemySpawnConsole console) { console.CreateTestAreaBoundary = false; console.LogSpawnEffects = false; }
            if (scene is ElevatorController elevator) elevator.NextStagePath = "res://scenes/tests/KeyHintPreview.tscn";
            var player = FeedbackPlayer("FeedbackPlayer", new Vector2(10000, 0)); world.AddChild(player);
            var camera = new Camera2D { Name = "FeedbackCamera", Enabled = false }; world.AddChild(camera);
            var manager = new CutsceneManager { Name = "FeedbackCutscene", PlayerPath = "../FeedbackPlayer", CameraPath = "../FeedbackCamera" };
            world.AddChild(manager);
            world.AddChild(scene);
            if (path.EndsWith("taxiSign.tscn"))
            {
                var animation = new AnimationPlayer { Name = "TaxiAnimation" };
                var library = new AnimationLibrary();
                library.AddAnimation("taxi_enter", new Animation { Length = 10 });
                library.AddAnimation("taxi_idle", new Animation { Length = 10 });
                animation.AddAnimationLibrary("", library); world.AddChild(animation);
                world.AddChild(new TaxiController { Name = "FeedbackTaxi", AnimationPlayerPath = "../TaxiAnimation",
                    InteractionAreaPath = "../TaxiSign/InteractArea", HintLabelPath = "../TaxiSign/HintLabel",
                    NextStagePath = "res://scenes/tests/KeyHintPreview.tscn" });
            }
            var area = scene.GetNode<Area2D>("InteractArea");
            var shape = area.GetNode<CollisionShape2D>("CollisionShape2D");
            Vector2 center = shape.GlobalPosition;
            Vector2 outside = shape.ToGlobal(new Vector2(shape.Shape.GetRect().End.X + 50, 0));
            var range = PlayerInteractionRange.Attach(area);
            var outline = scene.GetNode<ProximityOutlineHighlight>("OutlineEffect");
            var sprite = scene.GetNode<Sprite2D>(scene is ElevatorController ? "Environments/Outline" : "Outline");
            var hint = scene.GetNode<Label>("HintLabel");
            bool Highlighted() => ((ShaderMaterial)sprite.Material).GetShaderParameter("outline_color").AsColor() == outline.HighlightOutlineColor;
            bool ShowingKey() => hint.IsVisibleInTree() && hint.GetNode<KeyHintPresenter>("KeyHintPresenter").Display.Badges.Any(b => b.IsVisibleInTree());
            await PhysicsFrames();
            Check(area.GetChildren().OfType<PlayerInteractionRange>().Count() == 1,
                path + ": outline and controller share exactly one range detector");
            player.GlobalPosition = outside; await PhysicsFrames();
            Check(area.OverlapsArea(player.GetNode<Area2D>("GrabArea")) && !range.IsPlayerInRange && !Highlighted() && !ShowingKey(),
                path + ": large player child Areas cannot activate an out-of-range interaction");
            player.GlobalPosition = center; await PhysicsFrames();
            Check(range.ContainsPlayer(player) && Highlighted() && ShowingKey(),
                path + ": feet entering activates the outline and authored key badge together");
            Check(PlayerInteractionRange.Attach(area) == range, path + ": a late consumer reuses current overlaps");
            player.GetNode<Area2D>("GrabArea").Position = new Vector2(10000, 0);
            player.GetNode<Area2D>("HitArea").Monitorable = false; await PhysicsFrames();
            Check(range.IsPlayerInRange && Highlighted() && ShowingKey(),
                path + ": child Areas exiting or disabling cannot clear feet-based feedback");
            player.GlobalPosition = outside;
            player.GetNode<Area2D>("GrabArea").Position = Vector2.Zero; await PhysicsFrames();
            Check(area.OverlapsArea(player.GetNode<Area2D>("GrabArea")) && !range.IsPlayerInRange && !Highlighted() && !ShowingKey(),
                path + ": feet leaving clears both layers even while GrabArea still overlaps");
            player.GlobalPosition = center; await PhysicsFrames();
            Check(Highlighted() && ShowingKey(), path + ": re-entering restores both feedback layers");
            if (scene is HomeComputerController)
            {
                int oldKey = GameSettingsManager.Instance!.GetActionKeycode("interact");
                GameSettingsManager.Instance.SetActionBinding("interact", (int)Key.J); await Frames(3);
                Check(hint.GetNode<KeyHintPresenter>("KeyHintPresenter").Display.Badges.Single().KeyText == "J",
                    "homeTable hint reads the current interaction binding");
                GameSettingsManager.Instance.SetActionBinding("interact", oldKey);
                typeof(CutsceneManager).GetProperty("IsPlaying")!.SetValue(manager, true); await Frames(2);
                Check(!Highlighted() && !ShowingKey(), "homeTable suppresses both feedback layers during a cutscene");
                typeof(CutsceneManager).GetProperty("IsPlaying")!.SetValue(manager, false); await Frames(2);
                Check(Highlighted() && ShowingKey(), "homeTable restores both feedback layers after the cutscene");
            }
            if (scene is ElevatorController controller)
            {
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                typeof(ElevatorController).GetMethod("StartClosing", flags)!.Invoke(controller, null); await Frames(2);
                Check(!Highlighted() && !ShowingKey(), "elevator closing hides both interactive feedback layers");
            }
            if (path.EndsWith("taxiSign.tscn"))
            {
                var taxi = world.GetNode<TaxiController>("FeedbackTaxi");
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                typeof(TaxiController).GetMethod("StartCalling", flags)!.Invoke(taxi, null); await Frames(2);
                Check(!Highlighted() && !ShowingKey(), "taxi calling hides both interactive feedback layers");
                typeof(TaxiController).GetMethod("EnterCalledState", flags)!.Invoke(taxi, null); await Frames(2);
                Check(Highlighted() && ShowingKey(), "taxi ready restores both interactive feedback layers");
            }
            if (scene is EnemySpawnConsole)
            {
                var lateArea = new Area2D { Position = world.ToLocal(center), CollisionLayer = 0, CollisionMask = 4 };
                lateArea.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 20 } });
                world.AddChild(lateArea); await PhysicsFrames();
                Check(PlayerInteractionRange.Attach(lateArea).ContainsPlayer(player),
                    "a detector created after the feet already overlap initializes its current state");
                lateArea.QueueFree();
                var second = FeedbackPlayer("SecondFeedbackPlayer", world.ToLocal(center)); world.AddChild(second);
                await PhysicsFrames(); player.GlobalPosition = outside; await PhysicsFrames();
                Check(range.IsPlayerInRange && Highlighted() && ShowingKey(), "one player leaving does not clear another player's overlap");
                second.QueueFree(); await PhysicsFrames();
                Check(!range.IsPlayerInRange && !Highlighted() && !ShowingKey(), "removing the final overlapping player clears both layers");
                player.GlobalPosition = center; await PhysicsFrames();
            }
            player.QueueFree(); await PhysicsFrames();
            Check(!range.IsPlayerInRange && !Highlighted() && !ShowingKey(), path + ": deleting a nearby player clears shared feedback");
            world.QueueFree(); await PhysicsFrames();
        }
    }
    private static (int White, int Holes) CountGlyphPixels(Image image, Rect2 bounds)
    {
        int white = 0, holes = 0;
        for (int y = (int)bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = (int)bounds.Position.X; x < bounds.End.X; x++)
        {
            if ((new Vector2(x, y) - bounds.GetCenter()).Length() > bounds.Size.Y * .34f) continue;
            var pixel = image.GetPixel(x, y);
            if (pixel.A < .05f) holes++;
            if (pixel.A > .95f && pixel.R > .95f) white++;
        }
        return (white, holes);
    }

    private async Task GlyphFillRendering(InteractionKeyHint hint)
    {
        var bounds = hint.Badges.Single().GetGlobalRect();
        hint.GlyphFillAlpha = 0; await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var baseline = _view.GetTexture().GetImage();
        var glyphPixels = new System.Collections.Generic.List<Vector2I>();
        var platePixels = new System.Collections.Generic.List<Vector2I>();
        for (int y = (int)bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = (int)bounds.Position.X; x < bounds.End.X; x++)
        {
            if ((new Vector2(x, y) - bounds.GetCenter()).Length() > bounds.Size.Y * .30f) continue;
            var pixel = baseline.GetPixel(x, y);
            if (pixel.A < .01f) glyphPixels.Add(new Vector2I(x, y));
            if (pixel.A > .995f && pixel.R > .995f) platePixels.Add(new Vector2I(x, y));
        }
        Check(glyphPixels.Count > 20 && platePixels.Count > 100, "alpha-zero mode retains actual transparent holes and white plate");
        foreach (int alpha in new[] { 100, 255 })
        {
            int builds = hint.RebuildCount;
            hint.GlyphFillAlpha = alpha; await Frames(3);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = _view.GetTexture().GetImage();
            float actualAlpha = 0, blackRgb = 0, plateAlpha = 0, plateRgb = 0;
            foreach (var point in glyphPixels)
            { var pixel = image.GetPixel(point.X, point.Y); actualAlpha += pixel.A; blackRgb += pixel.R + pixel.G + pixel.B; }
            actualAlpha /= glyphPixels.Count; blackRgb /= glyphPixels.Count * 3;
            foreach (var point in platePixels)
            { var pixel = image.GetPixel(point.X, point.Y); plateAlpha += pixel.A; plateRgb += pixel.R; }
            plateAlpha /= platePixels.Count; plateRgb /= platePixels.Count;
            Check(Mathf.Abs(actualAlpha - alpha / 255f) < .025f && blackRgb < .025f,
                $"GPU glyph fill is black at configured alpha {alpha} (actual={actualAlpha:0.000})");
            Check(plateAlpha > .99f && plateRgb > .99f && hint.RebuildCount == builds,
                $"alpha {alpha} changes only the glyph and updates without rebuilding");
            Check(image.GetPixel((int)bounds.Position.X + 1, (int)bounds.Position.Y + 1).A < .01f,
                $"alpha {alpha} keeps the outside of the round badge transparent");
            image.SavePng($"res://.godot/key-hint-check/glyph-fill-{alpha:000}.png");
        }
        hint.GlyphFillAlpha = KeyHintBadge.DefaultGlyphFillAlpha;
    }

    private async Task MouseStrokeReadability()
    {
        var viewport = new SubViewport { Size = new Vector2I(1200, 600), TransparentBg = true,
            Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(viewport);
        var samples = new System.Collections.Generic.List<(KeyHintBadge Badge, int FontSize, float Ratio, bool Left)>();
        int row = 0;
        foreach (int fontSize in new[] { 16, 36, 64 })
        {
            int column = 0;
            foreach (float ratio in new[] { 0, KeyHintGlyph.DefaultStrokeRatio, .15f, KeyHintGlyph.MaxStrokeRatio })
            {
                foreach (bool left in new[] { true, false })
                {
                    var badge = new KeyHintBadge { Position = new Vector2(20 + column * 140, 20 + row * 180) };
                    badge.Configure(left ? "鼠标左键" : "鼠标右键", fontSize, Colors.White, 0, ratio, glyphFillAlpha: 0);
                    viewport.AddChild(badge); samples.Add((badge, fontSize, ratio, left)); column++;
                }
            }
            row++;
        }
        await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = viewport.GetTexture().GetImage();
        foreach (var sample in samples)
        {
            var glyph = sample.Badge.GetNode<KeyHintGlyph>("Cutout/Glyph");
            Vector2 center = glyph.Size * .5f;
            Vector2 offset = new(glyph.Size.Y * .23f * .5f, -glyph.Size.Y * .31f * .48f);
            float leftAlpha = SampleAlpha(image, glyph.GetGlobalTransform() * (center + new Vector2(-offset.X, offset.Y)));
            float rightAlpha = SampleAlpha(image, glyph.GetGlobalTransform() * (center + offset));
            float selected = sample.Left ? leftAlpha : rightAlpha;
            float unselected = sample.Left ? rightAlpha : leftAlpha;
            Check(unselected > .65f && unselected - selected > .45f,
                $"mouse {(sample.Left ? "left" : "right")} stays distinct at size={sample.FontSize}, stroke={sample.Ratio:0.000} (selected={selected:0.00}, white={unselected:0.00})");
        }
        var previousMouse = samples.Single(s => s.FontSize == 36 && s.Left && Mathf.IsEqualApprox(s.Ratio, .15f));
        var expandedMouse = samples.Single(s => s.FontSize == 36 && s.Left && Mathf.IsEqualApprox(s.Ratio, KeyHintGlyph.MaxStrokeRatio));
        int previousMouseHoles = CountGlyphPixels(image, previousMouse.Badge.GetGlobalRect()).Holes;
        int expandedMouseHoles = CountGlyphPixels(image, expandedMouse.Badge.GetGlobalRect()).Holes;
        Check(expandedMouseHoles > previousMouseHoles + 10,
            $"GPU mouse cutout keeps growing past 0.15 (0.15={previousMouseHoles}, 0.3={expandedMouseHoles})");
        image.SavePng("res://.godot/key-hint-check/mouse-strokes.png");
        viewport.QueueFree(); await Frames(2);
    }
    private static float SampleAlpha(Image image, Vector2 point)
    {
        float alpha = 0;
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
            alpha += image.GetPixel(Mathf.RoundToInt(point.X + x * .4f), Mathf.RoundToInt(point.Y + y * .4f)).A;
        return alpha / 9;
    }

    private async Task WorldZoomRendering()
    {
        var viewport = new SubViewport { Size = new Vector2I(320, 240), TransparentBg = true, Disable3D = true,
            Snap2DTransformsToPixel = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(viewport);
        var world = new Node2D(); viewport.AddChild(world);
        var host = new Label { Position = new Vector2(-370, -575), Size = new Vector2(56, 88),
            HorizontalAlignment = HorizontalAlignment.Center };
        host.AddThemeFontSizeOverride("font_size", 64);
        host.AddThemeFontOverride("font", GD.Load<Font>("res://assets/fonts/NotoSansSC-VF.ttf"));
        var hint = InteractionKeyHint.Create(); hint.Name = "KeyHintDisplay";
        hint.KeySize = 140; hint.Roughness = 0; hint.GlyphStrokeRatio = .3f; hint.PlateColor = Colors.White;
        hint.EnablePopAnimation = false; // GPU轮廓取样测最终形状；弹出/收起时序由PopVisibilityContracts单独覆盖。
        hint.ActionName = "interact"; host.AddChild(hint); world.AddChild(host);
        KeyHintPresenter.Attach(host, actionName: "interact"); await Frames(4);
        var authoredRect = new Rect2(-370, -575, 56, 88);
        Check(host.GetRect().IsEqualApprox(authoredRect), "world label keeps its authored rectangle before showing a prompt");
        host.Text = "[E]"; await Frames(4);
        Check(host.GetRect().IsEqualApprox(authoredRect) && hint.Badges.Single().GetGlobalRect().GetCenter().IsEqualApprox(authoredRect.GetCenter()),
            "large world badge stays centered at the editor-authored position");
        Check(!host.ClipText && !host.ClipContents, "small world label does not clip its larger badge child");
        host.Text = "[Space]"; await Frames(4);
        Check(host.GetRect().IsEqualApprox(authoredRect) && hint.Badges.Single().GetGlobalRect().GetCenter().IsEqualApprox(authoredRect.GetCenter()),
            "long key names preserve the same world anchor");
        host.Text = "[E]";
        var camera = new Camera2D { Position = authoredRect.GetCenter() }; world.AddChild(camera);
        foreach (float zoom in new[] { 1f, .43f, .2f })
        {
            camera.Zoom = Vector2.One * zoom; await Frames(5);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = viewport.GetTexture().GetImage();
            int left = image.GetWidth(), top = image.GetHeight(), right = -1, bottom = -1;
            for (int y = 0; y < image.GetHeight(); y++)
            for (int x = 0; x < image.GetWidth(); x++)
                if (image.GetPixel(x, y).A > .5f)
                { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
            Check(right > left && bottom > top, $"world badge remains visible at camera zoom {zoom:0.00}");
            var bounds = new Rect2(left, top, right - left + 1, bottom - top + 1);
            Check(bounds.GetCenter().DistanceTo(new Vector2(160, 120)) <= 1,
                $"camera zoom {zoom:0.00} preserves the rendered badge center");
            float diameter = 135 * zoom;
            Check(Mathf.Abs(bounds.Size.X - diameter) < 2.5f && Mathf.Abs(bounds.Size.Y - diameter) < 2.5f,
                $"camera zoom {zoom:0.00} renders a complete circle without parent clipping");
            var radii = new System.Collections.Generic.List<float>();
            Vector2 center = bounds.GetCenter();
            for (int y = top; y <= bottom; y++)
            {
                if (Mathf.Abs(y + .5f - center.Y) > diameter * .4f) continue;
                int first = 0, last = image.GetWidth() - 1;
                while (first < image.GetWidth() && image.GetPixel(first, y).A <= .5f) first++;
                while (last >= 0 && image.GetPixel(last, y).A <= .5f) last--;
                if (first <= 0 || last >= image.GetWidth() - 1 || first > last) continue;
                float a = image.GetPixel(first - 1, y).A, b = image.GetPixel(first, y).A;
                float c = image.GetPixel(last, y).A, d = image.GetPixel(last + 1, y).A;
                float lx = first - .5f + (.5f - a) / (b - a);
                float rx = last + .5f + (c - .5f) / (c - d);
                radii.Add(new Vector2(lx, y + .5f).DistanceTo(center));
                radii.Add(new Vector2(rx, y + .5f).DistanceTo(center));
            }
            float radius = radii.Average();
            float error = radii.Average(value => Mathf.Abs(value - radius));
            Check(error < .16f, $"camera zoom {zoom:0.00} retains a smooth circular contour (mean error={error:0.000}px)");
            image.SavePng($"res://.godot/key-hint-check/world-zoom-{zoom:0.00}.png");
        }
        viewport.QueueFree(); await Frames(2);
    }

    private async Task InstanceContracts()
    {
        var host = new Label { Name = "ConfiguredHintHost", Text = "按 [E] 购买", Size = new Vector2(500, 160), Position = new Vector2(1200, 0) };
        host.AddThemeFontSizeOverride("font_size", 24);
        var configured = InteractionKeyHint.Create(); configured.Name = "KeyHintDisplay";
        configured.KeySize = 90; configured.GlyphStrokeRatio = .2f; configured.Roughness = .25f;
        configured.GlyphFillAlpha = 40;
        configured.PlateColor = Colors.CornflowerBlue;
        host.AddChild(configured); _board.AddChild(host);
        var presenter = KeyHintPresenter.Attach(host)!; await Frames(4);
        Check(presenter.Display == configured && configured.GetParent() == host
            && host.FindChildren("KeyHintDisplay", "", true, false).Count == 1,
            "adapter reuses the authored scene child without duplicating or reparenting it");
        Check(configured.SceneFilePath == InteractionKeyHint.ScenePath, "display uses the shared PackedScene");
        configured.Position = new Vector2(10, 6); await Frames(3);
        Check(configured.Position == new Vector2(10, 6), "adapter preserves the authored display offset");
        Check(configured.Badges.Single().Size.Y == 90 && configured.PlateColor == Colors.CornflowerBlue,
            "authored size and color survive source binding");
        host.AddThemeFontSizeOverride("font_size", 48); await Frames(3);
        Check(configured.Badges.Single().Size.Y == 90 && configured.FindChildren("", "Label", true, false)
            .OfType<Label>().Any(label => label.Text.Contains("购买") && label.GetThemeFontSize("font_size") == 48),
            "key size stays fixed while source body text changes size");
        var badge = configured.Badges.Single(); int builds = configured.RebuildCount;
        configured.Roughness = .8f; configured.PlateColor = Colors.Gold; await Frames(3);
        var shape = badge.GetNode<ColorRect>("Cutout/Plate");
        Check(configured.RebuildCount == builds && Mathf.IsEqualApprox(((ShaderMaterial)shape.Material).GetShaderParameter("roughness").AsSingle(), .8f)
            && ((ShaderMaterial)badge.GetNode<CanvasGroup>("Cutout").Material).GetShaderParameter("plate_color").AsColor() == Colors.Gold,
            "roughness and plate color refresh immediately without rebuilding content");
        configured.KeySize = 110; host.Text = "按 [F] 购买"; await Frames(4);
        Check(configured.Badges.Single().Size.Y == 110 && configured.Badges.Single().KeyText == "F"
            && Mathf.IsEqualApprox(configured.GlyphStrokeRatio, .2f) && Mathf.IsEqualApprox(configured.Roughness, .8f),
            "content changes preserve each instance's independent appearance");

        // 未入树的模板不经过运行时适配；保存/重载验证真实场景序列化，不把临时主题状态写回资源。
        var templateRoot = InteractionKeyHint.Create(); templateRoot.Name = "CustomHintTemplate";
        templateRoot.KeySize = 72; templateRoot.GlyphStrokeRatio = .11f; templateRoot.Roughness = .3f;
        templateRoot.GlyphFillAlpha = 63;
        templateRoot.PlateColor = Colors.PaleGreen;
        var packed = new PackedScene();
        Check(packed.Pack(templateRoot) == Error.Ok
            && ResourceSaver.Save(packed, "res://.godot/key-hint-check/custom_hint.tscn") == Error.Ok,
            "custom hint parameters save in a reusable scene template");
        templateRoot.Free();
        var restoredTemplate = ResourceLoader.Load<PackedScene>("res://.godot/key-hint-check/custom_hint.tscn", cacheMode: ResourceLoader.CacheMode.Ignore);
        var restored = restoredTemplate.Instantiate<InteractionKeyHint>();
        Check(restored.KeySize == 72 && Mathf.IsEqualApprox(restored.GlyphStrokeRatio, .11f)
            && Mathf.IsEqualApprox(restored.Roughness, .3f) && restored.PlateColor == Colors.PaleGreen && restored.GlyphFillAlpha == 63,
            "size, stroke, roughness, fill alpha and color survive scene reload");
        restored.Free();
        var dynamicHost = LabelAt("G", new Vector2(1200, 220), new Vector2(200, 100), 24);
        var dynamicPresenter = KeyHintPresenter.Attach(dynamicHost, true, hintScene: restoredTemplate)!; await Frames(3);
        Check(dynamicPresenter.Display.KeySize == 72 && dynamicPresenter.Display.Badges.Single().Size.Y == 72,
            "dynamic labels instantiate their configured hint scene template");
        configured.GlyphStrokeRatio = .3f; configured.KeySize = 140; await Frames(3);
        configured.GlyphFillAlpha = 200;
        Check(dynamicPresenter.Display.KeySize == 72 && Mathf.IsEqualApprox(dynamicPresenter.Display.GlyphStrokeRatio, .11f)
            && dynamicPresenter.Display.GlyphFillAlpha == 63,
            "editing one hint does not alter a second instance or its template");
        configured.KeySize = 0; await Frames(3);
        Check(configured.Badges.Single().Size.Y == Mathf.Ceil(48 * 1.65f), "zero key size restores automatic source font sizing");
        var column = new VBoxContainer { Position = new Vector2(1200, 450), Size = new Vector2(500, 0) };
        var standalone = InteractionKeyHint.Create(); standalone.PromptText = "[E]"; standalone.KeySize = 160;
        column.AddChild(standalone); var footer = new Label { Text = "After key" }; column.AddChild(footer);
        _board.AddChild(column); await Frames(5);
        Check(standalone.GetCombinedMinimumSize().Y >= 160 && footer.Position.Y >= 160,
            "standalone scene contributes its key height to containers without overlapping following controls");
        column.QueueFree();
        host.QueueFree(); dynamicHost.QueueFree(); await Frames(2);
    }

    private async Task SceneContracts()
    {
        foreach (var (path, labelPath) in new[]
        {
            ("res://scenes/environments/HiddenRoomPortal.tscn", "HintLabel"),
            ("res://scenes/environments/reward_chest.tscn", "HintLabel"),
            ("res://scenes/environments/challenge_console.tscn", "HintLabel"),
            ("res://scenes/environments/reward_pickup.tscn", "HintLabel"),
            ("res://scenes/actors/etc/EnemySpawnConsole.tscn", "HintLabel"),
            ("res://scenes/environments/shop_room_display.tscn", "Overlay/Info/Margin/Rows/Prompt"),
            ("res://scenes/ui/ItemObtainedPopup.tscn", "BackgroundPanel/VBoxContainer/InstructionLabel"),
            ("res://scenes/ui/windows/DialogueWindow.tscn", "MainPanel/Footer/InstructionLabel"),
            ("res://scenes/ui/hud/CutsceneSkipHUD.tscn", "BottomRight/KeyHint")
        })
        {
            var scene = GD.Load<PackedScene>(path).Instantiate();
            if (scene is Control c) { c.Position = new Vector2(1200, 1200); c.Hide(); }
            else if (scene is Node2D n) n.Position = new Vector2(1200, 1200);
            _board.AddChild(scene); await Frames(2);
            var label = scene.GetNode<Label>(labelPath);
            var adapter = label.GetNodeOrNull<KeyHintPresenter>("KeyHintPresenter");
            Check(adapter != null && adapter.Display == label.GetNodeOrNull<InteractionKeyHint>("KeyHintDisplay"),
                path + " reuses its authored hint scene instance");
            scene.QueueFree(); await Frames(2);
        }
        var menu = GD.Load<PackedScene>("res://scenes/ui/menus/SettingsMenu.tscn").Instantiate<SettingsMenu>();
        menu.Hide(); _board.AddChild(menu); await Frames(3);
        var list = menu.GetNode<VBoxContainer>("MenuPanel/VBoxContainer/SettingsTabs/InputTab/Margin/VBox/Scroll/RebindList");
        Check(list.GetChildCount() > 0 && list.GetChildren().All(row => row.GetChildren().OfType<Label>()
            .Any(label => label.GetNodeOrNull<KeyHintPresenter>("KeyHintPresenter") != null)), "all generated rebind rows use literal key badges");
        Check(menu.GetNode<Label>("MenuPanel/VBoxContainer/SettingsTabs/InputTab/Margin/VBox/HintLabel")
            .GetNodeOrNull<KeyHintPresenter>("KeyHintPresenter") != null, "settings instruction keeps common display after fallback references resolve");
        menu.QueueFree(); await Frames(2);

        var escape = GD.Load<PackedScene>("res://scenes/ui/hud/EscapeHUD.tscn").Instantiate<EscapeHUD>();
        escape.Position = new Vector2(1200, 0); _board.AddChild(escape); escape.ShowSequence(2, 2, 10); await Frames(3);
        var left = escape.GetNode<Button>("Overlay/CenterContainer/Panel/VBox/HBox/LeftBox/ButtonLeft");
        int originalLeft = GameSettingsManager.Instance!.GetActionKeycode("move_left");
        GameSettingsManager.Instance.SetActionBinding("move_left", (int)Key.J); await Frames(3);
        Check(left.Text == "A" && left.GetNode<KeyHintPresenter>("KeyHintPresenter").Display.Badges.Single().KeyText == "J",
            "escape display follows real move-left action while button contract stays intact");
        GameSettingsManager.Instance.SetActionBinding("move_left", originalLeft);
        escape.QueueFree(); await Frames(2);

        var card = GD.Load<PackedScene>("res://scenes/ui/components/BuildCard.tscn").Instantiate<BuildCard>();
        card.Position = new Vector2(1200, 0); card.Size = new Vector2(260, 390); _board.AddChild(card); await Frames(3);
        card.KeyLabel!.Text = "[3]"; card.KeyLabel.Show(); await Frames(4);
        Check(card.KeyLabel.GetNode<KeyHintPresenter>("KeyHintPresenter").Display.Badges.Single().KeyText == "3"
            && card.KeyLabel.GetViewport() is SubViewport, "build card key survives migration into its own viewport");
        card.QueueFree(); await Frames(3);

        var skill = GD.Load<PackedScene>("res://scenes/ui/windows/SkillWindow.tscn").Instantiate<SkillWindow>();
        skill.Position = new Vector2(1200, 0); _board.AddChild(skill); await Frames(3);
        Check(skill.GetNode<Button>("MainPanel/DetailButton").GetNode<KeyHintPresenter>("KeyHintPresenter").Display.Badges.Single().KeyText == "TAB",
            "skill TAB button uses shared cutout display");
        skill.QueueFree(); await Frames(3);
    }
}
