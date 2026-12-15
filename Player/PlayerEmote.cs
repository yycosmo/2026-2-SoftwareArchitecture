using Fusion;
using UnityEngine;

/// <summary>
/// 춤 키로 춤을 켜고 끕니다. 맨손일 때만 출 수 있고, 손에 무언가 들거나(칸 바꾸기·줍기) 움직이거나
/// 점프·웅크리기·아이템 사용·피격이 있으면 바로 멈춥니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerEmote : NetworkBehaviour, IDamageReaction
{
    [Networked] public NetworkBool IsDancing { get; private set; }
    // 춤·점프·웅크리기·사용 누름을 판정할 이전 틱의 입력 버튼입니다.
    [Networked] private NetworkButtons PreviousButtons { get; set; }

    PlayerStatus status;
    PlayerInventory inventory;
    NetworkCharacterController cc;

    void Awake()
    {
        status = GetComponent<PlayerStatus>();
        inventory = GetComponent<PlayerInventory>();
        cc = GetComponent<NetworkCharacterController>();
    }

    public override void FixedUpdateNetwork()
    {
        bool hasInput = GetInput(out NetworkInputData input);
        NetworkButtons pressed = default;
        if (hasInput)
        {
            pressed = input.buttons.GetPressed(PreviousButtons);
            PreviousButtons = input.buttons;
        }

        if (!status.CanMove ||
            status.IsDead ||
            status.IsAttacking ||
            inventory.TryGetActiveHotbarItem(out _))
        {
            IsDancing = false;
            return;
        }

        if (!hasInput)
        {
            return;
        }

        if (input.moveInput.sqrMagnitude > 0f ||
            pressed.IsSet(PlayerInputButton.Jump) ||
            pressed.IsSet(PlayerInputButton.Crouch) ||
            pressed.IsSet(PlayerInputButton.UseItem))
        {
            IsDancing = false;
        }
        else if (pressed.IsSet(PlayerInputButton.Dance) && cc.Grounded)
        {
            IsDancing = !IsDancing;
        }
    }

    public void OnDamageApplied(in DamageResult result)
    {
        if (HasStateAuthority)
        {
            IsDancing = false;
        }
    }
}
