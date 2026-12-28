using System;
using System.Threading.Tasks;
using Godot;

namespace Kuros.Systems.Stage;

/// <summary>
/// Godot 4.5 Mono 可以在旧 C# 子资源的弱句柄失效、终结器还未执行时按路径重新取到它。
/// 仅冷加载前对齐已排队的终结器，同一轮 GC 的请求共用一次等待。这里不主动触发回收。
/// 入口均在主线程，后台任务只等待 CLR，不访问 Godot 对象。
/// </summary>
internal static class RoomSceneLoader
{
    private static long _collection;
    private static Task _pending = Task.CompletedTask;

    internal static PackedScene Load(string path)
    {
        // 持有缓存命中结果，避免检查后到再次按路径加载之间场景已被释放。
        if (ResourceLoader.GetCachedRef(path) is PackedScene cached) return cached;
        BeforeColdLoadAsync().GetAwaiter().GetResult();
        return ResourceLoader.Load<PackedScene>(path);
    }

    // 由首层预热及横版方案按序调用。每次冷读单独让出一帧，退树后不再发起读盘。
    internal static async Task<PackedScene?> LoadAsync(SceneTree tree, string path, Node? owner = null)
    {
        if (ResourceLoader.GetCachedRef(path) is PackedScene cached) return cached;
        await BeforeColdLoadAsync();
        if (!GodotObject.IsInstanceValid(tree)) return null;
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (owner != null && (!GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree() || owner.IsQueuedForDeletion()))
            return null;
        return Load(path);
    }

    private static Task BeforeColdLoadAsync()
    {
        var info = GC.GetGCMemoryInfo();
        if (info.Index != _collection && info.FinalizationPendingCount > 0)
        {
            _collection = info.Index;
            _pending = Task.Run(GC.WaitForPendingFinalizers);
        }
        return _pending;
    }
}
