using Fusion;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 조명 기구의 켜짐 상태를 네트워크로 동기화하고 Light와 발광 재질에 반영합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class LightFixtureController :
    NetworkBehaviour
{
    private static readonly int EmissionColorId =
        Shader.PropertyToID("_EmissionColor");

    [Header("상태")]
    [Tooltip("네트워크 생성 시 켜진 상태로 시작할 확률입니다. 1이면 항상 켜진 채, 0이면 꺼진 채 시작합니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float startLitChance = 1f;

    [Header("조명 연결")]
    [Tooltip("켜고 끌 자식 Light입니다. 색·세기·범위는 Light 컴포넌트 값을 그대로 씁니다.")]
    [FormerlySerializedAs("candleLight")]
    [SerializeField] private Light fixtureLight;
    [Tooltip("꺼졌을 때 발광을 끌 Renderer 목록입니다.")]
    [SerializeField] private Renderer[] emissionRenderers;

    [Header("피드백")]
    [Tooltip("켜고 끌 때 효과음을 재생할 어댑터입니다.")]
    [SerializeField] private InteractionFeedbackAdapter feedbackAdapter;

    private MaterialPropertyBlock unlitEmissionBlock;
    private bool hasAppliedLitState;
    private bool appliedLitState;

    /// <summary>
    /// 모든 클라이언트에 동기화된 현재 켜짐 상태입니다.
    /// </summary>
    [Networked] public NetworkBool IsLit { get; set; }

    /// <summary>
    /// 밤 진행에 의해 영구 소등되어 다시 켤 수 없는 상태입니다.
    /// </summary>
    [Networked]
    public NetworkBool IsPermanentlyExtinguished { get; private set; }

    private void Awake()
    {
        EnsureLightReference();
        EnsureFeedbackReference();
        ApplyLitState(startLitChance >= 1f, false);
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            IsPermanentlyExtinguished = false;
            // Random.value는 1을 포함하므로 확률 1은 따로 확실히 켭니다.
            IsLit = startLitChance >= 1f || Random.value < startLitChance;
        }

        ApplyLitState(IsLit && !IsPermanentlyExtinguished, false);
    }

    public override void Render()
    {
        bool lit = IsLit && !IsPermanentlyExtinguished;
        if (hasAppliedLitState && appliedLitState == lit)
        {
            return;
        }

        ApplyLitState(lit, true);
    }

    private void OnValidate()
    {
        EnsureLightReference();
    }

    /// <summary>
    /// State Authority가 조명을 지정한 상태로 변경합니다.
    /// </summary>
    /// <param name="lit">켜려면 true, 끄려면 false입니다.</param>
    public void SetLit(bool lit)
    {
        if (!HasStateAuthority ||
            (lit && IsPermanentlyExtinguished))
        {
            return;
        }

        ApplyNetworkState(lit);
    }

    /// <summary>
    /// State Authority에서 조명을 영구 소등합니다.
    /// </summary>
    public bool TryPermanentlyExtinguish()
    {
        if (Object == null ||
            Runner == null ||
            !HasStateAuthority ||
            IsPermanentlyExtinguished)
        {
            return false;
        }

        IsPermanentlyExtinguished = true;
        ApplyNetworkState(false);
        return true;
    }

    private void ApplyNetworkState(bool lit)
    {
        if (lit && IsPermanentlyExtinguished)
        {
            return;
        }

        IsLit = lit;
        ApplyLitState(lit, true);
    }

    private void EnsureLightReference()
    {
        if (fixtureLight == null)
        {
            fixtureLight = GetComponentInChildren<Light>(true);
        }
    }

    private void EnsureFeedbackReference()
    {
        if (feedbackAdapter == null)
        {
            feedbackAdapter = GetComponent<InteractionFeedbackAdapter>();
        }
    }

    private void ApplyLitState(bool lit, bool playFeedback)
    {
        if (hasAppliedLitState && appliedLitState == lit)
        {
            return;
        }

        // 초기 상태 적용(Awake/Spawned)이 아니라 실제 상태 변화일 때만 효과음을 재생합니다.
        bool shouldPlayFeedback = playFeedback && hasAppliedLitState;

        if (fixtureLight != null)
        {
            fixtureLight.enabled = lit;
        }

        ApplyEmission(lit);
        appliedLitState = lit;
        hasAppliedLitState = true;

        if (!shouldPlayFeedback || feedbackAdapter == null)
        {
            return;
        }

        if (lit)
        {
            feedbackAdapter.PlayLocalInteractionOnFeedback();
        }
        else
        {
            feedbackAdapter.PlayLocalInteractionOffFeedback();
        }
    }

    // 켜지면 재질 고유의 발광색을 쓰도록 프로퍼티 블록을 비우고, 꺼지면 발광색을 검정으로 덮습니다.
    private void ApplyEmission(bool lit)
    {
        if (emissionRenderers == null)
        {
            return;
        }

        if (!lit && unlitEmissionBlock == null)
        {
            unlitEmissionBlock = new MaterialPropertyBlock();
            unlitEmissionBlock.SetColor(EmissionColorId, Color.black);
        }

        for (int i = 0; i < emissionRenderers.Length; i++)
        {
            Renderer emissionRenderer = emissionRenderers[i];
            if (emissionRenderer != null)
            {
                emissionRenderer.SetPropertyBlock(lit ? null : unlitEmissionBlock);
            }
        }
    }
}
