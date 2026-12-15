using Fusion;
using UnityEngine;

public sealed class NetworkInputGateway : MonoBehaviour
{
    private INetworkInputSource inputSource;
    private RunnerCallbackHub callbackHub;

    public void BindCallbacks(RunnerCallbackHub callbacks)
    {
        if (callbackHub == callbacks)
        {
            return;
        }

        UnbindCallbacks();
        callbackHub = callbacks;
        if (callbackHub != null)
        {
            callbackHub.InputRequested += HandleInputRequested;
        }
    }

    public void UnbindCallbacks()
    {
        if (callbackHub != null)
        {
            callbackHub.InputRequested -= HandleInputRequested;
        }

        callbackHub = null;
    }

    public void BindInputSource(INetworkInputSource source) =>
        inputSource = source;

    public void UnbindInputSource(INetworkInputSource source)
    {
        if (ReferenceEquals(inputSource, source))
        {
            inputSource = null;
        }
    }

    private void OnDisable() => UnbindCallbacks();

    private void HandleInputRequested(NetworkRunner runner, NetworkInput input)
    {
        if (inputSource != null)
        {
            input.Set(inputSource.ConsumeNetworkInput());
        }
    }
}
