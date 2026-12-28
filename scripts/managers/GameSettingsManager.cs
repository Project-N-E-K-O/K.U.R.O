using Godot;
using System;
using System.Collections.Generic;

namespace Kuros.Managers
{
	/// <summary>
	/// 持久化游戏设置，在启动时应用窗口模式、音量和按键绑定。
	/// </summary>
	public partial class GameSettingsManager : Node
	{
		public static GameSettingsManager Instance { get; private set; } = null!;

		[Signal] public delegate void CrtEnabledChangedEventHandler(bool enabled);
		[Signal] public delegate void AudioSettingsChangedEventHandler();
		/// <summary>AI 助手 API 配置变化时触发（OllamaClient 订阅以即时应用）。</summary>
		[Signal] public delegate void AiSettingsChangedEventHandler();
		/// <summary>按键绑定变化时触发（改键 UI 刷新显示）。</summary>
		[Signal] public delegate void InputBindingsChangedEventHandler();

		private const string ConfigPath = "user://config/window_settings.cfg";
		private const string WindowSection = "Window";
		private const string CrtKey = "CrtEnabled";
		private const string AudioSection = "Audio";
		// 名称对应 default_bus_layout.tres 中可独立调节的总线，同名键存入用户配置。
		public enum AudioChannel { Master, Music, SFX }
		private readonly Dictionary<AudioChannel, float> _volumePercent = new();
		private const string AiSection = "AI";
		private const string AiProviderKey = "AiProvider";
		private const string AiEndpointKey = "AiEndpoint";
		private const string AiApiKeyKey = "AiApiKey";
		private const string AiModelKey = "AiModel";
		private const string AiEnabledKey = "AiEnabled";
		private const string InputSection = "Input";
		private const string HoldThresholdKey = "HoldThreshold";

		/// <summary>AI 提供商默认值（"openai_compat" = OpenAI 兼容协议，玩家场景主流是云 API；
		/// "anthropic" = Anthropic 原生协议（Claude）；开发用本地 Ollama 时切换为 "ollama" 并填本地地址）。</summary>
		public const string DefaultAiProvider = "openai_compat";
		/// <summary>端点/模型默认为空 = 未配置状态（玩家需自行填写自己的 API 配置；不回退开发默认值）。</summary>
		public const string DefaultAiEndpoint = "";
		public const string DefaultAiModel = "";

		private bool _crtEnabled = false;
		private string _aiProvider = DefaultAiProvider;
		private string _aiEndpoint = DefaultAiEndpoint;
		// 注意：ApiKey 明文存储于 user://config（单机 demo 可接受；联网发布时需自行加密）
		private string _aiApiKey = string.Empty;
		private string _aiModel = DefaultAiModel;
		private bool _aiEnabled = false;
		// 按键绑定：action → keycode int（正数=键盘 physical_keycode，负数=鼠标键）
		private readonly Dictionary<string, int> _inputBindings = new();
		// 长按触发标志：action → 是否通过长按触发（同键与其他动作形成长短按分流）
		private readonly Dictionary<string, bool> _longPressActions = new();
		private float _holdThresholdSeconds = 0.35f;

		public bool CrtEnabled => _crtEnabled;
		public string AiProvider => _aiProvider;
		public string AiEndpoint => _aiEndpoint;
		public string AiApiKey => _aiApiKey;
		public string AiModel => _aiModel;
		/// <summary>AI 助手是否启用（默认关——玩家未配置 API 时 P2 纯规则模式，不发 LLM 请求）。</summary>
		public bool AiEnabled => _aiEnabled;
		/// <summary>已自定义的按键绑定（action → keycode；未自定义的动作用 project.godot 默认）。</summary>
		public IReadOnlyDictionary<string, int> InputBindings => _inputBindings;
		/// <summary>长按触发标志（action → 是否长按触发；take_up 恒 true）。</summary>
		public IReadOnlyDictionary<string, bool> LongPressActions => _longPressActions;
		/// <summary>长按判定阈值（秒）：短按/长按（如拾取/放置）的分界时长。</summary>
		public float HoldThresholdSeconds => _holdThresholdSeconds;

