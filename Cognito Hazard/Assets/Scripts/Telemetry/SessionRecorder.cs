using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.XR;

public class SessionRecorder : MonoBehaviour
{
    private enum Phase { Baseline, Stress, Rest }

    private static readonly Dictionary<string, string> Columns = new Dictionary<string, string>
    {
        ["participants"] = "id,code,platform",
        ["runs"] = "id,participant_id,phase,started_at,ended_at,end_reason,app_version,seed,perceived_stress,sickness,presence,wall_speed,look_wall_sec,look_test_sec,lookback_count",
        ["trials"] = "run_id,trial_index,shown_at,word,ink,rule,congruent,expected,pressed,is_correct,reaction_time_ms,wall_proximity,look_wall_ms",
        ["heart_rate"] = "run_id,received_at,seq,bpm,status,ibi_ms"
    };
    private const string ParticipantKey = "Telemetry.ParticipantId";
    private const float LookHysteresis = 5f;

    private static bool participantFromRest;

    [SerializeField] private Phase phase;
    [SerializeField] private QuizManager quiz;

    [Header("Doar in scena de stres")]
    [SerializeField] private Transform wall;
    [Tooltip("Distanta (m) dintre fata peretelui si capul participantului la care Proximity ajunge la 1.")]
    [SerializeField] private float stopDistance = 0.5f;
    [Tooltip("Ecranul si butoanele. Privirea la oricare dintre ele inseamna privire la test.")]
    [SerializeField] private Transform[] testTargets;
    [Tooltip("Peste atatea grade fata de cea mai apropiata tinta, participantul se uita la perete.")]
    [SerializeField] private float lookAwayAngle = 45f;

    private readonly Dictionary<string, string> unwritten = new Dictionary<string, string>();
    private readonly Dictionary<string, List<object[]>> runRows = new Dictionary<string, List<object[]>>();
    private Coroutine upload;
    private HydraulicPressScript press;
    private Guid runId, participantId;
    private DateTime startedAt;
    private DateTime? endedAt;
    private string endReason;
    private int? seed;
    private bool runOpen;
    private int? stress, sickness, presence;
    private Vector3 playerAnchor, wallStart, wallLast;
    private float wallTravel, wallMovingSec, lookWallSec, lookTestSec, lookWallSecAtShown;
    private int lookbackCount;
    private bool lookingAtWall;

    public float Proximity => Mathf.Clamp01(1f - Gap(wall.position) / Gap(wallStart));

    public void MarkWallEnd()
    {
        if (endReason == null)
            endReason = "wall";
    }

    private string ParticipantCode => "P" + participantId.ToString("N").Substring(0, 8).ToUpperInvariant();

    public static string Folder => Path.Combine(Application.persistentDataPath, "telemetry");

    public static SessionRecorder StartRest()
    {
        var host = new GameObject("RestRecorder");
        host.SetActive(false);
        var recorder = host.AddComponent<SessionRecorder>();
        recorder.phase = Phase.Rest;
        host.SetActive(true);
        recorder.BeginRun(null);
        return recorder;
    }

    public void FinishRest()
    {
        EndRun("completed");
        CloseRun();
    }

    private void Awake()
    {
        LoadOrCreateParticipantId();
        if (phase == Phase.Rest) return;
        if (HeartRateReceiver.Instance == null) new GameObject("HeartRateReceiver").AddComponent<HeartRateReceiver>();
        if (phase == Phase.Stress)
        {
            wallStart = wall.position;
            press = wall.GetComponent<HydraulicPressScript>();
        }
        quiz.TestStarted += s => BeginRun(s);
        quiz.TrialShown += () => lookWallSecAtShown = lookWallSec;
        quiz.TrialCompleted += RecordTrial;
        quiz.TestEnded += () => EndRun(endReason ?? "completed");
        quiz.RatingsAnswered += (s, k, p) =>
        {
            (stress, sickness, presence) = (s, k, p);
            CloseRun();
            if (upload != null) StopCoroutine(upload);
            upload = StartCoroutine(SupabaseUploader.SendPending());
        };
        upload = StartCoroutine(SupabaseUploader.SendPending());
    }

    private void Update()
    {
        if (!runOpen || endedAt != null) return;
        RecordHeartRate();
        if (phase != Phase.Stress) return;

        TrackLook();
        TrackWall();
        if ((Proximity >= 1f || press.SequenceHasEnded) && endReason == null)
        {
            endReason = "wall";
            quiz.StopTest();
        }
    }

    private void OnDestroy()
    {
        if (!runOpen) return;
        if (endedAt == null) EndRun("aborted");
        CloseRun();
    }

    private void BeginRun(int? testSeed)
    {
        SaveParticipant();
        runId = Guid.NewGuid();
        startedAt = DateTime.UtcNow;
        seed = testSeed;
        if (phase == Phase.Stress)
        {
            playerAnchor = Camera.main.transform.position;
            wallLast = wall.position;
        }
        runOpen = true;
        Debug.Log($"[Telemetrie] {ParticipantCode} {phase}, run {runId}, seed {seed}, in {Folder}");
    }

