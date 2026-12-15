using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkLifeState))]
public sealed class RagdollController : NetworkBehaviour, IDamageReaction
{
    [Tooltip("복제 사망 상태를 제공하는 네트워크 생명 상태 컴포넌트입니다.")]
    [SerializeField] private NetworkLifeState lifeState;
    [Tooltip("치명타를 맞은 방향으로 래그돌에 주는 초기 속도(m/s)입니다. 맞은 쪽으로 넘어지게 합니다. 공격이 날려 보낼 속도(트럭 충돌 등)를 정하면 그 속도를 대신 씁니다.")]
    [SerializeField, Min(0f)] private float deathImpulseSpeed = 4f;
    [Tooltip("생존 중 표시할 캐릭터 모델입니다.")]
    [FormerlySerializedAs("charObj")]
    [SerializeField] private GameObject characterModel;
    [Tooltip("사망 시 표시할 래그돌 모델입니다.")]
    [FormerlySerializedAs("ragdollObj")]
    [SerializeField] private GameObject ragdollModel;
    [Tooltip("생존 중 사용하는 루트 충돌체입니다.")]
    [SerializeField] private Collider livingCollider;

    private readonly List<BonePair> bonePairs = new();
    private Rigidbody[] ragdollBodies = System.Array.Empty<Rigidbody>();
    private bool hasAppliedState;
    private bool appliedIsDead;
    // 치명타로 래그돌이 받을 초기 속도와 몸 전체 각속도입니다. State Authority에서만 채워지고 래그돌 전환 때 한 번 씁니다.
    private Vector3 fatalHitVelocity;
    private Vector3 fatalHitAngularVelocity;

    /// <summary>
    /// 데스캠이 중심으로 삼을 래그돌 몸통입니다. 래그돌 계층에서 가장 위에 있는 Rigidbody(보통 골반)를 씁니다.
    /// </summary>
    public Transform DeathCameraFocus { get; private set; }

    private readonly struct BonePair
    {
        public BonePair(Transform livingBone, Transform ragdollBone)
        {
            LivingBone = livingBone;
            RagdollBone = ragdollBone;
        }

        public Transform LivingBone { get; }
        public Transform RagdollBone { get; }
    }

    private void Awake()
    {
        ResolveReferences();
        CacheRagdollRig();
        ApplyAlivePresentation();
        hasAppliedState = false;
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
        CacheRagdollRig();

        if (lifeState == null ||
            characterModel == null ||
            ragdollModel == null ||
            livingCollider == null)
        {
            return;
        }

        for (int i = 0; i < ragdollBodies.Length; i++)
        {
            Rigidbody body = ragdollBodies[i];
            if (body != null && !body.TryGetComponent(out NetworkTransform _))
            {
                Debug.LogWarning(
                    $"{nameof(RagdollController)}: {body.name} 래그돌 본에 NetworkTransform이 없습니다.",
                    this);
            }
        }
    }

    // NetworkHealth가 Died보다 먼저 호출하므로 같은 틱의 래그돌 전환에서 방향을 쓸 수 있습니다.
    public void OnDamageApplied(in DamageResult result)
    {
        if (!result.WasFatal)
        {
            return;
        }

        // 공격이 날려 보낼 속도를 정했으면 그대로 쓰고, 아니면 맞은 쪽으로 넘어지는 기본 넉백을 줍니다.
        if (result.Request.LaunchVelocity != Vector3.zero)
        {
            fatalHitVelocity = result.Request.LaunchVelocity;
            fatalHitAngularVelocity = result.Request.LaunchAngularVelocity;
            return;
        }

        Vector3 direction = result.Request.Direction;
        direction.y = 0f;
        fatalHitVelocity = direction.sqrMagnitude > Mathf.Epsilon
            ? direction.normalized * deathImpulseSpeed
            : Vector3.zero;
    }

    private void ResolveReferences()
    {
        lifeState ??= GetComponent<NetworkLifeState>();
        livingCollider ??= GetComponent<Collider>();
    }

