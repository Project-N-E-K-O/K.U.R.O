using System;
using System.Collections.Generic;
using Godot;
using Kuros.Items.Pickups;
using Kuros.Scenes;
using Kuros.Systems.AI;

namespace Kuros.Companions
{
    /// <summary>
    /// Rule-based support brain for P2. Reads GameState and emits lightweight non-blocking hints.
    /// </summary>
    public partial class P2SupportBrain : Node
    {
        [ExportCategory("References")]
        [Export] public NodePath GameStateProviderPath { get; set; } = new("../GameStateProvider");
        [Export] public NodePath SupportExecutorPath { get; set; } = new("../AI_Executor");
        [Export] public NodePath SupportDecisionBridgePath { get; set; } = new("../AI_DecisionBridge");
        [Export] public NodePath AiDecisionBridgePath { get; set; } = new("../AiDecisionBridge");
        [Export] public P2CompanionController? Companion { get; set; }
        [Export] public NodePath DialogueControllerPath { get; set; } = new("../AI_Dialogue");

        [ExportCategory("AI Bridge")]
        [Export] public bool EnableAiDecisionBridge { get; set; } = false;
        [Export] public bool AiDecisionHasPriority { get; set; } = true;
        /// <summary>仅空闲时收集同房间内的金币，设为零关闭。</summary>
        [Export(PropertyHint.Range, "0,3000,10,or_greater")] public float CoinSearchRadius { get; set; } = 600f;
        [Export] public bool UseLiveAiDecisionSource { get; set; } = true;
        [Export] public bool RequestAiDecisionFromBridge { get; set; } = true;
        /// <summary>预取缓存：空闲时提前生成陪伴台词（零延迟弹出），瞬时信息不走此通道。</summary>
        [Export] public bool EnableAiPrefetch { get; set; } = true;
        /// <summary>AI 决策请求间隔（秒）：每 N 秒向 AiDecisionBridge 请求一次决策，避免频繁请求。</summary>
        [Export(PropertyHint.Range, "0.2,10,0.1")] public float AiRequestIntervalSeconds { get; set; } = 1.0f;
        [Export] public bool ConsumeOnlyFreshAiDecision { get; set; } = true;
        [Export(PropertyHint.MultilineText)] public string DebugAiSuggestionJson { get; set; } = string.Empty;

        [ExportCategory("AI Personality Chatter")]
        [Export] public bool EnableAiPersonalityChatter { get; set; } = true;
        [Export] public bool PersonalityChatterOnlyWhenSafe { get; set; } = false;
        [Export(PropertyHint.Range, "3,60,0.5")] public float PersonalityChatterMinIntervalSeconds { get; set; } = 14f;
        [Export(PropertyHint.Range, "0,1,0.01")] public float PersonalityChatterChance { get; set; } = 0.28f;
        [Export(PropertyHint.Range, "8,80,1")] public int PersonalityChatterMaxChars { get; set; } = 40;

        [ExportCategory("Timing")]
        [Export(PropertyHint.Range, "0.1,5,0.1")] public float EvaluateIntervalSeconds { get; set; } = 0.5f;
        [Export(PropertyHint.Range, "0.1,20,0.1")] public float GlobalHintCooldownSeconds { get; set; } = 2.2f;

        [ExportCategory("Rules")]
        [Export(PropertyHint.Range, "1,30,0.5")] public float QuietSceneReminderSeconds { get; set; } = 9f;
        /// <summary>AI 决策消费冷却（秒）：同一条 AI 决策映射执行的间隔。</summary>
        [Export(PropertyHint.Range, "0.2,10,0.1")] public float AiDecisionConsumeCooldownSeconds { get; set; } = 1.5f;

