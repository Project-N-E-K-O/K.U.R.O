using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Systems.Challenges;
using Kuros.UI;

public partial class ChallengeRoomProbe
{
    private async Task ChallengeTextRules()
    {
        using var source = FileAccess.Open(ChallengeTexts.CsvPath, FileAccess.ModeFlags.Read);
        string csv = source.GetAsText();
        Check(ChallengeTexts.TryReload(out var error), "the authoritative challenge text CSV loads: " + error);
        Check(ChallengeTextCatalog.TryParse(csv, out var catalog, out error) && catalog!.Count == 60,
            "all 60 required texts and placeholder contracts validate together");
        foreach (var file in new[] { "ExtraWaves", "DamageLimit", "TimedClear", "ProtectFurniture", "Counters", "Puzzle" })
        {
            var definition = GD.Load<ChallengeDefinition>($"res://resources/challenges/{file}.tres");
            Check(definition.NameTextKey == "name." + definition.Objective && definition.DisplayName == ""
                && definition.ResolvedDisplayName == ChallengeTexts.Get(definition.NameTextKey),
                file + " uses the shared catalog instead of a duplicated resource name");
        }
        var counter = new ChallengeDefinition { ChallengeId = "counter", Objective = ChallengeObjectiveKind.Counters, TargetCount = 5 };
        Check(counter.GetDescription(0).Contains("5次"), "furniture preview counts do not change a counter requirement");
        var damage = new ChallengeDefinition { ChallengeId = "damage", Objective = ChallengeObjectiveKind.DamageLimit, MaxDamageHits = 2 };
        Check(damage.Description.Contains("不超过2次"), "damage descriptions use configured values");
        Check(ChallengeTexts.Get("console.start") == "\n[{KEY}] 开启挑战", "escaped braces preserve the existing key hint placeholder");
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Check(ChallengeTexts.Get("hud.remaining", ("remaining", 12.5)) == "剩余时间 12.5 秒",
                "numeric placeholders have stable formatting across system cultures");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }

        string custom = csv.TrimEnd('\r', '\n') + "\r\n"
            + "test.special,\"中文,\"\"引号\"\"\n第二行\",,CSV quoting\r\n"
            + "test.format,{target:0.0}/{current}，再记{current}，{{保留}},target|current,Repeated arguments\r\n";
        Check(ChallengeTextCatalog.TryParse(custom, out var customCatalog, out error)
            && customCatalog!.TryFormat("test.special", Array.Empty<(string, object)>(), out var special, out error)
            && special == "中文,\"引号\"\n第二行", "CSV supports Unicode, commas, escaped quotes and quoted newlines");
        Check(customCatalog!.TryFormat("test.format", new (string, object)[] { ("current", 2), ("target", 3.5) }, out var formatted, out error)
            && formatted == "3.5/2，再记2，{保留}", "parameters can be reordered and repeated with numeric formats and literal braces");
        Check(!catalog!.TryFormat("hud.wave", new (string, object)[] { ("current", 1) }, out _, out _),
            "missing runtime arguments produce an explicit formatting error");
        Check(!catalog.TryFormat("missing.key", Array.Empty<(string, object)>(), out _, out _),
            "unknown text keys cannot silently return unrelated text");
        Check(!catalog.TryFormat("hud.remaining", new (string, object)[] { ("remaining", "text") }, out _, out _),
            "numeric templates reject nonnumeric arguments");

        string WithoutLine(string key) => string.Join("\n", csv.Split('\n').Where(line => !line.StartsWith(key + ",", StringComparison.Ordinal)));
        foreach (var (invalid, label) in new[] {
            (csv + "name.ClearWaves,duplicate,,bad\n", "duplicate keys"),
            (WithoutLine("hud.wave"), "missing required keys"),
            (csv.Replace("波次 {current}/{total}", "波次 {current}"), "deleted placeholders"),
            (csv.Replace("波次 {current}/{total}", "波次 {current}/{unknown}"), "unknown placeholders"),
            (csv.Replace("current|total", "current|total|extra"), "mismatched parameter declarations"),
            (csv.Replace("Key,Text,Parameters,Usage", "Key,Text,Parameters,Key"), "duplicate CSV headers"),
            (csv.Replace("name.ClearWaves,加波清场,", "name.ClearWaves,,"), "empty default text"),
            (csv + "test.bad,\"unclosed", "unclosed quotes"),
            (csv + "test.bad,broken\"quote,,bad\n", "quotes in unquoted cells"),
            (csv + "test.bad,{value:Q},value,bad\n", "unsupported numeric formats"),
            (csv + "test.bad,text,,usage,extra\n", "wrong column counts"),
            (csv.Replace("清场前成功触发{target}次反制。,target,", "清场前成功触发{other}次反制。,other,"), "renamed caller parameters")
        })
            Check(!ChallengeTextCatalog.TryParse(invalid, out var rejected, out var reason) && rejected == null && reason.Length > 0,
                "invalid catalog rejected atomically: " + label);

