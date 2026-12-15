using UnityEngine;

[CreateAssetMenu(
    menuName = "Monster/Knight Monster Definition",
    fileName = "KnightMonsterDefinition")]
public sealed class KnightMonsterDefinition : MonsterDefinition
{
    [Header("밤 대기")]
    [Tooltip("밤이 되기 전에 이 횟수 이상 맞으면 조기 기동합니다.")]
    [SerializeField, Min(1)] private int dormantWakeHitCount = 3;

    [Header("기동")]
    [Tooltip("맞거나 플레이어를 감지한 뒤, 칼을 꽂은 채 멈춰 있다가 눈에 불이 들어오기까지의 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float awakenDelaySeconds = 0.4f;
    [Tooltip("눈에 불이 들어오며 칼을 뽑아 든 뒤, 표적 쪽으로 돌아서서 추격을 시작하기까지의 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float awakenSeconds = 1f;

    [Header("추격")]
    [Tooltip("추격할 때 표적 앞 이 거리(m)에서 멈춥니다. 복귀·발차기 자리 이동은 목적지에 정확히 닿습니다.")]
    [SerializeField, Min(0f)] private float chaseStoppingDistance = 1f;

    [Header("문 발차기")]
    [SerializeField] private KnightDoorKickConfig doorKick = new();

    [Header("베기")]
    [Tooltip("선딜이 끝나는 순간 몸 정면에서 이 반각(도) 안에 있어야 맞습니다. 거리는 적중 거리(HitRange)를 씁니다.")]
    [SerializeField, Range(0f, 180f)] private float slashHitHalfAngle = 60f;

    public int DormantWakeHitCount => dormantWakeHitCount;
    public float AwakenDelaySeconds => awakenDelaySeconds;
    public float AwakenSeconds => awakenSeconds;
    public float ChaseStoppingDistance => chaseStoppingDistance;
    public KnightDoorKickConfig DoorKick => doorKick;
    public float SlashHitHalfAngle => slashHitHalfAngle;
}
