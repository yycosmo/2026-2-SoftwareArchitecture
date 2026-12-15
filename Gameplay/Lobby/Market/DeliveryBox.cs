using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 배송 트럭이 아이템 하나마다 트렁크에서 배송 지점으로 던지는 상자입니다.
/// 담긴 아이템(LobbyCartCodec, 아이템 1개)을 복제하고, 열면 LobbyDeliveryService가 아이템을 꺼낸 뒤 상자를 Despawn합니다.
/// 날아가고 떨어지는 위치는 같은 오브젝트의 Rigidbody를 State Authority가 시뮬레이션하고 NetworkRigidbody3D가 복제합니다.
/// 배송 기록과는 연결되지 않아, 씬이 바뀌면 열지 않은 상자도 로비 바닥의 다른 물건처럼 사라집니다.
/// 상호작용 입력은 같은 오브젝트의 DeliveryBoxInteractable이 받습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class DeliveryBox : NetworkBehaviour
{
    [Networked] public ulong PackedCart { get; private set; }
    [Networked] public NetworkBool IsOpened { get; private set; }

    public bool IsReady => Object != null && Object.IsValid;

    /// <summary>
    /// 상자 안 상품 수입니다. 상호작용 안내에 씁니다.
    /// </summary>
    public int ItemCount => IsReady ? LobbyCartCodec.GetTotalCount(PackedCart) : 0;

    /// <summary>
    /// LobbyDeliveryService가 Spawn의 생성 전 콜백에서 담긴 아이템을 기록합니다.
    /// </summary>
    internal void InitializeContents(ulong packedCart)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        PackedCart = packedCart;
        IsOpened = false;
    }

    /// <summary>
    /// 상자를 연 것으로 표시합니다. 이미 열렸으면 false를 반환해 상품을 두 번 꺼내지 않게 합니다.
    /// </summary>
    internal bool TryMarkOpened()
    {
        if (!HasStateAuthority || IsOpened)
        {
            return false;
        }

        IsOpened = true;
        return true;
    }

    /// <summary>
    /// 세션 Runner에 등록된 로비 마켓을 찾습니다. 로비 세션이 없으면 null입니다.
    /// </summary>
    internal LobbyMarketGateway ResolveMarket()
    {
        if (Runner == null ||
            !Runner.TryGetComponent(out SessionRunnerContext runnerContext))
        {
            return null;
        }

        return runnerContext.LobbySession.Market as LobbyMarketGateway;
    }
}