		/// <summary>动作是否通过长按触发（配置优先，未配置时 place 默认长按——放置=长按，拾取=短按）。</summary>
		public bool IsActionLongPress(string action)
		{
			if (_longPressActions.TryGetValue(action, out bool lp)) return lp;
			return action == "place";
		}

		public override void _Ready()
		{
			if (Instance != null && Instance != this)
			{
				QueueFree();
				return;
			}

			// 低延迟 GC 模式：游戏运行时用更频繁的小回收替代偶发的大停顿，
			// 消除周期性 50~150ms 的 Gen1/Gen2 回收帧尖峰（代价是略高的整体 GC CPU 开销）。
			System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;

			Instance = this;
			EnsureConfigDirectoryExists();
			LoadSettings();
			ApplyAudioSettings();
			AudioServer.BusLayoutChanged += ApplyAudioSettings;
			ApplyDisplaySettings();
			GetWindow().SizeChanged += UpdateFullscreenRenderSize;
		}

		public override void _ExitTree()
		{
			if (Instance != this) return;
			GetWindow().SizeChanged -= UpdateFullscreenRenderSize;
			AudioServer.BusLayoutChanged -= ApplyAudioSettings;
			Instance = null!;
		}

		public float GetVolumePercent(AudioChannel channel) => _volumePercent.GetValueOrDefault(channel, 100f);

		public void SetVolumePercent(AudioChannel channel, float percent)
		{
			if (!Enum.IsDefined(channel) || !float.IsFinite(percent)) return;
			percent = Mathf.Clamp(percent, 0f, 100f);
			if (percent == GetVolumePercent(channel)) return;
			_volumePercent[channel] = percent;
			ApplyVolume(channel);
			SaveSettings();
			EmitSignal(SignalName.AudioSettingsChanged);
		}

		private void ApplyAudioSettings()
		{
			foreach (var channel in Enum.GetValues<AudioChannel>())
				ApplyVolume(channel);
		}

		private void ApplyVolume(AudioChannel channel)
		{
			int bus = AudioServer.GetBusIndex(channel.ToString());
			// 暂时缺少某条总线时保留用户设置，不能把该通道的静音误施加到 Master。
			if (bus < 0) return;
			float percent = GetVolumePercent(channel);
			if (percent > 0f) AudioServer.SetBusVolumeLinear(bus, percent / 100f);
			AudioServer.SetBusMute(bus, percent == 0f);
		}

		/// <summary>
		/// 确保配置目录存在
		/// </summary>
		private void EnsureConfigDirectoryExists()
		{
			var dirAccess = DirAccess.Open("user://");
			if (dirAccess == null)
			{
				GD.PrintErr("GameSettingsManager: 无法打开 user:// 目录");
				return;
			}

			if (!dirAccess.DirExists("config"))
			{
				var err = dirAccess.MakeDir("config");
				if (err != Error.Ok)
				{
					GD.PrintErr($"GameSettingsManager: 无法创建 config 目录，错误: {err}");
				}
				else
				{
					GD.Print("GameSettingsManager: 已创建 config 目录");
				}
			}
		}

		public void SetCrtEnabled(bool value)
		{
			if (_crtEnabled == value) return;
			_crtEnabled = value;
			SaveSettings();
			EmitSignal(SignalName.CrtEnabledChanged, _crtEnabled);
		}

		/// <summary>保存 AI 助手 API 配置（改内存 → 存 cfg → 广播 AiSettingsChanged 即时应用）。
		/// provider："ollama" / "openai_compat" / "anthropic"；端点/模型允许空值（未配置状态，玩家自行填写）。</summary>
		public void SetAiSettings(string provider, string endpoint, string apiKey, string model)
		{
			_aiProvider = string.IsNullOrWhiteSpace(provider) ? DefaultAiProvider : provider;
			_aiEndpoint = endpoint ?? string.Empty;
			_aiApiKey = apiKey ?? string.Empty;
			_aiModel = model ?? string.Empty;
			SaveSettings();
			EmitSignal(SignalName.AiSettingsChanged);
		}

		/// <summary>启用/停用 AI 助手（存 cfg + 广播 AiSettingsChanged）。</summary>
		public void SetAiEnabled(bool enabled)
		{
			if (_aiEnabled == enabled) return;
			_aiEnabled = enabled;
			SaveSettings();
			EmitSignal(SignalName.AiSettingsChanged);
		}

