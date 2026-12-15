using MoreMountains.Tools;
using UnityEngine;

/// <summary>
/// 지금 보고 있는 구역과 정원 밝기에 맞춰 저택·정원 낮·정원 밤 배경음 루프를 섞어 재생합니다.
/// 네트워크로 맞추지 않고, 각 클라이언트가 LightingController의 구역·밝기 상태를 따라갑니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class AmbienceController : MonoBehaviour
{
    [Tooltip("구역과 정원 밝기를 알려 주는 조명 컨트롤러입니다.")]
    [SerializeField] private LightingController lightingController;
    [Tooltip("저택 실내에서 반복할 배경음입니다.")]
    [SerializeField] private AudioClip mansionLoop;
    [Tooltip("정원이 밝을 때 반복할 배경음입니다.")]
    [SerializeField] private AudioClip gardenDayLoop;
    [Tooltip("정원이 어두울 때 반복할 배경음입니다. 황혼 동안 밝기에 맞춰 낮 배경음과 섞입니다.")]
    [SerializeField] private AudioClip gardenNightLoop;
    [Tooltip("배경음 전체 크기입니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float volume = 1f;

    private AudioSource mansionSource;
    private AudioSource gardenDaySource;
    private AudioSource gardenNightSource;

    private void OnEnable()
    {
        // 조명이 첫 상태를 알리기 전의 기본값은 저택 실내라, 그 값을 쓰지 않고 무음으로 시작합니다.
        mansionSource = PlayLoop(mansionLoop);
        gardenDaySource = PlayLoop(gardenDayLoop);
        gardenNightSource = PlayLoop(gardenNightLoop);

        lightingController.GardenLightingChanged += HandleGardenLightingChanged;
    }

    private void OnDisable()
    {
        lightingController.GardenLightingChanged -= HandleGardenLightingChanged;

        FreeLoop(mansionSource);
        FreeLoop(gardenDaySource);
        FreeLoop(gardenNightSource);
        mansionSource = null;
        gardenDaySource = null;
        gardenNightSource = null;
    }

    private void HandleGardenLightingChanged(GardenLightingSnapshot snapshot)
    {
        mansionSource.volume = snapshot.IsGarden ? 0f : volume;
        gardenDaySource.volume = snapshot.IsGarden ? snapshot.GardenBrightness * volume : 0f;
        gardenNightSource.volume = snapshot.IsGarden ? (1f - snapshot.GardenBrightness) * volume : 0f;
    }

    private static AudioSource PlayLoop(AudioClip clip)
    {
        MMSoundManagerPlayOptions options = MMSoundManagerPlayOptions.Default;
        options.Loop = true;
        options.Volume = 0f;
        // Feel은 씬을 불러올 때 지속 표시가 없는 소리를 모두 끄므로, 수명은 이 컴포넌트가 직접 관리합니다.
        options.Persistent = true;
        return MMSoundManager.Instance.PlaySound(clip, options);
    }

    private static void FreeLoop(AudioSource source)
    {
        // 앱 종료 중에는 사운드 매니저와 풀이 먼저 사라질 수 있습니다.
        if (MMSoundManager.HasInstance && source != null)
        {
            MMSoundManager.Instance.FreeSound(source);
        }
    }
}
