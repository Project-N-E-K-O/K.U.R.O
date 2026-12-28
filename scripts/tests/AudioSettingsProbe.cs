using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Managers;
using Kuros.UI;

namespace Kuros.Tests;

public partial class AudioProbe
{
    // RunAudioChecks 启动第二个进程，先验证启动时的混音，再打开设置界面。
    private async Task CheckSettings()
    {
        foreach (string bus in new[] { "Music", "SFX", "Voice", "UI", "Combat", "Ambience", "Companion" })
        {
            int index = AudioServer.GetBusIndex(bus);
            string parent = bus is "Music" or "SFX" or "Voice" ? "Master" : "SFX";
            int target = AudioServer.GetBusIndex(parent);
            Check(target >= 0 && index > target && AudioServer.GetBusSend(index).ToString() == parent,
                $"{bus} routes to {parent}");
        }

        void VerifyBus(string bus, int percent)
        {
            int index = AudioServer.GetBusIndex(bus);
            Check(AudioServer.IsBusMute(index) == (percent == 0) &&
                (percent == 0 || Mathf.IsEqualApprox(AudioServer.GetBusVolumeLinear(index), percent / 100f)),
                $"{bus} applies {percent}%");
        }

        void VerifySavedMix()
        {
            VerifyBus("Master", 72);
            VerifyBus("Music", 34);
            VerifyBus("SFX", 0);
            Check(Mathf.IsEqualApprox(GameSettingsManager.Instance.HoldThresholdSeconds, 0.55f),
                "audio edits preserve input preferences");
        }

        var scene = GD.Load<PackedScene>("res://scenes/ui/menus/SettingsMenu.tscn");
        SettingsMenu OpenMenu()
        {
            var menu = scene.Instantiate<SettingsMenu>();
            AddChild(menu);
            return menu;
        }

        bool reload = OS.GetCmdlineUserArgs().Contains("--audio-reload");
        if (!reload)
        {
            GameSettingsManager.Instance.SetHoldThresholdSeconds(0.55f);
            var menu = OpenMenu();
            menu.MasterVolumeSlider.Value = 0;
            VerifyBus("Master", 0);
            menu.MasterVolumeSlider.Value = 72;
            menu.MusicVolumeSlider.Value = 0;
            VerifyBus("Music", 0);
            menu.MusicVolumeSlider.Value = 34;
            menu.SFXVolumeSlider.Value = 61;
            VerifyBus("SFX", 61);
            menu.SFXVolumeSlider.Value = 0;
            menu.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        VerifySavedMix();
        var reopened = OpenMenu();
        Check(reopened.MasterVolumeSlider.Value == 72 && reopened.MusicVolumeSlider.Value == 34 &&
            reopened.SFXVolumeSlider.Value == 0, reload ? "settings survive restart" : "settings survive reopening");
        VerifySavedMix();
        if (reload)
        {
            reopened.MasterVolumeSlider.Value = 100;
            reopened.MusicVolumeSlider.Value = 100;
            reopened.SFXVolumeSlider.Value = 100;
            VerifyBus("Master", 100);
            VerifyBus("Music", 100);
            VerifyBus("SFX", 100);
            GameSettingsManager.Instance.SetHoldThresholdSeconds(0.35f);
        }
        reopened.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
