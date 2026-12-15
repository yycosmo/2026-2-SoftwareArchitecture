using Fusion;
using UnityEngine;

/// <summary>
/// 일반 문의 잠금 상태를 소유합니다. 잠긴 문은 열쇠로만 열립니다.
/// 잠금이 풀리면 해제 소리를 냅니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OpenableDoorController), typeof(NetworkFeedbackEmitter))]
public sealed class DoorLock : NetworkBehaviour
{
    [Tooltip("네트워크 생성 시 문을 잠긴 상태로 시작할지 결정합니다.")]
    [SerializeField] private bool startLocked;

    private NetworkFeedbackEmitter feedbackEmitter;
    private bool hasAppliedLockedState;
    private bool appliedLockedState;

    [Networked] public NetworkBool IsLocked { get; private set; }

    public bool IsSpawned => Object != null && Object.IsValid;

    private void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            IsLocked = startLocked;
        }

        hasAppliedLockedState = false;
    }

    // 잠금이 풀리는 순간 각 클라이언트가 해제 소리를 냅니다. 늦게 접속한 시점의 상태는 소리 없이 받아들입니다.
    public override void Render()
    {
        bool locked = IsLocked;
        bool shouldPlayUnlock = hasAppliedLockedState && appliedLockedState && !locked;
        appliedLockedState = locked;
        hasAppliedLockedState = true;

        if (shouldPlayUnlock)
        {
            feedbackEmitter.PlayLocalOneShot(FeedbackCueId.DoorUnlocked);
        }
    }

    /// <summary>상태 권한 측에서 문을 잠급니다.</summary>
    public void Lock()
    {
        if (HasStateAuthority)
        {
            IsLocked = true;
        }
    }

    /// <summary>상태 권한 측에서 잠금을 해제합니다.</summary>
    public void Unlock()
    {
        if (HasStateAuthority)
        {
            IsLocked = false;
        }
    }
}
