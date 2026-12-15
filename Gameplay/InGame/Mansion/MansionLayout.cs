using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 방 모듈을 정수 격자 위에 배치하는 계산입니다. 씬 오브젝트를 만들지 않고 결과만 돌려줍니다.
/// 고정된 홀의 문·아치(출입구) 뒤에 방을 붙이고, 그 방의 문 자리 뒤로 방을 이어 붙여 목표 개수까지 채운 뒤,
/// 마주 본 빈 문 자리를 이어 순환 동선을 만듭니다.
/// 홀의 서쪽과 동쪽, 1층과 2층은 문면의 간격이 격자와 맞지 않아 서로 다른 구역으로 나누며, 구역끼리는 홀을 통해서만 이어집니다.
/// 칸 좌표는 구역마다 따로 세고, x는 홀에서 멀어지는 방향, y는 구역 번호, z는 홀 벽을 따라가는 방향입니다.
/// </summary>
public static class MansionLayout
{
    public const float CellSize = 5f;

    /// <summary>
    /// 홀에서 구역으로 나가는 출입구입니다. 구역의 x=0 경계에서 Row번째 칸에 면합니다.
    /// </summary>
    public struct Opening
    {
        public int Region;
        public int Row;
        public bool IsArch;
    }

    public struct Placement
    {
        public int Template;
        /// <summary>회전한 뒤 방이 차지하는 칸의 최소 모서리입니다. y는 구역 번호입니다.</summary>
        public Vector3Int Origin;
        /// <summary>Y축 90도 회전 횟수입니다.</summary>
        public int Rotation;
        public int OpenMask;
        public int ArchMask;
    }

    /// <summary>
    /// 방과 방 사이에 새로 놓을 문입니다. 홀의 출입구에는 문이 이미 있으므로 포함하지 않습니다.
    /// </summary>
    public struct Door
    {
        public Vector3Int Cell;
        public MansionSide Side;
        /// <summary>이 문이 잇는 두 방의 번호입니다.</summary>
        public int RoomA;
        public int RoomB;
    }

    public sealed class Result
    {
        public readonly List<Placement> Rooms = new();
        public readonly List<Door> Doors = new();
        /// <summary>방과 방 사이를 문 대신 아치로 이은 자리입니다. 홀의 아치 출입구에는 이미 아치가 있으므로 포함하지 않습니다.</summary>
        public readonly List<Door> Arches = new();
        /// <summary>홀을 포함해 서로 다른 길로 돌아 나갈 수 있는 고리의 수입니다.</summary>
        public int LoopCount;
        /// <summary>문 대신 아치로 이은 연결의 수입니다. 홀의 아치 출입구도 셉니다.</summary>
        public int ArchCount;
        /// <summary>잠근 채로 놓을 문과 그 문 뒤의 막다른 방(보상을 채울 자리가 있는 방)의 번호입니다. 잠글 방이 없으면 -1입니다.</summary>
        public int LockedDoor = -1;
        public int LockedRoom = -1;
        public bool HasAllRequired;
        public bool HasAllOpenings;
        public int Seed;
        public int Attempts;
    }

    private readonly struct SlotKey : IEquatable<SlotKey>
    {
        public readonly Vector3Int Cell;
        public readonly MansionSide Side;

        public SlotKey(Vector3Int cell, MansionSide side)
        {
            Cell = cell;
            Side = side;
        }

        /// <summary>이 슬롯과 이어질 수 있는 이웃 칸의 슬롯입니다.</summary>
        public SlotKey Facing => new(Cell + Direction(Side), Rotate(Side, 2));

        public bool Equals(SlotKey other) => Cell == other.Cell && Side == other.Side;
        public override bool Equals(object obj) => obj is SlotKey other && Equals(other);
        public override int GetHashCode() => Cell.GetHashCode() * 4 + (int)Side;
    }

    /// <summary>
    /// 슬롯의 주인입니다. Room이 음수면 홀의 출입구이고 번호는 -1 - Room입니다.
    /// </summary>
    private readonly struct SlotOwner
    {
        public readonly int Room;
        public readonly int Slot;

        public SlotOwner(int room, int slot)
        {
            Room = room;
            Slot = slot;
        }
    }

