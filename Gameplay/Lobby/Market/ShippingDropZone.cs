using UnityEngine;

/// <summary>
/// [로비 컴퓨터 발송] 아이템이나 판매 상자를 내려놓고 SELL 버튼을 누르면, 포장하지 않은 아이템을 판매 상자로 바꾼 뒤 트럭을 불러
/// 트럭이 앞에 멈춰 상자를 트렁크로 빨아들여 파는 발송 구역입니다.
/// 같은 오브젝트의 SalePlateValueZone(모을 아이템: AllSellable, 판매 상자만 받는 구역은 SalePackagesOnly)이 감지·합계를 맡고,
/// PackingTableFeedback이 포장 떨림을,
/// SalePlateSaleFeedback이 이 컴포넌트를 보고 페이드 대신 상자가 떨렸다가 트렁크로 빨려 들어가는 연출을 재생합니다.
/// 이 컴포넌트는 LobbyShippingService와 알림 RPC가 구역을 찾을 ID와, 판매가 시작될 때 멈춘 트럭의 트렁크 위치를 제공합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SalePlateValueZone))]
public sealed class ShippingDropZone : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 발송] 발송 구역을 구분할 ID입니다. LobbyMarketGateway의 판매 시작·확정 RPC가 이 값으로 모든 클라이언트에서 같은 구역을 찾으므로 씬 안에서 겹치지 않게 정합니다.")]
    [SerializeField] private byte zoneId;

    private SalePlateValueZone zone;

    public byte ZoneId => zoneId;

    /// <summary>
    /// 마지막 판매 때 발송 구역 앞에 멈춘 트럭의 트렁크 위치입니다. 판매 상자가 이곳으로 빨려 들어갑니다.
    /// </summary>
    public Vector3 PickupTrunkPosition { get; private set; }

    /// <summary>
    /// 마지막 판매 때 트럭이 달리던 방향입니다. 판매 상자가 트렁크 뒤쪽에서 들어가는 곡선을 만들 때 씁니다.
    /// </summary>
    public Vector3 PickupTruckForward { get; private set; }

    public SalePlateValueZone Zone
    {
        get
        {
            if (zone == null)
            {
                zone = GetComponent<SalePlateValueZone>();
            }

            return zone;
        }
    }

    private void Awake()
    {
        if (Zone != null && Zone.ItemFilter == SalePlateItemFilter.UnpackedValuables)
        {
            Debug.LogWarning(
                $"{nameof(ShippingDropZone)}: 발송 구역의 SalePlateValueZone 모을 아이템이 UnpackedValuables여서 판매 상자를 팔 수 없습니다. AllSellable이나 SalePackagesOnly로 둡니다.",
                this);
        }
    }

    /// <summary>
    /// 트럭이 발송 구역 앞에 멈춰 판매가 시작됐음을 알립니다. LobbyMarketGateway의 RPC가 모든 클라이언트에서 호출합니다.
    /// </summary>
    public void NotifyPickupStarted(Vector3 trunkPosition, Vector3 truckForward)
    {
        PickupTrunkPosition = trunkPosition;
        PickupTruckForward = truckForward;
        Zone.NotifySaleStarted();
    }
}
