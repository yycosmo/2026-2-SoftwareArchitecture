using System;
using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class PlayerAreaState : NetworkBehaviour, IPlayerAreaReadModel
{
    [Tooltip("플레이어가 네트워크에 생성될 때 적용할 최초 구역입니다.")]
    [SerializeField] private PlayerArea initialArea = PlayerArea.Garden;

    [Networked] public PlayerArea CurrentArea { get; private set; }

    private PlayerArea publishedArea;
    private bool hasPublishedArea;

    public event Action<PlayerArea> AreaChanged;

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            CurrentArea = initialArea;
        }

        PublishAreaChangedIfNeeded(true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasPublishedArea = false;
        publishedArea = default;
    }

    public override void Render()
    {
        PublishAreaChangedIfNeeded(false);
    }

    internal bool TrySetArea(PlayerArea area)
    {
        if (!HasStateAuthority)
        {
            return false;
        }

        CurrentArea = area;
        return true;
    }

    private void PublishAreaChangedIfNeeded(bool force)
    {
        PlayerArea area = CurrentArea;
        if (!force && hasPublishedArea && publishedArea == area)
        {
            return;
        }

        publishedArea = area;
        hasPublishedArea = true;
        AreaChanged?.Invoke(area);
    }
}