        string scratch = "res://.godot/challenge-check/texts-scratch.csv";
        string WriteScratch(string text)
        { using var file = FileAccess.Open(scratch, FileAccess.ModeFlags.Write); file.StoreString(text); return scratch; }
        string modified = csv.Replace("name.Counters,反制挑战,", "name.Counters,测试反制标题,")
            .Replace("清场前成功触发{target}次反制。", "测试目标：累计{target}次。")
            .Replace("反制次数 {current}/{target}", "测试进度 {current}/{target}")
            .Replace("波次 {current}/{total}", "测试波次 {current}/{total}")
            .Replace("反制次数不足{target}次", "测试未完成{target}次")
            .Replace("bubble.failed_title,哎呀，出错了,", "bubble.failed_title,测试失败标题,")
            .Replace("bubble.failed_body,无论出现什么问题，有可能是我们的错误，无法重试,", "bubble.failed_body,测试失败说明,");
        Node2D? room = null; CanvasLayer? layer = null;
        try
        {
            Check(ChallengeTexts.TryReload(WriteScratch(modified), out error), "a scratch CSV can be validated and reloaded without touching project source");
            counter.NameTextKey = "name.Counters"; counter.TargetCount = 2;
            var fixture = await HUDRoom(counter); room = fixture.Room;
            var chest = GD.Load<PackedScene>("res://scenes/environments/reward_chest.tscn").Instantiate<RewardChest>();
            chest.Position = new Vector2(900, 900);
            var access = new ChallengeChestAccess { Name = "ChallengeAccess" }; chest.AddChild(access); room.AddChild(chest);
            var ready = access.DescribePreview(_player);
            Check(ready.Title == "测试反制标题" && ready.Description == "测试目标：累计2次。",
                "the ready chest bubble resolves its title and configured target from the CSV");
            _player.GlobalPosition = room.GetNode<Node2D>("BattleArena").GlobalPosition;
            layer = new CanvasLayer(); AddChild(layer);
            var hud = GD.Load<PackedScene>("res://scenes/ui/hud/ChallengeHUD.tscn").Instantiate<ChallengeHUD>();
            layer.AddChild(hud); hud.SetViewer(_player);
            Check(fixture.Challenge.StartChallenge(_player), "editing text leaves the real challenge start and wave configuration valid");
            fixture.Challenge.Run!.RecordCounter();
            await CompletionWait(() => hud.Visible, "the HUD still follows the running challenge");
            Check(hud.GetNode<Label>("Content/Title").Text == "测试反制标题"
                && hud.GetNode<Label>("Content/Wave").Text == "测试波次 1/1"
                && hud.GetNode<Label>("Content/Objectives/ObjectiveRow").Text == "测试进度 1/2",
                "changing one source table reaches the actual HUD name, wave and goal row");
            var preview = GD.Load<PackedScene>("res://scenes/tests/ChallengeHUDPreview.tscn").Instantiate<Control>();
            layer.AddChild(preview);
            Check(preview.GetNode<Label>("ChallengeHUD/Content/Wave").Text == "测试波次 1/3",
                "the F6 preview resolves the same edited CSV instead of stale scene example text");
            preview.QueueFree();
            fixture.Challenge.Run.CompleteWaves(0);
            Check(fixture.Challenge.Run.State == ChallengeState.Failed && fixture.Challenge.Run.FailureReason == "测试未完成2次",
                "failure wording changes without changing success criteria");
            var failed = access.DescribePreview(_player);
            Check(failed.Title == "测试失败标题" && failed.Reason == "测试失败说明" && !failed.ShowAction && failed.EmphasizeTitle,
                "failure bubbles retain their intended style while reading both strings from CSV");
            Check(!ChallengeTexts.TryReload(WriteScratch(modified + "name.Counters,duplicate,,bad\n"), out error)
                && error.Length > 0 && ChallengeTexts.Get("name.Counters") == "测试反制标题",
                "a rejected reload leaves the last valid catalog active");
        }
        finally
        {
            layer?.QueueFree(); room?.QueueFree();
            Check(ChallengeTexts.TryReload(out error) && ChallengeTexts.Get("name.Counters") == "反制挑战",
                "the default catalog is restored after isolated checks");
            await Frames(4);
        }
        var pack = new PckPacker();
        string packedPath = "res://.godot/challenge-check/packed-texts.csv";
        string packPath = "res://.godot/challenge-check/texts-check.pck";
        Check(pack.PckStart(ProjectSettings.GlobalizePath(packPath)) == Error.Ok
            && pack.AddFile(packedPath, ProjectSettings.GlobalizePath(ChallengeTexts.CsvPath)) == Error.Ok
            && pack.Flush() == Error.Ok && ProjectSettings.LoadResourcePack(packPath)
            && ChallengeTextCatalog.TryLoad(packedPath, out var packed, out _) && packed!.Count == 60,
            "raw CSV loading also works through Godot's packed virtual filesystem");
        using var presets = FileAccess.Open("res://export_presets.cfg", FileAccess.ModeFlags.Read);
        Check(presets.GetAsText().Contains("include_filter=\"data/challenge_texts.csv\""),
            "the export preset explicitly includes the runtime CSV source");
    }
}
