using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [오르골] 플레이어가 지금 선택한 손 슬롯에 들고 있는 동안 음악이 나오는 수집품의 설정입니다.
/// 손에 든 동안은 음악을 계속 반복하고, 다른 칸·가방으로 옮기거나 차량에 타면 바로 멈춥니다.
/// 손에서 울리던 채로 바닥에 내려놓으면 바닥 재생 시간만큼 더 울린 뒤 멈춥니다. 새로 재생할 때는 항상 처음부터 나옵니다.
/// 수집품 정의(ValuableItemDefinition)를 상속하므로 값어치로 판매하고 의뢰 대상·저택 방 배치에도 쓸 수 있습니다.
/// 오르골은 내구도를 쓰지 않으므로 최대 내구도는 0으로 둡니다.
/// </summary>
[CreateAssetMenu(
    fileName = "MusicBoxItemDefinition",
    menuName = "Game/Items/Music Box Item Definition")]
public sealed class MusicBoxItemDefinition : ValuableItemDefinition
{
    [Header("오르골 설정")]
    [Tooltip("[오르골] 재생할 오르골 음악입니다. 재생하는 동안 계속 반복합니다. 비워 두면 경고만 표시하고 모형 회전만 작동합니다. 음량·3D 거리·믹서 그룹은 프리팹의 AudioSource에서 조절합니다.")]
    [SerializeField] private AudioClip musicClip;

    [Tooltip("[오르골] 손에서 울리던 오르골을 바닥에 내려놓은 뒤 더 울리는 시간(초)입니다. 그 사이 누가 집으면 끝납니다.")]
    [SerializeField, Min(0f)] private float floorPlayDuration = 15f;

    public AudioClip MusicClip => musicClip;
    public float FloorPlayDuration => floorPlayDuration;

    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        base.ValidateSpecific(item, errors);

        if (item != null && !(item is MusicBoxItem))
        {
            errors.Add("프리팹의 아이템 타입이 MusicBoxItem이 아닙니다.");
        }

        if (MaxDurability > 0f)
        {
            errors.Add("오르골은 내구도를 쓰지 않으므로 최대 내구도를 0으로 두어야 합니다.");
        }
    }
}