		/// <summary>设置动作是否长按触发：存 cfg + 广播 InputBindingsChanged（改键 UI/仲裁器刷新）。
		/// 同键多个动作时，勾选长按的动作在阈值时触发，同键其他动作短按触发（松开确认）。</summary>
		public void SetActionLongPress(string action, bool isLongPress)
		{
			if (action == "place")
			{
				_longPressActions[action] = true; // place 恒长按（放置=长按，与拾取短按同键时长短按分流）
				SaveSettings();
				EmitSignal(SignalName.InputBindingsChanged);
				return;
			}

			if (isLongPress)
			{
				_longPressActions[action] = true;
			}
			else
			{
				_longPressActions.Remove(action);
			}
			SaveSettings();
			EmitSignal(SignalName.InputBindingsChanged);
		}

		/// <summary>设置长按判定阈值（秒）：存 cfg + 广播 InputBindingsChanged（改键 UI 同步刷新）。</summary>
		public void SetHoldThresholdSeconds(float seconds)
		{
			_holdThresholdSeconds = Mathf.Clamp(seconds, 0.1f, 1f);
			SaveSettings();
			EmitSignal(SignalName.InputBindingsChanged);
		}

		/// <summary>获取动作当前绑定的键（自定义优先，否则回退 InputMap 默认首个键盘事件；无返回 0）。
		/// 物理键优先（与布局无关），但项目里部分动作只配了 keycode（如 cutscene_skip = Q，physical_keycode 为 0）
		/// ——此时回退读 Keycode，否则按键提示会显示成 "?"。</summary>
		public int GetActionKeycode(string action)
		{
			if (_inputBindings.TryGetValue(action, out int custom))
			{
				return custom;
			}

			foreach (var e in InputMap.ActionGetEvents(action))
			{
				if (e is InputEventKey keyEvent)
				{
					if (keyEvent.PhysicalKeycode != Key.None) return (int)keyEvent.PhysicalKeycode;
					if (keyEvent.Keycode != Key.None) return (int)keyEvent.Keycode;
				}
			}
			return 0;
		}

		/// <summary>鼠标按键中文名（-1 左键 / -2 右键 / -3 中键 / -4 X1 / -5 X2，其他回退数值）。</summary>
		private static string MouseButtonDisplayName(MouseButton button)
		{
			return button switch
			{
				MouseButton.Left => "鼠标左键",
				MouseButton.Right => "鼠标右键",
				MouseButton.Middle => "鼠标中键",
				_ => $"鼠标键{(int)button}"
			};
		}

		/// <summary>获取动作当前绑定键的显示名（键盘返回键名如 "E"；鼠标返回中文名；无绑定返回 "?"）。</summary>
		public string GetActionKeyDisplayName(string action)
		{
			int keycode = GetActionKeycode(action);
			if (keycode > 0) return OS.GetKeycodeString((Key)keycode);
			if (keycode < 0) return MouseButtonDisplayName((MouseButton)(-keycode));
			return "?";
		}

		/// <summary>把提示模板中的 {KEY} 占位符替换为动作当前绑定键（如 "[{KEY}] 交互" → "[F] 交互"）。
		/// 模板不含占位符时原样返回（可用于"加载中..."等无按键提示）。</summary>
		public string FormatActionPrompt(string template, string action)
		{
			return template.Replace("{KEY}", GetActionKeyDisplayName(action));
		}

		/// <summary>设置动作按键绑定：改内存 → InputMap 即时应用 → 存 cfg → 广播 InputBindingsChanged。
		/// keycode = physical_keycode int（0 表示重置回默认）。</summary>
		public void SetActionBinding(string action, int keycode)
		{
			if (!InputMap.HasAction(action)) return;

			if (keycode <= 0)
			{
				_inputBindings.Remove(action);
			}
			else
			{
				_inputBindings[action] = keycode;
			}
			ApplyActionBinding(action, keycode);
			SaveSettings();
			EmitSignal(SignalName.InputBindingsChanged);
		}