    /// <summary>
    /// 배치를 계산합니다. 출입구나 필수 방이 빠지거나 방 수·고리 수가 목표에 못 미치거나 잠글 방이 없으면 다음 시드로 다시 계산하고,
    /// 시도 횟수 안에 목표를 채우지 못하면 가장 나은 배치를 돌려줍니다.
    /// requestTemplates는 전용 몬스터 방과 별개로 이번 배치에 최소 한 번은 들어가야 하는 방 종류이고,
    /// lockableTemplates는 잠긴 방의 보상을 채울 자리가 있어 잠글 수 있는 방 종류입니다.
    /// </summary>
    public static Result Build(
        IReadOnlyList<Opening> openings,
        IReadOnlyList<MansionRoom> templates,
        IReadOnlyList<int> requestTemplates,
        ICollection<int> lockableTemplates,
        int roomCount,
        int minLoops,
        int maxAttempts,
        int seed)
    {
        Result best = null;
        int attempts = 0;
        while (attempts < maxAttempts)
        {
            Result result = BuildOnce(openings, templates, requestTemplates, lockableTemplates, roomCount, seed + attempts);
            attempts++;
            if (best == null || Score(result) > Score(best))
            {
                best = result;
            }

            if (result.HasAllOpenings &&
                result.HasAllRequired &&
                result.Rooms.Count >= roomCount &&
                result.LoopCount >= minLoops &&
                result.LockedRoom >= 0)
            {
                break;
            }
        }

        best.Attempts = attempts;
        return best;
    }

    public static Vector3Int Direction(MansionSide side)
    {
        switch (side)
        {
            case MansionSide.North: return new Vector3Int(0, 0, 1);
            case MansionSide.East: return new Vector3Int(1, 0, 0);
            case MansionSide.South: return new Vector3Int(0, 0, -1);
            default: return new Vector3Int(-1, 0, 0);
        }
    }

    public static MansionSide Rotate(MansionSide side, int rotation)
    {
        return (MansionSide)(((int)side + rotation) % 4);
    }

    /// <summary>
    /// 회전한 방이 차지하는 칸 수입니다. x는 격자의 x 방향, y는 격자의 z 방향입니다.
    /// </summary>
    public static Vector2Int RotateSize(Vector2Int size, int rotation)
    {
        return rotation % 2 == 0 ? size : new Vector2Int(size.y, size.x);
    }

    /// <summary>
    /// 방 안의 칸 좌표를, 회전한 방이 차지하는 칸의 최소 모서리 기준 격자 좌표로 바꿉니다.
    /// </summary>
    public static Vector3Int RotateCell(Vector2Int cell, Vector2Int size, int rotation)
    {
        switch (rotation)
        {
            case 1: return new Vector3Int(cell.y, 0, size.x - 1 - cell.x);
            case 2: return new Vector3Int(size.x - 1 - cell.x, 0, size.y - 1 - cell.y);
            case 3: return new Vector3Int(size.y - 1 - cell.y, 0, cell.x);
            default: return new Vector3Int(cell.x, 0, cell.y);
        }
    }

    /// <summary>
    /// 회전한 방의 루트(피벗)가 놓일 격자 꼭짓점을, 차지하는 칸의 최소 모서리 기준으로 돌려줍니다.
    /// </summary>
    public static Vector3Int PivotOffset(Vector2Int size, int rotation)
    {
        switch (rotation)
        {
            case 1: return new Vector3Int(0, 0, size.x);
            case 2: return new Vector3Int(size.x, 0, size.y);
            case 3: return new Vector3Int(size.y, 0, 0);
            default: return Vector3Int.zero;
        }
    }

    private static long Score(Result result)
    {
        return (result.HasAllOpenings && result.HasAllRequired ? 1_000_000L : 0L) +
               result.Rooms.Count * 1_000L +
               (result.LockedRoom >= 0 ? 500L : 0L) +
               result.LoopCount;
    }

