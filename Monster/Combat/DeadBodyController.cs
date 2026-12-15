using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkLifeState), typeof(Rigidbody))]
public sealed class DeadBodyController : NetworkBehaviour
{
    [Tooltip("복제 사망 상태를 제공하는 네트워크 생명 상태 컴포넌트입니다.")]
    [SerializeField] private NetworkLifeState lifeState;
    [Tooltip("생존 중 표시할 캐릭터 모델입니다.")]
    [FormerlySerializedAs("charObj")]
    [SerializeField] private GameObject characterModel;
    [Tooltip("사망 시 표시할 모델입니다. 생존 모델과 같은 뼈 구조여야 하며, 죽는 순간의 생존 모델 자세를 그대로 옮겨 받습니다.")]
    [FormerlySerializedAs("ragdollObj")]
    [SerializeField] private GameObject deadModel;
    [Tooltip("사망 순간 몸이 앞으로 넘어지도록 주는 회전 속도(rad/s)입니다. 몸 오른쪽 축을 돌아 윗부분이 앞으로 기웁니다.")]
    [SerializeField, Min(0f)] private float fallAngularSpeed = 1.5f;

    Rigidbody rb;
    BoxCollider deadBodyCollider;

    // 사망 모델 뼈와 같은 경로의 생존 모델 뼈입니다. 죽는 순간의 자세를 사망 모델에 옮겨 그 자세로 굳힙니다.
    private readonly List<(Transform Living, Transform Dead)> bonePairs = new();

    private bool hasAppliedState;
    private bool appliedIsDead;

    private void Awake()
    {
        ResolveReferences();
        CacheBonePairs();
        ApplyAlivePresentation();
        hasAppliedState = false;
        deadBodyCollider.enabled = false;
    }

    public override void Spawned()
    {
        ApplyState(lifeState != null && lifeState.IsDead, true);
    }

    public override void Render()
    {
        if (lifeState == null)
        {
            return;
        }

        ApplyState(lifeState.IsDead, false);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        ApplyAlivePresentation();
        hasAppliedState = false;
    }

    private void OnValidate()
    {
        ResolveReferences();
    }

    private void ResolveReferences()
    {
        lifeState ??= GetComponent<NetworkLifeState>();

        if (rb == null)
        {
            rb = GetComponent<Rigidbody>();
        }

        if (deadBodyCollider == null)
        {
            deadBodyCollider = GetComponent<BoxCollider>();
        }

        SetRigidbody(false);
    }

    void SetRigidbody(bool enable)
    {
        rb.isKinematic = !enable;
        rb.useGravity = enable;
    }

    private void ApplyState(bool isDead, bool force)
    {
        if (!force && hasAppliedState && appliedIsDead == isDead)
        {
            return;
        }

        hasAppliedState = true;
        appliedIsDead = isDead;
        if (isDead)
        {
            ApplyDeadPresentation();

            // 물리는 State Authority만 계산하므로 넘어뜨리는 회전도 그쪽에서만 줍니다.
            // 이미 죽은 채로 스폰된 경우(force)에는 넘어지는 과정을 다시 만들지 않습니다.
            if (!force && HasStateAuthority)
            {
                rb.angularVelocity = transform.right * fallAngularSpeed;
            }
        }
        else
        {
            ApplyAlivePresentation();
        }
    }

    private void ApplyDeadPresentation()
    {
        gameObject.layer = LayerMask.NameToLayer("CharacterDead");
        deadBodyCollider.enabled = true;

        if (deadModel != null)
        {
            deadModel.SetActive(true);
            CopyLivingPoseToDeadModel();
        }

        if (characterModel != null)
        {
            characterModel.SetActive(false);
        }

        SetRigidbody(true);
    }

    private void CacheBonePairs()
    {
        bonePairs.Clear();
        if (characterModel == null || deadModel == null)
        {
            return;
        }

        Transform livingRoot = characterModel.transform;
        Transform deadRoot = deadModel.transform;
        foreach (Transform deadBone in deadModel.GetComponentsInChildren<Transform>(true))
        {
            if (deadBone == deadRoot)
            {
                continue;
            }

            Transform livingBone = livingRoot.Find(GetRelativePath(deadRoot, deadBone));
            if (livingBone != null)
            {
                bonePairs.Add((livingBone, deadBone));
            }
        }
    }

    private void CopyLivingPoseToDeadModel()
    {
        foreach ((Transform living, Transform dead) in bonePairs)
        {
            dead.SetLocalPositionAndRotation(living.localPosition, living.localRotation);
        }
    }

    private static string GetRelativePath(Transform root, Transform target)
    {
        Stack<string> names = new();
        for (Transform current = target; current != root; current = current.parent)
        {
            names.Push(current.name);
        }

        return string.Join("/", names);
    }

    private void ApplyAlivePresentation()
    {
        if (deadModel != null)
        {
            deadModel.SetActive(false);
        }

        if (characterModel != null)
        {
            characterModel.SetActive(true);
        }
    }
}
