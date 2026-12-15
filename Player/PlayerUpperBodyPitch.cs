using UnityEngine;

/// <summary>
/// 시선 상하 각도를 상체 본에 나눠 적용해 몸이 시선을 따라 숙이고 젖혀지게 합니다. 로컬, 원격 모두 적용합니다.
/// </summary>
// 로컬 모델 yaw 보정(PlayerFirstPersonPresentation, -100) 뒤, 든 아이템이 LateUpdate에서 손 본을 읽기 전에 돌아야 합니다.
[DefaultExecutionOrder(-90)]
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerLook))]
public sealed class PlayerUpperBodyPitch : MonoBehaviour
{
    [Tooltip("몸 모델 Animator입니다. 비워 두면 자식의 PlayerAnimatorController에서 찾습니다.")]
    [SerializeField] private Animator characterAnimator;

    [Tooltip("시선 상하 각도 중 상체에 반영할 비율입니다. 1이면 시선과 같은 각도로 숙입니다.")]
    [SerializeField, Range(0f, 1f)] private float pitchWeight = 0.7f;

    private static readonly HumanBodyBones[] UpperBodyBones =
    {
        HumanBodyBones.Spine,
        HumanBodyBones.Chest,
        HumanBodyBones.UpperChest
    };

    private PlayerLook look;
    private Transform[] bones = System.Array.Empty<Transform>();

    private void Awake()
    {
        look = GetComponent<PlayerLook>();
        if (characterAnimator == null)
        {
            PlayerAnimatorController animatorController =
                GetComponentInChildren<PlayerAnimatorController>(true);
            characterAnimator = animatorController != null
                ? animatorController.GetComponent<Animator>()
                : null;
        }

        if (characterAnimator == null)
        {
            return;
        }

        var found = new System.Collections.Generic.List<Transform>(UpperBodyBones.Length);
        foreach (HumanBodyBones bone in UpperBodyBones)
        {
            Transform boneTransform = characterAnimator.GetBoneTransform(bone);
            if (boneTransform != null)
            {
                found.Add(boneTransform);
            }
        }

        bones = found.ToArray();
    }

    private void LateUpdate()
    {
        // 탑승, 사망처럼 몸이 시선을 따라 돌지 않는 동안에는 상체도 기울이지 않습니다.
        if (bones.Length == 0 || !look.RenderFollowsBody)
        {
            return;
        }

        float anglePerBone = look.RenderPitch * pitchWeight / bones.Length;
        Vector3 right = Quaternion.Euler(0f, look.RenderYaw, 0f) * Vector3.right;
        Quaternion delta = Quaternion.AngleAxis(anglePerBone, right);
        foreach (Transform bone in bones)
        {
            bone.rotation = delta * bone.rotation;
        }
    }
}
