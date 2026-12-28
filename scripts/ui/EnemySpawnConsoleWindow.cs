using Godot;
using System;
using System.Collections.Generic;

namespace Kuros.UI
{
    /// <summary>
    /// 敌人生成配置。包含敌人数量和特殊选项。
    /// </summary>
    public class EnemySpawnConfig
    {
        public Dictionary<int, int> Requests { get; set; } = new();
        public bool DisableAI { get; set; }
        public bool Friendly { get; set; }
    }

    /// <summary>
    /// 敌人生成控制台弹窗。
    /// 显示可生成的敌人列表（名称 + 数量选择器），点击"确认生成"后通知控制台执行生成。
    /// </summary>
    public partial class EnemySpawnConsoleWindow : Control
    {
        [ExportCategory("UI References")]
        [Export] public Button? CloseButton { get; private set; }
        [Export] public Button? CancelButton { get; private set; }
        [Export] public Button? ConfirmButton { get; private set; }
        [Export] public VBoxContainer? EnemyListContainer { get; private set; }
        [Export] public CheckBox? DisableAICheckBox { get; private set; }
        [Export] public CheckBox? FriendlyCheckBox { get; private set; }
        [Export] public Label? ValidationLabel { get; private set; }
        [Export] public Button? KillAllEnemiesButton { get; private set; }

        [ExportCategory("Spawn Settings")]
        /// <summary>最大敌人生成总数（所有敌人的数量和不能超过此值，0表示无限制）。</summary>
        [Export(PropertyHint.Range, "0,1000,1")] public int MaxEnemyCount { get; set; } = 0;

        // UIManager 会复用同一个窗口，回调只属于当前打开它的控制台。
        private Node? _consoleOwner;
        private Action<EnemySpawnConfig>? _onConfirmed;
        private Action? _onClear;
        private Func<PackedScene, bool>? _supportsFriendly;
        private Kuros.Managers.PauseManager? _pause;
        private bool _isOpen = false;

        /// <summary>
        /// 获取窗口是否开启
        /// </summary>
        public bool IsOpen => _isOpen;

        private readonly List<(int Index, PackedScene Scene, SpinBox Count)> _rows = new();

        public override void _Ready()
        {
            base._Ready();
            ProcessMode = ProcessModeEnum.Always;
            if (CloseButton != null) CloseButton.Pressed += CloseWindow;
            if (CancelButton != null) CancelButton.Pressed += CloseWindow;
            if (ConfirmButton != null) ConfirmButton.Pressed += OnConfirmPressed;
            if (KillAllEnemiesButton != null) KillAllEnemiesButton.Pressed += OnClearPressed;
            if (FriendlyCheckBox != null) FriendlyCheckBox.Toggled += OnFriendlyToggled;
            Visible = false;
            SetProcessInput(false);
            SetProcessUnhandledInput(false);
            _isOpen = false;
        }

        public override void _Input(InputEvent @event)
        {
            // 检查窗口是否打开
            if (!Visible || !_isOpen) return;

            if (TryHandleCloseInput(@event, useAcceptEvent: true, useSetInputAsHandled: true))
            {
                return;
            }
        }

        public override void _GuiInput(InputEvent @event)
        {
            // 检查窗口是否打开
            if (!Visible || !_isOpen) return;

            if (TryHandleCloseInput(@event, useAcceptEvent: true, useSetInputAsHandled: false))
            {
                return;
            }
        }

        public override void _UnhandledInput(InputEvent @event)
        {
            // 检查窗口是否打开
            if (!Visible || !_isOpen) return;

            if (TryHandleCloseInput(@event, useAcceptEvent: false, useSetInputAsHandled: true))
            {
                return;
            }
        }

        /// <summary>
        /// 通过取消或返回动作关闭窗口。
        /// </summary>
        /// <param name="event">输入事件</param>
        /// <param name="useAcceptEvent">是否调用AcceptEvent</param>
        /// <param name="useSetInputAsHandled">是否调用SetInputAsHandled</param>
        /// <returns>如果输入被处理返回true，否则返回false</returns>
        private bool TryHandleCloseInput(InputEvent @event, bool useAcceptEvent, bool useSetInputAsHandled)
        {
            var itemPopup = Kuros.Managers.UIManager.Instance?.GetUI<ItemObtainedPopup>("ItemObtainedPopup");
            if (itemPopup != null && itemPopup.Visible)
            {
                return false;
            }

            if (@event.IsActionPressed("ui_cancel") || @event.IsActionPressed("Return"))
            {
                CloseWindow();
                if (useSetInputAsHandled) GetViewport().SetInputAsHandled();
                if (useAcceptEvent) AcceptEvent();
                return true;
            }
            return false;
        }

