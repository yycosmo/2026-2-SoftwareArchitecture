using UnityEngine;

public sealed class BootstrapStartup : MonoBehaviour
{
    [Tooltip("애플리케이션의 영구 서비스를 소유하는 Root입니다.")]
    [SerializeField] private PersistentRoot persistentRoot;

    private void Start()
    {
        if (persistentRoot == null)
        {
            Debug.LogError(
                $"{nameof(BootstrapStartup)}: {nameof(PersistentRoot)}가 연결되지 않았습니다.",
                this);
            return;
        }

        persistentRoot.StartApplication();
    }
}