    private static Result BuildOnce(
        IReadOnlyList<Opening> openings,
        IReadOnlyList<MansionRoom> templates,
        IReadOnlyList<int> requestTemplates,
        ICollection<int> lockableTemplates,
        int roomCount,
        int seed)
    {
        System.Random random = new(seed);
        Result result = new() { Seed = seed };
        HashSet<Vector3Int> occupied = new();
        Dictionary<SlotKey, SlotOwner> openSlots = new();
        List<SlotKey> frontier = new();
        HashSet<long> linkedPairs = new();
        List<SlotKey> openingKeys = new();
        bool[] isOpeningFilled = new bool[openings.Count];
        int[] placedCounts = new int[templates.Count];
        int connectionCount = 0;

        for (int i = 0; i < openings.Count; i++)
        {
            // 출입구는 구역 경계 바로 안쪽(x = -1)에서 구역을 향해 열린 슬롯으로 다룹니다.
            SlotKey key = new(
                new Vector3Int(-1, openings[i].Region, openings[i].Row),
                MansionSide.East);
            openingKeys.Add(key);
            openSlots[key] = new SlotOwner(-1 - i, 0);
            frontier.Add(key);
        }

        void Place(MansionRoom room, int template, Vector3Int origin, int rotation)
        {
            int roomIndex = result.Rooms.Count;
            Vector2Int rotatedSize = RotateSize(room.Size, rotation);
            for (int x = 0; x < rotatedSize.x; x++)
            {
                for (int z = 0; z < rotatedSize.y; z++)
                {
                    occupied.Add(origin + new Vector3Int(x, 0, z));
                }
            }

            for (int i = 0; i < room.Slots.Count; i++)
            {
                SlotKey key = ToKey(room, i, origin, rotation);
                openSlots[key] = new SlotOwner(roomIndex, i);
                frontier.Add(key);
            }

            result.Rooms.Add(new Placement
            {
                Template = template,
                Origin = origin,
                Rotation = rotation
            });
            placedCounts[template]++;
        }

        void MarkConnected(SlotOwner self, bool isArch)
        {
            if (self.Room < 0)
            {
                isOpeningFilled[-1 - self.Room] = true;
                return;
            }

            Placement placement = result.Rooms[self.Room];
            placement.OpenMask |= 1 << self.Slot;
            if (isArch)
            {
                placement.ArchMask |= 1 << self.Slot;
            }

            result.Rooms[self.Room] = placement;
        }

        // 한쪽이 홀이면 그 출입구가 아치인지로 정하고, 양쪽이 방이면 두 문 자리가 모두 아치를 허용할 때만 아치로 잇습니다.
        bool IsArchConnection(SlotOwner a, SlotOwner b)
        {
            if (a.Room < 0)
            {
                return openings[-1 - a.Room].IsArch;
            }

            if (b.Room < 0)
            {
                return openings[-1 - b.Room].IsArch;
            }

            return AllowsArch(a) && AllowsArch(b);
        }

        bool AllowsArch(SlotOwner owner)
        {
            return templates[result.Rooms[owner.Room].Template].Slots[owner.Slot].allowArch;
        }

        void Connect(SlotKey key)
        {
            SlotKey facing = key.Facing;
            SlotOwner a = openSlots[key];
            SlotOwner b = openSlots[facing];
            bool isArch = IsArchConnection(a, b);
            MarkConnected(a, isArch);
            MarkConnected(b, isArch);
            openSlots.Remove(key);
            openSlots.Remove(facing);
            frontier.Remove(key);
            frontier.Remove(facing);
            connectionCount++;
            if (isArch)
            {
                result.ArchCount++;
            }

            if (a.Room >= 0 && b.Room >= 0)
            {
                linkedPairs.Add(PairKey(a.Room, b.Room));
                Door connection = new()
                {
                    Cell = key.Cell,
                    Side = key.Side,
                    RoomA = a.Room,
                    RoomB = b.Room
                };

                // 아치로 이은 연결에는 문 대신 아치 문틀을 놓습니다.
                if (isArch)
                {
                    result.Arches.Add(connection);
                }
                else
                {
                    result.Doors.Add(connection);
                }
            }
        }

        bool TryPlaceAt(SlotKey target, int template)
        {
            MansionRoom room = templates[template];
            SlotKey needed = target.Facing;
            int bestScore = -1;
            Vector3Int bestOrigin = default;
            int bestRotation = 0;
            for (int rotation = 0; rotation < 4; rotation++)
            {
                Vector2Int rotatedSize = RotateSize(room.Size, rotation);
                for (int i = 0; i < room.Slots.Count; i++)
                {
                    MansionRoom.Slot slot = room.Slots[i];
                    if (Rotate(slot.side, rotation) != needed.Side)
                    {
                        continue;
                    }

                    Vector3Int origin = needed.Cell - RotateCell(slot.cell, room.Size, rotation);
                    // x가 음수인 칸은 홀이 차지하는 쪽입니다.
                    if (origin.x < 0 || !IsFree(occupied, origin, rotatedSize))
                    {
                        continue;
                    }

                    // 이미 놓인 방이나 홀의 빈 슬롯과 마주치는 슬롯이 많은 자리를 고르고, 같으면 무작위로 고릅니다.
                    int score = 0;
                    for (int other = 0; other < room.Slots.Count; other++)
                    {
                        if (other != i &&
                            openSlots.ContainsKey(ToKey(room, other, origin, rotation).Facing))
                        {
                            score++;
                        }
                    }

                    score = score * 1000 + random.Next(1000);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestOrigin = origin;
                        bestRotation = rotation;
                    }
                }
            }

            if (bestScore < 0)
            {
                return false;
            }

            Place(room, template, bestOrigin, bestRotation);
            Connect(target);
            return true;
        }

