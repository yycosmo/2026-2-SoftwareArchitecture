/// <summary>
/// 씬 전환 뒤 남아 있으면 안 되는 일시 아이템 상태를 초기화하는 계약입니다.
/// </summary>
public interface IResettableItemState
{
    void ResetItemStateForSceneTransition();
}
