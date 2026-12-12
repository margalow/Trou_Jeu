using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Game flow + all the UI, built from code (no scene setup needed, it spawns itself at startup):
///   start -> menu screen with leaderboard + "Nouvelle partie"
///   game  -> HUD, on starvation -> end screen (score, name entry, leaderboard, "Rejouer" / "Quitter")
///   "Rejouer" reloads the scene and goes straight to the game.
/// The score is the number of hunger cycles survived.
/// </summary>
public class GameFlow : MonoBehaviour
{
    private enum Screen { Menu, Playing, End }

    private static GameFlow instance;

    private BacteriaHunger bacteria;
    private Screen screen;
    private bool skipMenuOnNextLoad;
    private bool scoreSaved;
    private int finalScore;

    private GameObject menuPanel, hudPanel, endPanel;
    private Text menuLeaderboardText, endLeaderboardText, endScoreText;
    private Text hudCycleText, hudEatenText, hudTimerText;
    private InputField nameInput;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Spawn()
    {
        if (instance != null)
            return;

        Debug.Log("[GameFlow] spawn");
        var go = new GameObject("GameFlow");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GameFlow>();
    }

    private void Awake()
    {
        BuildUI();
        SceneManager.sceneLoaded += OnSceneLoaded;
        BeginScene(skipMenu: false); // Spawn runs after the first scene is already loaded
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Time.timeScale = 1f;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BeginScene(skipMenuOnNextLoad);
        skipMenuOnNextLoad = false;
    }

    private void BeginScene(bool skipMenu)
    {
        bacteria = FindAnyObjectByType<BacteriaHunger>();
        if (bacteria != null)
            bacteria.OnStarved += OnStarved;

        scoreSaved = false;
        if (skipMenu)
            StartGame();
        else
            ShowMenu();
    }

    // ---------- Flow ----------

    private void ShowMenu()
    {
        screen = Screen.Menu;
        Time.timeScale = 0f;
        menuLeaderboardText.text = FormatLeaderboard();
        SetPanels(menu: true);
    }

    private void StartGame()
    {
        screen = Screen.Playing;
        Time.timeScale = 1f;
        SetPanels(hud: true);
    }

    private void OnStarved()
    {
        screen = Screen.End;
        finalScore = bacteria.CycleCount;
        Time.timeScale = 0f;
        endScoreText.text = $"Score : {finalScore}";
        endLeaderboardText.text = FormatLeaderboard();
        nameInput.text = PlayerPrefs.GetString("playerName", "");
        SetPanels(end: true);
    }

    private void SaveScore()
    {
        if (scoreSaved)
            return;

        scoreSaved = true;
        PlayerPrefs.SetString("playerName", nameInput.text);
        Leaderboard.Add(nameInput.text, finalScore);
    }

