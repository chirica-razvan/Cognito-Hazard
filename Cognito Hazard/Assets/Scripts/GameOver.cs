using UnityEngine;

public class GameOver : MonoBehaviour
{
    [SerializeField] private HydraulicPressScript hydraulicPress;
    [SerializeField] private QuizManager quizManager;
    [SerializeField] private SessionRecorder sessionRecorder;

    private bool triggered = false;

    private void Awake()
    {
        if (hydraulicPress == null)
            hydraulicPress = FindFirstObjectByType<HydraulicPressScript>();
        if (quizManager == null)
            quizManager = FindFirstObjectByType<QuizManager>();
        if (sessionRecorder == null)
            sessionRecorder = FindFirstObjectByType<SessionRecorder>();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (triggered || !other.CompareTag("Hydraulic Wall"))
            return;

        triggered = true;

        if (sessionRecorder != null)
            sessionRecorder.MarkWallEnd();

        if (hydraulicPress != null)
            hydraulicPress.EndSequence();

        if (quizManager != null)
            quizManager.StopTest();

        Debug.Log("Game Over");
    }
}