        // 방 종류 하나를 그때까지 열려 있는 자리 가운데 들어가는 곳에 놓습니다.
        bool TryPlaceAnywhere(int template)
        {
            List<SlotKey> targets = new(frontier);
            Shuffle(targets, random);
            foreach (SlotKey target in targets)
            {
                if (TryPlaceAt(target, template))
                {
                    return true;
                }
            }

            return false;
        }

        // 전용 몬스터 방은 정확히 한 번만 놓습니다. 의뢰에 필요한 방은 먼저 한 번 놓고 무작위 후보에도 남깁니다.
        List<int> required = new();
        List<int> optional = new();
        for (int i = 0; i < templates.Count; i++)
        {
            if (templates[i].IsRequired)
            {
                required.Add(i);
            }
            else if (templates[i].Weight > 0f)
            {
                optional.Add(i);
            }
        }

        foreach (int template in requestTemplates)
        {
            if (!required.Contains(template))
            {
                required.Add(template);
            }
        }

        // 필수 방은 그때까지 열려 있는 아무 자리에나 한 번씩 놓습니다.
        Shuffle(required, random);
        result.HasAllRequired = true;
        foreach (int template in required)
        {
            result.HasAllRequired &= TryPlaceAnywhere(template);
        }

        // 최대 개수에 닿지 않은 방 종류를 비중에 따른 무작위 순서로 돌려줍니다.
        List<int> PickOrder()
        {
            List<int> candidates = optional.FindAll(template =>
                templates[template].MaxCount == 0 ||
                placedCounts[template] < templates[template].MaxCount);
            ShuffleByWeight(candidates, templates, random);
            return candidates;
        }

        // 홀의 출입구는 항상 뚫려 있으므로 남은 출입구마다 방을 붙입니다. 자리가 정해져 있어 그 자리에 들어가는 방을 고릅니다.
        List<SlotKey> remainingOpenings = new(openingKeys);
        Shuffle(remainingOpenings, random);
        foreach (SlotKey opening in remainingOpenings)
        {
            if (!openSlots.ContainsKey(opening))
            {
                continue;
            }

            foreach (int template in PickOrder())
            {
                if (TryPlaceAt(opening, template))
                {
                    break;
                }
            }
        }