        private GameStateProvider? _gameStateProvider;
        private P2SupportExecutor? _supportExecutor;
        private P2SupportDecisionBridge? _decisionBridge;
        private AiDecisionBridge? _aiDecisionBridge;
        private P2DialogueController? _dialogue;
        private float _tickAccum;
        private ulong _globalNextHintAtMs;
        private ulong _nextAiRequestAtMs;
        private ulong _nextPersonalityChatterAtMs;
        private string _lastConsumedAiDecisionSignature = string.Empty;
        private readonly System.Collections.Generic.Queue<string> _personalitySignatureHistory = new();
        private const int PersonalitySignatureHistoryMax = 5; // 台词去重窗口：与最近 5 条签名不同才说
        private readonly Dictionary<string, ulong> _ruleCooldownUntilMs = new();
        private bool _playerDyingDialogueEmitted; // 死亡台词只说一次（场景重载自然重置）
        private int _lastAliveEnemyCount = -1; // 清场边沿检测：上次存活敌人数（-1 = 首帧不触发）
        private ulong _lastClearAtMs; // 最近一次清场时间戳（AI 回忆衔接窗口用）
        /// <summary>清场后此窗口内的预取请求强制走"记忆回顾"话题并注入清场上下文。</summary>
        private const ulong ClearContextWindowMs = 10_000;
        private const string ClearContextGuide =
            "你们刚刚清光了这一带的敌人，战斗刚结束。用同伴口吻回忆或点评刚才的战斗。" +
            "示例句式：\"刚才那几下漂亮！不过走廊尽头好像还有动静……\"";

        public ulong LastEvaluateAtMs { get; private set; }
        public string LastTriggeredRuleKey { get; private set; } = string.Empty;
        public string LastDecisionJson { get; private set; } = string.Empty;
        public string LastAiRejectReason { get; private set; } = string.Empty;
        public bool HasAiDecisionBridge => _aiDecisionBridge != null && IsInstanceValid(_aiDecisionBridge) && _aiDecisionBridge.IsInsideTree();
        public bool IsAiRequestInFlight => _aiDecisionBridge?.RequestInFlight == true;
        public string LastAiDecisionIntent => _aiDecisionBridge?.LastStructuredDecision?.Intent ?? string.Empty;
        public string LastAiDecisionUrgency => _aiDecisionBridge?.LastStructuredDecision?.Urgency ?? string.Empty;
        public string LastAiDecisionParseError => _aiDecisionBridge?.LastDecisionParseError ?? string.Empty;
        public string LastConsumedAiDecisionSignature => _lastConsumedAiDecisionSignature;
        public ulong TotalDecisionsEmitted { get; private set; }
        public ulong TotalDecisionsApplied { get; private set; }
        public ulong TotalDecisionsRejected { get; private set; }
        public ulong TotalFallbackHints { get; private set; }
        public ulong TotalAiMappedApplied { get; private set; }
        public ulong TotalPersonalityChatters { get; private set; }

        public override void _Ready()
        {
            // LLM 启用状态由玩家设置驱动（默认关 = P2 纯规则模式，不发 LLM 请求）；
            // P2.tscn 的 EnableAiDecisionBridge 仅作为进树初值，_Ready 时被设置覆盖
            ApplyAiEnabledFromSettings();
            var settings = Kuros.Managers.GameSettingsManager.Instance;
            if (settings != null)
            {
                settings.AiSettingsChanged += ApplyAiEnabledFromSettings;
            }
        }

        public override void _ExitTree()
        {
            var settings = Kuros.Managers.GameSettingsManager.Instance;
            if (settings != null)
            {
                settings.AiSettingsChanged -= ApplyAiEnabledFromSettings;
            }
            base._ExitTree();
        }

        /// <summary>从 GameSettingsManager 同步 AI 启用开关。</summary>
        private void ApplyAiEnabledFromSettings()
        {
            var settings = Kuros.Managers.GameSettingsManager.Instance;
            if (settings == null) return;
            EnableAiDecisionBridge = settings.AiEnabled;
        }

        public override void _Process(double delta)
        {
            ResolveDependencies();
            if (_gameStateProvider == null || _supportExecutor == null)
            {
                return;
            }

            _tickAccum += (float)delta;
            if (_tickAccum < Mathf.Max(0.1f, EvaluateIntervalSeconds))
            {
                return;
            }

            _tickAccum = 0f;
            if (Companion is { IsCompanionAvailable: false } || Companion?.Tasks is { BlocksSupport: true }
                || Kuros.Core.Interactions.WorldInteractionFocus.Suspended(this)) return;
            Evaluate(_gameStateProvider.CaptureGameState());
        }

