using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 지금 쓸 수 있는 조작을 화면 오른쪽에 줄마다 키 아이콘과 함께 표시합니다.
/// 위에서부터 가방 열기, 내려놓기(가방 제외), 손에 든 아이템 정의의 조작 안내 순이며, 줄이 늘면 아래로 쌓입니다.
/// 맨손이면 가방 열기만 표시하고, 일반 조작 모드가 아니면 모두 숨깁니다.
/// 차량에 타면 아이템 안내 대신 운전석일 때만 경적 안내 한 줄을 표시하고, 다른 좌석이면 모두 숨깁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ControlGuideUI : MonoBehaviour
{
    [Tooltip("안내 한 줄의 프리팹입니다. 필요한 만큼 이 오브젝트 아래에 만들어 재사용합니다.")]
    [SerializeField] private ControlHintRow rowPrefab;

    [Tooltip("손에 무언가 들고 있을 때 가방 열기 아래, 아이템 조작 위에 표시할 내려놓기 안내입니다.")]
    [SerializeField] private ControlHint dropHint;

    [Tooltip("손에 든 것과 관계없이 맨 위에 표시할 가방 열기 안내입니다.")]
    [SerializeField] private ControlHint backpackHint;

    [Tooltip("[차량 경적] 운전석에 앉았을 때 표시할 경적 안내입니다. VehicleHorn이 탑승 중 아이템 사용 키(좌클릭)를 경적으로 받으므로 같은 UseItem 액션을 넣습니다.")]
    [SerializeField] private ControlHint vehicleHornHint;

    private readonly List<ControlHintRow> rows = new();
    private readonly List<ControlHint> hints = new();
    private IPlayerStatusReadModel statusReadModel;
    private IInventoryReadModel inventoryReadModel;
    private IInputModeService inputModes;
    // [차량 경적] 탑승했을 때 찾아 둔 씬의 차량들입니다. 내리면 비웁니다.
    private VehicleBoardingState[] boardedVehicles;
    // [차량 경적] 마지막으로 안내에 반영한 운전석 여부입니다.
    private bool isLocalDriver;

    public bool HasRequiredReferences => rowPrefab != null;

    private void Awake()
    {
        ShowRows(0);
    }

    private void Update()
    {
        // 운전자는 차량의 네트워크 상태라 상태 스냅샷 이벤트와 다른 때에 도착할 수 있어, 탑승 중에는 매 프레임 확인합니다.
        bool isDriver = ReadIsLocalDriver();
        if (isDriver != isLocalDriver)
        {
            isLocalDriver = isDriver;
            Refresh();
        }
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        statusReadModel = context.StatusReadModel;
        inventoryReadModel = context.InventoryReadModel;
        inputModes = context.InputModes;
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
        }

        if (inventoryReadModel != null)
        {
            inventoryReadModel.InventorySnapshotChanged += HandleInventoryChanged;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged += HandleModeChanged;
        }

        Refresh();
    }

    public void Unbind()
    {
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
        }

        if (inventoryReadModel != null)
        {
            inventoryReadModel.InventorySnapshotChanged -= HandleInventoryChanged;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged -= HandleModeChanged;
        }

        statusReadModel = null;
        inventoryReadModel = null;
        inputModes = null;
        boardedVehicles = null;
        isLocalDriver = false;
        ShowRows(0);
    }

    private void HandleStatusChanged(PlayerStatusSnapshot snapshot) => Refresh();
    private void HandleInventoryChanged(PlayerInventorySnapshot snapshot) => Refresh();
    private void HandleModeChanged(LocalInputMode mode) => Refresh();

    private void Refresh()
    {
        hints.Clear();
        isLocalDriver = ReadIsLocalDriver();
        bool isGameplay =
            inputModes != null &&
            inputModes.CurrentMode == LocalInputMode.Gameplay &&
            statusReadModel != null;
        if (isGameplay && statusReadModel.StatusSnapshot.IsBoarded)
        {
            // 탑승 중에는 아이템을 쓸 수 없어 아이템 안내를 숨기고, 운전석이면 같은 좌클릭으로 울리는 경적만 안내합니다.
            if (isLocalDriver)
            {
                hints.Add(vehicleHornHint);
            }
        }
        else if (isGameplay && inventoryReadModel != null)
        {
            // 늘 보이는 줄부터 위에 두어, 손에 드는 것이 바뀌어도 이미 있던 줄은 자리를 지키고 새 줄만 아래에 붙습니다.
            hints.Add(backpackHint);
            PlayerInventorySnapshot inventory = inventoryReadModel.InventorySnapshot;
            if (inventory.ActiveItem.IsValid)
            {
                // 가방은 항상 메고 있어 4번으로 앞에 들어도 내려놓을 수 없습니다.
                if (inventory.ActiveHotbarSlot != PlayerHotbarSlot.Backpack)
                {
                    hints.Add(dropHint);
                }

                hints.AddRange(inventory.ActiveItem.ControlHints);
            }
        }

        for (int i = 0; i < hints.Count; i++)
        {
            if (i == rows.Count)
            {
                rows.Add(Instantiate(rowPrefab, transform));
            }

            rows[i].Set(hints[i]);
        }

        ShowRows(hints.Count);
    }

    /// <summary>
    /// [차량 경적] 로컬 플레이어가 차량 운전석에 앉아 있는지 확인합니다. 운전자의 Input Authority가 이 클라이언트면 로컬 플레이어입니다.
    /// </summary>
    private bool ReadIsLocalDriver()
    {
        if (statusReadModel == null || !statusReadModel.StatusSnapshot.IsBoarded)
        {
            boardedVehicles = null;
            return false;
        }

        // 탑승해 있는 동안 차량이 새로 생기지 않으므로 탈 때 한 번만 찾습니다.
        boardedVehicles ??= FindObjectsByType<VehicleBoardingState>(FindObjectsSortMode.None);
        foreach (VehicleBoardingState vehicle in boardedVehicles)
        {
            if (vehicle == null || vehicle.Object == null || !vehicle.Object.IsValid)
            {
                continue;
            }

            NetworkObject driver = vehicle.DriverObject;
            if (driver != null && driver.HasInputAuthority)
            {
                return true;
            }
        }

        return false;
    }

    private void ShowRows(int count)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            // 씬 해제 때는 Instantiate한 줄이 이 컴포넌트보다 먼저 파괴될 수 있습니다.
            if (rows[i] != null)
            {
                rows[i].gameObject.SetActive(i < count);
            }
        }
    }
}
