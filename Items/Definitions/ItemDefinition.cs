using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 같은 종류의 모든 아이템 인스턴스가 공유하는 불변 데이터를 정의합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "ItemDefinition",
    menuName = "Game/Items/Item Definition")]
public class ItemDefinition : ScriptableObject
{
    [Header("식별 및 표시")]
    [Tooltip("씬 전환 스냅샷에서 사용할 안정적인 문자열 ID입니다.")]
    [SerializeField] private string id;

    [Tooltip("UI에 표시할 아이템 이름입니다.")]
    [SerializeField] private string displayName;

    [Tooltip("아이템 분류입니다. 책·보석처럼 바리에이션이 여러 개인 아이템을 같은 분류로 묶습니다. 지정하지 않으면 기본(Default)입니다.")]
    [SerializeField] private ItemCategory category = ItemCategory.Default;

    [Tooltip("이 정의로 생성할 Fusion 네트워크 아이템 프리팹입니다.")]
    [SerializeField] private NetworkObject prefab;

    [Header("공통 스탯")]
    [Tooltip("아이템의 무게입니다.")]
    [SerializeField, Min(0f)] private float weight = 1f;

    [Header("내구도")]
    [Tooltip("아이템의 최대 내구도입니다. 0이면 내구도를 사용하지 않습니다. 0보다 크면 프리팹에 ItemDurability가 필요합니다.")]
    [SerializeField, Min(0f)] private float maxDurability;

    [Tooltip("내구도를 모두 소모했을 때의 처리 방식입니다. DisableUse는 사용만 막고, Destroy는 아이템을 제거합니다.")]
    [SerializeField] private ItemDepletionBehavior depletionBehavior = ItemDepletionBehavior.DisableUse;

    [Header("인벤토리 아이콘")]
    [Tooltip("아이콘을 구울 때 모델의 기본 시점에 추가할 회전값입니다.")]
    [SerializeField] private Vector3 inventoryPreviewEulerAngles;

    [Tooltip("아이콘을 구울 때 모델의 자동 맞춤 크기에 적용할 배율입니다.")]
    [SerializeField, Min(0.1f)] private float inventoryPreviewScale = 1f;

    [Tooltip("인벤토리 슬롯에 표시되는 아이콘입니다. 비어 있으면 Tools/Items/Bake Inventory Icons가 모델을 찍어 채우고, 손으로 만든 이미지를 넣으면 굽기가 덮어쓰지 않습니다.")]
    [SerializeField] private Sprite inventoryIcon = null;

    [Header("조작 안내")]
    [Tooltip("손에 들었을 때 화면 오른쪽 아래에 표시할 이 아이템의 조작입니다. 내려놓기 안내는 모든 아이템에 자동으로 붙습니다.")]
    [SerializeField] private ControlHint[] controlHints = System.Array.Empty<ControlHint>();

    [Header("줍기")]
    [Tooltip("[아이템 줍기] 시선이 이 아이템 Collider를 이 거리(m)만큼 빗나가도 주울 대상으로 인정하는 추가 보정 반경입니다. PlayerInteractionCoordinator(줍기 대상 찾기·외곽선)와 PlayerItemInteractionAuthority(서버 줍기 검증)가 PlayerActionAreaData.gazeAssistRadius에 더해 씁니다. 섬광탄처럼 Collider가 작아 조준하기 어려운 아이템에만 0보다 크게 둡니다.")]
    [SerializeField, Min(0f)] private float pickupGazeAssistRadius;

    public string Id => id;
    public string DisplayName => displayName;
    public ItemCategory Category => category;
    public NetworkObject Prefab => prefab;
    public float Weight => weight;
    public float MaxDurability => maxDurability;
    public ItemDepletionBehavior DepletionBehavior => depletionBehavior;
    public Vector3 InventoryPreviewEulerAngles => inventoryPreviewEulerAngles;
    public float InventoryPreviewScale => inventoryPreviewScale;
    public Sprite InventoryIcon => inventoryIcon;
    public IReadOnlyList<ControlHint> ControlHints => controlHints;
    public float PickupGazeAssistRadius => pickupGazeAssistRadius;

    /// <summary>
    /// 월드 아이템 오브젝트의 정의에서 줍기 시선 보정 반경(pickupGazeAssistRadius)을 읽습니다.
    /// 클라이언트의 줍기 대상 찾기와 서버의 줍기 검증이 같은 값을 쓰도록 한곳에서 구합니다. 아이템이 아니거나 정의가 없으면 0입니다.
    /// </summary>
    public static float GetPickupGazeAssistRadius(NetworkObject itemObject)
    {
        return itemObject != null &&
               itemObject.TryGetComponent(out InventoryItem item) &&
               item.Definition != null
            ? item.Definition.PickupGazeAssistRadius
            : 0f;
    }

    public bool TryValidate(out string errorMessage)
    {
        List<string> errors = new();
        InventoryItem item = null;

        if (string.IsNullOrWhiteSpace(id))
        {
            errors.Add("안정 ID가 비어 있습니다.");
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            errors.Add("표시 이름이 비어 있습니다.");
        }

        if (weight < 0f)
        {
            errors.Add("무게는 0 이상이어야 합니다.");
        }

        if (inventoryPreviewScale < 0.1f)
        {
            errors.Add("인벤토리 아이콘 배율은 0.1 이상이어야 합니다.");
        }

        if (prefab == null)
        {
            errors.Add("네트워크 프리팹이 연결되지 않았습니다.");
        }
        else if (!prefab.TryGetComponent(out item))
        {
            errors.Add("네트워크 프리팹에 InventoryItem이 없습니다.");
        }
        else if (item.Definition != this)
        {
            errors.Add("프리팹의 InventoryItem이 이 정의를 역참조하지 않습니다.");
        }
        else if (maxDurability > 0f && !prefab.TryGetComponent<ItemDurability>(out _))
        {
            errors.Add("최대 내구도가 설정되었지만 프리팹에 ItemDurability가 없습니다.");
        }

        ValidateSpecific(item, errors);

        errorMessage = errors.Count == 0
            ? string.Empty
            : $"{name}: 아이템 정의 검증에 실패했습니다. " +
              string.Join(" ", errors);
        return errors.Count == 0;
    }

    protected virtual void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
    }

    protected virtual void OnValidate()
    {
        weight = Mathf.Max(0f, weight);
        maxDurability = Mathf.Max(0f, maxDurability);
        inventoryPreviewScale = Mathf.Max(0.1f, inventoryPreviewScale);
        pickupGazeAssistRadius = Mathf.Max(0f, pickupGazeAssistRadius);
    }
}
