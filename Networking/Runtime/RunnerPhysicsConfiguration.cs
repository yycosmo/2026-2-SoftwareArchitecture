using Fusion;
using Fusion.Addons.Physics;

/// <summary>
/// 프로젝트의 서버 권위 3D 네트워크 물리 설정을 모든 Runner 생성 경로에 동일하게 적용합니다.
/// </summary>
internal static class RunnerPhysicsConfiguration
{
    /// <summary>
    /// Client는 서버 물리 결과를 보간하고 물리 쿼리에 필요한 Transform만 동기화합니다.
    /// </summary>
    public static RunnerSimulatePhysics3D Configure3D(NetworkRunner runner)
    {
        RunnerSimulatePhysics3D physicsSimulator =
            runner.GetComponent<RunnerSimulatePhysics3D>();

        if (physicsSimulator == null)
        {
            physicsSimulator =
                runner.gameObject.AddComponent<RunnerSimulatePhysics3D>();
        }

        physicsSimulator.ClientPhysicsSimulation =
            ClientPhysicsSimulation.SyncTransforms;
        return physicsSimulator;
    }
}
