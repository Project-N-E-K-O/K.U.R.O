using System.Collections.Generic;
using Godot;
using Kuros.Utils;
using Kuros.Actors.Heroes;

namespace Kuros.Actors.Npc
{
	/// <summary>
	/// 使用 Dialogic 插件的 NPC 交互组件。
	/// 当玩家进入 Area2D 范围并按下交互键时启动 Dialogic Timeline。
	/// 玩家完全离开范围时，只结束本次交互启动的对白。
	/// </summary>
	public partial class DialogicInteraction : Node2D
	{
		/// <summary>动态提示使用的按键场景；留空时使用通用场景。</summary>
		[Export] public PackedScene? KeyHintScene { get; set; }
		/// <summary>
		/// 要播放的 Dialogic Timeline 路径
		/// 例如："res://dialogic/timeline/B_begin_timeline.dtl"
		/// 或直接填写名称："B_begin_timeline"
		/// </summary>
		[Export] public string TimelinePath { get; set; } = "";

		/// <summary>
		/// 对应的 Dialogic 角色资源路径（.dch 文件）
		/// 例如："res://dialogic/character/Enemy_Normal_guard2_B_begin_gate.dch"
		/// 填写后气泡对话框会跟随 BubbleAnchorPath 指定的节点位置显示
		/// 留空则气泡显示在默认位置
		/// </summary>
		[Export] public string CharacterPath { get; set; } = "";

		/// <summary>
		/// 气泡对话框跟随的锚点节点路径（默认为子节点 Marker2D）
		/// 需要配合 CharacterPath 一起使用
		/// </summary>
		[Export] public NodePath BubbleAnchorPath { get; set; } = "Marker2D";

		/// <summary>
		/// 交互提示文字（{KEY} 由当前 interact 绑定键替换）
		/// </summary>
		[Export] public string PromptText { get; set; } = "[{KEY}] 交互";   //留空时进入area2d范围自动触发对话

		/// <summary>
		/// 是否只触发一次（触发后禁用交互）
		/// </summary>
		[Export] public bool TriggerOnce { get; set; } = false;

		private Area2D? _area;
		private readonly HashSet<ulong> _contacts = new();
		private bool PlayerInRange => _contacts.Count > 0;
		private bool _hasTriggered = false;
		private Label? _promptLabel;
		private Kuros.Core.GameActor? _parentActor;
		private long _playback;
		private Node? _bridge;

		public override void _ExitTree()
		{
			_contacts.Clear();
			EndDialogue();

			// 清理 Area2D 信号
			if (_area != null)
			{
				try
				{
					_area.AreaEntered -= OnAreaEntered;
					_area.AreaExited -= OnAreaExited;
					_area.BodyEntered -= OnBodyEntered;
					_area.BodyExited -= OnBodyExited;
				}
				catch (System.Exception ex)
				{
					GD.PrintErr($"DialogicInteraction: 清理 Area2D 信号时出错：{ex.Message}");
				}
			}

			// 清理改键刷新订阅
			if (Kuros.Managers.GameSettingsManager.Instance != null)
				Kuros.Managers.GameSettingsManager.Instance.InputBindingsChanged -= OnInputBindingsChanged;
		}

		public override void _Ready()
		{
			_bridge = DialogicUtils.Bridge(this);
			_area = GetNodeOrNull<Area2D>("Area2D");
			if (_area == null)
			{
				GD.PrintErr("DialogicInteraction: 找不到 Area2D 子节点！");
				return;
			}

			// 缓存父 GameActor（通常是敌人）
			_parentActor = GetParent() as Kuros.Core.GameActor;

			_area.AreaEntered += OnAreaEntered;
			_area.AreaExited += OnAreaExited;
			_area.BodyEntered += OnBodyEntered;
			_area.BodyExited += OnBodyExited;

			CreatePromptLabel();
			UpdatePrompt();

			// 改键后实时刷新提示文本
			Kuros.Managers.GameSettingsManager.Instance.InputBindingsChanged += OnInputBindingsChanged;
		}

