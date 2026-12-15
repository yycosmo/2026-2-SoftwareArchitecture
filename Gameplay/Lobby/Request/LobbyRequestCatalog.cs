using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// [의뢰] 의뢰 대상 아이템 목록과 의뢰 생성·보수 수치를 모은 설정입니다.
/// LobbySession 프리팹의 LobbyRequestBoard가 참조하며, State Authority가 로비에 들어올 때마다 이 설정으로 의뢰를 추가합니다.
/// 목록의 아이템마다 하나의 후보가 되고, 의뢰는 그 아이템 하나를 요구합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "LobbyRequestCatalog",
    menuName = "Game/Lobby/Lobby Request Catalog")]
public sealed class LobbyRequestCatalog : ScriptableObject
{
    [Serializable]
    public sealed class Entry
    {
        [Tooltip("[의뢰] 의뢰 대상이 될 수 있는 수집품입니다. 보수는 이 아이템의 판매가(Value)와 무게로 정합니다.")]
        public ValuableItemDefinition item;

        [Tooltip("[의뢰] 아이템을 무작위로 고를 때의 가중치입니다. 클수록 자주 뽑히고, 0이면 뽑히지 않습니다.")]
        [Min(0f)]
        public float weight = 1f;
    }

    [Header("대상 아이템")]
    [Tooltip("[의뢰] 의뢰 대상이 될 수 있는 아이템 목록입니다. 이미 올라와 있는 의뢰와 같은 아이템은 뽑히지 않습니다.")]
    [SerializeField] private Entry[] entries = Array.Empty<Entry>();

    [Header("의뢰 생성")]
    [Tooltip("[의뢰] LobbyRequestBoard가 로비에 들어올 때마다(최초 접속, InGame에서 복귀) 추가할 의뢰 수의 최소값입니다. 최소~최대 사이에서 무작위로 정하며, 의뢰 칸(최대 8개)에 빈 자리가 모자라면 빈 자리만큼만 추가합니다.")]
    [Range(0, LobbyRequestBoard.RequestCapacity)]
    [SerializeField] private int minRequestsPerLobbyVisit = 2;

    // 예전에는 고정 생성 수(requestsPerLobbyVisit) 한 칸이었으므로, 그 값을 최대값으로 이어받습니다.
    [Tooltip("[의뢰] LobbyRequestBoard가 로비에 들어올 때마다 추가할 의뢰 수의 최대값입니다. 최소값보다 작으면 최소값에 맞춥니다.")]
    [Range(0, LobbyRequestBoard.RequestCapacity)]
    [FormerlySerializedAs("requestsPerLobbyVisit")]
    [SerializeField] private int maxRequestsPerLobbyVisit = 4;

    [Header("의뢰 기간")]
    [Tooltip("[의뢰] LobbyRequestBoard가 의뢰를 올릴 때 남은 기간(일)을 뽑는 가중치입니다. 첫 칸이 1일, 둘째 칸이 2일, n번째 칸이 n일이 뽑힐 가중치입니다. 기간은 저택에 다녀올 때마다 1일씩 줄고, 0일인 채로 출발하면 그때 사라집니다. Treasure Hunter 의뢰 카드 왼쪽 위에 표시됩니다.")]
    [SerializeField] private float[] dayWeights = { 30f, 50f, 20f };

    [Header("의뢰 보수")]
    [Tooltip("[의뢰] 보수 = 판매가 + 기본 보너스(최소 ~ 최대 사이 무작위) + 판매가 × 판매가 보너스 비율 + 무게(kg) × kg당 보너스를 1 $ 단위로 올림한 값입니다. 의뢰 아이템을 팔면 판매가 대신 이 보수만 받습니다. 최소 보수는 1 $입니다. 이 칸은 기본 보너스의 최소값($)입니다.")]
    [Min(0f)]
    [SerializeField] private float minBonus = 10f;

    [Tooltip("[의뢰] 기본 보너스의 최대값($)입니다. 최소값보다 작으면 최소값에 맞춥니다.")]
    [Min(0f)]
    [SerializeField] private float maxBonus = 20f;