        private void Evaluate(GameState state)
        {
            LastEvaluateAtMs = Time.GetTicksMsec();

            // 玩家死亡：最高优先级——抑制 LLM 桥、个性台词与全部支持规则，触发一次死亡台词
            // （规则路径 dtl 文本，不依赖 LLM；有/无 LLM 均正常工作）
            if (IsPlayerDying(state))
            {
                TryEmitPlayerDyingDialogue();
                return;
            }

            // 预取：缓存未满时空闲发起一次（节流/静默在 bridge 内部，不阻塞、不影响实时链路）
            PrefetchAiDecisionsIfNeeded();

            // Personality chatter runs on its own low-frequency gate and should not depend on rule branch returns.
            TryEmitPersonalityChatter(state);

            bool aiDecisionApplied = EnableAiDecisionBridge && TryEmitAiDecision(state);
            if (aiDecisionApplied && AiDecisionHasPriority)
            {
                return;
            }

            // 清场即时播报：存活敌人从 >0 变 0 的边沿（最后一个敌人进入死亡流程瞬间）
            DetectEnemyClear(state);

            if (state.PlayerMaxHp <= 0)
            {
                return;
            }

            if (TryFetchNearbyCoin()) return;

            if (state.AliveEnemyCount == 0)
            {
                TryEmitDecision(
                    ruleKey: "quiet_scene_pickup",
                    decision: SupportDecision.Hint(
                        // 无后缀 key：PushHint 会自动发现 dtl 中 quiet_scene_pickup_N 变体并随机
                        message: "quiet_scene_pickup",
                        sourceRule: "quiet_scene_pickup",
                        reason: "no alive enemies",
                        urgency: "low",
                        durationSeconds: 1.8f),
                    perRuleCooldownSeconds: QuietSceneReminderSeconds);
            }
        }

        private bool TryFetchNearbyCoin()
        {
            if (CoinSearchRadius <= 0 || Companion?.Tasks is not { Active: false } tasks
                || Companion.Player is not { } player || !tasks.CanCommand
                || !RoomScope2D.TryResolve(player, out var room)) return false;
            float best = CoinSearchRadius * CoinSearchRadius;
            Coin? nearest = null;
            foreach (var node in GetTree().GetNodesInGroup(Coin.CompanionPickupGroup))
            {
                if (node is not Coin coin || !tasks.CanTarget(coin, room)) continue;
                float distance = Companion.GlobalPosition.DistanceSquaredTo(coin.GlobalPosition);
                if (distance > best || player.GlobalPosition.DistanceSquaredTo(coin.GlobalPosition) >
                    CoinSearchRadius * CoinSearchRadius) continue;
                nearest = coin;
                best = distance;
            }
            return nearest != null && tasks.TryFetchCoin(nearest, room);
        }

        private bool TryEmitAiDecision(GameState state)
        {
            if (_decisionBridge == null)
            {
                LastAiRejectReason = "decision bridge not available";
                return false;
            }

            if (UseLiveAiDecisionSource)
            {
                RequestLiveAiDecisionIfNeeded();

                if (_aiDecisionBridge?.LastStructuredDecision?.IsValid == true)
                {
                    var live = _aiDecisionBridge.LastStructuredDecision;
                    string signature = BuildAiDecisionSignature(live);
                    if (ConsumeOnlyFreshAiDecision && signature == _lastConsumedAiDecisionSignature)
                    {
                        LastAiRejectReason = "ai decision unchanged";
                        return false;
                    }

                    if (!_decisionBridge.TryBuildDecisionFromAiDecision(live, out var mappedDecision, out string mapReject))
                    {
                        LastAiRejectReason = mapReject;
                        return false;
                    }

                    if (!_decisionBridge.TryValidateDecision(mappedDecision, state, out string liveValidateReject))
                    {
                        LastAiRejectReason = liveValidateReject;
                        return false;
                    }

                    LastAiRejectReason = string.Empty;
                    _lastConsumedAiDecisionSignature = signature;
                    TryEmitDecision("ai_bridge_live", mappedDecision, perRuleCooldownSeconds: AiDecisionConsumeCooldownSeconds);
                    return true;
                }
            }

            if (string.IsNullOrWhiteSpace(DebugAiSuggestionJson))
            {
                LastAiRejectReason = UseLiveAiDecisionSource ? "no valid live ai decision yet" : "empty ai suggestion json";
                return false;
            }

            if (!_decisionBridge.TryBuildDecisionFromJson(DebugAiSuggestionJson, out var aiDecision, out string parseReject))
            {
                LastAiRejectReason = parseReject;
                return false;
            }

            if (!_decisionBridge.TryValidateDecision(aiDecision, state, out string validateReject))
            {
                LastAiRejectReason = validateReject;
                return false;
            }

            LastAiRejectReason = string.Empty;
            TryEmitDecision("ai_bridge_debug", aiDecision, perRuleCooldownSeconds: AiDecisionConsumeCooldownSeconds);
            return true;
        }

