#if TOOLS
using Godot;
using Kuros.Scenes;
using Kuros.Systems.Stage;

[Tool]
public partial class GridRoomWallPreviewPlugin : EditorPlugin
{
    private GridRoomWallPreview? _preview;
    private bool _queued;

    public override void _EnterTree()
    {
        SceneChanged += OnSceneChanged;
        // 冷启动直接打开首个房间时，编辑器可能只把根节点挂入 2D 视口。
        EditorInterface.Singleton.GetEditorViewport2D().ChildEnteredTree += OnSceneChanged;
        SceneSaved += OnSceneSaved;
        ResourceSaved += OnResourceSaved;
        EditorInterface.Singleton.GetInspector().PropertyEdited += OnEdited;
        ScheduleRefresh();
    }

    public override void _ExitTree()
    {
        SceneChanged -= OnSceneChanged;
        EditorInterface.Singleton.GetEditorViewport2D().ChildEnteredTree -= OnSceneChanged;
        SceneSaved -= OnSceneSaved;
        ResourceSaved -= OnResourceSaved;
        EditorInterface.Singleton.GetInspector().PropertyEdited -= OnEdited;
        ClearPreview();
    }

    private void OnSceneChanged(Node scene)
    {
        // 切回已打开的标签时，第二个信号可能晚于第一次延迟刷新。
        if (scene != GetTree().EditedSceneRoot || (IsInstanceValid(_preview) && _preview!.GetParent() == scene)) return;
        ScheduleRefresh();
    }

    private void OnSceneSaved(string path) => ScheduleRefresh();
    private void OnResourceSaved(Resource resource)
    {
        if (resource is GridWallVisual or GridFloorWallSet or GridFloorConfig or RoomCatalog)
            ScheduleRefresh();
    }

    private void OnEdited(string property)
    {
        // 撤销时 Inspector 可能已选中了家具或锚点，按变更的属性判断。
        if (property == nameof(GridRoomContent.Footprint) || property.StartsWith(nameof(GridRoomContent.WallVisuals)) ||
            EditorInterface.Singleton.GetInspector().GetEditedObject() is GridWallVisual or GridFloorWallSet or GridFloorConfig)
            ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (_queued) return;
        _queued = true;
        Callable.From(Refresh).CallDeferred();
    }

    private void Refresh()
    {
        _queued = false;
        if (!IsInsideTree()) return;
        ClearPreview();
        _preview = GridRoomWallPreview.Attach(GetTree().EditedSceneRoot);
    }

    private void ClearPreview()
    {
        if (IsInstanceValid(_preview)) _preview!.Free();
        _preview = null;
    }
}
#endif
