using UnityEngine;

[CreateAssetMenu(menuName = "Game/Player/Stat")]
public class PlayerStatData : ScriptableObject
{
    [Header("Basic Status")]
    public int hp;
    public float stamina;
    public float staminaConsumeRate;
    public float staminaRegenRate;
    [Tooltip("스태미나를 쓴 뒤 재생이 시작되기까지의 지연(초)입니다.")]
    [Min(0f)]
    public float staminaRegenDelay = 1f;
    [Tooltip("점프 한 번에 쓰는 스태미나입니다. 조금이라도 남아 있으면 점프할 수 있습니다.")]
    [Min(0f)]
    public float jumpStaminaCost = 10f;
    [Space(15)]

    [Header("Movement")]
    [Tooltip("아이템을 휴대하지 않을 때의 걷기 속도입니다.")]
    [Min(0f)]
    public float walkSpeed = 4f;
    [Tooltip("아이템을 휴대하지 않을 때의 달리기 속도입니다.")]
    [Min(0f)]
    public float sprintSpeed = 6.5f;
    [Tooltip("아이템을 휴대하지 않을 때의 웅크리기 속도입니다.")]
    [Min(0f)]
    public float crouchSpeed = 6.5f;
    [Tooltip("이 무게(kg)를 휴대하면 이동 속도가 절반이 되고 달리기 스태미나 소모가 두 배가 됩니다. 상한 없이 무게만큼 계속 느려집니다.")]
    [Min(0.01f)]
    public float halfSpeedWeight = 45f;

    [Header("낙하 피해")]
    [Tooltip("[낙하 피해] 이 높이(m)까지는 떨어져도 피해가 없습니다. 점프 최고 높이(약 0.8m)보다 충분히 높게 둡니다.")]
    [Min(0f)]
    public float safeFallHeight = 3f;
    [Tooltip("[낙하 피해] 안전 높이를 넘어 떨어지면 받는 기본 피해입니다.")]
    [Min(0)]
    public int fallDamage = 10;
    [Tooltip("[낙하 피해] 안전 높이를 넘은 뒤 이 높이(m)만큼 더 떨어질 때마다 피해가 한 단계 늘어납니다.")]
    [Min(0.01f)]
    public float fallDamageStepHeight = 5f;
    [Tooltip("[낙하 피해] 한 단계마다 늘어나는 피해입니다.")]
    [Min(0)]
    public int fallDamageStepIncrease = 5;

    [Header("etc.")]
    public float invincibleTime;

    private void OnValidate()
    {
        walkSpeed = Mathf.Max(0f, walkSpeed);
        sprintSpeed = Mathf.Max(walkSpeed, sprintSpeed);
        crouchSpeed = Mathf.Max(0, crouchSpeed);
        halfSpeedWeight = Mathf.Max(0.01f, halfSpeedWeight);
        safeFallHeight = Mathf.Max(0f, safeFallHeight);
        fallDamage = Mathf.Max(0, fallDamage);
        fallDamageStepHeight = Mathf.Max(0.01f, fallDamageStepHeight);
        fallDamageStepIncrease = Mathf.Max(0, fallDamageStepIncrease);
        invincibleTime = Mathf.Max(0, invincibleTime);
    }
}