        /// <summary>跟随模式倾向话题（记忆回顾/鼓励/吐槽）——TopicPool 0-based 索引。</summary>
        private static readonly int[] FollowPrefetchTopics = { 5, 6, 2 };
        /// <summary>自由游走倾向话题（环境氛围/武器评价/敌人外貌）——TopicPool 0-based 索引。</summary>
        private static readonly int[] FreeRoamPrefetchTopics = { 4, 3, 0 };

        /// <summary>预取缓存：缓存未满且无请求占用时发起一次（节流与静默失败在 bridge 内部）。
        /// 按 P2 移动模式限缩话题池——跟随偏回忆/鼓励，自由游走偏环境/评价。</summary>
        private void PrefetchAiDecisionsIfNeeded()
        {
            if (!EnableAiDecisionBridge || !EnableAiPrefetch || _aiDecisionBridge == null)
            {
                return;
            }

            if (_aiDecisionBridge.RequestInFlight
                || _aiDecisionBridge.PrefetchCount >= _aiDecisionBridge.PrefetchTargetCount)
            {
                return;
            }

            ulong now = Time.GetTicksMsec();
            if (_lastClearAtMs != 0 && now - _lastClearAtMs < ClearContextWindowMs)
            {
                // 清场后窗口内：强制"记忆回顾"话题 + 清场场景上下文（AI 补充清场感想）
                _ = _aiDecisionBridge.RequestPrefetchAsync(new[] { 5 }, ClearContextGuide);
                return;
            }

            bool followMode = IsCompanionFollowing();
            _ = _aiDecisionBridge.RequestPrefetchAsync(followMode ? FollowPrefetchTopics : FreeRoamPrefetchTopics);
        }

        /// <summary>P2 当前是否处于跟随模式（companions 组内 P2CompanionController）。</summary>
        private bool IsCompanionFollowing()
        {
            var controller = GetTree().GetFirstNodeInGroup("companions") as P2CompanionController;
            return controller != null && IsInstanceValid(controller) && controller.IsFollowingMode;
        }

        private void RequestLiveAiDecisionIfNeeded()
        {
            if (!RequestAiDecisionFromBridge || _aiDecisionBridge == null)
            {
                return;
            }

            ulong now = Time.GetTicksMsec();
            if (now < _nextAiRequestAtMs || _aiDecisionBridge.RequestInFlight)
            {
                return;
            }

            _ = _aiDecisionBridge.RequestDecisionAsync();
            _nextAiRequestAtMs = now + SecondsToMs(AiRequestIntervalSeconds);
        }

        private static string BuildAiDecisionSignature(AiDecision decision)
        {
            return string.Join("|", new[]
            {
                decision.Intent ?? string.Empty,
                decision.Target ?? string.Empty,
                decision.Urgency ?? string.Empty,
                decision.DurationSeconds.ToString("0.###"),
                decision.Reason ?? string.Empty
            });
        }

        private void TryEmitDecision(string ruleKey, SupportDecision decision, float perRuleCooldownSeconds)
        {
            ulong now = Time.GetTicksMsec();
            if (now < _globalNextHintAtMs)
            {
                return;
            }

            if (_ruleCooldownUntilMs.TryGetValue(ruleKey, out ulong untilMs) && now < untilMs)
            {
                return;
            }

            LastTriggeredRuleKey = ruleKey;
            LastDecisionJson = decision.ToJson(pretty: false);
            TotalDecisionsEmitted++;

            bool applied = _supportExecutor?.TryExecute(decision) == true;
            if (!applied && _supportExecutor != null)
            {
                TotalDecisionsRejected++;
                string fallbackMessage = BuildFallbackHint(ruleKey);
                // 兜底返回空串表示该场景无需提示（如玩家已有护盾），跳过兜底
                if (!string.IsNullOrWhiteSpace(fallbackMessage))
                {
                    var fallback = SupportDecision.Hint(
                        message: fallbackMessage,
                        sourceRule: $"{ruleKey}_fallback_hint",
                        reason: $"fallback because primary decision rejected: {_supportExecutor.LastRejectedReason}",
                        urgency: "medium",
                        durationSeconds: 1.8f);

                    LastTriggeredRuleKey = $"{ruleKey}_fallback_hint";
                    LastDecisionJson = fallback.ToJson(pretty: false);
                    TotalFallbackHints++;
                    bool fallbackApplied = _supportExecutor.TryExecute(fallback);
                    if (fallbackApplied)
                    {
                        TotalDecisionsApplied++;
                    }
                }
            }
            else if (applied)
            {
                TotalDecisionsApplied++;
                if (ruleKey.StartsWith("ai_bridge", System.StringComparison.Ordinal))
                {
                    TotalAiMappedApplied++;
                }
            }

            _globalNextHintAtMs = now + SecondsToMs(GlobalHintCooldownSeconds);
            _ruleCooldownUntilMs[ruleKey] = now + SecondsToMs(perRuleCooldownSeconds);
        }

