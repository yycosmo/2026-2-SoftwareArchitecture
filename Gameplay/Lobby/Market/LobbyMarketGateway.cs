using System;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 구매 사이트 요청을 Fusion RPC로 State Authority에 전달하고 결과를 요청자에게 돌려줍니다.
/// LobbySession 프리팹(세션 전역)에 LobbySessionGateway, LobbyMarketState와 함께 붙습니다.
/// State Authority의 FixedUpdateNetwork에서 트럭 묶음 배차(LobbyTruckDispatcher), 배송 상자 배치(LobbyDeliveryService),
/// 발송 구역 트럭 수거 판매(LobbyShippingService), 시작 메뉴 Spawn Item 창이 요청한 아이템 떨어뜨리기(LobbyItemSpawnService)를 진행합니다.
/// 발송 구역 트럭 호출 버튼 요청은 LobbySessionGateway가 TryRequestShippingPickup으로 넘깁니다.
/// 씬 오브젝트(모니터, 배송 지점, 배송 트럭 경로, 발송 구역)는 LobbyManager가 BindScene으로 연결하고 씬을 떠날 때 UnbindScene합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(LobbyMarketState), typeof(LobbySessionState))]
public sealed class LobbyMarketGateway : NetworkBehaviour, ILobbyMarketCommands
{
    [Tooltip("[로비 컴퓨터] 트럭 묶음·속도, 장바구니 제한, 배송 상자·트럭·판매 상자 프리팹을 모은 설정입니다. 비어 있거나 잘못되면 마켓 요청을 거부합니다.")]
    [SerializeField] private LobbyMarketSettings settings;

    [Tooltip("[로비 컴퓨터 배송] 배송 상자를 열 때 상자가 있던 자리에 개봉 연출(DeliveryBoxOpened)을 재생할 FeedbackPlayer입니다. 상자는 열리는 즉시 사라지므로 세션 전역인 이 오브젝트가 대신 재생합니다.")]
    [SerializeField] private FeedbackPlayer feedbackPlayer;

    private LobbySessionState lobbyState;
    private LobbyMarketState marketState;
    private LobbyTruckDispatcher truckDispatcher;
    private LobbyDeliveryService deliveryService;
    private LobbyShippingService shippingService;
    private LobbyItemSpawnService itemSpawnService;
    private bool isConfigurationValid;

    // LobbyManager가 연결한 현재 씬 오브젝트입니다. 로비가 아니면 비어 있습니다.
    private LobbyComputerTerminal[] terminals = Array.Empty<LobbyComputerTerminal>();
    private DeliveryDropPoint[] dropPoints = Array.Empty<DeliveryDropPoint>();
    private DeliveryTruckRoute truckRoute;
    private ShippingDropZone[] shippingZones = Array.Empty<ShippingDropZone>();

    public event Action<LobbyCommandResult> CommandCompleted;

    public LobbyMarketSettings Settings => settings;
    public LobbyMarketState State => marketState;

    private void Awake()
    {
        // 같은 오브젝트의 LobbySessionGateway.Spawned가 먼저 실행돼 LobbyManager가 BindScene을 부를 수 있으므로
        // 상태 컴포넌트는 Spawned보다 앞선 Awake에서 찾아 둡니다.
        lobbyState = GetComponent<LobbySessionState>();
        marketState = GetComponent<LobbyMarketState>();
    }

    public override void Spawned()
    {
        LobbySessionGateway sessionGateway = GetComponent<LobbySessionGateway>();
        LobbySessionCatalog catalog = sessionGateway != null ? sessionGateway.Catalog : null;

        isConfigurationValid = TryValidateConfiguration(catalog, out string errorMessage);
        if (!isConfigurationValid)
        {
            Debug.LogError($"{nameof(LobbyMarketGateway)}: {errorMessage}", this);
            return;
        }

        // [의뢰] 발송 구역에서 판매 상자를 팔 때도 상자에 기록된 의뢰를 완료합니다.
        LobbyShopService shopService = new(
            Runner,
            lobbyState,
            catalog,
            GetComponent<LobbyRequestBoard>());
        truckDispatcher = new LobbyTruckDispatcher(Runner, marketState, settings);
        deliveryService = new LobbyDeliveryService(Runner, lobbyState, marketState, catalog, settings, truckDispatcher);
        shippingService = new LobbyShippingService(Runner, shopService, truckDispatcher);
        itemSpawnService = new LobbyItemSpawnService(Runner, catalog);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        UnbindScene();
        truckDispatcher = null;
        deliveryService = null;
        shippingService = null;
        itemSpawnService = null;
        isConfigurationValid = false;
    }

