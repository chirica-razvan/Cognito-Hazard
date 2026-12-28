using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

// Puts the participant's head where the rig was placed in the scene (X/Z and heading), wherever they
// really are in the room. Height stays the real one. Runs at startup and again after a headset recenter.
[RequireComponent(typeof(XROrigin))]
public class SeatAligner : MonoBehaviour
{
    readonly List<XRInputSubsystem> subsystems = new();
    XROrigin origin;
    Vector3 seatPosition;
    Vector3 seatForward;

    void Awake()
    {
        origin = GetComponent<XROrigin>();
        seatPosition = transform.position;
        seatForward = transform.forward;
    }

    void OnEnable()
    {
        SubsystemManager.GetSubsystems(subsystems);
        foreach (var subsystem in subsystems)
            subsystem.trackingOriginUpdated += OnTrackingOriginUpdated;
        StartCoroutine(AlignWhenWorn());
    }

    void OnDisable()
    {
        foreach (var subsystem in subsystems)
            subsystem.trackingOriginUpdated -= OnTrackingOriginUpdated;
        StopAllCoroutines();
    }

    void OnTrackingOriginUpdated(XRInputSubsystem subsystem)
    {
        StopAllCoroutines();
        StartCoroutine(AlignWhenWorn());
    }

    IEnumerator AlignWhenWorn()
    {
        while (!IsHeadsetWorn())
            yield return null;

        // The camera gets the new tracking pose only on the following frames.
        yield return null;
        yield return null;

        origin.MatchOriginUpCameraForward(Vector3.up, seatForward);
        var offset = seatPosition - origin.Camera.transform.position;
        offset.y = 0f;
        transform.position += offset;
        Physics.SyncTransforms(); // otherwise the CharacterController can undo the move

        Debug.Log($"[SeatAligner] Head at {origin.Camera.transform.position}, origin mode {origin.CurrentTrackingOriginMode}");
    }

    static bool IsHeadsetWorn()
    {
        const InputTrackingState pose = InputTrackingState.Position | InputTrackingState.Rotation;
        var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        if (!head.TryGetFeatureValue(CommonUsages.trackingState, out var state) || (state & pose) != pose)
            return false;

        // After Build and Run the headset is often still on the desk; not every runtime reports presence.
        return !head.TryGetFeatureValue(CommonUsages.userPresence, out var worn) || worn;
    }
}
