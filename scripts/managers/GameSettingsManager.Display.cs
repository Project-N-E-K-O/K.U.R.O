using Godot;
using System;
using System.Collections.Generic;

namespace Kuros.Managers
{
	public partial class GameSettingsManager
	{
		public enum DisplayMode { Windowed, Borderless, Fullscreen }

		[Signal] public delegate void DisplaySettingsChangedEventHandler();

		// 所有档位保持与项目画布一致的 16:9 比例。配置存高度，不依赖下拉列表顺序。
		private static readonly int[] Heights = { 540, 720, 900, 1080, 1296, 1440, 1800, 2160 };
		private const int DefaultHeight = 1080;
		private int _preferredHeight = DefaultHeight;
		public DisplayMode CurrentDisplayMode { get; private set; } = DisplayMode.Windowed;
		public Vector2I CurrentResolution { get; private set; } = SizeForHeight(DefaultHeight);

		private static Vector2I SizeForHeight(int height) => new(height * 16 / 9, height);

		private void LoadDisplaySettings(ConfigFile config)
		{
			// 兼容旧版把模式和分辨率合并在 Preset 里的存档。下次保存时写入新字段。
			string legacy = config.GetValue(WindowSection, "Preset", "").AsString();
			var mode = config.GetValue(WindowSection, "Mode",
				legacy == "fullscreen_1080p" ? nameof(DisplayMode.Fullscreen) : nameof(DisplayMode.Windowed));
			var height = config.GetValue(WindowSection, "ResolutionHeight", legacy == "window_720p" ? 720 : DefaultHeight);
			if (Enum.TryParse<DisplayMode>(mode.AsString(), out var parsed) && Enum.IsDefined(parsed))
				CurrentDisplayMode = parsed;
			if (height.VariantType == Variant.Type.Int && Array.Exists(Heights, value => value == height.AsInt64()))
				_preferredHeight = height.AsInt32();
		}

		/// <summary>窗口要留出任务栏和系统边框。全屏使用整块显示器作为上限。</summary>
		public IEnumerable<Vector2I> AvailableResolutions()
		{
			var limit = SizeForHeight(Heights[^1]);
			if (DisplayServer.GetName() != "headless")
			{
				int screen = DisplayServer.WindowGetCurrentScreen();
				limit = CurrentDisplayMode == DisplayMode.Fullscreen
					? DisplayServer.ScreenGetSize(screen) : DisplayServer.ScreenGetUsableRect(screen).Size;
				if (CurrentDisplayMode == DisplayMode.Windowed)
					limit -= DisplayServer.WindowGetSizeWithDecorations() - DisplayServer.WindowGetSize();
			}

			foreach (int height in Heights)
			{
				var size = SizeForHeight(height);
				if (height != Heights[0] && (size.X > limit.X || size.Y > limit.Y)) yield break;
				yield return size;
			}
		}

		public void SetDisplayMode(DisplayMode mode)
		{
			if (!Enum.IsDefined(mode) || mode == CurrentDisplayMode) return;
			CurrentDisplayMode = mode;
			CommitDisplaySettings();
		}

		public void SetResolution(int height)
		{
			foreach (var size in AvailableResolutions())
			{
				if (height != size.Y) continue;
				_preferredHeight = height;
				CommitDisplaySettings();
				return;
			}
		}

		private void CommitDisplaySettings()
		{
			ApplyDisplaySettings();
			SaveSettings();
			EmitSignal(SignalName.DisplaySettingsChanged);
		}

		private void ApplyDisplaySettings()
		{
			var window = GetWindow();
			bool fullscreen = CurrentDisplayMode == DisplayMode.Fullscreen;
			bool headless = DisplayServer.GetName() == "headless";
			if (!headless)
			{
				// 退出全屏后才能恢复标题栏。无边框窗口仍是可选尺寸的普通窗口。
				var mode = fullscreen ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
				if (window.Mode != mode) window.Mode = mode;
				if (!fullscreen) window.Borderless = CurrentDisplayMode == DisplayMode.Borderless;
				window.ContentScaleMode = fullscreen ? Window.ContentScaleModeEnum.Viewport
					: Window.ContentScaleModeEnum.CanvasItems;
			}

			// 切回较小的工作区时只降低实际档位，保留玩家首选值，回到全屏时可以恢复。
			foreach (var size in AvailableResolutions())
			{
				if (size.Y > _preferredHeight) break;
				CurrentResolution = size;
			}
			if (headless) return;
			if (fullscreen)
			{
				UpdateFullscreenRenderSize();
				return;
			}

			if (window.Size != CurrentResolution) window.Size = CurrentResolution;
			var area = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
			var offset = window.Position - DisplayServer.WindowGetPositionWithDecorations();
			window.Position = area.Position + (area.Size - DisplayServer.WindowGetSizeWithDecorations()) / 2 + offset;
		}

		/// <summary>供按片元像素定位的遮罩和描边使用。窗口的 GetFinalTransform 包含最后一次放大到显示器的比例。</summary>
		public static Transform2D GetRenderTransform(Viewport viewport)
		{
			if (viewport is Window window && Instance is { CurrentDisplayMode: DisplayMode.Fullscreen } settings
				&& window == settings.GetWindow() && window.ContentScaleMode == Window.ContentScaleModeEnum.Viewport)
			{
				var scale = (Vector2)settings.CurrentResolution / window.ContentScaleSize;
				return window.GlobalCanvasTransform.Scaled(scale);
			}
			return viewport.GetFinalTransform();
		}

		private void UpdateFullscreenRenderSize()
		{
			if (CurrentDisplayMode != DisplayMode.Fullscreen || DisplayServer.GetName() == "headless") return;
			var window = GetWindow();
			if (window.Mode != Window.ModeEnum.Fullscreen || window.ContentScaleMode != Window.ContentScaleModeEnum.Viewport)
				return;

			// 保留根窗口的设计尺寸和输入映射。只缩放绘制目标，避免改变相机视野和控件锚点。
			// 窗口重建绘制目标（例如显示器变化）时也要重新应用这对参数。
			var rid = window.GetViewportRid();
			RenderingServer.ViewportSetSize(rid, CurrentResolution.X, CurrentResolution.Y);
			RenderingServer.ViewportSetGlobalCanvasTransform(rid, GetRenderTransform(window));
		}
	}
}
