using Fusion;
using UnityEngine;

/// <summary>
/// 복제된 사망 상태를 읽어 사망 중에는 생존용 충돌체를 끄고, 부활하면 다시 켭니다.
/// 스켈레톤처럼 사망 시 모델을 시체로 교체하지 않고 뼈만 바닥에 남기는 몬스터는
/// 보이는 것이 없는데도 충돌체가 남아 플레이어를 막기 때문에 이 컴포넌트가 필요합니다.
/// 충돌체는 복제되지 않는 각 클라이언트의 로컬 물리 객체라서 State Authority에서만 끄면
/// 다른 클라이언트에는 반영되지 않습니다. 그래서 모든 클라이언트에서 호출되는 Render에서
/// 복제 상태를 반영합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkLifeState))]
public sealed class DeadStateColliderToggle : NetworkBehaviour
{
    [Tooltip("복제된 사망 상태를 제공하는 네트워크 생명 상태 컴포넌트입니다.")]
    [SerializeField] private NetworkLifeState lifeState;
    [Tooltip("사망 중 비활성화할 생존용 충돌체입니다. 비워 두면 같은 오브젝트의 충돌체를 사용합니다.")]
    [SerializeField] private Collider livingCollider;
    [Tooltip("부활 후 뼈가 다 모일 때까지도 충돌체를 꺼 두기 위한 뼈 흩어짐 연출입니다. 비워 두면 같은 오브젝트에서 찾고, 없으면 사망 여부만 봅니다.")]
    [SerializeField] private SkeletonBoneScatterView boneScatterView;

    // 같은 상태를 매 프레임 다시 적용하지 않도록 직전에 반영한 사망 여부를 기억합니다.
    private bool hasAppliedState;
    private bool appliedIsDead;

    private void Awake()
    {
        EnsureReferences();
    }

    private void OnValidate()
    {
        EnsureReferences();
    }

    public override void Spawned()
    {
        // 이미 죽어 있는 몬스터를 처음 보게 된 경우(사망 중 접속)에도 첫 프레임부터
        // 올바른 상태가 되도록 변화 여부를 따지지 않고 강제로 적용합니다.
        ApplyState(lifeState != null && lifeState.IsDead, true);
    }

    public override void Render()
    {
        if (lifeState == null)
        {
            return;
        }

        // 조립은 클라이언트마다 로컬로 끝나므로 충돌체도 각 클라이언트의 연출에 맞춰 켜집니다.
        bool isBoneScattered = boneScatterView != null && boneScatterView.IsBoneScattered;
        ApplyState(lifeState.IsDead || isBoneScattered, false);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        // 오브젝트가 재사용될 때 충돌체가 꺼진 채 남지 않게 되돌립니다.
        SetColliderEnabled(true);
        hasAppliedState = false;
    }

    private void EnsureReferences()
    {
        if (lifeState == null)
        {
            lifeState = GetComponent<NetworkLifeState>();
        }

        if (livingCollider == null)
        {
            livingCollider = GetComponent<Collider>();
        }

        if (boneScatterView == null)
        {
            boneScatterView = GetComponent<SkeletonBoneScatterView>();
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
        SetColliderEnabled(!isDead);
    }

    private void SetColliderEnabled(bool isEnabled)
    {
        if (livingCollider == null)
        {
            return;
        }

        livingCollider.enabled = isEnabled;
    }
}
