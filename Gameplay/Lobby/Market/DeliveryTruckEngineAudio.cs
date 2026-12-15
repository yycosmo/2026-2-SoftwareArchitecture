using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 배송 트럭의 엔진 소리를 트럭 속도에 맞춰 이 기기에서 재생합니다.
/// 공회전 루프와 주행 루프를 함께 틀어 두고, 멈춰 있으면 공회전만, 일정 속도로 달리면 주행만 들리도록 섞습니다.
/// 속도가 붙을수록 주행 소리의 음 높이를 올려, 발송 구역 앞에서 서고 다시 출발하는 소리를 냅니다.
/// 트럭 위치와 속도는 모든 클라이언트가 같은 Tick으로 계산하므로 소리는 네트워크로 보내지 않습니다.
/// 보간된 위치로 움직이는 트럭 모델 아래에 두어 소리가 트럭을 매끄럽게 따라가게 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class DeliveryTruckEngineAudio : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 배송] 속도를 읽을 배송 트럭입니다.")]
    [SerializeField] private DeliveryTruck truck;

    [Tooltip("[로비 컴퓨터 배송] 멈춰 있을 때 들리는 공회전 루프입니다. 프리팹 볼륨은 0으로 두고 이 컴포넌트가 정합니다.")]
    [SerializeField] private AudioSource idleSource;

    [Tooltip("[로비 컴퓨터 배송] 달릴 때 들리는 주행 루프입니다. 프리팹 볼륨은 0으로 두고 이 컴포넌트가 정합니다.")]
    [SerializeField] private AudioSource driveSource;

    [Tooltip("[로비 컴퓨터 배송] 완전히 멈췄을 때 공회전 소리의 볼륨입니다.")]
    [SerializeField, Range(0f, 1f)] private float idleVolume = 0.2f;

    [Tooltip("[로비 컴퓨터 배송] 일정 속도로 달릴 때 주행 소리의 볼륨입니다.")]
    [SerializeField, Range(0f, 1f)] private float driveVolume = 0.35f;

    [Tooltip("[로비 컴퓨터 배송] 막 출발하거나 거의 멈췄을 때 주행 소리의 음 높이입니다. 일정 속도에서는 1입니다.")]
    [SerializeField, Range(0.1f, 1f)] private float lowSpeedDrivePitch = 0.7f;

    [Tooltip("[로비 컴퓨터 배송] 트럭이 나타난 뒤 엔진 소리가 0에서 정해진 볼륨까지 커지는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float fadeInSeconds = 0.5f;

    private float fade;

    private void OnEnable()
    {
        fade = 0f;
    }

    private void LateUpdate()
    {
        if (truck.Object == null || !truck.Object.IsValid)
        {
            return;
        }

        float speedRatio = Mathf.Clamp01(truck.GetRenderSpeed() / truck.CruiseSpeed);

        // 두 소리를 합친 크기가 섞는 도중에 줄지 않도록 cos/sin 곡선으로 나눕니다.
        float blend = speedRatio * Mathf.PI * 0.5f;
        fade = fadeInSeconds > 0f ? Mathf.MoveTowards(fade, 1f, Time.deltaTime / fadeInSeconds) : 1f;
        idleSource.volume = Mathf.Cos(blend) * idleVolume * fade;
        driveSource.volume = Mathf.Sin(blend) * driveVolume * fade;
        driveSource.pitch = Mathf.Lerp(lowSpeedDrivePitch, 1f, speedRatio);
    }
}
