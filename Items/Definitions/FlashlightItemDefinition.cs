using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 손전등의 네트워크 생성 시 초기 점등 상태를 정의합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "FlashlightItemDefinition",
    menuName = "Game/Items/Flashlight Item Definition")]
public sealed class FlashlightItemDefinition : ItemDefinition
{
    [Header("손전등 설정")]
    [Tooltip("네트워크 생성 시 손전등을 켜진 상태로 시작할지 결정합니다.")]
    [SerializeField] private bool startLit;

    [Tooltip("손전등이 켜져 있는 동안 1초마다 소모하는 내구도(배터리)입니다. 최대 내구도가 0이면 사용하지 않습니다.")]
    [SerializeField, Min(0f)] private float durabilityDrainPerSecond = 1f;

    public bool StartLit => startLit;
    public float DurabilityDrainPerSecond => durabilityDrainPerSecond;

    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && !(item is FlashlightItem))
        {
            errors.Add("프리팹의 아이템 타입이 FlashlightItem이 아닙니다.");
        }
    }
}