    [Tooltip("[의뢰] 판매가에 비례해 더하는 보너스 비율입니다. 0.2면 판매가의 20%를 더합니다.")]
    [Min(0f)]
    [SerializeField] private float valueBonusRatio = 0.2f;

    [Tooltip("[의뢰] 아이템 무게 1kg당 더하는 보너스($)입니다. 무거운 아이템을 들고 오는 수고를 보상합니다.")]
    [Min(0f)]
    [SerializeField] private float bonusPerKg = 1f;

    public int EntryCount => entries != null ? entries.Length : 0;

    /// <summary>
    /// 로비 한 번에 추가할 의뢰 수를 최소~최대(둘 다 포함) 사이에서 무작위로 정합니다. 빈 칸 수로 줄이는 것은 LobbyRequestBoard가 합니다.
    /// </summary>
    public int RollRequestsPerLobbyVisit()
    {
        int min = Mathf.Clamp(minRequestsPerLobbyVisit, 0, LobbyRequestBoard.RequestCapacity);
        int max = Mathf.Clamp(maxRequestsPerLobbyVisit, min, LobbyRequestBoard.RequestCapacity);
        return UnityEngine.Random.Range(min, max + 1);
    }

    /// <summary>
    /// 새 의뢰의 남은 기간(일)을 기간별 가중치(dayWeights)에 따라 뽑습니다. 가중치가 모두 0이면 1일입니다.
    /// </summary>
    public int RollDays()
    {
        float totalWeight = 0f;
        foreach (float weight in dayWeights)
        {
            totalWeight += weight;
        }

        float roll = UnityEngine.Random.Range(0f, totalWeight);
        for (int index = 0; index < dayWeights.Length; index++)
        {
            roll -= dayWeights[index];
            if (dayWeights[index] > 0f && roll <= 0f)
            {
                return index + 1;
            }
        }

        return 1;
    }

    /// <summary>
    /// 목록 번호의 대상 아이템을 읽습니다. 번호가 범위를 벗어나거나 비어 있으면 false를 반환합니다.
    /// </summary>
    public bool TryGetItem(int index, out ValuableItemDefinition item)
    {
        item = null;
        if (entries == null || index < 0 || index >= entries.Length || entries[index] == null)
        {
            return false;
        }

        item = entries[index].item;
        return item != null;
    }

    /// <summary>
    /// 목록 번호의 뽑기 가중치입니다. 비어 있는 항목은 0입니다.
    /// </summary>
    public float GetWeight(int index)
    {
        return TryGetItem(index, out _) ? Mathf.Max(0f, entries[index].weight) : 0f;
    }

    /// <summary>
    /// 판매가에 기본 보너스(무작위)·판매가 비례 보너스·무게 비례 보너스를 더해 보수를 정합니다. 1 $ 단위로 올림하고 최소 1 $입니다.
    /// </summary>
    public int RollReward(ValuableItemDefinition item)
    {
        int value = item != null ? Mathf.Max(0, item.Value) : 0;
        float weight = item != null ? item.Weight : 0f;
        double reward = Math.Ceiling(
            value * (1d + valueBonusRatio) +
            UnityEngine.Random.Range(minBonus, maxBonus) +
            weight * (double)bonusPerKg);
        return (int)Math.Clamp(reward, 1d, int.MaxValue);
    }

    private void OnValidate()
    {
        maxRequestsPerLobbyVisit = Mathf.Max(minRequestsPerLobbyVisit, maxRequestsPerLobbyVisit);
        for (int index = 0; index < dayWeights.Length; index++)
        {
            dayWeights[index] = Mathf.Max(0f, dayWeights[index]);
        }

        minBonus = Mathf.Max(0f, minBonus);
        maxBonus = Mathf.Max(minBonus, maxBonus);
        valueBonusRatio = Mathf.Max(0f, valueBonusRatio);
        bonusPerKg = Mathf.Max(0f, bonusPerKg);
        if (entries != null)
        {
            foreach (Entry entry in entries)
            {
                if (entry != null)
                {
                    entry.weight = Mathf.Max(0f, entry.weight);
                }
            }
        }
    }
}