        // ── 公共接口 ──────────────────────────────────────────────

        /// <summary>
        /// 以给定的敌人场景列表填充列表并显示窗口。
        /// </summary>
        public void ShowWindow(List<PackedScene> scenes, Node owner, Action<EnemySpawnConfig> onConfirmed,
            Action onClear, Func<PackedScene, bool> supportsFriendly)
        {
            if (!IsInstanceValid(owner) || !owner.IsInsideTree() || owner.IsQueuedForDeletion()) return;
            if (_isOpen && _consoleOwner == owner) return;
            CloseWindow();

            _consoleOwner = owner;
            _consoleOwner.TreeExiting += CloseWindow;
            _onConfirmed = onConfirmed;
            _onClear = onClear;
            _supportsFriendly = supportsFriendly;
            FriendlyCheckBox?.SetPressedNoSignal(false);
            PopulateEnemyList(scenes);
            _isOpen = true;
            if (!ValidateSelection()) return;
            Visible = true;
            ProcessMode = ProcessModeEnum.Always;
            SetProcessInput(true);
            SetProcessUnhandledInput(true);
            _pause = Kuros.Managers.PauseManager.Instance;
            if (IsInstanceValid(_pause)) _pause!.PushPause();
        }

        public void CloseFor(Node owner)
        {
            if (_consoleOwner == owner) CloseWindow();
        }

        public override void _ExitTree()
        {
            CloseWindow();
            base._ExitTree();
        }

        /// <summary>
        /// 关闭窗口（不触发生成）。
        /// </summary>
        public void CloseWindow()
        {
            if (!_isOpen) return;

            _isOpen = false;
            if (IsInstanceValid(_consoleOwner)) _consoleOwner!.TreeExiting -= CloseWindow;
            _consoleOwner = null;
            _onConfirmed = null;
            _onClear = null;
            _supportsFriendly = null;
            _rows.Clear();
            if (IsInstanceValid(_pause)) _pause!.PopPause();
            _pause = null;
            Visible = false;
            SetProcessInput(false);
            SetProcessUnhandledInput(false);
        }

        // ── 列表填充 ──────────────────────────────────────────────

        private void PopulateEnemyList(List<PackedScene> scenes)
        {
            if (EnemyListContainer == null) return;

            // 清空旧行
            foreach (Node child in EnemyListContainer.GetChildren())
            {
                EnemyListContainer.RemoveChild(child);
                child.QueueFree();
            }

            if (scenes.Count == 0)
            {
                var emptyLabel = new Label();
                emptyLabel.Text = "暂无数据";
                emptyLabel.AddThemeFontSizeOverride("font_size", 16);
                emptyLabel.HorizontalAlignment = HorizontalAlignment.Center;
                EnemyListContainer.AddChild(emptyLabel);
                return;
            }

            for (int i = 0; i < scenes.Count; i++)
            {
                var scene = scenes[i];
                if (scene == null) continue;

                var row = BuildEnemyRow(scene, i);
                EnemyListContainer.AddChild(row);
            }
        }

        private HBoxContainer BuildEnemyRow(PackedScene scene, int index)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);

            // 序号
            var indexLabel = new Label();
            indexLabel.Text = $"{index + 1}.";
            indexLabel.CustomMinimumSize = new Vector2(28, 0);
            indexLabel.VerticalAlignment = VerticalAlignment.Center;
            indexLabel.AddThemeFontSizeOverride("font_size", 16);

            // 敌人名称
            var nameLabel = new Label();
            nameLabel.Text = GetEnemyDisplayName(scene);
            nameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            nameLabel.VerticalAlignment = VerticalAlignment.Center;
            nameLabel.AddThemeFontSizeOverride("font_size", 18);

            // 数量标签
            var countLabel = new Label();
            countLabel.Text = "数量";
            countLabel.VerticalAlignment = VerticalAlignment.Center;
            countLabel.AddThemeFontSizeOverride("font_size", 16);