        private void TryEmitPersonalityChatter(GameState state)
        {
            if (!EnableAiPersonalityChatter || _supportExecutor == null || _aiDecisionBridge == null)
            {
                return;
            }

            if (PersonalityChatterOnlyWhenSafe && state.AliveEnemyCount > 0)
            {
                return;
            }

            ulong now = Time.GetTicksMsec();
            if (now < _nextPersonalityChatterAtMs)
            {
                return;
            }

            if (GD.Randf() > Mathf.Clamp(PersonalityChatterChance, 0f, 1f))
            {
                _nextPersonalityChatterAtMs = now + SecondsToMs(PersonalityChatterMinIntervalSeconds * 0.5f);
                return;
            }

            // 预取缓存优先（零延迟台词）；缓存空则回退实时决策
            var decision = _aiDecisionBridge.TryDequeuePrefetch()
                ?? (_aiDecisionBridge.LastStructuredDecision.IsValid ? _aiDecisionBridge.LastStructuredDecision : null);
            if (decision == null)
            {
                return;
            }

            string sourceSignature = BuildAiDecisionSignature(decision);
            // 去重：与最近 N 条台词签名都不同才说（消除相同状态下的雷同）
            if (_personalitySignatureHistory.Contains(sourceSignature))
            {
                _nextPersonalityChatterAtMs = now + SecondsToMs(PersonalityChatterMinIntervalSeconds * 0.75f);
                return;
            }

            string text = BuildPersonalityText(decision);
            if (string.IsNullOrWhiteSpace(text))
            {
                _nextPersonalityChatterAtMs = now + SecondsToMs(PersonalityChatterMinIntervalSeconds * 0.5f);
                return;
            }

            var hint = SupportDecision.HintRaw(
                rawText: text,
                sourceRule: "ai_personality_chatter",
                reason: "ambient chatter from live ai decision",
                urgency: "low",
                durationSeconds: 2.4f,
                target: "player");

            if (_supportExecutor.TryExecute(hint))
            {
                // 记录签名到历史窗口（超出容量移除最旧）
                _personalitySignatureHistory.Enqueue(sourceSignature);
                while (_personalitySignatureHistory.Count > PersonalitySignatureHistoryMax)
                {
                    _personalitySignatureHistory.Dequeue();
                }
                TotalPersonalityChatters++;
            }

            _nextPersonalityChatterAtMs = now + SecondsToMs(PersonalityChatterMinIntervalSeconds);
        }

