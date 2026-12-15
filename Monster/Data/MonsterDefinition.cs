using UnityEngine;

/// <summary>
/// 모든 몬스터 종류가 공통으로 갖는 수치 설정을 담는 ScriptableObject 기반 클래스입니다.
/// 몬스터별 전용 수치는 이 클래스를 상속하는 구체 클래스(ButlerMonsterDefinition 등)에서
/// 추가로 선언합니다. MonsterAttack/MonsterVision 등은 IMonsterDefinitionSource를,
/// NetworkHealth는 IHealthConfigSource를 통해 필요한 값만 읽습니다.
/// </summary>
public abstract class MonsterDefinition : ScriptableObject
{
    [Header("체력")]
    [SerializeField] private MonsterHealthConfig health = new();

    [Header("공격")]
    [SerializeField] private MonsterAttackConfig attack = new();

    [Header("시야")]
    [SerializeField] private MonsterVisionConfig vision = new();

    [Header("이동")]
    [SerializeField] private MonsterMovementConfig movement = new();

    [Header("피격 반응")]
    [SerializeField] private MonsterHitReactionConfig hitReaction = new();

    [Header("배회")]
    [SerializeField] private MonsterWanderConfig wander = new();

    [Header("애니메이션")]
    [SerializeField] private MonsterAnimationConfig animation = new();

    public MonsterHealthConfig Health => health;
    public MonsterAttackConfig Attack => attack;
    public MonsterVisionConfig Vision => vision;
    public MonsterMovementConfig Movement => movement;
    public MonsterHitReactionConfig HitReaction => hitReaction;
    public MonsterWanderConfig Wander => wander;
    public MonsterAnimationConfig Animation => animation;
}
