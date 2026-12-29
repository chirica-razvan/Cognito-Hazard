using System.Collections.Generic;
using UnityEngine;

public class StressLightingController : MonoBehaviour
{
    private struct LightState
    {
        public Light light;
        public float baseIntensity;
        public Color baseColor;
        public float noiseOffset;
        public float dipTimer;
        public float dipMultiplier;
    }

    [SerializeField] private HydraulicPressScript hydraulicPress;
    [SerializeField] private float triggerTimeSeconds = 60f;

    [Header("Lumini")]
    [SerializeField] private List<Light> targetLights = new List<Light>();
    [SerializeField] private bool autoFindLightsIfEmpty = true;

    [Header("Lumina ambientala")]
    [SerializeField] private bool affectAmbientLight = true;
    [SerializeField, Range(0f, 1f)] private float ambientStressMultiplier = 0.45f;
    [SerializeField, Range(0f, 1f)] private float ambientBlackoutMultiplier = 0.05f;
    [SerializeField] private Color ambientStressTint = new Color(0.7f, 0.12f, 0.12f);

    [Header("Flicker")]
    [SerializeField] private bool enableFlicker = true;
    [SerializeField, Range(0f, 1f)] private float minFlickerMultiplier = 0.15f;
    [SerializeField] private float minFlickerSpeed = 2.5f;
    [SerializeField] private float maxFlickerSpeed = 7.5f;
    [SerializeField, Range(0f, 1f)] private float dipChanceStart = 0.15f;
    [SerializeField, Range(0f, 1f)] private float dipChanceEnd = 0.5f;

    [Header("Schimbare culori")]
    [SerializeField] private bool enableColorShift = true;
    [SerializeField] private Color[] stressColors =
    {
        new Color(1f, 0.55f, 0.12f),
        new Color(1f, 0.22f, 0.05f),
        new Color(0.95f, 0.06f, 0.06f),
        new Color(0.55f, 0.04f, 0.16f),
        new Color(0.85f, 0.9f, 1f)
    };
    [SerializeField] private float minColorShiftSpeed = 0.2f;
    [SerializeField] private float maxColorShiftSpeed = 1.1f;
    [SerializeField, Range(0f, 1f)] private float colorBlendStrength = 0.85f;

    [Header("Blackouts")]
    [SerializeField] private bool enableBlackouts = true;
    [SerializeField] private float blackoutIntervalAtStartMin = 12f;
    [SerializeField] private float blackoutIntervalAtStartMax = 18f;
    [SerializeField] private float blackoutIntervalAtEndMin = 3f;
    [SerializeField] private float blackoutIntervalAtEndMax = 6f;
    [SerializeField] private float minBlackoutDuration = 0.15f;
    [SerializeField] private float maxBlackoutDuration = 0.75f;
    [SerializeField, Range(0f, 1f)] private float blackoutIntensityMultiplier = 0f;
    [SerializeField] private bool blackoutAffectsAllLights = true;
    [SerializeField] private float recoveryFlickerDuration = 0.35f;

    [Header("Audio loop")]
    [SerializeField] private AudioClip brokenLightLoopClip;
    [SerializeField, Range(0f, 1f)] private float brokenLightLoopVolume = 0.25f;
    [SerializeField, Range(0f, 1f)] private float brokenLightSpatialBlend = 0f;

    [SerializeField] private AudioSource sfxSource;
    [SerializeField] private AudioClip blackoutClip;
    [SerializeField] private AudioClip powerBackClip;

    [SerializeField] private bool forceActiveForTesting = false;
    [SerializeField, Range(0f, 1f)] private float testStressLevel = 0.5f;

    private readonly List<LightState> lightStates = new List<LightState>();
    private Color originalAmbientLight;
    private float originalAmbientIntensity;

    private bool effectsActive = false;
    private float stressLevel = 0f;
    private float colorPhase = 0f;

    private bool isInBlackout = false;
    private float blackoutTimer = 0f;
    private float nextBlackoutCountdown = 0f;
    private int singleBlackoutLightIndex = -1;
    private float recoveryFlickerTimer = 0f;
    private bool wasPressPaused = false;

