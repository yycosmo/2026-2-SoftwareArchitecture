using System;
using Fusion;
using UnityEngine;

public enum LobbyMapId : byte
{
    None,
    Mansion
}

/// <summary>
/// 세션 전체에서 유지할 로비 상태를 Fusion 스냅샷으로 복제합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class LobbySessionState : NetworkBehaviour
{
    [Networked] public int PartyFunds { get; private set; }
    [Networked] public LobbyMapId SelectedMap { get; private set; }
    [Networked] public NetworkBool IsInitialized { get; private set; }

    /// <summary>
    /// [로비 컴퓨터 발송] SELL을 누른 뒤 포장·트럭 호출·트렁크 판매가 끝날 때까지 true입니다.
    /// LobbySessionGateway가 매 Tick 쓰고, SELL 버튼이 "트럭이 이미 출발했습니다."를 띄우고 SellPressSound가 누름음을 낼 때 읽습니다.
    /// </summary>
    [Networked] public NetworkBool IsSellInProgress { get; private set; }

    /// <summary>
    /// [호스트 승계] Host가 마지막으로 다 불러온 네트워크 씬의 빌드 번호입니다. 0이면 아직 기록 전입니다.
    /// 이 오브젝트는 승계 스냅샷에 실리므로, 새 Host는 이 값과 지금 열린 씬을 비교해 스냅샷이 다른 씬에서 찍혔는지(씬 전환 도중 이탈) 알아냅니다.
    /// </summary>
    [Networked] public int ActiveSceneIndex { get; private set; }

    public event Action StateChanged;

    private int renderedPartyFunds;
    private LobbyMapId renderedSelectedMap;
    private bool renderedInitialized;

    public override void Spawned()
    {
        CacheRenderedState();
        StateChanged?.Invoke();
    }

    public override void Render()
    {
        bool initialized = IsInitialized;
        if (renderedPartyFunds == PartyFunds &&
            renderedSelectedMap == SelectedMap &&
            renderedInitialized == initialized)
        {
            return;
        }

        CacheRenderedState();
        StateChanged?.Invoke();
    }

    internal bool TryInitialize(int initialPartyFunds, LobbyMapId initialMap)
    {
        if (!HasStateAuthority || IsInitialized)
        {
            return false;
        }

        PartyFunds = Mathf.Max(0, initialPartyFunds);
        SelectedMap = initialMap;
        IsInitialized = true;
        return true;
    }

    internal bool TrySpendFunds(int amount)
    {
        if (!HasStateAuthority || !IsInitialized || amount < 0 || PartyFunds < amount)
        {
            return false;
        }

        PartyFunds -= amount;
        return true;
    }

    internal bool TryAddFunds(int amount)
    {
        if (!HasStateAuthority || !IsInitialized || amount < 0)
        {
            return false;
        }

        PartyFunds = (int)Math.Min(int.MaxValue, (long)PartyFunds + amount);
        return true;
    }

    internal bool TrySetSelectedMap(LobbyMapId mapId)
    {
        if (!HasStateAuthority || !IsInitialized)
        {
            return false;
        }

        SelectedMap = mapId;
        return true;
    }

    internal void SetSellInProgress(bool inProgress)
    {
        if (HasStateAuthority)
        {
            IsSellInProgress = inProgress;
        }
    }

    /// <summary>
    /// [호스트 승계] Host가 씬 로드를 마치면 그 씬의 빌드 번호를 기록합니다. SessionCoordinator가 부릅니다.
    /// </summary>
    internal void SetActiveSceneIndex(int buildIndex)
    {
        if (HasStateAuthority)
        {
            ActiveSceneIndex = buildIndex;
        }
    }

    private void CacheRenderedState()
    {
        renderedPartyFunds = PartyFunds;
        renderedSelectedMap = SelectedMap;
        renderedInitialized = IsInitialized;
    }
}
