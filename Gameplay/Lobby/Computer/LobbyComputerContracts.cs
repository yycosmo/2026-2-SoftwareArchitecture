using System;

/// <summary>
/// [로비 컴퓨터] 모니터(LobbyComputerTerminal)가 사용 요청을 보낼 대상입니다. 씬의 LobbyComputerUI가 구현합니다.
/// </summary>
public interface ILobbyComputerHost
{
    /// <summary>
    /// 로컬 플레이어가 준비됐고 일반 조작 중이라 컴퓨터를 켤 수 있는지 여부입니다.
    /// </summary>
    bool CanUseComputer { get; }

    /// <summary>
    /// 이 터미널로 줌인하고 바탕화면 조작을 시작합니다.
    /// </summary>
    void RequestUse(LobbyComputerTerminal terminal);
}

/// <summary>
/// [로비 컴퓨터] 바탕화면(RetroDesktop)과 사이트 페이지가 읽는 로비 세션·로컬 플레이어 연결 정보입니다.
/// LobbyComputerUI가 구현하며, 세션이나 로컬 플레이어가 바뀌면 ServicesChanged를 발생시킵니다.
/// </summary>
public interface ILobbyComputerServices
{
    /// <summary>
    /// 공동 자금을 읽을 로비 세션 상태입니다. 세션이 준비되지 않았으면 null입니다.
    /// </summary>
    LobbySessionState LobbyState { get; }

    /// <summary>
    /// 구매 사이트 상품 목록을 읽을 로비 카탈로그입니다. 세션이 준비되지 않았으면 null입니다.
    /// </summary>
    LobbySessionCatalog Catalog { get; }

    /// <summary>
    /// 결제 요청을 보낼 로비 마켓 명령입니다. 세션이 준비되지 않았으면 null입니다.
    /// </summary>
    ILobbyMarketCommands Market { get; }

    /// <summary>
    /// [의뢰] Treasure Hunter 사이트가 의뢰 목록을 읽을 의뢰 상태입니다. 세션이 준비되지 않았으면 null입니다.
    /// </summary>
    LobbyRequestBoard Requests { get; }

    /// <summary>
    /// 시작 메뉴의 Add Funds 항목이 자금 추가 요청을 보낼 로비 세션 명령입니다. 세션이 준비되지 않았으면 null입니다.
    /// </summary>
    ILobbySessionCommands Commands { get; }

    /// <summary>
    /// 위 연결 정보 중 하나라도 바뀌면 발생합니다.
    /// </summary>
    event Action ServicesChanged;

    /// <summary>
    /// 시작 메뉴의 "시스템 종료"처럼 바탕화면에서 컴퓨터 사용을 끝낼 때 호출합니다.
    /// </summary>
    void RequestExit();
}
