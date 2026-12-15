using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 배송 트럭, 구매 사이트 배송, 포장대 포장 수치를 모은 설정입니다.
/// LobbySession 프리팹의 LobbyMarketGateway가 읽고, 서비스(LobbyTruckDispatcher, LobbyDeliveryService 등)에 넘깁니다.
/// </summary>
[CreateAssetMenu(
    fileName = "LobbyMarketSettings",
    menuName = "Game/Lobby/Lobby Market Settings")]
public sealed class LobbyMarketSettings : ScriptableObject
{
    [Header("배송 트럭")]
    [Tooltip("[로비 트럭] 첫 요청(결제·발송 트럭 호출)부터 이 시간(초) 안에 들어온 구매·판매를 한 트럭이 함께 처리합니다. 그 사이 결제가 더 들어오면 그 결제부터 이 시간을 다시 잽니다(발송 호출은 늘리지 않음). 시간이 끝나면 경로 시작점에 트럭이 나타나 바로 출발하고, 그 뒤 요청은 다음 트럭으로 모읍니다.")]
    [Min(0f)]
    [SerializeField] private float truckGatherSeconds = 3f;

    [Tooltip("[로비 트럭] 트럭이 달리는 속도(m/s)입니다. 트럭이 배송 지점 옆을 지나는 순간 상자가 도착하므로 도착 시각도 이 속도로 정해집니다.")]
    [Min(0.1f)]
    [SerializeField] private float truckSpeed = 10f;

    [Tooltip("[로비 트럭] 요청을 모으는 시간이 끝나면 LobbyTruckDispatcher가 로비 도로(DeliveryTruckRoute) 시작점에 생성할 트럭 프리팹입니다. DeliveryTruck이 필요합니다.")]
    [SerializeField] private NetworkObject deliveryTruckPrefab;

    [Header("구매·배송")]
    [Tooltip("[로비 컴퓨터 배송] 결제·판매 등록 요청을 보낸 플레이어가 가장 가까운 모니터에서 이 거리(m) 안에 있어야 합니다. LobbyMarketGateway가 검증합니다.")]
    [Min(0.5f)]
    [SerializeField] private float terminalUseRange = 4f;

    [Tooltip("[로비 컴퓨터 배송] 배송이 도착하면 LobbyDeliveryService가 아이템 하나마다 트럭 트렁크에서 던질 배송 상자 프리팹입니다. DeliveryBox, DeliveryBoxInteractable, Rigidbody, NetworkRigidbody3D가 필요합니다.")]
    [SerializeField] private NetworkObject deliveryBoxPrefab;

    [Tooltip("[로비 컴퓨터 배송] 배송 상자를 열 때 상품이 상자 주변에 흩어지는 반지름(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float unpackScatterRadius = 0.6f;

    [Tooltip("[로비 컴퓨터 배송] 배송 상자를 열 때 상품이 생기는 높이(m)입니다. 상자 위치 기준입니다.")]
    [Min(0f)]
    [SerializeField] private float unpackSpawnHeight = 0.4f;

    [Tooltip("[로비 컴퓨터 배송] 배송 상자를 열 때 상품이 바깥쪽 위로 튀어나오는 속도(m/s)입니다. 0이면 생긴 자리에서 그대로 떨어집니다.")]
    [Min(0f)]
    [SerializeField] private float unpackLaunchSpeed = 2f;

    [Tooltip("[로비 컴퓨터 배송] 트렁크에서 떨어질 자리까지 상자가 날아가는 기준 시간(초)입니다. 상자마다 이 값의 0.8~1.25배 사이로 달라지며, 길수록 높이 솟았다가 수직에 가깝게 떨어져 덜 굴러갑니다.")]
    [Min(0.1f)]
    [SerializeField] private float deliveryThrowSeconds = 1f;

    [Header("판매·포장·발송")]
    [Tooltip("[로비 포장] 포장대 위 아이템 하나가 바뀔 판매 상자 정의입니다. LobbyPackingService가 아이템마다 프리팹을 생성하고 그 아이템의 가치를 기록합니다.")]
    [SerializeField] private SalePackageItemDefinition salePackageDefinition;

    [Tooltip("[로비 포장] 아이템이 부풀며 떨리기 시작해 판매 상자로 바뀌기까지의 시간(초)입니다. LobbyPackingService(바뀌는 Tick)와 PackingTableFeedback(떨림 시작)이 같은 값을 씁니다.")]
    [Min(0f)]
    [SerializeField] private float packWindupSeconds = 0.5f;

    [Tooltip("[로비 포장] 포장대 위 아이템이 하나씩 상자로 바뀌는 간격(초)입니다.")]
    [Min(0f)]
    [SerializeField] private float packItemIntervalSeconds = 0.3f;

    public float TruckGatherSeconds => truckGatherSeconds;
    public float TruckSpeed => truckSpeed;
    public float TerminalUseRange => terminalUseRange;
    public NetworkObject DeliveryBoxPrefab => deliveryBoxPrefab;
    public NetworkObject DeliveryTruckPrefab => deliveryTruckPrefab;
    public float UnpackScatterRadius => unpackScatterRadius;
    public float UnpackSpawnHeight => unpackSpawnHeight;
    public float UnpackLaunchSpeed => unpackLaunchSpeed;
    public float DeliveryThrowSeconds => deliveryThrowSeconds;
    public SalePackageItemDefinition SalePackageDefinition => salePackageDefinition;
    public float PackWindupSeconds => packWindupSeconds;
    public float PackItemIntervalSeconds => packItemIntervalSeconds;

    /// <summary>
    /// 배송 상자·배송 트럭과 판매 상자 설정이 모두 연결됐는지 검사합니다.
    /// </summary>
    public bool TryValidate(out string errorMessage)
    {
        if (deliveryBoxPrefab == null || !deliveryBoxPrefab.TryGetComponent<DeliveryBox>(out _))
        {
            errorMessage = $"{name}: 배송 상자 프리팹이 없거나 DeliveryBox가 없습니다.";
            return false;
        }

        if (deliveryTruckPrefab == null || !deliveryTruckPrefab.TryGetComponent<DeliveryTruck>(out _))
        {
            errorMessage = $"{name}: 배송 트럭 프리팹이 없거나 DeliveryTruck이 없습니다.";
            return false;
        }

        if (salePackageDefinition == null)
        {
            errorMessage = $"{name}: 판매 상자 정의가 연결되지 않았습니다.";
            return false;
        }

        if (!salePackageDefinition.TryValidate(out string packageError))
        {
            errorMessage = packageError;
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }
}