		/// <summary>把自定义绑定应用到 InputMap。keycode 语义：正数 = 键盘 physical_keycode；
		/// 负数 = 鼠标键（-1 左键 / -2 右键 / -3 中键 / -4+ 侧键）；0 = 清空自定义回退默认。
		/// 先擦除该动作全部事件再添加新事件（避免键盘/鼠标事件并存）。</summary>
		private static void ApplyActionBinding(string action, int keycode)
		{
			InputMap.ActionEraseEvents(action);

			if (keycode > 0)
			{
				InputMap.ActionAddEvent(action, new InputEventKey
				{
					PhysicalKeycode = (Key)keycode,
					Pressed = true
				});
			}
			else if (keycode < 0)
			{
				InputMap.ActionAddEvent(action, new InputEventMouseButton
				{
					ButtonIndex = (MouseButton)(-keycode),
					Pressed = true
				});
			}
		}

		private void LoadSettings()
		{
			var config = new ConfigFile();
			var result = config.Load(ConfigPath);

			if (result == Error.Ok)
			{
				LoadDisplaySettings(config);
				_crtEnabled = (bool)config.GetValue(WindowSection, CrtKey, false);
				foreach (var channel in Enum.GetValues<AudioChannel>())
				{
					var value = config.GetValue(AudioSection, channel.ToString(), 100f);
					if (value.VariantType is Variant.Type.Float or Variant.Type.Int && float.IsFinite(value.AsSingle()))
						_volumePercent[channel] = Mathf.Clamp(value.AsSingle(), 0f, 100f);
				}
				_aiProvider = (string)config.GetValue(AiSection, AiProviderKey, DefaultAiProvider);
				_aiEndpoint = (string)config.GetValue(AiSection, AiEndpointKey, DefaultAiEndpoint);
				_aiApiKey = (string)config.GetValue(AiSection, AiApiKeyKey, string.Empty);
				_aiModel = (string)config.GetValue(AiSection, AiModelKey, DefaultAiModel);
				_aiEnabled = (bool)config.GetValue(AiSection, AiEnabledKey, false);
				_holdThresholdSeconds = (float)config.GetValue(InputSection, HoldThresholdKey, 0.35f);

				// 加载按键绑定并即时应用（覆盖 project.godot 默认）
				if (config.HasSection(InputSection))
				{
					_inputBindings.Clear();
					_longPressActions.Clear();
					foreach (string action in config.GetSectionKeys(InputSection))
					{
						if (action.StartsWith("LP_", System.StringComparison.Ordinal))
						{
							bool lp = (bool)config.GetValue(InputSection, action, false);
							_longPressActions[action["LP_".Length..]] = lp;
							continue;
						}

						int keycode = (int)config.GetValue(InputSection, action, 0);
						if (InputMap.HasAction(action))
						{
							_inputBindings[action] = keycode;
							ApplyActionBinding(action, keycode);
						}
					}
				}
			}
			else
			{
				GD.PushWarning($"GameSettingsManager: 无法加载配置文件 ({ConfigPath})，使用默认窗口模式。错误: {result}");
				SaveSettings();
			}
		}

		private void SaveSettings()
		{
			var config = new ConfigFile();
			config.SetValue(WindowSection, "Mode", CurrentDisplayMode.ToString());
			config.SetValue(WindowSection, "ResolutionHeight", _preferredHeight);
			config.SetValue(WindowSection, CrtKey, _crtEnabled);
			foreach (var channel in Enum.GetValues<AudioChannel>())
				config.SetValue(AudioSection, channel.ToString(), GetVolumePercent(channel));
			config.SetValue(AiSection, AiProviderKey, _aiProvider);
			config.SetValue(AiSection, AiEndpointKey, _aiEndpoint);
			config.SetValue(AiSection, AiApiKeyKey, _aiApiKey);
			config.SetValue(AiSection, AiModelKey, _aiModel);
			config.SetValue(AiSection, AiEnabledKey, _aiEnabled);

			config.SetValue(InputSection, HoldThresholdKey, _holdThresholdSeconds);
			foreach (var pair in _inputBindings)
			{
				config.SetValue(InputSection, pair.Key, pair.Value);
			}
			foreach (var pair in _longPressActions)
			{
				config.SetValue(InputSection, $"LP_{pair.Key}", pair.Value);
			}

			var err = config.Save(ConfigPath);
			if (err != Error.Ok)
			{
				GD.PushWarning($"GameSettingsManager: 保存配置失败 ({err})，路径: {ConfigPath}");
			}
		}
	}
}
