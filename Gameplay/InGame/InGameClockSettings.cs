using UnityEngine;

[CreateAssetMenu(
    fileName = "InGameClockSettings",
    menuName = "Game/In-Game Clock Settings")]
public sealed class InGameClockSettings : ScriptableObject
{
    private const float HoursPerDay = 24f;

    [Header("Clock")]
    [Tooltip("활성화하면 인게임 네트워크 상태가 생성될 때 시간이 자동으로 흐릅니다.")]
    [SerializeField] private bool playOnStart = true;

    [Tooltip("낮 단계가 지속되는 실제 초입니다.")]
    [Min(0f)]
    [SerializeField] private float dayDurationSeconds = 480f;

    [Tooltip("밤이 시작되기 직전 황혼 단계가 지속되는 실제 초입니다.")]
    [Min(0f)]
    [SerializeField] private float duskDurationSeconds = 120f;

    [Header("Display Time")]
    [Tooltip("인게임 시작 시 표시할 시각입니다.")]
    [Range(0f, 24f)]
    [SerializeField] private float dayStartHour = 6f;

    [Tooltip("밤이 시작될 때 표시할 인게임 시각입니다.")]
    [Range(0f, 24f)]
    [SerializeField] private float nightStartHour = 20f;

    [Header("Danger")]
    [Tooltip("밤 시작 후 위험도가 커브의 최종 값에 도달할 때까지 걸리는 실제 초입니다.")]
    [Min(0f)]
    [SerializeField] private float nightEscalationDurationSeconds = 600f;

    [Tooltip("밤 진행도에 따라 적용할 위험도 배율입니다.")]
    [SerializeField] private AnimationCurve dangerCurve =
        AnimationCurve.Linear(0f, 1f, 1f, 2f);

    public bool PlayOnStart => playOnStart;
    public float DayDurationSeconds => dayDurationSeconds;
    public float DuskDurationSeconds => duskDurationSeconds;
    public float DayStartHour => dayStartHour;
    public float NightStartHour => nightStartHour;
    public float NightEscalationDurationSeconds =>
        nightEscalationDurationSeconds;
    public AnimationCurve DangerCurve => dangerCurve;

    private void OnValidate()
    {
        dayDurationSeconds = Mathf.Max(0f, dayDurationSeconds);
        duskDurationSeconds = Mathf.Max(0f, duskDurationSeconds);
        nightEscalationDurationSeconds = Mathf.Max(
            0f,
            nightEscalationDurationSeconds);
        dayStartHour = Mathf.Repeat(dayStartHour, HoursPerDay);
        nightStartHour = Mathf.Repeat(nightStartHour, HoursPerDay);

        if (dangerCurve == null || dangerCurve.length == 0)
        {
            dangerCurve = AnimationCurve.Linear(0f, 1f, 1f, 2f);
        }
    }
}