        // 나머지는 방 종류를 먼저 뽑고 그 방이 들어가는 자리를 찾습니다.
        // 자리를 먼저 고르면 큰 방이 좁은 자리에서 밀려나 비중보다 덜 나옵니다.
        bool isPlaced = true;
        while (result.Rooms.Count < roomCount && isPlaced)
        {
            isPlaced = false;
            foreach (int template in PickOrder())
            {
                if (TryPlaceAnywhere(template))
                {
                    isPlaced = true;
                    break;
                }
            }
        }

        // 마주 본 빈 슬롯을 이어 순환 동선을 만듭니다. 방 한 쌍에는 문을 하나만 내고, 홀의 출입구는 마주치면 항상 잇습니다.
        foreach (SlotKey key in new List<SlotKey>(openSlots.Keys))
        {
            if (!openSlots.TryGetValue(key, out SlotOwner owner) ||
                !openSlots.TryGetValue(key.Facing, out SlotOwner facingOwner))
            {
                continue;
            }

            bool involvesHall = owner.Room < 0 || facingOwner.Room < 0;
            if (!involvesHall && linkedPairs.Contains(PairKey(owner.Room, facingOwner.Room)))
            {
                continue;
            }

            Connect(key);
        }

        result.HasAllOpenings = Array.TrueForAll(isOpeningFilled, isFilled => isFilled);
        // 홀과 방을 점, 연결을 선으로 본 그래프에서 나무 구조보다 많은 연결 수가 고리의 수입니다.
        result.LoopCount = connectionCount - result.Rooms.Count;

        // 연결이 새로 놓는 문 하나뿐인 막다른 방 가운데 보상을 채울 자리가 있는 방 하나를 잠급니다. 몬스터가 갇히지 않게 전용 방은 뺍니다.
        List<(int Door, int Room)> lockable = new();
        for (int i = 0; i < result.Doors.Count; i++)
        {
            foreach (int room in new[] { result.Doors[i].RoomA, result.Doors[i].RoomB })
            {
                int template = result.Rooms[room].Template;
                int openMask = result.Rooms[room].OpenMask;
                if ((openMask & (openMask - 1)) == 0 &&
                    !templates[template].IsRequired &&
                    lockableTemplates.Contains(template))
                {
                    lockable.Add((i, room));
                }
            }
        }

        if (lockable.Count > 0)
        {
            (result.LockedDoor, result.LockedRoom) = lockable[random.Next(lockable.Count)];
        }

        return result;
    }

    private static SlotKey ToKey(MansionRoom room, int slotIndex, Vector3Int origin, int rotation)
    {
        MansionRoom.Slot slot = room.Slots[slotIndex];
        return new SlotKey(
            origin + RotateCell(slot.cell, room.Size, rotation),
            Rotate(slot.side, rotation));
    }

    private static bool IsFree(HashSet<Vector3Int> occupied, Vector3Int origin, Vector2Int size)
    {
        for (int x = 0; x < size.x; x++)
        {
            for (int z = 0; z < size.y; z++)
            {
                if (occupied.Contains(origin + new Vector3Int(x, 0, z)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static long PairKey(int roomA, int roomB)
    {
        return (long)Math.Min(roomA, roomB) * 100_000L + Math.Max(roomA, roomB);
    }

    /// <summary>
    /// 방 종류를 비중에 따른 무작위 순서로 섞습니다. 남은 후보 가운데 비중에 비례해 하나씩 뽑아 앞에서부터 채웁니다.
    /// </summary>
    private static void ShuffleByWeight(
        List<int> candidates,
        IReadOnlyList<MansionRoom> templates,
        System.Random random)
    {
        for (int i = 0; i < candidates.Count - 1; i++)
        {
            float total = 0f;
            for (int j = i; j < candidates.Count; j++)
            {
                total += templates[candidates[j]].Weight;
            }

            float pick = (float)random.NextDouble() * total;
            int chosen = candidates.Count - 1;
            for (int j = i; j < candidates.Count; j++)
            {
                pick -= templates[candidates[j]].Weight;
                if (pick < 0f)
                {
                    chosen = j;
                    break;
                }
            }

            (candidates[i], candidates[chosen]) = (candidates[chosen], candidates[i]);
        }
    }

    private static void Shuffle<T>(List<T> list, System.Random random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
