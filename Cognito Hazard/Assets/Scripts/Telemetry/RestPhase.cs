using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[RequireComponent(typeof(Button))]
public class RestPhase : MonoBehaviour
{
    private const int UiLayer = 5;

    [SerializeField] private float restSeconds = 120f;
    [SerializeField] private float pulseTimeout = 15f;
    [SerializeField] private float fadeSeconds = 2f;
    [SerializeField] private Color background = new Color(0.35f, 0.35f, 0.35f);
    [SerializeField] private string nextScene = "ControlScene";
    [SerializeField, TextArea] private string message =
        "Stai așezat, relaxează-te și respiră normal.\nTe rugăm să nu vorbești și să nu te miști.\n\nExperimentul continuă automat.";

    private Button button;
    private TMP_Text label;
    private float volumeBefore;
    private bool clicked, muted;

    private static bool HasPulse
    {
        get
        {
            var receiver = HeartRateReceiver.Instance;
            return receiver != null && !receiver.IsStale && receiver.Latest.IsValid && receiver.Latest.hr > 0;
        }
    }

    private void Awake()
    {
        button = GetComponent<Button>();
        label = GetComponentInChildren<TMP_Text>(true);
        button.onClick.AddListener(() => clicked = true);
        if (HeartRateReceiver.Instance == null) new GameObject("HeartRateReceiver").AddComponent<HeartRateReceiver>();
    }

    private IEnumerator Start()
    {
        while (!clicked) yield return null;
        yield return WaitForPulse();
        button.interactable = false;

        var cam = Camera.main;
        yield return FadeOut(cam);
        var bar = ShowMessage(cam);

        var recorder = SessionRecorder.StartRest();
        for (float t = 0f; t < restSeconds; t += Time.deltaTime)
        {
            bar.anchorMax = new Vector2(t / restSeconds, 1f);
            yield return null;
        }
        recorder.FinishRest();
        SceneManager.LoadScene(nextScene);
    }

    private void OnDestroy()
    {
        if (muted) AudioListener.volume = volumeBefore;
    }

    private IEnumerator WaitForPulse()
    {
        clicked = false;
        button.interactable = false;
        label.fontSizeMax = label.fontSize;
        label.fontSizeMin = 0f;
        label.enableAutoSizing = true;
        label.text = "Caut ceasul...";

        float giveUpAt = Time.time + pulseTimeout;
        while (!HasPulse && !clicked)
        {
            if (!button.interactable && Time.time > giveUpAt)
            {
                Debug.LogWarning("[Rest] Ceasul nu trimite puls valid.");
                label.text = "Ceas negăsit. Continuă fără puls";
                button.interactable = true;
            }
            yield return null;
        }
    }

    private IEnumerator FadeOut(Camera cam)
    {
        var cover = CreateCanvas("RestCover", cam.transform, 100, new Vector2(3f, 3f));
        cover.localPosition = Vector3.forward * 0.3f;
        var image = CreateImage("Cover", cover, Color.clear);

        var volumes = FindObjectsByType<Volume>(FindObjectsSortMode.None);
        var weights = System.Array.ConvertAll(volumes, v => v.weight);
        volumeBefore = AudioListener.volume;
        muted = true;

        for (float t = 0f; t < 1f;)
        {
            t = Mathf.Min(1f, t + Time.deltaTime / fadeSeconds);
            image.color = new Color(background.r, background.g, background.b, t);
            for (int i = 0; i < volumes.Length; i++) volumes[i].weight = weights[i] * (1f - t);
            AudioListener.volume = volumeBefore * (1f - t);
            yield return null;
        }

        GetComponentInParent<Canvas>().rootCanvas.enabled = false;
        cam.cullingMask = 1 << UiLayer;
    }

    private RectTransform ShowMessage(Camera cam)
    {
        var forward = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
        var canvas = CreateCanvas("RestMessage", cam.transform.parent, 101, new Vector2(1400f, 600f));
        canvas.localScale = Vector3.one * 0.001f;
        canvas.SetPositionAndRotation(cam.transform.position + forward * 2f, Quaternion.LookRotation(forward));

        var text = CreateChild("Text", canvas).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = label.font;
        text.fontSize = 60f;
        text.alignment = TextAlignmentOptions.Center;
        text.text = message;

        var track = CreateImage("Track", canvas, new Color(1f, 1f, 1f, 0.15f)).rectTransform;
        track.anchorMin = new Vector2(0.3f, 0f);
        track.anchorMax = new Vector2(0.7f, 0.015f);
        var bar = CreateImage("Bar", track, new Color(1f, 1f, 1f, 0.5f)).rectTransform;
        bar.anchorMax = Vector2.up;
        return bar;
    }

    private static RectTransform CreateCanvas(string name, Transform parent, int order, Vector2 size)
    {
        var rect = CreateChild(name, parent);
        var canvas = rect.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = order;
        rect.anchorMin = rect.anchorMax = Vector2.one * 0.5f;
        rect.sizeDelta = size;
        return rect;
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        var image = CreateChild(name, parent).gameObject.AddComponent<Image>();
        image.color = color;
        return image;
    }

    private static RectTransform CreateChild(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)) { layer = UiLayer }.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }
}
