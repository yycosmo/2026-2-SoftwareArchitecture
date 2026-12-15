using Fusion;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 1인칭 카메라가 시점을 빌린 플레이어의 몸을 화면에 맞게 보정합니다.
/// 화면에는 카메라에 붙은 1인칭 팔만 그리므로 몸과 등에 멘 가방은 그림자만 남기고,
/// 로컬 플레이어의 몸 방향을 프레임 단위 시선에 맞춥니다.
/// </summary>
// 손에 든 아이템이 LateUpdate에서 손 본 위치를 읽기 전에 몸 방향 보정을 끝내야 합니다.
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerLook))]
public sealed class PlayerFirstPersonPresentation : MonoBehaviour
{
    [Tooltip("몸 모델 루트를 찾을 캐릭터 Animator입니다. 비워 두면 자식에서 찾습니다.")]
    [SerializeField] private Animator characterAnimator;

    private PlayerLook look;
    private Transform modelRoot;
    private Quaternion modelLocalRotation = Quaternion.identity;
    private bool isFirstPersonActive;
    private bool isModelYawOverridden;
    private PlayerBackpack backpack;
    private NetworkObject hiddenBackpack;
    private Renderer[] hiddenBackpackRenderers;
    private ShadowCastingMode[] hiddenBackpackShadowModes;
    // 몸, 눈, 머리카락처럼 생존 모델 아래의 모든 렌더러입니다. 꺼져 있는 머리카락도 켜질 수 있으므로 함께 모읍니다.
    private Renderer[] bodyRenderers = System.Array.Empty<Renderer>();
    private ShadowCastingMode[] bodyShadowModes = System.Array.Empty<ShadowCastingMode>();

    private void Awake()
    {
        look = GetComponent<PlayerLook>();
        backpack = GetComponent<PlayerBackpack>();
        if (characterAnimator == null)
        {
            PlayerAnimatorController animatorController =
                GetComponentInChildren<PlayerAnimatorController>(true);
            characterAnimator = animatorController != null
                ? animatorController.GetComponent<Animator>()
                : null;
        }

        if (characterAnimator != null)
        {
            modelRoot = characterAnimator.transform;
            modelLocalRotation = modelRoot.localRotation;
        }
    }

    /// <summary>
    /// 카메라가 이 플레이어의 눈 위치를 사용하기 시작하거나 그만둘 때 호출합니다.
    /// </summary>
    public void SetFirstPersonActive(bool isActive)
    {
        if (isFirstPersonActive == isActive)
        {
            return;
        }

        isFirstPersonActive = isActive;
        if (isActive)
        {
            HideBody();
            return;
        }

        RestoreBody();
        RestoreHiddenBackpack();
    }

    private void OnDestroy()
    {
        RestoreHiddenBackpack();
        RestoreBody();
    }

    private void LateUpdate()
    {
        UpdateModelYaw();
        UpdateBackpackVisibility();
    }

    private void UpdateModelYaw()
    {
        if (modelRoot == null)
        {
            return;
        }

        if (!look.IsLocallyControlled || !look.RenderFollowsBody)
        {
            if (isModelYawOverridden)
            {
                modelRoot.localRotation = modelLocalRotation;
                isModelYawOverridden = false;
            }

            return;
        }

        // 네트워크 루트의 회전은 틱 단위로 적용되어 시선보다 늦으므로 모델만 시선 방향으로 돌립니다.
        float yawDelta = Mathf.DeltaAngle(
            transform.eulerAngles.y,
            look.RenderYaw);
        modelRoot.localRotation = modelLocalRotation;
        modelRoot.rotation =
            Quaternion.AngleAxis(yawDelta, Vector3.up) * modelRoot.rotation;
        isModelYawOverridden = true;
    }

    /// <summary>
    /// 몸은 그림자만 남겨 벽과 바닥에 비친 내 그림자는 그대로 보이게 합니다.
    /// 차량 탑승처럼 렌더러를 끄는 연출은 enabled만 바꾸므로 이 설정과 겹치지 않습니다.
    /// </summary>
    private void HideBody()
    {
        if (modelRoot == null)
        {
            return;
        }

        bodyRenderers = modelRoot.GetComponentsInChildren<Renderer>(true);
        bodyShadowModes = new ShadowCastingMode[bodyRenderers.Length];
        for (int i = 0; i < bodyRenderers.Length; i++)
        {
            bodyShadowModes[i] = bodyRenderers[i].shadowCastingMode;
            bodyRenderers[i].shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        }
    }

    private void RestoreBody()
    {
        for (int i = 0; i < bodyRenderers.Length; i++)
        {
            if (bodyRenderers[i] != null)
            {
                bodyRenderers[i].shadowCastingMode = bodyShadowModes[i];
            }
        }

        bodyRenderers = System.Array.Empty<Renderer>();
        bodyShadowModes = System.Array.Empty<ShadowCastingMode>();
    }

    private void UpdateBackpackVisibility()
    {
        NetworkObject backpackOnBack = FindBackpackOnBack();
        if (backpackOnBack == hiddenBackpack)
        {
            return;
        }

        RestoreHiddenBackpack();
        if (backpackOnBack == null)
        {
            return;
        }

        // 그림자는 남기고 모습만 숨겨 벽에 비친 내 그림자에서 가방이 사라지지 않게 합니다.
        hiddenBackpack = backpackOnBack;
        hiddenBackpackRenderers =
            backpackOnBack.GetComponentsInChildren<Renderer>(true);
        hiddenBackpackShadowModes =
            new ShadowCastingMode[hiddenBackpackRenderers.Length];
        for (int i = 0; i < hiddenBackpackRenderers.Length; i++)
        {
            hiddenBackpackShadowModes[i] =
                hiddenBackpackRenderers[i].shadowCastingMode;
            hiddenBackpackRenderers[i].shadowCastingMode =
                ShadowCastingMode.ShadowsOnly;
        }
    }

    private NetworkObject FindBackpackOnBack()
    {
        if (!isFirstPersonActive ||
            backpack == null ||
            backpack.Object == null ||
            !backpack.Object.IsValid ||
            backpack.IsHeldInFront)
        {
            return null;
        }

        return backpack.EquippedBackpackObject;
    }

    private void RestoreHiddenBackpack()
    {
        if (hiddenBackpackRenderers == null)
        {
            return;
        }

        for (int i = 0; i < hiddenBackpackRenderers.Length; i++)
        {
            if (hiddenBackpackRenderers[i] != null)
            {
                hiddenBackpackRenderers[i].shadowCastingMode =
                    hiddenBackpackShadowModes[i];
            }
        }

        hiddenBackpack = null;
        hiddenBackpackRenderers = null;
        hiddenBackpackShadowModes = null;
    }
}
