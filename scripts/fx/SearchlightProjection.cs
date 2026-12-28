using Godot;

namespace Kuros.Fx;

[Tool, GlobalClass]
public partial class SearchlightProjection : InkProjection
{
    private bool _handDrawn = true;
    internal bool HandDrawn
    {
        get => _handDrawn;
        set => SetArea(ref _handDrawn, value);
    }

    protected override bool DrawStandardOutline => !HandDrawn || base.DrawStandardOutline;
    internal float OutlinePadding => DrawStandardOutline ? 7 : 4 * Mathf.Max(RingWidth, SideWidth) + 4;
}