    /// <summary>
    /// LobbyManager가 로비 씬의 마켓 오브젝트를 연결합니다. 트럭 경로가 없으면 배송 트럭 없이 상자만 놓습니다.
    /// </summary>
    public void BindScene(
        LobbyComputerTerminal[] sceneTerminals,
        DeliveryDropPoint[] sceneDropPoints,
        DeliveryTruckRoute sceneTruckRoute,
        ShippingDropZone[] sceneShippingZones)
    {
        UnbindScene();
        terminals = sceneTerminals ?? Array.Empty<LobbyComputerTerminal>();
        dropPoints = sceneDropPoints ?? Array.Empty<DeliveryDropPoint>();
        truckRoute = sceneTruckRoute;
        shippingZones = sceneShippingZones ?? Array.Empty<ShippingDropZone>();
    }

    /// <summary>
    /// 로비 씬을 떠날 때 씬 오브젝트 연결을 끊고 트럭 묶음을 버립니다. 주문은 그대로 유지합니다.
    /// </summary>
    public void UnbindScene()
    {
        truckDispatcher?.Clear();
        terminals = Array.Empty<LobbyComputerTerminal>();
        dropPoints = Array.Empty<DeliveryDropPoint>();
        truckRoute = null;
        shippingZones = Array.Empty<ShippingDropZone>();
    }

    public void RequestCheckout(ulong packedCart)
    {
        if (!CanSendRequest())
        {
            PublishResult(LobbyCommandType.Checkout, LobbyCommandResultCode.InvalidSession);
            return;
        }

        RPC_RequestCheckout(packedCart);
    }

    public void RequestSpawnItem(int itemIndex)
    {
        if (CanSendRequest())
        {
            RPC_RequestSpawnItem(itemIndex);
        }
    }

    public void RequestSpawnAllItems()
    {
        if (CanSendRequest())
        {
            RPC_RequestSpawnAllItems();
        }
    }

    /// <summary>
    /// DeliveryBoxInteractable이 시선 판정을 통과한 열기 요청을 넘깁니다. State Authority에서만 동작합니다.
    /// </summary>
    internal InteractionResult TryOpenDeliveryBox(DeliveryBox box)
    {
        if (!HasStateAuthority || deliveryService == null)
        {
            return InteractionResult.DomainRejected;
        }

        // 상자는 열리는 틱에 디스폰되므로 위치를 먼저 읽어 둡니다.
        Vector3 boxPosition = box != null ? box.transform.position : default;
        InteractionResult result = deliveryService.TryOpenBox(box);
        if (result == InteractionResult.Success)
        {
            RPC_NotifyDeliveryBoxOpened(boxPosition);
        }

        return result;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || !isConfigurationValid)
        {
            return;
        }

        truckDispatcher.Tick(truckRoute);
        deliveryService.Tick(dropPoints);
        itemSpawnService.Tick(dropPoints);
        shippingService.Tick(
            out bool hasStarted,
            out byte startedZoneId,
            out Vector3 trunkPosition,
            out Vector3 truckForward,
            out bool hasCompleted,
            out LobbyPlateSaleResult completedResult);
        if (hasStarted)
        {
            RPC_NotifyShippingStarted(startedZoneId, trunkPosition, truckForward);
        }

