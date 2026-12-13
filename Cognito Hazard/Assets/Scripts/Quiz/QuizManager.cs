using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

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

    private static readonly ButtonColor[] Colors = { ButtonColor.Red, ButtonColor.Yellow, ButtonColor.Blue, ButtonColor.Green };

    [SerializeField] private TMP_Text instructionText;
    [SerializeField] private TMP_Text bannerText;
    [SerializeField] private float noGoDuration = 1.2f;
    [SerializeField] private float pauseBetweenTrials = 0.4f;

    [Header("Generare test (multipli de 8 = perfect echilibrat pe culori)")]
    [Tooltip("0 = seed nou la fiecare rulare. Pune seed-ul din log ca sa reproduci exact o sesiune.")]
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

        Debug.Log("seed;index;word;ink;meaning;rule;congruent;pressed;correct;rt");
        int correct = 0;

        for (int index = 0; index < trials.Length; index++)
        {
            var trial = trials[index];
            Show(trial);
            pressed = ButtonColor.None;
            reactionTime = 0f;
            shownAt = Time.time;
            accepting = true;

            float deadline = trial.rule == Rule.NoGo
                ? shownAt + noGoDuration
                : float.PositiveInfinity;

            while (accepting && Time.time < deadline)
                yield return null;

            accepting = false;

            bool isCorrect = pressed == Expected(trial);
            if (isCorrect) correct++;

            Debug.Log($"{seed};{index};{trial.word};{trial.ink};{trial.meaning};{trial.rule};{trial.Congruent};{pressed};{isCorrect};{(pressed == ButtonColor.None ? "" : reactionTime.ToString("F3"))}");

            instructionText.text = "";
            bannerText.text = "";
            yield return new WaitForSeconds(pauseBetweenTrials);
        }

        instructionText.color = Color.white;
        instructionText.text = $"Final: {correct} din {trials.Length} corecte";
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
