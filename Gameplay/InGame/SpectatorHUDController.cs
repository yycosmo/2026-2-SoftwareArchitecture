using System;
using UnityEngine;

/// <summary>
/// [관전 HUD] 아군을 관전하는 동안 HUD를 관전 대상의 체력·스태미나·슬롯으로 바꿔 보여 주고,
/// 관전이 끝나면(데스캠·전멸 사망 화면) 로컬 플레이어 HUD로 되돌립니다.
/// 왼쪽 위 의뢰는 팀 공통 데이터라 일반 플레이 UI가 다시 켜지기만 하면 그대로 보입니다.
/// </summary>
public sealed class SpectatorHUDController : IDisposable
{
    private readonly LocalPlayerContext localContext;
    private readonly SpectatorController spectator;
    private readonly PlayerHUDUI hud;
    private readonly PlayerUIVisibilityController visibility;
    private Transform shownTarget;
    private SpectatedPlayerAdapter targetAdapter;

    public SpectatorHUDController(
        LocalPlayerContext localContext,
        SpectatorController spectator,
        PlayerHUDUI hud,
        PlayerUIVisibilityController visibility)
    {
        this.localContext = localContext;
        this.spectator = spectator;
        this.hud = hud;
        this.visibility = visibility;

        spectator.VisibilityChanged += HandleVisibilityChanged;
        // 이미 죽은 채로 다시 연결돼 생성 직후부터 관전 중일 수 있습니다.
        Show(spectator.Target);
    }

    public void Dispose()
    {
        spectator.VisibilityChanged -= HandleVisibilityChanged;
        targetAdapter?.Dispose();
        targetAdapter = null;
        shownTarget = null;
    }

    private void HandleVisibilityChanged(bool isVisible) => Show(spectator.Target);

    private void Show(Transform target)
    {
        // 파괴된 대상도 null과 같다고 비교되지 않도록 참조로 비교합니다. 아군이 한 명이면 다음 대상도 같은 대상입니다.
        if (ReferenceEquals(target, shownTarget))
        {
            return;
        }

        SpectatedPlayerAdapter previousAdapter = targetAdapter;
        shownTarget = target;
        targetAdapter = target != null ? new SpectatedPlayerAdapter(target) : null;

        // 일반 플레이 UI가 다시 켜질 때 HUD가 슬롯 강조를 지우므로, 먼저 켜고 나서 보여 줄 플레이어를 넘깁니다.
        visibility.SetSpectatingTeammate(target != null);
        if (targetAdapter != null)
        {
            hud.ShowPlayer(targetAdapter, targetAdapter, targetAdapter);
        }
        else
        {
            hud.ShowPlayer(
                localContext.StatusReadModel,
                localContext.InventoryReadModel,
                localContext.BackpackReadModel);
        }

        previousAdapter?.Dispose();
    }
}