    private AudioSource loopAudioSource;
    private bool loopAudioPaused = false;
    private bool sequenceEnded = false;

    public bool IsStressLightingActive => effectsActive;
    public float StressLevel => stressLevel;

    private void Awake()
    {
        if (hydraulicPress == null)
            hydraulicPress = FindFirstObjectByType<HydraulicPressScript>();

        if (hydraulicPress != null)
            hydraulicPress.SequenceEnded += EndSequence;

        if (targetLights.Count == 0 && autoFindLightsIfEmpty)
            targetLights.AddRange(FindObjectsByType<Light>(FindObjectsSortMode.None));

        originalAmbientLight = RenderSettings.ambientLight;
        originalAmbientIntensity = RenderSettings.ambientIntensity;

        loopAudioSource = gameObject.AddComponent<AudioSource>();
        loopAudioSource.clip = brokenLightLoopClip;
        loopAudioSource.loop = true;
        loopAudioSource.playOnAwake = false;
        loopAudioSource.volume = brokenLightLoopVolume;
        loopAudioSource.spatialBlend = brokenLightSpatialBlend;

        CacheLightStates();

        if (hydraulicPress == null && !forceActiveForTesting)
            Debug.LogWarning("StressLightingController: Nu am gasit HydraulicPressScript in scena.", this);

        if (lightStates.Count == 0)
            Debug.LogWarning("StressLightingController: Nu exista lumini asignate.", this);
    }

    private void CacheLightStates()
    {
        lightStates.Clear();
        for (int i = 0; i < targetLights.Count; i++)
        {
            Light l = targetLights[i];
            if (l == null) continue;

            lightStates.Add(new LightState
            {
                light = l,
                baseIntensity = l.intensity,
                baseColor = l.color,
                noiseOffset = i * 17.37f + Random.Range(0f, 10f)
            });
        }
    }

    private void OnDestroy()
    {
        if (hydraulicPress != null)
            hydraulicPress.SequenceEnded -= EndSequence;
    }

    private void OnDisable()
    {
        ResetLights();
    }

    private void Update()
    {
        if (sequenceEnded && !forceActiveForTesting)
            return;

        bool shouldBeActive = forceActiveForTesting ||
                              (hydraulicPress != null && hydraulicPress.ElapsedTime >= triggerTimeSeconds);

        if (!shouldBeActive)
        {
            if (effectsActive)
                ResetLights();
            return;
        }

        if (!effectsActive)
        {
            effectsActive = true;
            ScheduleNextBlackout();
            StartLoopAudio();
        }

        if (forceActiveForTesting)
        {
            stressLevel = testStressLevel;
        }
        else
        {
            float remainingDuration = Mathf.Max(0.01f, hydraulicPress.DurationInSeconds - triggerTimeSeconds);
            stressLevel = Mathf.Clamp01((hydraulicPress.ElapsedTime - triggerTimeSeconds) / remainingDuration);
        }

        bool canAdvanceEvents = forceActiveForTesting ||
                                hydraulicPress.IsMoving ||
                                hydraulicPress.Progress >= 1f;

        if (!canAdvanceEvents)
        {
            if (!wasPressPaused)
            {
                wasPressPaused = true;
                isInBlackout = false;
                singleBlackoutLightIndex = -1;
                PauseLoopAudio();
                ApplyLighting(advanceDipTimers: false);
            }
            return;
        }

        if (wasPressPaused)
            ResumeLoopAudio();
        wasPressPaused = false;

        UpdateLoopAudioSettings();
        UpdateBlackoutState();
        UpdateColorPhase();
        ApplyLighting(advanceDipTimers: true);
    }

