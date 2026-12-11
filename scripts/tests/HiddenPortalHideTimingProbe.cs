using System.Threading.Tasks;
using Godot;
using Kuros.Environments;

public partial class HiddenPortalProbe
{
    private async Task DepartureHideTimingRules()
    {
        var f = await Create(); await PrepareDeparture(f); await Enter(f);
        var timeline = Pod(f.Source).Timeline;
        timeline.Pause(); timeline.Seek(.29, true); await Frame(); await Frame();
        Check(f.Player.Visible && f.Companion.Visible && f.Player.ProcessMode == ProcessModeEnum.Disabled
            && f.Companion.ProcessMode == ProcessModeEnum.Disabled && f.Transfers == 0,
            "at down 0.29s player and companion remain visible with input frozen and no transfer");
        await ToSignal(GetTree().CreateTimer(.35), SceneTreeTimer.SignalName.Timeout);
        Check(f.Player.Visible && f.Companion.Visible && f.Transfers == 0,
            "paused animation before the threshold cannot hide travelers on a wall-clock timer");
        timeline.Play("down"); timeline.SpeedScale = 0; timeline.Seek(.3, true); await Frame(); await Frame();
        Check(!f.Player.Visible && !f.Companion.Visible && f.Transfers == 0,
            "after down 0.3s both travelers hide but position has not transferred");
        timeline.SpeedScale = 1; timeline.Advance(2);
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalRising, "end of down commits the delayed-hidden transfer");
        Check(f.Transfers == 1 && f.CommittedWhileHidden, "transfer commits once only after the travelers hide");
        await CompleteArrival(f, true); f.Root.Free(); await Frame();

        foreach (bool afterHide in new[] { false, true })
        {
            f = await Create(false); await PrepareDeparture(f); await Enter(f);
            timeline = Pod(f.Source).Timeline; timeline.SpeedScale = 0; timeline.Seek(afterHide ? .31 : .1, true);
            await Frame(); await Frame();
            Check(f.Player.Visible == !afterHide && !f.Companion.Visible,
                "delay preserves an originally hidden companion before and after the hide point");
            f.Target.QueueFree();
            await Until(() => !f.Cutscene.IsPlaying, "deletion during door closing cancels the transfer");
            Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Companion.Visible
                && f.Companion.ProcessMode == ProcessModeEnum.Always && f.Transfers == 0,
                "cancellation on either side of 0.3s restores original visibility and control");
            f.Root.Free(); await Frame();
        }

        foreach (float hideTime in new[] { 0f, 100f })
        {
            f = await Create(); f.Source.DepartureHideTime = hideTime;
            await PrepareDeparture(f); await CommitArrival(f);
            Check(f.Transfers == 1 && f.CommittedWhileHidden,
                "zero delay and delay beyond clip length still hide before committing");
            await CompleteArrival(f, true); f.Root.Free(); await Frame();
        }

        f = await Create(); await PrepareDeparture(f); await Enter(f);
        Pod(f.Source).Timeline.Stop(); await Frame(); await Frame();
        Check(f.Player.Visible && f.Companion.Visible && f.Cutscene.IsPlaying,
            "stopping down before the hide point does not hide travelers prematurely");
        await Until(() => !f.Cutscene.IsPlaying, "stopped door-closing animation times out safely");
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && f.Companion.Visible
            && f.Companion.ProcessMode == ProcessModeEnum.Always && f.Transfers == 0 && !f.Source.IsTransferring,
            "stopped departure animation restores control without transferring or leaving travelers hidden");
        f.Root.Free(); await Frame();
    }
}
