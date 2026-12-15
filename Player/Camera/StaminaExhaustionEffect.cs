using MoreMountains.FeedbacksForThirdParty;
using UnityEngine;

/// <summary>
/// 로컬 플레이어의 스태미나가 바닥나면 화면 Volume을 켜고, 일정 비율까지 회복되면 다시 끕니다.
/// 켜지고 꺼지는 시간과 커브는 같은 오브젝트의 MMGlobalPostProcessingVolumeAutoBlend_URP가,
/// 화면의 생김새(비네트·채도)는 Volume 프로필이 정합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MMGlobalPostProcessingVolumeAutoBlend_URP))]
public sealed class StaminaExhaustionEffect : MonoBehaviour
{
    // 이 비율 이하를 스태미나가 바닥난 것으로 봅니다.
    const float ExhaustedRatio = 0.001f;

    [Tooltip("스태미나가 이 비율 이상 회복되면 탈진 연출을 끝냅니다.")]
    [SerializeField, Range(0.05f, 1f)] float recoverRatio = 0.1f;

    LocalPlayerManager localPlayerManager;
    MMGlobalPostProcessingVolumeAutoBlend_URP volumeBlend;
    IPlayerStatusReadModel statusReadModel;
    bool isExhausted;

    void Awake()
    {
        localPlayerManager = GetComponentInParent<LocalPlayerManager>();
        volumeBlend = GetComponent<MMGlobalPostProcessingVolumeAutoBlend_URP>();
    }

    void OnEnable()
    {
        if (localPlayerManager == null)
        {
            return;
        }

        localPlayerManager.ContextBound += HandleContextBound;
        localPlayerManager.ContextUnbinding += HandleContextUnbinding;
        if (localPlayerManager.TryGetContext(out LocalPlayerContext context))
        {
            HandleContextBound(context);
        }
    }

    void OnDisable()
    {
        if (localPlayerManager != null)
        {
            localPlayerManager.ContextBound -= HandleContextBound;
            localPlayerManager.ContextUnbinding -= HandleContextUnbinding;
        }

        Unbind();
    }

    void HandleContextBound(LocalPlayerContext context)
    {
        Unbind();
        statusReadModel = context.StatusReadModel;
        if (statusReadModel == null)
        {
            return;
        }

        statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
        HandleStatusChanged(statusReadModel.StatusSnapshot);
    }

    void HandleContextUnbinding(LocalPlayerContext context)
    {
        Unbind();
    }

    void Unbind()
    {
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
            statusReadModel = null;
        }

        SetExhausted(false);
    }

    void HandleStatusChanged(PlayerStatusSnapshot snapshot)
    {
        if (snapshot.IsDead)
        {
            SetExhausted(false);
            return;
        }

        // 바닥난 뒤 조금만 회복돼도 바로 꺼지지 않도록 켜짐·꺼짐 기준을 다르게 둡니다.
        if (!isExhausted && snapshot.StaminaRatio <= ExhaustedRatio)
        {
            SetExhausted(true);
        }
        else if (isExhausted && snapshot.StaminaRatio >= recoverRatio)
        {
            SetExhausted(false);
        }
    }

    void SetExhausted(bool exhausted)
    {
        if (isExhausted == exhausted)
        {
            return;
        }

        isExhausted = exhausted;
        if (exhausted)
        {
            volumeBlend.Blend();
        }
        else
        {
            volumeBlend.BlendBack();
        }
    }
}