    private void UpdateBlackoutState()
    {
        if (!enableBlackouts || lightStates.Count == 0)
        {
            isInBlackout = false;
            return;
        }

        if (recoveryFlickerTimer > 0f)
            recoveryFlickerTimer -= Time.deltaTime;

        if (isInBlackout)
        {
            blackoutTimer -= Time.deltaTime;
            if (blackoutTimer <= 0f)
            {
                isInBlackout = false;
                singleBlackoutLightIndex = -1;
                recoveryFlickerTimer = recoveryFlickerDuration;
                PlaySfx(powerBackClip);
                ScheduleNextBlackout();
            }
            return;
        }

        nextBlackoutCountdown -= Time.deltaTime;
        if (nextBlackoutCountdown <= 0f)
            TriggerBlackoutNow();
    }

    private void UpdateColorPhase()
    {
        if (!enableColorShift || stressColors == null || stressColors.Length == 0)
            return;

        float speed = Mathf.Lerp(minColorShiftSpeed, maxColorShiftSpeed, stressLevel);
        colorPhase += Time.deltaTime * speed;
    }

    private void ApplyLighting(bool advanceDipTimers)
    {
        float flickerSpeed = Mathf.Lerp(minFlickerSpeed, maxFlickerSpeed, stressLevel);
        float dipChance = Mathf.Lerp(dipChanceStart, dipChanceEnd, stressLevel);
        Color targetShiftColor = EvaluateStressColor();

        float averageIntensityRatio = 0f;

        for (int i = 0; i < lightStates.Count; i++)
        {
            LightState state = lightStates[i];
            if (state.light == null) continue;

            float intensityMultiplier = 1f;
            bool thisLightInBlackout = isInBlackout &&
                                       (blackoutAffectsAllLights || i == singleBlackoutLightIndex);

            if (thisLightInBlackout)
            {
                intensityMultiplier = blackoutIntensityMultiplier;
            }
            else if (enableFlicker)
            {
                float noise = Mathf.PerlinNoise(Time.time * flickerSpeed, state.noiseOffset);
                float smoothFlicker = Mathf.Lerp(minFlickerMultiplier, 1f, noise);

                float flickerWeight = Mathf.Lerp(0.35f, 1f, stressLevel);
                intensityMultiplier = Mathf.Lerp(1f, smoothFlicker, flickerWeight);

                if (advanceDipTimers)
                {
                    if (state.dipTimer > 0f)
                    {
                        state.dipTimer -= Time.deltaTime;
                    }
                    else if (Random.value < dipChance * Time.deltaTime)
                    {
                        state.dipTimer = Random.Range(0.06f, 0.16f);
                        state.dipMultiplier = Random.Range(0.05f, 0.35f);
                    }
                }

                if (state.dipTimer > 0f)
                    intensityMultiplier *= state.dipMultiplier;

                if (recoveryFlickerTimer > 0f)
                    intensityMultiplier *= Random.value > 0.45f ? 1f : minFlickerMultiplier;
            }

            state.light.intensity = state.baseIntensity * intensityMultiplier;

            if (enableColorShift && stressColors != null && stressColors.Length > 0)
            {
                float blend = colorBlendStrength * Mathf.Lerp(0.25f, 1f, stressLevel);
                state.light.color = Color.Lerp(state.baseColor, targetShiftColor, blend);
            }
            else
            {
                state.light.color = state.baseColor;
            }

            lightStates[i] = state;
            averageIntensityRatio += intensityMultiplier;
        }

        if (affectAmbientLight && lightStates.Count > 0)
        {
            averageIntensityRatio /= lightStates.Count;
            bool fullBlackout = isInBlackout && blackoutAffectsAllLights;

            if (fullBlackout)
            {
                RenderSettings.ambientLight = originalAmbientLight * ambientBlackoutMultiplier;
                RenderSettings.ambientIntensity = originalAmbientIntensity * ambientBlackoutMultiplier;
            }
            else
            {
                float ambientFactor = Mathf.Lerp(ambientStressMultiplier, 1f, averageIntensityRatio * 0.5f);
                Color tintedAmbient = Color.Lerp(originalAmbientLight, ambientStressTint, stressLevel * 0.5f);
                RenderSettings.ambientLight = tintedAmbient * ambientFactor;
                RenderSettings.ambientIntensity = originalAmbientIntensity * ambientFactor;
            }
        }
    }

