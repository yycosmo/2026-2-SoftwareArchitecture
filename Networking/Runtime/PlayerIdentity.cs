using System;
using System.Threading;
using UnityEngine;

/// <summary>
/// [재접속] 이 기기(실행 인스턴스)의 플레이어 키를 한 번 만들어 PlayerPrefs에 보관합니다.
/// 연결이 끊긴 뒤 다시 들어올 때 같은 키를 보내야 호스트가 기존 아바타를 돌려줄 수 있으므로, 앱을 다시 켜도 같은 값을 씁니다.
/// </summary>
public static class PlayerIdentity
{
    private const string PrefsKey = "AlphaProject.PlayerKey";

    private static PlayerKey cachedKey;

#if !UNITY_EDITOR
    // 빌드에서 한 PC에 여러 인스턴스를 띄우면 PlayerPrefs를 함께 써서 키가 겹칩니다.
    // 실행 중인 인스턴스마다 이름 있는 Mutex로 칸 번호를 하나씩 잡아, 칸마다 다른 키를 씁니다.
    private const string InstanceMutexPrefix = "AlphaProject.PlayerKey.Instance.";
    private const int MaxInstanceSlots = 8;

    // 칸을 잡은 Mutex는 프로세스가 끝날 때까지 놓지 않도록 참조를 들고 있습니다. 읽지는 않으므로 미사용 경고를 끕니다.
#pragma warning disable CS0414
    private static Mutex instanceSlotMutex;
#pragma warning restore CS0414
#endif

    /// <summary>
    /// 이 인스턴스의 플레이어 키입니다. 처음 읽을 때 저장된 값을 불러오거나 새로 만듭니다.
    /// </summary>
    public static PlayerKey Local
    {
        get
        {
            if (!cachedKey.IsValid)
            {
                cachedKey = LoadOrCreate();
            }

            return cachedKey;
        }
    }

    private static PlayerKey LoadOrCreate()
    {
        string prefsKey = PrefsKey + GetInstanceSuffix();
        if (PlayerKey.TryParse(PlayerPrefs.GetString(prefsKey, string.Empty), out PlayerKey storedKey) &&
            storedKey.IsValid &&
            !storedKey.IsPlayerRefFallback)
        {
            return storedKey;
        }

        PlayerKey newKey = PlayerKey.FromGuid(Guid.NewGuid());
        PlayerPrefs.SetString(prefsKey, newKey.ToString());
        PlayerPrefs.Save();
        return newKey;
    }

    /// <summary>
    /// 같은 PC에서 동시에 실행한 인스턴스끼리 키가 겹치지 않도록 저장 키 뒤에 붙일 구분자를 만듭니다.
    /// </summary>
    private static string GetInstanceSuffix()
    {
#if UNITY_EDITOR
        // ParrelSync 클론은 원본과 PlayerPrefs(레지스트리)를 공유하지만 프로젝트 경로가 다르므로, 경로로 구분합니다.
        // 같은 프로젝트를 다시 열어도 경로가 같아 키가 유지됩니다.
        return "." + ComputeStableHash(Application.dataPath).ToString("x8");
#else
        int slot = AcquireInstanceSlot();
        return slot == 0 ? string.Empty : "." + slot;
#endif
    }

#if !UNITY_EDITOR
    /// <summary>
    /// 비어 있는 첫 칸 번호를 잡습니다. 혼자 실행하면 항상 0번이라, 다시 켜도 같은 키로 재접속합니다.
    /// Mutex를 쓸 수 없는 플랫폼에서는 0번을 씁니다.
    /// </summary>
    private static int AcquireInstanceSlot()
    {
        for (int slot = 0; slot < MaxInstanceSlots; slot++)
        {
            try
            {
                Mutex mutex = new Mutex(true, InstanceMutexPrefix + slot, out bool createdNew);
                if (createdNew)
                {
                    instanceSlotMutex = mutex;
                    return slot;
                }

                mutex.Dispose();
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    $"{nameof(PlayerIdentity)}: 인스턴스 칸을 확인하지 못해 기본 키를 씁니다. {exception.Message}");
                return 0;
            }
        }

        return 0;
    }
#endif

    /// <summary>
    /// 실행할 때마다 같은 값을 주는 FNV-1a 해시입니다. string.GetHashCode는 런타임에 따라 실행마다 달라질 수 있어 쓰지 않습니다.
    /// </summary>
    private static uint ComputeStableHash(string text)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;
        uint hash = offsetBasis;
        foreach (char character in text)
        {
            hash ^= character;
            hash *= prime;
        }

        return hash;
    }
}
