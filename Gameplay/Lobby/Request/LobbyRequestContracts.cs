using Fusion;

/// <summary>
/// [의뢰] 의뢰 한 칸입니다. LobbyRequestBoard가 Networked 배열로 모든 클라이언트에 복제합니다.
/// RequestId가 0이면 빈 칸입니다. 의뢰는 목표 아이템 하나를 납품하면 완료됩니다.
/// 의뢰는 남은 기간(DaysLeft) 동안 탐험을 넘어 남습니다. 저택에 다녀올 때마다 하루씩 줄고, 0일인 채로 출발하면 그때 사라집니다.
/// 납품한 의뢰는 다음 탐험을 떠날 때 사라집니다.
/// </summary>
public struct LobbyRequest : INetworkStruct
{
    public int RequestId;

    // 의뢰 카탈로그(LobbyRequestCatalog) 대상 목록에서 목표 아이템의 번호입니다.
    public short EntryIndex;

    // 의뢰가 올라온 로비 다음의 탐험 번호입니다. 이 번호 이후의 탐험에서 얻은 아이템(InventoryItem.FoundExpedition)만 납품으로 인정합니다.
    public int Expedition;

    // InGame에서 살아 있는 플레이어의 손·가방이나 차 트렁크에 납품으로 인정되는 목표 아이템이 있는지입니다.
    // 미션 창의 체크 표시에 쓰며, 로비에서는 마지막 값을 유지합니다.
    public NetworkBool IsCollected;

    // 로비에서 판매로 납품했는지입니다. 납품한 의뢰는 다음 탐험을 떠날 때까지 "납품 완료"로 남습니다.
    public NetworkBool IsDelivered;

    // 의뢰를 생성할 때 정한 보수입니다. 납품하면 판매가 대신 이 금액을 받습니다. 이후 설정이 바뀌어도 그대로 둡니다.
    public int Reward;

    // 의뢰가 사라지기까지 남은 일수입니다. 올라올 때 카탈로그의 최소~최대 기간에서 정하고, 저택에 다녀와 로비에 들어올 때마다 1씩 줄입니다.
    // 0일이면 이번 로비가 마지막 납품 기회이고, 납품하지 않고 출발하면 그때 지웁니다(LobbyRequestBoard.BeginExpedition).
    public int DaysLeft;

    public bool IsActive => RequestId != 0;
}
