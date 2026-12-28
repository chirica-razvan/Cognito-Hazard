using UnityEngine;

public class HydraulicPressScript : MonoBehaviour
{
    [SerializeField] private GameObject HydraulicPress;

    [Header("Sunete")]
    public AudioClip hydraulicSoundStart;
    public AudioClip hydraulicSoundLoop;
    public AudioClip hydraulicSoundEnd;
    [SerializeField, Range(0f, 1f)] private float volume = 1f;
    [SerializeField, Range(0f, 1f)] private float spatialBlend = 1f; // 0 = 2D, 1 = 3D
    [SerializeField] private float minDistance = 10f; // până la această distanță se aude la volum maxim

    [Header("Mișcare")]
    [SerializeField] private Transform playerTarget;
    [SerializeField] private float distance = 35.5f;
    [SerializeField] private float durationInSeconds = 180f;

    private bool isMoving = false;
    private float speed;
    private float distanceTraveled = 0f;
    private float moveDirection = 1f;

    private AudioSource startSource;
    private AudioSource loopSource;
    private AudioSource endSource;

    void Awake()
    {
        startSource = CreateSource(hydraulicSoundStart, false);
        loopSource = CreateSource(hydraulicSoundLoop, true);
        endSource = CreateSource(hydraulicSoundEnd, false);
    }

    private AudioSource CreateSource(AudioClip clip, bool loop)
    {
        // Sursa stă pe perete, ca sunetul să se miște odată cu el
        AudioSource source = HydraulicPress.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.playOnAwake = false;
        source.volume = volume;
        source.spatialBlend = spatialBlend;
        source.minDistance = minDistance;
        return source;
    }

    public void StartMoving()
    {
        if (isMoving)
            return;

        if (playerTarget != null)
        {
            float deltaZ = playerTarget.position.z - HydraulicPress.transform.position.z;
            distance = distanceTraveled + Mathf.Abs(deltaZ);
            moveDirection = Mathf.Sign(deltaZ);
        }

        if (distanceTraveled >= distance)
            return;

        // Viteza se calculează o singură dată, după ce știm distanța reală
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

    private void PlayStartAndLoop()
    {
        endSource.Stop();

        double startTime = AudioSettings.dspTime + 0.05;
        double loopTime = startTime;

        if (hydraulicSoundStart != null)
        {
            startSource.PlayScheduled(startTime);
            // Loop-ul începe exact când se termină Start
            loopTime += (double)hydraulicSoundStart.samples / hydraulicSoundStart.frequency;
        }

        if (hydraulicSoundLoop != null)
            loopSource.PlayScheduled(loopTime);
        Debug.Log($"Start={hydraulicSoundStart?.name}, Loop={hydraulicSoundLoop?.name}, End={hydraulicSoundEnd?.name}", this);

    }

    private void PlayEnd()
    {
        Debug.Log($"END de pe {name}, parcurs {distanceTraveled}/{distance}", this);
        // Stop() anulează și loop-ul programat, dacă Start încă se auzea
        startSource.Stop();
        loopSource.Stop();

        if (hydraulicSoundEnd != null)
            endSource.Play();
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
            StartMoving();

        if (Input.GetKeyDown(KeyCode.Backspace))
            StopMoving();

        if (!isMoving)
            return;

        float step = Mathf.Min(speed * Time.deltaTime, distance - distanceTraveled);

        HydraulicPress.transform.Translate(0f, 0f, moveDirection * step, Space.World);
        distanceTraveled += step;

        if (distanceTraveled >= distance)
            StopMoving();
    }
}