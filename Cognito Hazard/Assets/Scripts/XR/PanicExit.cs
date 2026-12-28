using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Samples.Hands;

public class PanicExit : MonoBehaviour
{
    [SerializeField] private MetaSystemGestureDetector gesture;
    [SerializeField] private float holdSeconds = 1f;

    private float held;

    private void Update()
    {
        var hand = MetaAimHand.left;
        bool pinching = hand != null && hand.isTracked.isPressed && hand.indexPressed.isPressed
            && gesture.systemGestureState.Value == MetaSystemGestureDetector.SystemGestureState.Started;
        bool escape = Keyboard.current != null && Keyboard.current.escapeKey.isPressed;
        held = pinching || escape ? held + Time.unscaledDeltaTime : 0f;
        if (held < holdSeconds) return;

        enabled = false;
        Debug.Log("[Panica] Participantul a iesit din aplicatie.");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.ExitPlaymode();
#else
        Application.Quit();
#endif
    }
}
