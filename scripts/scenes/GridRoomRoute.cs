using System;
using System.Collections.Generic;
using Godot;

namespace Kuros.Scenes;

internal static class GridRoomRoute
{
    private readonly record struct Visit(int Distance, int PathCount, Vector2I PreviousRoom);

    internal static bool TryFind(Vector2I begin, Vector2I end,
        IEnumerable<(Vector2I First, Vector2I Second)> passages, Func<Vector2I, Vector2I> getRoomId,
        out IReadOnlyList<Vector2I> route, out bool isUnique)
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
        var pending = new Queue<Vector2I>();
        pending.Enqueue(begin);
        while (pending.TryDequeue(out var room))
        {
            // BFS 取出终点前已经遍历完上一层，终点的最短路线数已确定。
            if (room == end) break;
            if (!neighbors.TryGetValue(room, out var adjacentRooms)) continue;

            Visit current = visits[room];
            int nextDistance = current.Distance + 1;
            foreach (var adjacentRoom in adjacentRooms)
            {
                if (!visits.TryGetValue(adjacentRoom, out var previousVisit))
                {
                    visits.Add(adjacentRoom, new Visit(nextDistance, current.PathCount, room));
                    pending.Enqueue(adjacentRoom);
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

        var orderedRooms = new Vector2I[arrival.Distance + 1];
        orderedRooms[^1] = end;
        for (int index = orderedRooms.Length - 2; index >= 0; index--)
            orderedRooms[index] = visits[orderedRooms[index + 1]].PreviousRoom;

        route = orderedRooms;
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