            // 数量选择器
            var spinBox = new SpinBox();
            spinBox.MinValue = 0;
            spinBox.MaxValue = 99;
            spinBox.Value = 0;
            spinBox.Step = 1;
            spinBox.CustomArrowStep = 1;
            spinBox.AllowGreater = false;
            spinBox.AllowLesser = false;
            spinBox.CustomMinimumSize = new Vector2(110, 0);

            // 当SpinBox值改变时，检查总数是否超过最大值
            spinBox.ValueChanged += (value) => OnSpinBoxValueChanged(spinBox);

            row.AddChild(indexLabel);
            row.AddChild(nameLabel);
            row.AddChild(countLabel);
            row.AddChild(spinBox);

            _rows.Add((index, scene, spinBox));
            return row;
        }

        // ── 敌人数量限制 ────────────────────────────────────────

        /// <summary>
        /// 当任意SpinBox的值改变时，检查总数是否超过MaxEnemyCount。
        /// 如果超过，则将当前SpinBox的值限制为允许的最大值。
        /// </summary>
        private void OnSpinBoxValueChanged(SpinBox changedSpinBox)
        {
            if (!_isOpen) return;
            if (MaxEnemyCount > 0)
            {
                int total = 0;
                foreach (var row in _rows) total += (int)row.Count.Value;
                if (total > MaxEnemyCount)
                {
                    changedSpinBox.Value = Mathf.Max(0, (int)changedSpinBox.Value - (total - MaxEnemyCount));
                    return; // 回退值会再次触发 ValueChanged
                }
            }
            ValidateSelection();
        }

        private void OnFriendlyToggled(bool _) => ValidateSelection();

        private bool HasActiveOwner => IsInstanceValid(_consoleOwner) && _consoleOwner!.IsInsideTree()
            && !_consoleOwner.IsQueuedForDeletion();

        private bool ValidateSelection()
        {
            if (!_isOpen) return false;
            if (!HasActiveOwner)
            {
                CloseWindow();
                return false;
            }

            // 只查询数量为正的型号。切换友军或更改数量都保留已经填写的选择。
            var unsupported = new List<string>();
            if (FriendlyCheckBox?.ButtonPressed == true)
            {
                foreach (var row in _rows)
                {
                    if (row.Count.Value <= 0 || _supportsFriendly?.Invoke(row.Scene) == true) continue;
                    unsupported.Add(GetEnemyDisplayName(row.Scene));
                }
            }

            bool valid = unsupported.Count == 0;
            if (ValidationLabel != null)
            {
                ValidationLabel.Text = valid ? string.Empty
                    : $"{string.Join("、", unsupported)} 暂不支持作为友军。请将这些型号的数量改为 0，或取消勾选「友军」。";
                ValidationLabel.Visible = !valid;
            }
            if (ConfirmButton != null) ConfirmButton.Disabled = !valid;
            return valid;
        }

        // ── 确认生成 ──────────────────────────────────────────────

        private void OnConfirmPressed()
        {
            if (!ValidateSelection()) return;
            var config = new EnemySpawnConfig
            {
                DisableAI = DisableAICheckBox?.ButtonPressed ?? false,
                Friendly = FriendlyCheckBox?.ButtonPressed ?? false
            };
            int total = 0;
            foreach (var row in _rows)
            {
                int count = (int)row.Count.Value;
                if (count <= 0) continue;
                config.Requests[row.Index] = count;
                total += count;
            }

            if (MaxEnemyCount > 0 && total > MaxEnemyCount) return;
            var confirm = _onConfirmed;
            CloseWindow();
            if (total > 0) confirm?.Invoke(config);
        }

        private void OnClearPressed()
        {
            if (!_isOpen) return;
            if (HasActiveOwner)
                _onClear?.Invoke();
            else
                CloseWindow();
        }

        // ── 工具方法 ──────────────────────────────────────────────

        private static string GetEnemyDisplayName(PackedScene scene)
        {
            var path = scene.ResourcePath;
            if (string.IsNullOrEmpty(path))
            {
                if (!string.IsNullOrWhiteSpace(scene.ResourceName)) return scene.ResourceName;
                var state = scene.GetState();
                return state.GetNodeCount() > 0 ? state.GetNodeName(0).ToString() : "未命名型号";
            }
            var lastSlash = path.LastIndexOf('/');
            var fileName = lastSlash >= 0 ? path[(lastSlash + 1)..] : path;
            var dot = fileName.LastIndexOf('.');
            return dot >= 0 ? fileName[..dot] : fileName;
        }
    }
}
