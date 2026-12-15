using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 밤 진행도에 따라 씬의 조명 기구를 무작위 순서와 시점에 영구 소등합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LightFixtureOutageController : MonoBehaviour
{
    private readonly struct OutageEntry
    {
        public OutageEntry(LightFixtureController fixture, float threshold)
        {
            Fixture = fixture;
            Threshold = threshold;
        }

        public LightFixtureController Fixture { get; }
        public float Threshold { get; }
    }

    private readonly List<OutageEntry> outageEntries = new();

    private InGameClockState clockState;
    private int nextOutageIndex;
    private bool isInitialized;

    public void Bind(InGameClockState state)
    {
        Unbind();
        clockState = state;
        if (clockState == null)
        {
            return;
        }

        clockState.SnapshotChanged += HandleClockChanged;
        HandleClockChanged(clockState.Snapshot);
    }

    public void Unbind()
    {
        if (clockState != null)
        {
            clockState.SnapshotChanged -= HandleClockChanged;
        }

        clockState = null;
        outageEntries.Clear();
        nextOutageIndex = 0;
        isInitialized = false;
    }

    private void OnDisable()
    {
        Unbind();
    }

    private void HandleClockChanged(ClockSnapshot snapshot)
    {
        if (clockState == null ||
            !clockState.HasStateAuthority ||
            snapshot.Phase != InGameTimePhase.Night ||
            !TryInitializeOutages())
        {
            return;
        }

        float nightProgress = Mathf.Clamp01(snapshot.NightProgress);
        if (nightProgress <= 0f)
        {
            return;
        }

        while (nextOutageIndex < outageEntries.Count &&
               outageEntries[nextOutageIndex].Threshold <= nightProgress)
        {
            OutageEntry entry = outageEntries[nextOutageIndex];
            entry.Fixture?.TryPermanentlyExtinguish();
            nextOutageIndex++;
        }
    }

    private bool TryInitializeOutages()
    {
        if (isInitialized)
        {
            return true;
        }

        if (clockState.Runner == null)
        {
            return false;
        }

        LightFixtureController[] fixtures = FindObjectsByType<LightFixtureController>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.InstanceID);
        for (int i = 0; i < fixtures.Length; i++)
        {
            LightFixtureController fixture = fixtures[i];
            if (fixture == null ||
                fixture.gameObject.scene != gameObject.scene ||
                fixture.Runner != clockState.Runner)
            {
                continue;
            }

            float threshold = Mathf.Sqrt(Random.value);
            outageEntries.Add(new OutageEntry(fixture, threshold));
        }

        if (outageEntries.Count == 0)
        {
            return false;
        }

        outageEntries.Sort(CompareEntries);
        isInitialized = true;
        return true;
    }

    private static int CompareEntries(OutageEntry left, OutageEntry right)
    {
        int thresholdComparison = left.Threshold.CompareTo(right.Threshold);
        if (thresholdComparison != 0)
        {
            return thresholdComparison;
        }

        return left.Fixture.GetInstanceID().CompareTo(
            right.Fixture.GetInstanceID());
    }
}
