using System;
using Godot;

namespace Kuros.Fx;

/// <summary>只在入树时选一次笔触。负数使用随机种子，非负数可重现同一块地痕。</summary>
public partial class InkScorch : FadeInOutDestroy
{
    [Export(PropertyHint.Range, "-1,999999,1")] public int Seed { get; set; } = -1;
    [Export] public bool Persistent { get; set; }

    public override void _Ready()
    {
        if (Seed < 0) Seed = Random.Shared.Next(1_000_000);
        if (Material is ShaderMaterial template)
        {
            // 每个爆点只独享参数，仍共享 Shader 程序和干刷原画。
            var ink = (ShaderMaterial)template.Duplicate();
            ink.SetShaderParameter("seed", Seed);
            Material = ink;
        }

        if (Persistent) SetProcess(false);
        else base._Ready();
    }
}
