using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 복제된 기사 몬스터 상태를 안광에 반영합니다. 쫓을 표적이 있는 동안 켜고,
/// 대기자세에서 깨어나는(Awaken) 순간 밝기와 크기를 키웠다가 원래대로 잦아들게 해 번쩍입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(KnightMonsterAI))]
public sealed class KnightEyeLightView : MonoBehaviour
{
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Header("연결")]
    [FormerlySerializedAs("knightMonsterAI")]
    [SerializeField] private KnightMonsterAI monsterAI;
    [SerializeField] private GameObject eyeLight;

    [Header("기동 번쩍임")]
    [Tooltip("깨어나는 순간의 번쩍임이 원래 밝기로 잦아드는 시간(초)입니다.")]
    [SerializeField, Min(0.01f)] private float flashDuration = 0.6f;
    [Tooltip("번쩍이는 순간의 발광 세기 배율입니다.")]
    [SerializeField, Min(1f)] private float flashEmissionMultiplier = 6f;
    [Tooltip("번쩍이는 순간의 안광 크기 배율입니다.")]
    [SerializeField, Min(1f)] private float flashScaleMultiplier = 2f;

    private Renderer eyeRenderer;
    private MaterialPropertyBlock propertyBlock;
    private Color baseEmission;
    private Vector3 baseScale;
    private KnightMonsterState lastState;
    private float flashStartTime = float.NegativeInfinity;

    private void Awake()
    {
        EnsureReferences();
        eyeRenderer = eyeLight.GetComponent<Renderer>();
        baseEmission = eyeRenderer.sharedMaterial.GetColor(EmissionColorId);
        baseScale = eyeLight.transform.localScale;
        propertyBlock = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        if (monsterAI.Object == null || !monsterAI.Object.IsValid)
        {
            return;
        }

        KnightMonsterState state = monsterAI.CurrentState;
        if (state == KnightMonsterState.Awaken && lastState != KnightMonsterState.Awaken)
        {
            flashStartTime = Time.time;
        }

        lastState = state;

        // 쫓을 표적이 있을 때만 켭니다. 복귀 중 길을 막은 문을 찰 때는 꺼진 채로 둡니다.
        // 맞거나 감지한 직후 칼을 꽂은 채 멈춰 있는 동안(Dormant·Guard·Stirring)도 꺼 두었다가, Awaken에서 번쩍이며 켭니다.
        bool shouldShow = monsterAI.CurrentTarget != null &&
                          state is not (KnightMonsterState.Dormant
                              or KnightMonsterState.Guard
                              or KnightMonsterState.Stirring);
        if (eyeLight.activeSelf != shouldShow)
        {
            eyeLight.SetActive(shouldShow);
        }

        if (!shouldShow)
        {
            return;
        }

        float flash = 1f - Mathf.Clamp01((Time.time - flashStartTime) / flashDuration);
        flash *= flash;
        propertyBlock.SetColor(
            EmissionColorId,
            baseEmission * Mathf.Lerp(1f, flashEmissionMultiplier, flash));
        eyeRenderer.SetPropertyBlock(propertyBlock);
        eyeLight.transform.localScale =
            baseScale * Mathf.Lerp(1f, flashScaleMultiplier, flash);
    }

    private void OnValidate()
    {
        EnsureReferences();
    }

    private void EnsureReferences()
    {
        if (monsterAI == null)
        {
            monsterAI = GetComponent<KnightMonsterAI>();
        }
    }
}
