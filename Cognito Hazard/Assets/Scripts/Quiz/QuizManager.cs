using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class QuizManager : MonoBehaviour
{
    private enum ButtonColor { None = 0, Red = 1, Yellow = 2, Blue = 3, Green = 4 }
    private enum Rule { Ink, Word, NoGo }

    private struct Trial
    {
        public string word;
        public ButtonColor ink;
        public ButtonColor meaning;
        public Rule rule;
        public bool Congruent => ink == meaning;
    }

    public struct TrialResult
    {
        public int index;
        public DateTime shownAt;
        public string word, ink, rule, expected, pressed;
        public bool congruent, isCorrect;
        public float? reactionTimeMs;
    }

    public event Action<int> TestStarted;
    public event Action TrialShown;
    public event Action<TrialResult> TrialCompleted;
    public event Action TestEnded;
    public event Action<int, int, int?> RatingsAnswered;

    private static readonly ButtonColor[] Colors = { ButtonColor.Red, ButtonColor.Yellow, ButtonColor.Blue, ButtonColor.Green };

    [SerializeField] private TMP_Text instructionText;
    [SerializeField] private TMP_Text bannerText;
    [SerializeField] private float noGoDuration = 1.2f;
    [SerializeField] private float pauseBetweenTrials = 0.4f;

    [Tooltip("Doar in scena de stres.")]
    [SerializeField] private bool askPresence;

    [Tooltip("Scena incarcata dupa scor, la apasarea oricarui buton. Gol = testul se opreste la scor.")]
    [SerializeField] private string nextScene;

    [Header("Generare test (multipli de 8 = perfect echilibrat pe culori)")]
    [Tooltip("0 = seed nou la fiecare rulare. Pune seed-ul din runs.csv ca sa reproduci exact o sesiune.")]
    [SerializeField] private int seed;
    [SerializeField] private int inkTrials = 64;
    [SerializeField] private int wordTrials = 16;
    [SerializeField] private int noGoTrials = 16;
    [SerializeField] private int maxSameTypeInARow = 3;

    private Trial[] trials;
    private ButtonColor pressed;
    private bool accepting;
    private float shownAt;
    private float reactionTime;
    private bool stopped;
    private int rating;

    private void Start()
    {
        if (seed == 0) seed = Environment.TickCount & int.MaxValue | 1;
        trials = GenerateTrials(new System.Random(seed));
        StartCoroutine(RunTest());
    }

    // Apelata din Select Entered: Rosu=1, Galben=2, Albastru=3, Verde=4
    public void SubmitAnswer(int button)
    {
        if (!accepting) return;
        accepting = false;
        pressed = (ButtonColor)button;
        reactionTime = Time.time - shownAt;
    }

    public void StopTest() => stopped = true;

    private IEnumerator RunTest()
    {
        // Participantul porneste cand e pregatit; apasarile din numaratoare sunt ignorate (accepting = false).
        instructionText.color = Color.white;
        instructionText.text = "Apasa orice buton cand esti pregatit";
        bannerText.text = "";
        accepting = true;
        while (accepting) yield return null;

        for (int i = 3; i > 0; i--)
        {
            instructionText.text = i.ToString();
            yield return new WaitForSeconds(1f);
        }
        instructionText.text = "START";
        yield return new WaitForSeconds(0.75f);
        instructionText.text = "";
        yield return new WaitForSeconds(pauseBetweenTrials);

        TestStarted?.Invoke(seed);
        int correct = 0;

        for (int index = 0; index < trials.Length && !stopped; index++)
        {
            var trial = trials[index];
            Show(trial);
            pressed = ButtonColor.None;
            reactionTime = 0f;
            shownAt = Time.time;
            var shownAtUtc = DateTime.UtcNow;
            TrialShown?.Invoke();
            accepting = true;

            float deadline = trial.rule == Rule.NoGo
                ? shownAt + noGoDuration
                : float.PositiveInfinity;

            while (accepting && !stopped && Time.time < deadline)
                yield return null;

            accepting = false;
            if (stopped && pressed == ButtonColor.None) break;

            bool isCorrect = pressed == Expected(trial);
            if (isCorrect) correct++;

            TrialCompleted?.Invoke(new TrialResult
            {
                index = index,
                shownAt = shownAtUtc,
                word = trial.word,
                ink = trial.ink.ToString(),
                rule = trial.rule.ToString(),
                congruent = trial.Congruent,
                expected = Expected(trial).ToString(),
                pressed = pressed.ToString(),
                isCorrect = isCorrect,
                reactionTimeMs = pressed == ButtonColor.None ? null : reactionTime * 1000f
            });

            instructionText.text = "";
            bannerText.text = "";
            yield return new WaitForSeconds(pauseBetweenTrials);
        }

        TestEnded?.Invoke();

        instructionText.text = "";
        bannerText.text = "";
        yield return new WaitForSeconds(1f);
        yield return AskRating("Cat de stresat te-ai simtit?", 1, 10);
        int stress = rating;
        yield return AskRating("Cat de rau (ameteala, greata) ti-a fost?", 0, 10);
        int sickness = rating;
        int? presence = null;
        if (askPresence)
        {
            yield return AskRating("Cat de prezent te-ai simtit in camera?", 1, 10);
            presence = rating;
        }
        RatingsAnswered?.Invoke(stress, sickness, presence);

        bannerText.text = "";
        instructionText.text = $"Final: {correct} din {trials.Length} corecte";
        if (string.IsNullOrEmpty(nextScene)) yield break;

        instructionText.text += "\n<size=40%>Apasa orice buton pentru a continua experimentul";
        accepting = true;
        while (accepting) yield return null;
        SceneManager.LoadScene(nextScene);
    }

    private IEnumerator AskRating(string question, int min, int max)
    {
        rating = 5;
        instructionText.color = Color.white;
        bannerText.text = $"<size=60%>{question} ({min}-{max})";
        while (true)
        {
            instructionText.text = $"{rating}\n<size=40%>ROSU: -   VERDE: +   ALBASTRU: OK";
            accepting = true;
            while (accepting) yield return null;
            if (pressed == ButtonColor.Blue) yield break;
            if (pressed == ButtonColor.Red) rating = Mathf.Max(min, rating - 1);
            if (pressed == ButtonColor.Green) rating = Mathf.Min(max, rating + 1);
        }
    }

    // Set fix (aceeasi compozitie pentru toti), ordine amestecata per participant cu constrangeri.
    private Trial[] GenerateTrials(System.Random rng)
    {
        var pool = new List<Trial>();
        AddBlock(pool, Rule.Ink, inkTrials);
        AddBlock(pool, Rule.Word, wordTrials);
        AddBlock(pool, Rule.NoGo, noGoTrials);

        // Greedy aleator cu restart: la fiecare pas alege un item valid fata de cei de dinainte.
        for (int attempt = 0; attempt < 1000; attempt++)
        {
            var remaining = new List<Trial>(pool);
            var sequence = new List<Trial>(pool.Count);
            while (remaining.Count > 0)
            {
                var candidates = remaining.FindAll(t => IsValidNext(sequence, t));
                if (candidates.Count == 0) break;
                var pick = candidates[rng.Next(candidates.Count)];
                sequence.Add(pick);
                remaining.Remove(pick);
            }
            if (sequence.Count == pool.Count) return sequence.ToArray();
        }

        Debug.LogError($"QuizManager: nu am gasit o ordine valida (seed {seed}); folosesc amestecare simpla.");
        var fallback = pool.ToArray();
        for (int i = fallback.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (fallback[i], fallback[j]) = (fallback[j], fallback[i]);
        }
        return fallback;
    }

    // Jumatate congruente, jumatate incongruente; fiecare culoare de cerneala apare la fel de des.
    private static void AddBlock(List<Trial> pool, Rule rule, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int inkIndex = (i / 2) % Colors.Length;
            bool congruent = i % 2 == 0;
            int meaningIndex = congruent ? inkIndex : (inkIndex + 1 + (i / 8) % 3) % Colors.Length;
            pool.Add(new Trial
            {
                ink = Colors[inkIndex],
                meaning = Colors[meaningIndex],
                word = WordFor(Colors[meaningIndex]),
                rule = rule
            });
        }
    }

    private bool IsValidNext(List<Trial> sequence, Trial next)
    {
        if (sequence.Count == 0) return true;
        var prev = sequence[sequence.Count - 1];

        if (next.ink == prev.ink) return false;

        // Negative priming: distractorul ignorat la itemul anterior nu devine raspunsul corect acum.
        var expected = Expected(next);
        if (expected != ButtonColor.None && !prev.Congruent && expected == Distractor(prev)) return false;

        int run = 0;
        for (int i = sequence.Count - 1; i >= 0 && sequence[i].rule == next.rule && sequence[i].Congruent == next.Congruent; i--)
            run++;
        return run < maxSameTypeInARow;
    }

    private void Show(Trial trial)
    {
        instructionText.color = ToColor(trial.ink);
        instructionText.text = trial.rule == Rule.NoGo ? trial.word + " !" : trial.word;
        bannerText.text = trial.rule == Rule.Word ? "APASA CE SCRIE!" : "";
    }

    private static ButtonColor Expected(Trial trial) => trial.rule switch
    {
        Rule.Ink => trial.ink,
        Rule.Word => trial.meaning,
        _ => ButtonColor.None // la No-Go, corect inseamna sa nu apesi nimic
    };

    private static ButtonColor Distractor(Trial trial) => trial.rule switch
    {
        Rule.Ink => trial.meaning,
        Rule.Word => trial.ink,
        _ => ButtonColor.None
    };

    private static string WordFor(ButtonColor color) => color switch
    {
        ButtonColor.Red => "ROSU",
        ButtonColor.Yellow => "GALBEN",
        ButtonColor.Blue => "ALBASTRU",
        ButtonColor.Green => "VERDE",
        _ => ""
    };

    private static Color ToColor(ButtonColor color) => color switch
    {
        ButtonColor.Red => Color.red,
        ButtonColor.Yellow => Color.yellow,
        ButtonColor.Blue => Color.blue,
        ButtonColor.Green => Color.green,
        _ => Color.white
    };
}