    private void CacheRagdollRig()
    {
        bonePairs.Clear();
        ragdollBodies = ragdollModel != null
            ? ragdollModel.GetComponentsInChildren<Rigidbody>(true)
            : System.Array.Empty<Rigidbody>();
        DeathCameraFocus = FindRootBody(ragdollBodies);

        if (characterModel == null || ragdollModel == null)
        {
            return;
        }

        Transform livingRoot = characterModel.transform;
        Transform ragdollRoot = ragdollModel.transform;
        Transform[] ragdollTransforms =
            ragdollModel.GetComponentsInChildren<Transform>(true);

        for (int i = 0; i < ragdollTransforms.Length; i++)
        {
            Transform ragdollBone = ragdollTransforms[i];
            string relativePath = GetRelativePath(ragdollRoot, ragdollBone);
            Transform livingBone = string.IsNullOrEmpty(relativePath)
                ? livingRoot
                : livingRoot.Find(relativePath);
            if (livingBone != null)
            {
                bonePairs.Add(new BonePair(livingBone, ragdollBone));
            }
        }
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
        }
        else
        {
            ApplyAlivePresentation();
        }
    }

    private void ApplyDeadPresentation()
    {
        SetBodiesKinematic(true, true);

        if (ragdollModel != null)
        {
            ragdollModel.SetActive(true);
            CopyLivingPoseToRagdoll();
        }

        if (characterModel != null)
        {
            characterModel.SetActive(false);
        }

        if (livingCollider != null)
        {
            livingCollider.enabled = false;
        }

        if (HasStateAuthority)
        {
            SetBodiesKinematic(false, false);
            // 차량 출발 사망처럼 방향이 없으면 제자리에서 무너집니다.
            // 몸 전체를 한 덩어리로 보고 무게중심을 축으로 돌게 해, 관절끼리 서로 당기지 않고 같이 돕니다.
            Vector3 centerOfMass = GetRagdollCenterOfMass();
            for (int i = 0; i < ragdollBodies.Length; i++)
            {
                Rigidbody body = ragdollBodies[i];
                if (body == null)
                {
                    continue;
                }

                Vector3 bodyCenter = body.transform.TransformPoint(body.centerOfMass);
                body.linearVelocity = fatalHitVelocity +
                                      Vector3.Cross(fatalHitAngularVelocity, bodyCenter - centerOfMass);
                body.angularVelocity = fatalHitAngularVelocity;
            }
        }
    }

    private void ApplyAlivePresentation()
    {
        fatalHitVelocity = Vector3.zero;
        fatalHitAngularVelocity = Vector3.zero;
        SetBodiesKinematic(true, true);

        if (ragdollModel != null)
        {
            ragdollModel.SetActive(false);
        }

        if (characterModel != null)
        {
            characterModel.SetActive(true);
        }

        if (livingCollider != null)
        {
            livingCollider.enabled = true;
        }
    }

    // 래그돌 본들의 질량 가중 무게중심입니다. 자세를 막 옮긴 직후라 Rigidbody 대신 Transform 기준으로 계산합니다.
    private Vector3 GetRagdollCenterOfMass()
    {
        Vector3 weightedSum = Vector3.zero;
        float totalMass = 0f;
        for (int i = 0; i < ragdollBodies.Length; i++)
        {
            Rigidbody body = ragdollBodies[i];
            if (body == null)
            {
                continue;
            }

            weightedSum += body.transform.TransformPoint(body.centerOfMass) * body.mass;
            totalMass += body.mass;
        }

        return totalMass > 0f ? weightedSum / totalMass : transform.position;
    }

    private void CopyLivingPoseToRagdoll()
    {
        for (int i = 0; i < bonePairs.Count; i++)
        {
            BonePair pair = bonePairs[i];
            pair.RagdollBone.SetLocalPositionAndRotation(
                pair.LivingBone.localPosition,
                pair.LivingBone.localRotation);
        }
    }

    private void SetBodiesKinematic(bool isKinematic, bool clearVelocity)
    {
        for (int i = 0; i < ragdollBodies.Length; i++)
        {
            Rigidbody body = ragdollBodies[i];
            if (body == null)
            {
                continue;
            }

            if (clearVelocity && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            body.isKinematic = isKinematic;
        }
    }

    private static Transform FindRootBody(Rigidbody[] bodies)
    {
        Transform rootBody = null;
        int rootDepth = int.MaxValue;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i] == null)
            {
                continue;
            }

            Transform bodyTransform = bodies[i].transform;
            int depth = 0;
            for (Transform parent = bodyTransform.parent; parent != null; parent = parent.parent)
            {
                depth++;
            }

            if (depth < rootDepth)
            {
                rootDepth = depth;
                rootBody = bodyTransform;
            }
        }

        return rootBody;
    }

    private static string GetRelativePath(Transform root, Transform target)
    {
        if (target == root)
        {
            return string.Empty;
        }

        Stack<string> names = new();
        Transform current = target;
        while (current != null && current != root)
        {
            names.Push(current.name);
            current = current.parent;
        }

        return current == root
            ? string.Join("/", names)
            : string.Empty;
    }
}
