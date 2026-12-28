using Godot;
using Kuros.Items;

namespace Kuros.UI;

/// <summary>投掷 HUD 只保存原图的可见矩形，避免举起家具时从显存取回整张大图。</summary>
[Tool, GlobalClass]
public partial class ThrowIconBounds : Resource
{
    [Export] public Godot.Collections.Dictionary<string, Rect2I> Regions { get; set; } = new();

    public Rect2 GetBounds(Texture2D icon)
    {
        var path = icon.ResourcePath;
        if (Regions.TryGetValue(path, out var rect) && rect.HasArea()) return rect;

        // 新增的家具未预计算时，首次使用才读取。无路径的动态贴图不共用缓存。
        using var image = icon.GetImage();
        if (image != null && !image.IsEmpty() && (!image.IsCompressed() || image.Decompress() == Error.Ok))
            rect = image.GetUsedRect();
        if (!rect.HasArea()) return new Rect2(Vector2.Zero, icon.GetSize());
        if (path.Length > 0) Regions[path] = rect;
        return rect;
    }

#if TOOLS
    [ExportToolButton("重新计算家具图标范围")]
    public Callable RefreshBounds => Callable.From(Rebuild);

    public void Rebuild()
    {
        const string directory = "res://resources/items/";
        var regions = new Godot.Collections.Dictionary<string, Rect2I>();
        foreach (string file in DirAccess.GetFilesAt(directory))
        {
            if (!file.EndsWith(".tres") || ResourceLoader.Load(directory + file) is not ItemDefinition
                { IsFurniture: true, Icon: CompressedTexture2D icon }) continue;
            var path = icon.ResourcePath;
            if (regions.ContainsKey(path)) continue;
            using var image = Image.LoadFromFile(path);
            if (image == null || image.IsEmpty()) continue;
            var rect = image.GetUsedRect();
            if (rect.HasArea()) regions[path] = rect;
        }
        Regions = regions;
        EmitChanged();
        GD.Print($"[ThrowCore] 已计算 {regions.Count} 张家具图标的可见范围");
    }
#endif
}
