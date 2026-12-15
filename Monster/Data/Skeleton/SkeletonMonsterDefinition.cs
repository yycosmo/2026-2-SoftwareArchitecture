using UnityEngine;

[CreateAssetMenu(
    menuName = "Monster/Skeleton Monster Definition",
    fileName = "SkeletonMonsterDefinition")]
public sealed class SkeletonMonsterDefinition : MonsterDefinition
{
    [Header("스켈레톤 고유효과")]
    [SerializeField] private SkeletonSpecialConfig special = new();

    public SkeletonSpecialConfig Special => special;
}