        if (hasCompleted)
        {
            RPC_NotifyShippingCompleted(completedResult.OptionId, completedResult.SoldValue);
            LogResult(LobbyCommandType.CallShippingTruck, completedResult.ResultCode, "발송 구역 판매");
        }
    }

    /// <summary>
    /// [로비 컴퓨터 발송] 발송 구역 옆 버튼 요청으로 판매 상자를 수거할 트럭을 부릅니다. LobbySessionGateway가 State Authority에서 호출합니다.
    /// </summary>
    internal LobbyCommandResultCode TryRequestShippingPickup(
        PlayerRef requester,
        SalePlateValueZone saleZone)
    {
        if (!HasStateAuthority || !isConfigurationValid || shippingService == null)
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        return saleZone != null && saleZone.TryGetComponent(out ShippingDropZone zone)
            ? shippingService.TryRequestPickup(requester, zone, truckRoute)
            : LobbyCommandResultCode.EmptySalePlate;
    }

    /// <summary>
    /// [로비 컴퓨터 발송] 이 발송 구역으로 트럭이 오는 중이거나 판매 중이면 true입니다. LobbySessionGateway가 SELL 포장을 시작하기 전에 확인합니다.
    /// </summary>
    internal bool IsShippingInProgress(SalePlateValueZone saleZone)
    {
        return shippingService != null &&
               saleZone != null &&
               saleZone.TryGetComponent(out ShippingDropZone zone) &&
               shippingService.IsBusy(zone);
    }

    [Rpc(
        RpcSources.All,
        RpcTargets.StateAuthority,
        HostMode = RpcHostMode.SourceIsHostPlayer)]
    private void RPC_RequestCheckout(ulong packedCart, RpcInfo info = default)
    {
        LobbyCommandResultCode result;
        if (!isConfigurationValid || deliveryService == null)
        {
            result = LobbyCommandResultCode.NotStateAuthority;
        }
        else if (!IsRequesterNearTerminal(info.Source))
        {
            // 사이트는 로컬 UI라 어디서든 요청을 보낼 수 있으므로, 모니터 근처에 있는지 서버가 다시 확인합니다.
            result = LobbyCommandResultCode.TerminalOutOfRange;
        }
        else
        {
            result = deliveryService.TryPlaceOrder(info.Source, packedCart, dropPoints, truckRoute);
        }

        ReportResult(info.Source, LobbyCommandType.Checkout, result);
    }

    [Rpc(
        RpcSources.All,
        RpcTargets.StateAuthority,
        HostMode = RpcHostMode.SourceIsHostPlayer)]
    private void RPC_RequestSpawnItem(int itemIndex)
    {
        itemSpawnService?.Enqueue(itemIndex);
    }

    [Rpc(
        RpcSources.All,
        RpcTargets.StateAuthority,
        HostMode = RpcHostMode.SourceIsHostPlayer)]
    private void RPC_RequestSpawnAllItems()
    {
        itemSpawnService?.EnqueueAll();
    }

    /// <summary>
    /// 발송 구역 판매가 시작됐음을 모든 클라이언트에 알려 판매 상자가 트렁크로 빨려 들어가는 연출을 재생하게 합니다.
    /// </summary>
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyShippingStarted(byte zoneId, Vector3 trunkPosition, Vector3 truckForward)
    {
        if (TryGetShippingZone(zoneId, out ShippingDropZone zone))
        {
            zone.NotifyPickupStarted(trunkPosition, truckForward);
        }
    }

    /// <summary>
    /// 발송 구역 판매가 확정됐음을 모든 클라이언트에 알려 판매 금액 연출을 재생하게 합니다.
    /// </summary>
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyShippingCompleted(byte zoneId, int soldValue)
    {
        if (TryGetShippingZone(zoneId, out ShippingDropZone zone))
        {
            zone.Zone.NotifySaleCompleted(soldValue);
        }
    }

    /// <summary>
    /// 배송 상자가 열렸음을 모든 클라이언트에 알려 상자가 있던 자리에 개봉 연출을 재생하게 합니다.
    /// </summary>
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyDeliveryBoxOpened(Vector3 boxPosition)
    {
        if (feedbackPlayer != null)
        {
            feedbackPlayer.Play(FeedbackCueId.DeliveryBoxOpened, boxPosition);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReportResult(
        [RpcTarget] PlayerRef targetPlayer,
        LobbyCommandType commandType,
        LobbyCommandResultCode resultCode,
        int currentFunds)
    {
        CommandCompleted?.Invoke(
            new LobbyCommandResult(commandType, default, resultCode, currentFunds));
    }

    private bool TryGetShippingZone(byte zoneId, out ShippingDropZone matchedZone)
    {
        matchedZone = null;
        foreach (ShippingDropZone zone in shippingZones)
        {
            if (zone != null && zone.Zone != null && zone.ZoneId == zoneId)
            {
                matchedZone = zone;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 요청한 플레이어가 로비 모니터 근처에 있는지 확인합니다.
    /// </summary>
    internal bool IsRequesterNearTerminal(PlayerRef requester)
    {
        if (!requester.IsRealPlayer || terminals.Length == 0)
        {
            return false;
        }

        NetworkObject playerObject = Runner.GetPlayerObject(requester);
        if (playerObject == null)
        {
            return false;
        }

        float maxDistanceSqr = settings.TerminalUseRange * settings.TerminalUseRange;
        Vector3 playerPosition = playerObject.transform.position;
        foreach (LobbyComputerTerminal terminal in terminals)
        {
            if (terminal != null &&
                (terminal.transform.position - playerPosition).sqrMagnitude <= maxDistanceSqr)
            {
                return true;
            }
        }

        return false;
    }

    private bool CanSendRequest()
    {
        return Runner != null &&
               Runner.IsRunning &&
               Object != null &&
               Object.IsValid &&
               Runner.LocalPlayer.IsRealPlayer;
    }

    private void ReportResult(
        PlayerRef requester,
        LobbyCommandType commandType,
        LobbyCommandResultCode resultCode)
    {
        LogResult(commandType, resultCode, null);
        if (!requester.IsRealPlayer)
        {
            return;
        }

        int currentFunds = lobbyState != null ? lobbyState.PartyFunds : 0;
        if (requester == Runner.LocalPlayer)
        {
            CommandCompleted?.Invoke(
                new LobbyCommandResult(commandType, default, resultCode, currentFunds));
            return;
        }

        RPC_ReportResult(requester, commandType, resultCode, currentFunds);
    }

    private void PublishResult(LobbyCommandType commandType, LobbyCommandResultCode resultCode)
    {
        LogResult(commandType, resultCode, null);
        // 세션이 끝나는 중일 수 있으므로 상태 객체가 유효할 때만 Networked 자금을 읽습니다.
        int currentFunds = lobbyState != null &&
                           lobbyState.Object != null &&
                           lobbyState.Object.IsValid
            ? lobbyState.PartyFunds
            : 0;
        CommandCompleted?.Invoke(
            new LobbyCommandResult(commandType, default, resultCode, currentFunds));
    }

    private bool TryValidateConfiguration(
        LobbySessionCatalog catalog,
        out string errorMessage)
    {
        if (lobbyState == null || marketState == null)
        {
            errorMessage = "LobbySessionState 또는 LobbyMarketState가 없습니다.";
            return false;
        }

        if (catalog == null)
        {
            errorMessage = "LobbySessionGateway의 카탈로그를 찾지 못했습니다.";
            return false;
        }

        if (settings == null)
        {
            errorMessage = "LobbyMarketSettings가 연결되지 않았습니다.";
            return false;
        }

        return settings.TryValidate(out errorMessage);
    }

    private static void LogResult(
        LobbyCommandType commandType,
        LobbyCommandResultCode resultCode,
        string actionNameOverride)
    {
        string actionName = actionNameOverride ?? commandType switch
        {
            LobbyCommandType.Checkout => "구매 사이트 결제",
            _ => "로비 마켓"
        };

        if (resultCode == LobbyCommandResultCode.Success)
        {
            Debug.Log($"[LobbyMarket] {actionName} 성공");
            return;
        }

        Debug.LogWarning(
            $"[LobbyMarket] {actionName} 실패: {LobbyMarketMessages.GetFailureReason(resultCode)}");
    }
}
