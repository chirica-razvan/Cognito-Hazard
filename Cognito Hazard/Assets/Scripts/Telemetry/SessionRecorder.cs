using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.XR;

public class SessionRecorder : MonoBehaviour
{
    private enum Phase { Baseline, Stress }

    private static readonly Dictionary<string, string> Columns = new Dictionary<string, string>
    {
        ["participants"] = "id,code,platform",
        ["runs"] = "id,participant_id,phase,started_at,ended_at,end_reason,app_version,seed,perceived_stress,sickness,presence,wall_speed,look_wall_sec,look_test_sec,lookback_count",
        ["trials"] = "run_id,trial_index,shown_at,word,ink,rule,congruent,expected,pressed,is_correct,reaction_time_ms,wall_proximity,look_wall_ms",
        ["heart_rate"] = "run_id,received_at,seq,bpm,status,ibi_ms"
    };
    private const float LookHysteresis = 5f;

    [Tooltip("Cod anonim (ex. P001). Acelasi in ambele scene pentru acelasi participant.")]
    [SerializeField] private string participantCode = "TEST";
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
    private Guid runId, participantId;
    private DateTime startedAt;
    private DateTime? endedAt;
    private string endReason;
    private int seed;
    private bool runOpen;
    private int? stress, sickness, presence;
    private Vector3 playerAnchor, wallStart, wallLast;
    private float wallTravel, wallMovingSec, lookWallSec, lookTestSec, lookWallSecAtShown;
    private int lookbackCount;
    private bool lookingAtWall;

    public float Proximity => Mathf.Clamp01(1f - Gap(wall.position) / Gap(wallStart));

    public static string Folder => Path.Combine(Application.persistentDataPath, "telemetry");

    private void Awake()
    {
        if (!Regex.IsMatch(participantCode, "^[A-Za-z0-9_-]+$"))
        {
            Debug.LogError($"[Telemetrie] Cod de participant invalid: '{participantCode}'. Testul nu porneste.");
            quiz.enabled = false;
            enabled = false;
            return;
        }
        if (phase == Phase.Stress) wallStart = wall.position;
        quiz.TestStarted += BeginRun;
        quiz.TrialShown += () => lookWallSecAtShown = lookWallSec;
        quiz.TrialCompleted += RecordTrial;
        quiz.TestEnded += () => EndRun(endReason ?? "completed");
        quiz.RatingsAnswered += (s, k, p) =>
        {
            (stress, sickness, presence) = (s, k, p);
            CloseRun();
        };
    }

    private void Update()
    {
        if (!runOpen || endedAt != null) return;
        RecordHeartRate();
        if (phase != Phase.Stress) return;

        TrackLook();
        TrackWall();
        if (Proximity >= 1f && endReason == null)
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

    private void BeginRun(int testSeed)
    {
        LoadOrCreateParticipant();
        runId = Guid.NewGuid();
        startedAt = DateTime.UtcNow;
        seed = testSeed;
        if (phase == Phase.Stress)
        {
            playerAnchor = Camera.main.transform.position;
            wallLast = wall.position;
        }
        runOpen = true;
        Debug.Log($"[Telemetrie] {participantCode} {phase}, run {runId}, seed {seed}, in {Folder}");
    }

    private void LoadOrCreateParticipant()
    {
        string platform = XRSettings.isDeviceActive && !XRSettings.loadedDeviceName.StartsWith("Mock") ? "VR" : "PC";
        string path = PathFor("participants");
        if (File.Exists(path))
        {
            string[] saved = File.ReadAllLines(path)[1].Split(',');
            participantId = Guid.Parse(saved[0]);
            if (saved[2] != platform)
                Debug.LogError($"[Telemetrie] {participantCode} a fost inregistrat pe {saved[2]}, acum ruleaza pe {platform}. Verifica codul participantului.");
            return;
        }
        if (phase == Phase.Stress)
            Debug.LogWarning($"[Telemetrie] {participantCode} nu are Baseline inregistrat. Verifica codul participantului.");
        participantId = Guid.NewGuid();
        Append("participants", participantId, participantCode, platform);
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
        Debug.Log($"[Telemetrie] Run {runId} salvat ({endReason}).");
    }

    private string PathFor(string table) => Path.Combine(Folder, $"{participantCode}_{table}.csv");

    private void Append(string table, params object[] values)
    {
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
