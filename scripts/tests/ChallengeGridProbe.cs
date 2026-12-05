using System;
using System.Linq;
using Godot;
using Kuros.Controllers;
using Kuros.Fx;
using Kuros.Scenes;
using Kuros.Systems.Challenges;

/// <summary>直接运行真实Stage_test生成流程，只检查装配结果，不替换房间坐标或生成算法。</summary>
public partial class ChallengeGridProbe : StageTest
{
    public override void _EnterTree()
    {
        if(GetNodeOrNull<EnemyStageWarmer>("/root/EnemyStageWarmer") is {} e) e.EnemySceneDirs=new();
        if(GetNodeOrNull<ParticleEffectWarmer>("/root/ParticleEffectWarmer") is {} p) p.ScenesToWarm=new();
    }
    public override async void _Ready()
    {
        base._Ready();
        try
        {
            ChallengeRoomController[] rooms=Array.Empty<ChallengeRoomController>();
            for(int i=0;i<150;i++)
            {
                await ToSignal(GetTree().CreateTimer(.1),SceneTreeTimer.SignalName.Timeout);
                rooms=FindChildren("Challenge","",true,false).OfType<ChallengeRoomController>().ToArray();
                if(rooms.Length>0 && rooms.All(r=>r.Run!=null)) break;
            }
            if(rooms.Length==0 || rooms.Any(r=>r.Run==null)) throw new Exception("generated grid has missing or invalid challenge contents");
            if(rooms.Any(r=>r.CountFurniture()!=6 || r.GetParent().GetNode<WaveSpawnManager>("WaveSpawnManager").IsRunning))
                throw new Exception("grid changed furniture placement or automatically started a wave");
            GD.Print($"[ChallengeGridProbe] COMPLETE rooms={rooms.Length}, furniture preserved, all waves idle");
            GetTree().Quit();
        }
        catch(Exception error) { GD.PushError("[ChallengeGridProbe] FAIL "+error);GetTree().Quit(1); }
    }
}
