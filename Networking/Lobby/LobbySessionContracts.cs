using System;

public enum LobbyProductId : byte
{
    Flashlight,
    BaseballBat,
    // [섬광탄] 값은 네트워크 상점 요청에 그대로 실리므로 새 상품은 항상 맨 뒤에 붙입니다.
    // LobbySessionCatalog 에셋에 이 상품이 없으면 카탈로그 검증이 실패하므로 Tools/Items/Build Flashbang으로 등록합니다.
    Flashbang,
    // [음료] 마시면 잠시 이동 속도가 오르고 달리기 스태미나 소모가 줄어드는 에너지 드링크입니다.
    EnergyDrink,
    // [나침반] 가장 가까운 의뢰 아이템을 가리키는 도구입니다.
    // LobbySessionCatalog 에셋에 이 상품이 없으면 카탈로그 검증이 실패하므로 Tools/Items/Build Compass로 등록합니다.
    Compass
}

public enum LobbyCommandType : byte
{
    Buy,
    Sell,
    SelectMap,
    // [로비 컴퓨터 발송] 발송 구역의 판매 상자를 수거해 팔 트럭을 부르는 명령입니다. RPC 직렬화 값(3)을 유지하려고 이 자리에 둡니다.
    CallShippingTruck,
    // [로비 컴퓨터] 구매 사이트 장바구니 결제, 포장대 포장 명령입니다. 기존 값을 유지하려고 끝에 추가합니다.
    Checkout,
    // 판매 사이트 등록(5)을 없애 RPC 값을 유지하려고 값을 적어 둡니다.
    Pack = 6
}

public enum LobbyCommandResultCode : byte
{
    Success,
    InvalidSession,
    InvalidPlayer,
    InvalidProduct,
    InsufficientFunds,
    NoEmptyCarrySlot,
    MissingPurchasePrefab,
    PurchaseSpawnFailed,
    EmptyActiveSlot,
    UnsellableItem,
    SaleDespawnFailed,
    NotStateAuthority,
    InvalidMap,
    // 발송 구역 판매 결과입니다. 기존 값과 RPC 직렬화 값을 유지하려고 끝에 추가합니다.
    EmptySalePlate,
    SaleInProgress,
    // [로비 컴퓨터] 결제·포장 결과입니다. 기존 값과 RPC 직렬화 값을 유지하려고 끝에 추가합니다.
    CartEmpty,
    CartTooLarge,
    OrderQueueFull,
    TerminalOutOfRange,
    // 판매 사이트 등록 결과(19, 20)를 없애 RPC 값을 유지하려고 값을 적어 둡니다.
    NothingToPack = 21,
    PackingInProgress,
    PackageSpawnFailed
}

public readonly struct LobbyCommandResult
{
    public LobbyCommandResult(
        LobbyCommandType commandType,
        LobbyProductId productId,
        LobbyCommandResultCode resultCode,
        int currentFunds)
    {
        CommandType = commandType;
        ProductId = productId;
        ResultCode = resultCode;
        CurrentFunds = currentFunds;
    }

    public LobbyCommandType CommandType { get; }
    public LobbyProductId ProductId { get; }
    public LobbyCommandResultCode ResultCode { get; }
    public int CurrentFunds { get; }
}

public interface ILobbySessionCommands
{
    event Action<LobbyCommandResult> CommandCompleted;
    void RequestSelectMap(LobbyMapId mapId);
    void RequestAddFunds();
}

public readonly struct LobbySessionRuntime
{
    public LobbySessionRuntime(
        LobbySessionState state,
        ILobbySessionCommands commands,
        LobbySessionCatalog catalog = null,
        ILobbyMarketCommands market = null,
        LobbyRequestBoard requests = null)
    {
        State = state;
        Commands = commands;
        Catalog = catalog;
        Market = market;
        Requests = requests;
    }

    public LobbySessionState State { get; }
    public ILobbySessionCommands Commands { get; }

    /// <summary>
    /// [로비 컴퓨터] 구매 사이트가 상품 목록을 읽을 카탈로그입니다. 없으면 null입니다.
    /// </summary>
    public LobbySessionCatalog Catalog { get; }

    /// <summary>
    /// [로비 컴퓨터] 결제·판매 등록 요청을 보낼 마켓 명령입니다. LobbySession 프리팹에 LobbyMarketGateway가 없으면 null입니다.
    /// </summary>
    public ILobbyMarketCommands Market { get; }

    /// <summary>
    /// [의뢰] 진행 중인 의뢰를 복제하는 의뢰 상태입니다. LobbySession 프리팹에 LobbyRequestBoard가 없으면 null입니다.
    /// </summary>
    public LobbyRequestBoard Requests { get; }

    public bool IsReady =>
        State != null &&
        Commands != null &&
        State.IsInitialized;
}