    private void LoadOrCreateParticipantId()
    {
        bool reuse = phase == Phase.Stress || (phase == Phase.Baseline && participantFromRest);
        participantFromRest = phase == Phase.Rest;
        if (reuse && Guid.TryParse(PlayerPrefs.GetString(ParticipantKey), out participantId)) return;
        if (phase == Phase.Stress)
            Debug.LogWarning("[Telemetrie] Nu exista participant din Baseline; generez unul nou.");
        participantId = Guid.NewGuid();
        PlayerPrefs.SetString(ParticipantKey, participantId.ToString());
        PlayerPrefs.Save();
    }

    private void SaveParticipant()
    {
        string platform = XRSettings.isDeviceActive && !XRSettings.loadedDeviceName.StartsWith("Mock") ? "VR" : "PC";
        string path = PathFor("participants");
        if (!File.Exists(path))
        {
            Append("participants", participantId, ParticipantCode, platform);
            return;
        }
        AddRunRow("participants", participantId, ParticipantCode, platform);
        string saved = File.ReadAllLines(path)[1].Split(',')[2];
        if (saved != platform)
            Debug.LogError($"[Telemetrie] {ParticipantCode} a inceput pe {saved}, acum ruleaza pe {platform}.");
    }

    private void RecordTrial(QuizManager.TrialResult t)
    {
        bool isStress = phase == Phase.Stress;
        Append("trials", runId, t.index, t.shownAt, t.word, t.ink, t.rule, t.congruent, t.expected, t.pressed,
            t.isCorrect, t.reactionTimeMs,
            isStress ? Proximity : (float?)null,
            isStress ? (lookWallSec - lookWallSecAtShown) * 1000f : (float?)null);
    }

    private void RecordHeartRate()
    {
        var receiver = HeartRateReceiver.Instance;
        if (receiver == null) return;
        while (receiver.Pending.TryDequeue(out var p))
        {
            if (p.receivedUtc < startedAt) continue;
            Append("heart_rate", runId, p.receivedUtc, p.seq,
                p.hr > 0 ? p.hr : (int?)null,
                p.hrStatus != int.MinValue ? p.hrStatus : (int?)null,
                p.ibi);
        }
    }

    private void TrackLook()
    {
        Transform head = Camera.main.transform;
        float angle = testTargets.Min(t => Vector3.Angle(head.forward, t.position - head.position));
        bool nowAtWall = angle > (lookingAtWall ? lookAwayAngle - LookHysteresis : lookAwayAngle);
        if (nowAtWall && !lookingAtWall) lookbackCount++;
        lookingAtWall = nowAtWall;
        if (lookingAtWall) lookWallSec += Time.deltaTime;
        else lookTestSec += Time.deltaTime;
    }

    private float Gap(Vector3 wallPosition) =>
        Vector3.Dot(playerAnchor - wallPosition, wall.forward) - wall.lossyScale.z / 2f - stopDistance;

    private void TrackWall()
    {
        float step = Vector3.Distance(wall.position, wallLast);
        wallLast = wall.position;
        if (step == 0f) return;
        wallTravel += step;
        wallMovingSec += Time.deltaTime;
    }

    private void EndRun(string reason)
    {
        RecordHeartRate();
        endReason = reason;
        endedAt = DateTime.UtcNow;
    }

    private void CloseRun()
    {
        runOpen = false;
        bool isStress = phase == Phase.Stress;
        Append("runs", runId, participantId, phase, startedAt, endedAt, endReason, Application.version, seed,
            stress, sickness, presence,
            isStress && wallMovingSec > 0f ? wallTravel / wallMovingSec : (float?)null,
            isStress ? lookWallSec : (float?)null,
            isStress ? lookTestSec : (float?)null,
            isStress ? lookbackCount : (int?)null);
        SupabaseUploader.Enqueue(startedAt, runId, runRows, Columns);
        Debug.Log($"[Telemetrie] Run {runId} salvat ({endReason}).");
    }

    private string PathFor(string table) => Path.Combine(Folder, $"{ParticipantCode}_{table}.csv");

    private void AddRunRow(string table, params object[] values)
    {
        if (!runRows.TryGetValue(table, out var rows)) runRows[table] = rows = new List<object[]>();
        rows.Add(values);
    }

    private void Append(string table, params object[] values)
    {
        AddRunRow(table, values);
        unwritten.TryGetValue(table, out string waiting);
        unwritten[table] = waiting + ToCsvRow(values) + "\n";
        foreach (string name in unwritten.Keys.ToArray())
        {
            string path = PathFor(name);
            try
            {
                Directory.CreateDirectory(Folder);
                string header = File.Exists(path) ? "" : Columns[name] + "\n";
                File.AppendAllText(path, header + unwritten[name]);
                unwritten.Remove(name);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"[Telemetrie] Nu pot scrie {path}: {e.Message}");
            }
        }
    }

    public static string ToCsvRow(params object[] values) => string.Join(",", values.Select(Format));

    private static string Format(object value)
    {
        string text = value switch
        {
            null => "",
            bool b => b ? "true" : "false",
            DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            int[] list => "{" + string.Join(",", list) + "}",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture)
        };
        return text.IndexOfAny(new[] { ',', '"', '\n' }) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
