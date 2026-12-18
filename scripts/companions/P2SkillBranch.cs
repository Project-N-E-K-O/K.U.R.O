using Godot;

namespace Kuros.Companions;

[GlobalClass]
public partial class P2SkillBranch : Resource
{
    [Export] public P2SupportSkillHandler? OverrideHandler { get; set; }
    [Export] public int Price { get; set; } = 3;
    [Export] public string Id { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = "";
    [Export] public string Title { get; set; } = "";
    [Export(PropertyHint.Range,"0.05,5,0.05")] public float CooldownScale { get; set; } = 1;
    [Export(PropertyHint.Range,"0.05,5,0.05")] public float RangeScale { get; set; } = 1;
    [Export(PropertyHint.Range,"0.05,5,0.05")] public float PowerScale { get; set; } = 1;
}