    private void Replay()
    {
        SaveScore();
        skipMenuOnNextLoad = true;
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void Quit()
    {
        SaveScore();
#if UNITY_WEBGL && !UNITY_EDITOR
        // Can't close a browser tab: go back to the menu instead.
        skipMenuOnNextLoad = false;
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
#elif UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void Update()
    {
        if (screen != Screen.Playing || bacteria == null)
            return;

        hudCycleText.text = $"Cycle {bacteria.CycleCount + 1}";
        hudEatenText.text = $"{bacteria.EatenThisCycle} / {bacteria.CurrentQuota}";
        hudTimerText.text = $"{Mathf.Max(0f, bacteria.TimeLeft):0.0} s";
    }

    private string FormatLeaderboard()
    {
        var entries = Leaderboard.Load();
        if (entries.Count == 0)
            return "Aucun score pour l'instant";

        var sb = new StringBuilder();
        for (int i = 0; i < entries.Count; i++)
            sb.AppendLine($"{i + 1,2}.  {entries[i].name}  -  {entries[i].score}");
        return sb.ToString();
    }

    private void SetPanels(bool menu = false, bool hud = false, bool end = false)
    {
        menuPanel.SetActive(menu);
        hudPanel.SetActive(hud);
        endPanel.SetActive(end);
    }

    // ---------- UI construction ----------

    private static Font font;

    private void BuildUI()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        if (FindAnyObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            es.transform.SetParent(transform);
        }

        var canvasGo = new GameObject("UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = 0.5f;
        var root = (RectTransform)canvasGo.transform;

        // Menu: leaderboard + new game
        menuPanel = MakePanel(root, "Menu", new Vector2(640, 560));
        MakeText(menuPanel.transform, "Title", "Meilleurs scores", 44, TextAnchor.MiddleCenter, new Vector2(0, 230), new Vector2(600, 70));
        menuLeaderboardText = MakeText(menuPanel.transform, "Leaderboard", "", 30, TextAnchor.UpperCenter, new Vector2(0, 20), new Vector2(560, 380));
        MakeButton(menuPanel.transform, "Nouvelle partie", new Vector2(0, -230), StartGame);

        // HUD
        hudPanel = new GameObject("HUD", typeof(RectTransform));
        hudPanel.transform.SetParent(root, false);
        Stretch((RectTransform)hudPanel.transform);
        hudCycleText = MakeText(hudPanel.transform, "Cycle", "", 32, TextAnchor.UpperLeft, Vector2.zero, new Vector2(300, 50), TopLeft(20, -20));
        hudEatenText = MakeText(hudPanel.transform, "Eaten", "", 32, TextAnchor.UpperCenter, Vector2.zero, new Vector2(300, 50), TopCenter(-20));
        hudTimerText = MakeText(hudPanel.transform, "Timer", "", 32, TextAnchor.UpperRight, Vector2.zero, new Vector2(300, 50), TopRight(-20, -20));

        // End screen: score + name + leaderboard + replay / quit
        endPanel = MakePanel(root, "End", new Vector2(640, 680));
        MakeText(endPanel.transform, "Title", "Défaite", 44, TextAnchor.MiddleCenter, new Vector2(0, 290), new Vector2(600, 60));
        endScoreText = MakeText(endPanel.transform, "Score", "", 34, TextAnchor.MiddleCenter, new Vector2(0, 235), new Vector2(600, 50));
        nameInput = MakeInput(endPanel.transform, new Vector2(0, 170), "Entre ton nom");
        endLeaderboardText = MakeText(endPanel.transform, "Leaderboard", "", 28, TextAnchor.UpperCenter, new Vector2(0, -20), new Vector2(560, 330));
        MakeButton(endPanel.transform, "Rejouer", new Vector2(-150, -290), Replay, 250);
        MakeButton(endPanel.transform, "Quitter", new Vector2(150, -290), Quit, 250);

        SetPanels();
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    // anchor min/max + pivot + anchored position
    private static (Vector2 anchor, Vector2 pos) TopLeft(float x, float y) => (new Vector2(0, 1), new Vector2(x, y));
    private static (Vector2 anchor, Vector2 pos) TopCenter(float y) => (new Vector2(0.5f, 1), new Vector2(0, y));
    private static (Vector2 anchor, Vector2 pos) TopRight(float x, float y) => (new Vector2(1, 1), new Vector2(x, y));

    private static GameObject MakePanel(RectTransform parent, string name, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = size;
        go.GetComponent<Image>().color = new Color(0.05f, 0.08f, 0.1f, 0.9f);
        return go;
    }

    private static Text MakeText(Transform parent, string name, string content, int fontSize, TextAnchor align,
        Vector2 pos, Vector2 size, (Vector2 anchor, Vector2 pos)? anchored = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = size;
        if (anchored.HasValue)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = anchored.Value.anchor;
            rt.anchoredPosition = anchored.Value.pos;
        }
        else
        {
            rt.anchoredPosition = pos;
        }

        var text = go.GetComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.alignment = align;
        text.color = Color.white;
        text.text = content;
        text.raycastTarget = false;
        return text;
    }

    private static void MakeButton(Transform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick, float width = 320)
    {
        var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(width, 70);
        rt.anchoredPosition = pos;
        go.GetComponent<Image>().color = new Color(0.25f, 0.6f, 0.35f);
        go.GetComponent<Button>().onClick.AddListener(onClick);
        MakeText(go.transform, "Label", label, 32, TextAnchor.MiddleCenter, Vector2.zero, new Vector2(width, 70));
    }

    private static InputField MakeInput(Transform parent, Vector2 pos, string placeholder)
    {
        var go = new GameObject("NameInput", typeof(RectTransform), typeof(Image), typeof(InputField));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(400, 60);
        rt.anchoredPosition = pos;
        go.GetComponent<Image>().color = new Color(1, 1, 1, 0.15f);

        var text = MakeText(go.transform, "Text", "", 30, TextAnchor.MiddleCenter, Vector2.zero, new Vector2(380, 60));
        var ph = MakeText(go.transform, "Placeholder", placeholder, 30, TextAnchor.MiddleCenter, Vector2.zero, new Vector2(380, 60));
        ph.fontStyle = FontStyle.Italic;
        ph.color = new Color(1, 1, 1, 0.5f);

        var input = go.GetComponent<InputField>();
        input.textComponent = text;
        input.placeholder = ph;
        input.characterLimit = 12;
        return input;
    }
}
