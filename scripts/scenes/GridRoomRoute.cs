using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.Scenes;

internal static class GridRoomRoute
{
    private readonly record struct Visit(int Distance, int PathCount, Vector2I PreviousRoom);

    internal static bool TryFind(Vector2I begin, Vector2I end,
        IEnumerable<(Vector2I First, Vector2I Second)> passages, Func<Vector2I, Vector2I> getRoomId,
        out IReadOnlyList<Vector2I> route, out bool isUnique, Func<Vector2I, int>? getRoomCost = null)
    {
        var neighbors = new Dictionary<Vector2I, HashSet<Vector2I>>();
        foreach (var (first, second) in passages)
        {
            Vector2I firstRoom = getRoomId(first);
            Vector2I secondRoom = getRoomId(second);
            if (firstRoom == secondRoom) continue;

            AddNeighbor(firstRoom, secondRoom);
            AddNeighbor(secondRoom, firstRoom);
        }

        var visits = new Dictionary<Vector2I, Visit> { [begin] = new(0, 1, begin) };
        var pending = new PriorityQueue<Vector2I, int>();
        pending.Enqueue(begin, 0);
        while (pending.TryDequeue(out var room, out int distance))
        {
            if (visits[room].Distance != distance) continue;
            // 占两格的大房间权重为 2；正权重保证终点出队前已汇总所有最短路径。
            if (room == end) break;
            if (!neighbors.TryGetValue(room, out var adjacentRooms)) continue;

            Visit current = visits[room];
            foreach (var adjacentRoom in adjacentRooms)
            {
                int cost = getRoomCost?.Invoke(adjacentRoom) ?? 1;
                if (cost <= 0) throw new ArgumentOutOfRangeException(nameof(getRoomCost), "房间占格数须大于零。");
                int nextDistance = current.Distance + cost;
                if (!visits.TryGetValue(adjacentRoom, out var previousVisit) || nextDistance < previousVisit.Distance)
                {
                    visits[adjacentRoom] = new Visit(nextDistance, current.PathCount, room);
                    pending.Enqueue(adjacentRoom, nextDistance);
                }
                else if (previousVisit.Distance == nextDistance)
                {
                    // 只区分唯一与并列最短，计数保留到 2 即可。
                    visits[adjacentRoom] = previousVisit with
                    {
                        PathCount = Math.Min(2, previousVisit.PathCount + current.PathCount),
                    };
                }
            }
        }

        route = Array.Empty<Vector2I>();
        isUnique = false;
        if (!visits.TryGetValue(end, out var arrival)) return false;

        var orderedRooms = new List<Vector2I>();
        for (var room = end; ; room = visits[room].PreviousRoom)
        {
            orderedRooms.Add(room);
            if (room == begin) break;
        }
        orderedRooms.Reverse();
        route = orderedRooms.AsReadOnly();
        isUnique = arrival.PathCount == 1;
        return true;

        void AddNeighbor(Vector2I from, Vector2I to)
        {
            if (!neighbors.TryGetValue(from, out var connectedRooms))
                neighbors[from] = connectedRooms = new HashSet<Vector2I>();
            connectedRooms.Add(to);
        }
    }
}