		public override void _Process(double delta)
		{
			if (_playback != 0 && _parentActor != null && _parentActor.IsDeadOrDying)
			{
				EndDialogue();
				QueueFree();
				return;
			}

			if (!string.IsNullOrEmpty(PromptText) && PlayerInRange && SamplePlayer.IsActionJustPressedGlobal("interact"))
			{
				StartDialogue();
			}
		}

		private void OnAreaEntered(Area2D area)
		{
			if (area.Name == "GrabArea" && area.GetParent()?.IsInGroup("player") == true)
				EnterRange(area);
		}

		private void OnAreaExited(Area2D area) => LeaveRange(area);

		private void OnBodyEntered(Node2D body)
		{
			if (body.IsInGroup("player"))
				EnterRange(body);
		}

		private void OnBodyExited(Node2D body) => LeaveRange(body);

		// 同一角色的 Body 和 Area 可能同时命中，只处理第一次进入和最后一次离开。
		private void EnterRange(Node2D contact)
		{
			if (!_contacts.Add(contact.GetInstanceId()) || _contacts.Count != 1)
				return;
			UpdatePrompt();
			if (string.IsNullOrEmpty(PromptText))
				StartDialogue();
		}

		private void LeaveRange(Node2D contact)
		{
			if (!_contacts.Remove(contact.GetInstanceId()) || PlayerInRange)
				return;
			UpdatePrompt();
			EndDialogue();
		}

		private void StartDialogue()
		{
			if (_playback != 0 || (TriggerOnce && _hasTriggered))
				return;
			if (string.IsNullOrWhiteSpace(TimelinePath) || !IsInstanceValid(_bridge))
			{
				GD.PushError("DialogicInteraction: 请检查 TimelinePath 和 DialogicBridge。");
				return;
			}

			var anchor = BubbleAnchorPath.IsEmpty ? null : GetNodeOrNull(BubbleAnchorPath);
			_playback = DialogicUtils.Play(_bridge!, TimelinePath, character: CharacterPath, anchor: anchor,
				finished: new Callable(this, MethodName.OnPlaybackFinished));
			if (_playback == 0) return;
			_hasTriggered = true;
			UpdatePrompt();
		}

		private void EndDialogue()
		{
			if (_playback == 0) return;
			DialogicUtils.RequestEnd(_bridge, _playback);
			_playback = 0;
		}

		private void OnPlaybackFinished(bool interrupted)
		{
			_playback = 0;
			if (!IsInsideTree() || IsQueuedForDeletion()) return;
			if (TriggerOnce && IsInstanceValid(_area))
				_area!.SetDeferred(Area2D.PropertyName.Monitoring, false);
			UpdatePrompt();
		}

		/// <summary>用当前 interact 绑定键格式化提示文本（模板中的 {KEY} 占位符）。</summary>
		private string FormatPromptText()
		{
			return Kuros.Managers.GameSettingsManager.Instance?.FormatActionPrompt(PromptText, "interact") ?? PromptText;
		}

		private void OnInputBindingsChanged()
		{
			if (_promptLabel != null && GodotObject.IsInstanceValid(_promptLabel))
				_promptLabel.Text = FormatPromptText();
		}

		private void CreatePromptLabel()
		{
			_promptLabel = new Label();
			_promptLabel.Text = FormatPromptText();
			_promptLabel.HorizontalAlignment = HorizontalAlignment.Center;
			_promptLabel.Visible = false;
			_promptLabel.Position = new Vector2(-60, -90);
			_promptLabel.AddThemeFontSizeOverride("font_size", 24);
			AddChild(_promptLabel);
            Kuros.UI.KeyHintPresenter.Attach(_promptLabel, actionName: "interact", hintScene: KeyHintScene);
		}

		private void UpdatePrompt()
		{
			if (_promptLabel == null) return;
			bool canInteract = PlayerInRange && !(TriggerOnce && _hasTriggered);
			_promptLabel.Visible = canInteract;
		}
	}
}
