using System;
using UnityEngine;

[Serializable]
public sealed class MonsterHealthConfig
{
    [Tooltip("[체력] NetworkHealth가 스폰할 때 읽어 현재 체력을 채우는 최대 체력입니다.")]
    [Min(1)]
    public int MaxHealth = 24;
}
