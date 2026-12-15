using UnityEngine;

[CreateAssetMenu(
    menuName = "Monster/Butler Monster Definition",
    fileName = "ButlerMonsterDefinition")]
public sealed class ButlerMonsterDefinition : MonsterDefinition
{
    [Header("순찰 감시")]
    [SerializeField] private ButlerWatchConfig watch = new();

    [Header("목 조르기")]
    [SerializeField] private ButlerChokeConfig choke = new();

    [Header("오르골 유인")]
    [SerializeField] private ButlerMusicLureConfig musicLure = new();

    [Header("떨어진 물건 줍기")]
    [SerializeField] private ButlerItemCarryConfig itemCarry = new();

    public ButlerWatchConfig Watch => watch;
    public ButlerChokeConfig Choke => choke;
    public ButlerMusicLureConfig MusicLure => musicLure;
    public ButlerItemCarryConfig ItemCarry => itemCarry;
}
