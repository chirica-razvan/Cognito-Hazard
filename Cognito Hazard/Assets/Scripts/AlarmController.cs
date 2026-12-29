using UnityEngine;

public class AlarmController : MonoBehaviour
{
    [Header("Sincronizare cu presa hidraulica")]
    [SerializeField] private HydraulicPressScript hydraulicPress;
    [SerializeField] private float triggerTimeSeconds = 120f;

    [Header("Audio")]
    [SerializeField] private AudioClip alarmClip;
    [SerializeField, Range(0f, 1f)] private float volume = 0.5f;
    [SerializeField, Range(0f, 1f)] private float spatialBlend = 1f;
    [SerializeField] private float minDistance = 2f;
    [SerializeField] private float maxDistance = 30f;
    [SerializeField] private AudioRolloffMode rolloffMode = AudioRolloffMode.Linear;

    [Header("Testare rapida")]
    [SerializeField] private bool forceActiveForTesting = false;

    private AudioSource alarmSource;
    private bool alarmActive = false;
    private bool alarmPaused = false;
    private bool sequenceEnded = false;

    public bool IsAlarmActive => alarmActive;

    private void Awake()
    {
        if (hydraulicPress == null)
            hydraulicPress = FindFirstObjectByType<HydraulicPressScript>();

        if (hydraulicPress != null)
            hydraulicPress.SequenceEnded += EndSequence;

        alarmSource = gameObject.AddComponent<AudioSource>();
        alarmSource.clip = alarmClip;
        alarmSource.loop = true;
        alarmSource.playOnAwake = false;
        ApplyAudioSettings();

        if (hydraulicPress == null && !forceActiveForTesting)
            Debug.LogWarning("AlarmController: Nu am gasit HydraulicPressScript in scena.", this);
    }

    private void OnDestroy()
    {
        if (hydraulicPress != null)
            hydraulicPress.SequenceEnded -= EndSequence;
    }

    private void OnDisable()
    {
        StopAlarm();
    }

    private void Update()
    {
        if (sequenceEnded && !forceActiveForTesting)
            return;

        bool shouldBeActive = forceActiveForTesting ||
                              (hydraulicPress != null && hydraulicPress.ElapsedTime >= triggerTimeSeconds);

        if (!shouldBeActive)
        {
            if (alarmActive)
                StopAlarm();
            return;
        }

        if (!alarmActive)
        {
            alarmActive = true;
            StartAlarm();
        }

        bool canAdvance = forceActiveForTesting ||
                          hydraulicPress.IsMoving ||
                          hydraulicPress.Progress >= 1f;

        if (!canAdvance)
        {
            PauseAlarm();
            return;
        }

        if (alarmPaused)
            ResumeAlarm();

        ApplyAudioSettings();

        if (alarmClip != null && alarmSource.clip != alarmClip)
            StartAlarm();
    }

    private void ApplyAudioSettings()
    {
        if (alarmSource == null) return;

        alarmSource.volume = volume;
        alarmSource.spatialBlend = spatialBlend;
        alarmSource.minDistance = Mathf.Max(0.1f, minDistance);
        alarmSource.maxDistance = Mathf.Max(alarmSource.minDistance + 0.1f, maxDistance);
        alarmSource.rolloffMode = rolloffMode;
    }

    private void StartAlarm()
    {
        if (alarmSource == null || alarmClip == null) return;

        alarmSource.clip = alarmClip;
        alarmSource.loop = true;
        ApplyAudioSettings();
        alarmPaused = false;

        if (!alarmSource.isPlaying)
            alarmSource.Play();
    }

    private void PauseAlarm()
    {
        if (alarmSource == null || !alarmSource.isPlaying) return;

        alarmSource.Pause();
        alarmPaused = true;
    }

    private void ResumeAlarm()
    {
        if (alarmSource == null) return;

        if (alarmPaused)
        {
            alarmSource.UnPause();
            alarmPaused = false;
        }
        else if (!alarmSource.isPlaying && alarmClip != null)
        {
            StartAlarm();
        }
    }

    public void EndSequence()
    {
        sequenceEnded = true;
        StopAlarm();
    }

    [ContextMenu("Stop Alarm")]
    public void StopAlarm()
    {
        alarmActive = false;
        alarmPaused = false;

        if (alarmSource != null)
            alarmSource.Stop();
    }
}