        /// <summary>个性台词：直接使用 LLM 生成的 reason——语气已由 AiDecisionBridge 的
        /// PersonaSystemPrompt（P2 人设 system 提示）引导，代码不再拼前缀。</summary>
        private string BuildPersonalityText(AiDecision decision)
        {
            string text = (decision.Reason ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            if (text.Length > Mathf.Max(8, PersonalityChatterMaxChars))
            {
                text = text[..Mathf.Max(8, PersonalityChatterMaxChars)] + "...";
            }

            return text;
        }

        /// <summary>生成兜底提示 key：按被拒规则选择对应文本；返回空串表示不触发兜底提示。
        /// enemy_too_close（护盾决策）在玩家已有护盾时返回空——有盾即无需告知"暂不可用"。</summary>
        private string BuildFallbackHint(string ruleKey)
        {
            if (ruleKey == "enemy_too_close")
            {
                // 玩家当前持有护盾：护盾决策被拒无需兜底提示（已有盾，不必提示"暂不可用"）
                if (_supportExecutor != null && _supportExecutor.GetActiveShieldPoints() > 0)
                {
                    return string.Empty;
                }

                return "fallback_enemy_close";
            }

            return "fallback_generic";
        }

        private void ResolveDependencies()
        {
            if (_gameStateProvider == null || !IsInstanceValid(_gameStateProvider) || !_gameStateProvider.IsInsideTree())
            {
                _gameStateProvider = GetNodeOrNull<GameStateProvider>(GameStateProviderPath)
                    ?? GetNodeOrNull<GameStateProvider>(NormalizeRelativePath(GameStateProviderPath))
                    ?? GetTree().GetFirstNodeInGroup("player")?.GetNodeOrNull<GameStateProvider>("GameStateProvider");
            }

            if (_supportExecutor == null || !IsInstanceValid(_supportExecutor) || !_supportExecutor.IsInsideTree())
            {
                _supportExecutor = GetNodeOrNull<P2SupportExecutor>(SupportExecutorPath)
                    ?? GetNodeOrNull<P2SupportExecutor>(NormalizeRelativePath(SupportExecutorPath));
            }

            if (_decisionBridge == null || !IsInstanceValid(_decisionBridge) || !_decisionBridge.IsInsideTree())
            {
                _decisionBridge = GetNodeOrNull<P2SupportDecisionBridge>(SupportDecisionBridgePath)
                    ?? GetNodeOrNull<P2SupportDecisionBridge>(NormalizeRelativePath(SupportDecisionBridgePath));
            }

            if (_aiDecisionBridge == null || !IsInstanceValid(_aiDecisionBridge) || !_aiDecisionBridge.IsInsideTree())
            {
                _aiDecisionBridge = GetNodeOrNull<AiDecisionBridge>(AiDecisionBridgePath)
                    ?? GetNodeOrNull<AiDecisionBridge>(NormalizeRelativePath(AiDecisionBridgePath));
            }

            if (_dialogue == null || !IsInstanceValid(_dialogue) || !_dialogue.IsInsideTree())
            {
                _dialogue = GetNodeOrNull<P2DialogueController>(DialogueControllerPath)
                    ?? GetNodeOrNull<P2DialogueController>(NormalizeRelativePath(DialogueControllerPath));
            }
        }

        /// <summary>清场即时播报：AliveEnemyCount 从 >0 边沿到 0 时触发一次（dtl enemies_cleared_N 随机变体）。
        /// GameStateProvider 已按 IsDeadOrDying 过滤——最后一个敌人进入 Dying 即视为清场（比死亡动画结束更早）。</summary>
        private void DetectEnemyClear(GameState state)
        {
            int count = state.AliveEnemyCount;
            bool clearedNow = _lastAliveEnemyCount > 0 && count == 0;
            _lastAliveEnemyCount = count;
            if (!clearedNow)
            {
                return;
            }

            // 记录清场时间戳：窗口内预取强制"记忆回顾"话题，让 LLM 补一段清场感想
            _lastClearAtMs = Time.GetTicksMsec();

            TryEmitDecision(
                ruleKey: "enemies_cleared",
                decision: SupportDecision.Hint(
                    message: "enemies_cleared",
                    sourceRule: "enemies_cleared",
                    reason: "last enemy defeated, arena cleared",
                    urgency: "low",
                    durationSeconds: 1.8f),
                perRuleCooldownSeconds: 6f);
        }

        /// <summary>玩家是否处于死亡流程（Dying/Dead 状态或血量为 0）。</summary>
        private static bool IsPlayerDying(GameState state)
        {
            if (state.PlayerHp <= 0)
            {
                return true;
            }

            string stateName = state.PlayerStateName ?? string.Empty;
            return stateName == "Dying" || stateName == "Dead";
        }

        /// <summary>死亡台词：规则路径 dtl 文本（player_dying_N 随机变体），整个死亡窗口只说一次。
        /// 不依赖 LLM——有/无 LLM 接入均正常触发。</summary>
        private void TryEmitPlayerDyingDialogue()
        {
            if (_playerDyingDialogueEmitted)
            {
                return;
            }

            _playerDyingDialogueEmitted = true;
            _dialogue?.Speak(P2DialogueEvent.PlayerDying);
        }

        private static ulong SecondsToMs(float seconds)
        {
            return (ulong)Mathf.RoundToInt(Mathf.Max(0f, seconds) * 1000f);
        }

        private static NodePath NormalizeRelativePath(NodePath path)
        {
            string text = path.ToString();
            if (string.IsNullOrWhiteSpace(text) || text.StartsWith("../", System.StringComparison.Ordinal))
            {
                return path;
            }

            return new NodePath($"../{text}");
        }
    }
}