    private Color EvaluateStressColor()
    {
        if (stressColors == null || stressColors.Length == 0)
            return Color.white;

        if (stressColors.Length == 1)
            return stressColors[0];

        float wrapped = Mathf.Repeat(colorPhase, stressColors.Length);
        int fromIndex = Mathf.FloorToInt(wrapped);
        int toIndex = (fromIndex + 1) % stressColors.Length;
        float t = wrapped - fromIndex;

        return Color.Lerp(stressColors[fromIndex], stressColors[toIndex], t);
    }

    private void ScheduleNextBlackout()
    {
        float minInterval = Mathf.Lerp(blackoutIntervalAtStartMin, blackoutIntervalAtEndMin, stressLevel);
        float maxInterval = Mathf.Lerp(blackoutIntervalAtStartMax, blackoutIntervalAtEndMax, stressLevel);
        nextBlackoutCountdown = Random.Range(minInterval, maxInterval);
    }

    private void StartLoopAudio()
    {
        if (loopAudioSource == null || brokenLightLoopClip == null) return;

        loopAudioSource.clip = brokenLightLoopClip;
        loopAudioSource.loop = true;
        loopAudioSource.volume = brokenLightLoopVolume;
        loopAudioSource.spatialBlend = brokenLightSpatialBlend;
        loopAudioPaused = false;

        if (!loopAudioSource.isPlaying)
            loopAudioSource.Play();
    }

    private void PauseLoopAudio()
    {
        if (loopAudioSource == null || !loopAudioSource.isPlaying) return;

        loopAudioSource.Pause();
        loopAudioPaused = true;
    }

    private void ResumeLoopAudio()
    {
        if (loopAudioSource == null) return;

        if (loopAudioPaused)
        {
            loopAudioSource.UnPause();
            loopAudioPaused = false;
        }
        else if (!loopAudioSource.isPlaying && brokenLightLoopClip != null)
        {
            StartLoopAudio();
        }
    }

    private void StopLoopAudio()
    {
        loopAudioPaused = false;
        if (loopAudioSource != null)
            loopAudioSource.Stop();
    }

    private void StopSfxAudio()
    {
        if (sfxSource != null)
            sfxSource.Stop();
    }

    public void EndSequence()
    {
        sequenceEnded = true;
        ResetLights();
    }

    private void UpdateLoopAudioSettings()
    {
        if (loopAudioSource == null) return;

        loopAudioSource.volume = brokenLightLoopVolume;
        loopAudioSource.spatialBlend = brokenLightSpatialBlend;

        if (brokenLightLoopClip != null && loopAudioSource.clip != brokenLightLoopClip)
            StartLoopAudio();
    }

    private void PlaySfx(AudioClip clip)
    {
        if (sfxSource != null && clip != null)
            sfxSource.PlayOneShot(clip);
    }

    [ContextMenu("Trigger Blackout Now")]
    public void TriggerBlackoutNow()
    {
        if (lightStates.Count == 0) return;

        isInBlackout = true;
        blackoutTimer = Random.Range(minBlackoutDuration, maxBlackoutDuration);
        singleBlackoutLightIndex = blackoutAffectsAllLights ? -1 : Random.Range(0, lightStates.Count);
        PlaySfx(blackoutClip);
    }

    [ContextMenu("Reset Lights")]
    public void ResetLights()
    {
        effectsActive = false;
        stressLevel = 0f;
        isInBlackout = false;
        blackoutTimer = 0f;
        recoveryFlickerTimer = 0f;
        singleBlackoutLightIndex = -1;
        wasPressPaused = false;
        StopLoopAudio();
        StopSfxAudio();

        for (int i = 0; i < lightStates.Count; i++)
        {
            LightState state = lightStates[i];
            state.dipTimer = 0f;
            state.dipMultiplier = 1f;
            lightStates[i] = state;

            if (state.light == null) continue;

            state.light.intensity = state.baseIntensity;
            state.light.color = state.baseColor;
        }

        if (affectAmbientLight)
        {
            RenderSettings.ambientLight = originalAmbientLight;
            RenderSettings.ambientIntensity = originalAmbientIntensity;
        }
    }
}
