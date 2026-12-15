using System;
using UnityEngine;

/// <summary>
/// [관전 HUD] 관전 중인 아군 한 명의 복제 상태를 HUD가 읽는 읽기 모델로 제공합니다.
/// 체력·스태미나·손 칸·선택 칸·가방은 모두 네트워크로 복제되고, 각 컴포넌트가 Render에서 바뀐 값을 알리므로
/// 관전자 클라이언트에서도 그대로 구독합니다.
/// 가방 스냅샷은 HUD가 가방 칸 아이콘에 쓰는 메고 있는지·열었는지만 채웁니다. 관전 중에는 가방 창을 띄우지 않으므로 칸 내용은 비워 둡니다.
/// </summary>
internal sealed class SpectatedPlayerAdapter :
    IPlayerStatusReadModel,
    IInventoryReadModel,
    IBackpackReadModel,
    IDisposable
{
    private readonly PlayerStatus status;
    private readonly PlayerInventory inventory;
    private readonly PlayerBackpack backpack;

    public SpectatedPlayerAdapter(Transform playerRoot)
    {
        status = playerRoot.GetComponent<PlayerStatus>();
        inventory = playerRoot.GetComponent<PlayerInventory>();
        backpack = playerRoot.GetComponent<PlayerBackpack>();

        status.StateChanged += HandleStatusChanged;
        inventory.StateChanged += HandleInventoryChanged;
        backpack.StateChanged += HandleBackpackChanged;

        StatusSnapshot = PlayerSnapshots.CreateStatus(status);
        InventorySnapshot = PlayerSnapshots.CreateInventory(inventory);
        BackpackSnapshot = CreateBackpackSnapshot();
    }

    public PlayerStatusSnapshot StatusSnapshot { get; private set; }
    public PlayerInventorySnapshot InventorySnapshot { get; private set; }
    public BackpackSnapshot BackpackSnapshot { get; private set; }

    public event Action<PlayerStatusSnapshot> StatusSnapshotChanged;
    public event Action<PlayerInventorySnapshot> InventorySnapshotChanged;
    public event Action<BackpackSnapshot> BackpackSnapshotChanged;

    public void Dispose()
    {
        // 대상이 이미 디스폰돼 파괴됐어도 C# 이벤트 해제는 안전하므로 Unity null 검사 없이 풉니다.
        status.StateChanged -= HandleStatusChanged;
        inventory.StateChanged -= HandleInventoryChanged;
        backpack.StateChanged -= HandleBackpackChanged;
    }

    private void HandleStatusChanged()
    {
        StatusSnapshot = PlayerSnapshots.CreateStatus(status);
        StatusSnapshotChanged?.Invoke(StatusSnapshot);
    }

    private void HandleInventoryChanged()
    {
        InventorySnapshot = PlayerSnapshots.CreateInventory(inventory);
        InventorySnapshotChanged?.Invoke(InventorySnapshot);
    }

    private void HandleBackpackChanged()
    {
        BackpackSnapshot = CreateBackpackSnapshot();
        BackpackSnapshotChanged?.Invoke(BackpackSnapshot);
    }

    private BackpackSnapshot CreateBackpackSnapshot()
    {
        return new BackpackSnapshot(
            null,
            null,
            backpack.TryGetStorage(out _),
            backpack.IsOpen);
    }
}
