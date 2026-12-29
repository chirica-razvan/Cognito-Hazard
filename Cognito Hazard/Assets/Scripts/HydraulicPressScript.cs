using System;
using UnityEngine;

public class HydraulicPressScript : MonoBehaviour
{
    [SerializeField] private GameObject HydraulicPress;
    [SerializeField] private QuizManager quizManager;

    [Header("Sunete")]
    public AudioClip hydraulicSoundStart;
    public AudioClip hydraulicSoundLoop;
    public AudioClip hydraulicSoundEnd;
    [SerializeField, Range(0f, 1f)] private float volume = 1f;
    [SerializeField, Range(0f, 1f)] private float spatialBlend = 1f;
    [SerializeField] private float minDistance = 2.5f;
    [SerializeField] private float maxDistance = 40f;
    [SerializeField] private AudioRolloffMode rolloffMode = AudioRolloffMode.Linear;

    [Header("Mișcare")]
    [SerializeField] private Transform playerTarget;
    [SerializeField] private float stopGap = 0.5f;
    [SerializeField] private float distance = 35.5f;
    [SerializeField] private float durationInSeconds = 180f;

    public event Action SequenceEnded;

    private bool isMoving = false;
    private bool sequenceEnded = false;
    private float speed;
    private float distanceTraveled = 0f;
    private float moveDirection = 1f;

    private AudioSource startSource;
    private AudioSource loopSource;
    private AudioSource endSource;

    public bool IsMoving => isMoving;
    public bool SequenceHasEnded => sequenceEnded;
    public float DurationInSeconds => durationInSeconds;
    public float DistanceTraveled => distanceTraveled;
    public float TotalDistance => distance;
    public float Progress => distance > 0f ? Mathf.Clamp01(distanceTraveled / distance) : 0f;
    public float ElapsedTime => speed > 0f ? distanceTraveled / speed : 0f;

    void Awake()
    {
        if (quizManager == null)
            quizManager = FindFirstObjectByType<QuizManager>();

        startSource = CreateSource(hydraulicSoundStart, false);
        loopSource = CreateSource(hydraulicSoundLoop, true);
        endSource = CreateSource(hydraulicSoundEnd, false);

        if (quizManager != null)
        {
            quizManager.TestStarted += OnTestStarted;
            quizManager.TestEnded += OnTestEnded;
        }
    }

    void OnDestroy()
    {
        if (quizManager != null)
        {
            quizManager.TestStarted -= OnTestStarted;
            quizManager.TestEnded -= OnTestEnded;
        }
    }

    private void OnTestStarted(int seed)
    {
        sequenceEnded = false;
        StartMoving();
    }

    private void OnTestEnded()
    {
        EndSequence();
    }

    private AudioSource CreateSource(AudioClip clip, bool loop)
    {
        AudioSource source = HydraulicPress.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.playOnAwake = false;
        ApplyAudioSettings(source);
        return source;
    }

    private void ApplyAudioSettings(AudioSource source)
    {
        if (source == null) return;
        source.volume = volume;
        source.spatialBlend = spatialBlend;
        source.minDistance = Mathf.Max(0.1f, minDistance);
        source.maxDistance = Mathf.Max(source.minDistance + 0.1f, maxDistance);
        source.rolloffMode = rolloffMode;
    }

    public void StartMoving()
    {
        if (isMoving || sequenceEnded)
            return;

        if (playerTarget == null && Camera.main != null)
            playerTarget = Camera.main.transform;

        if (playerTarget != null)
        {
            float deltaZ = playerTarget.position.z - HydraulicPress.transform.position.z;
            float halfThickness = HydraulicPress.transform.lossyScale.z / 2f;
            distance = distanceTraveled + Mathf.Max(0f, Mathf.Abs(deltaZ) - halfThickness - stopGap);
            moveDirection = Mathf.Sign(deltaZ);
        }

        if (distanceTraveled >= distance)
            return;

        if (distanceTraveled == 0f)
            speed = distance / durationInSeconds;

        isMoving = true;
        PlayStartAndLoop();
        Debug.Log("Hydraulic Press is moving forward.");
    }

    public void StopMoving()
    {
        if (!isMoving)
            return;

        isMoving = false;
        PlayEnd();
        Debug.Log("Hydraulic Press has stopped moving.");
    }

    public void EndSequence()
    {
        if (sequenceEnded)
            return;

        sequenceEnded = true;
        isMoving = false;
        StopAllSounds();
        SequenceEnded?.Invoke();
    }

    public void StopAllSounds()
    {
        if (startSource != null) startSource.Stop();
        if (loopSource != null) loopSource.Stop();
        if (endSource != null) endSource.Stop();
    }

    private void PlayStartAndLoop()
    {
        endSource.Stop();

        double startTime = AudioSettings.dspTime + 0.05;
        double loopTime = startTime;

        if (hydraulicSoundStart != null)
        {
            startSource.PlayScheduled(startTime);
            loopTime += (double)hydraulicSoundStart.samples / hydraulicSoundStart.frequency;
        }

        if (hydraulicSoundLoop != null)
            loopSource.PlayScheduled(loopTime);
        Debug.Log($"Start={hydraulicSoundStart?.name}, Loop={hydraulicSoundLoop?.name}, End={hydraulicSoundEnd?.name}", this);

    }

    private void PlayEnd()
    {
        Debug.Log($"END de pe {name}, parcurs {distanceTraveled}/{distance}", this);
        startSource.Stop();
        loopSource.Stop();

        if (hydraulicSoundEnd != null)
            endSource.Play();
    }

    void Update()
    {
        ApplyAudioSettings(startSource);
        ApplyAudioSettings(loopSource);
        ApplyAudioSettings(endSource);

        if (!isMoving)
            return;

        float step = Mathf.Min(speed * Time.deltaTime, distance - distanceTraveled);

        HydraulicPress.transform.Translate(0f, 0f, moveDirection * step, Space.World);
        distanceTraveled += step;

        if (distanceTraveled >= distance)
            EndSequence();
    }
}