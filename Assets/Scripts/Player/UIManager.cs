using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Drives the UI prefabs (Assets/UI): main menu, HUD, pause and game over.
/// Buttons are found by name inside each canvas, so only the 4 canvases and the player need to be assigned.
/// </summary>
public class UIManager : MonoBehaviour
{
    [Header("Canvases (scene instances of the Assets/UI prefabs)")]
    [SerializeField] GameObject menuHome;
    [SerializeField] GameObject hud;
    [SerializeField] GameObject pause;
    [SerializeField] GameObject gameOver;

    [Header("Game")]
    [Tooltip("The player, disabled in the scene until Play is pressed")]
    [SerializeField] PlayerBacteria player;

    const string VolumeKey = "Options.MasterVolume";
    const string MutedKey = "Options.Muted";
    GameObject options;
    TMP_Text volumeLabel;
    Slider volumeSlider;
    Toggle soundToggle;
    float masterVolume;
    bool muted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ProbeAfterSceneLoad()
    {
        // Diagnostic: proves the class is compiled, and tells whether the scene has a UIManager component
        Debug.Log($"UIManager probe: {FindObjectsByType<UIManager>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length} component(s) in the scene");
    }

    void Awake()
    {
        Debug.Log("UIManager.Awake() start");
        // The player starts inactive: include inactive objects when looking for it
        if (player == null) player = FindAnyObjectByType<PlayerBacteria>(FindObjectsInactive.Include);
        if (player == null) Debug.LogError("UIManager: no PlayerBacteria found, assign it in the Inspector");

        // The scene can leave the player active: it must wait for Play
        if (player != null) player.gameObject.SetActive(false);

        Bind(menuHome, "Button_Play", OnPlay);
        Bind(menuHome, "Button_Option", OnOptions);
        masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
        muted = PlayerPrefs.GetInt(MutedKey, 0) != 0;
        ApplyAudioOptions();
        Bind(hud, "Button_Pause", OnPause);
        Bind(pause, "Button_Resume", OnResume);
        Bind(pause, "Button_Exit", OnExit);
        Bind(gameOver, "Button_Menu", OnBackToMenu);

        // The player is inactive at start, so subscribe to it when it becomes available (see OnPlay)
        Show(menuHome);
        Time.timeScale = 1f;
        Debug.Log($"UIManager.Awake(): menu={menuHome.name} active={menuHome.activeSelf}, gameOver={gameOver.name} active={gameOver.activeSelf}, player={(player != null ? player.name : "NULL")}");
    }

    void OnDestroy()
    {
        if (player != null) player.OnGameOver -= OnPlayerGameOver;
        Time.timeScale = 1f;
    }

    void Update()
    {
        // Escape toggles pause, only while playing (HUD visible, game over not shown)
        var keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame) return;

        if (options != null && options.activeSelf) CloseOptions();
        else if (pause.activeSelf) OnResume();
        else if (hud.activeSelf) OnPause();
    }

    void OnPlay()
    {
        Show(hud); // first, so the menu closes even if the player is missing
        if (player == null) return;
        player.OnGameOver += OnPlayerGameOver;
        player.gameObject.SetActive(true);
    }

    void OnOptions()
    {
        if (options == null) CreateOptions();
        options.SetActive(true);
        RefreshOptions();
        volumeSlider.Select();
    }

    void CloseOptions()
    {
        options.SetActive(false);
        FindDeep(menuHome.transform, "Button_Option").GetComponent<Button>().Select();
    }

    void CreateOptions()
    {
        // Build inside the existing canvas so its scaler and input module are reused.
        options = new GameObject("Panel_Options", typeof(RectTransform), typeof(Image));
        options.transform.SetParent(menuHome.transform, false);
        var rect = (RectTransform)options.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        options.GetComponent<Image>().color = new Color(0.04f, 0.06f, 0.1f, 1f);

        var template = FindDeep(menuHome.transform, "Button_Option").GetComponent<Button>();
        CreateOptionLabel(template, "Txt_Options", "Options", 200f);
        volumeLabel = CreateOptionLabel(template, "Txt_Volume", "", 110f);

        var sliderObject = new GameObject("Slider_Volume", typeof(RectTransform), typeof(Slider));
        sliderObject.transform.SetParent(options.transform, false);
        PositionOption((RectTransform)sliderObject.transform, 45f);
        volumeSlider = sliderObject.GetComponent<Slider>();
        volumeSlider.minValue = 0f;
        volumeSlider.maxValue = 1f;

        CreateOptionImage("Track", sliderObject.transform, new Vector2(0f, 0.4f),
            new Vector2(1f, 0.6f), new Color(0.24f, 0.19f, 0.3f));
        var fillArea = new GameObject("FillArea", typeof(RectTransform)).GetComponent<RectTransform>();
        fillArea.SetParent(sliderObject.transform, false);
        fillArea.anchorMin = new Vector2(0f, 0.4f);
        fillArea.anchorMax = new Vector2(1f, 0.6f);
        fillArea.offsetMin = new Vector2(20f, 0f);
        fillArea.offsetMax = new Vector2(-20f, 0f);
        var fill = CreateOptionImage("Fill", fillArea, Vector2.zero, Vector2.one,
            new Color(0.76f, 0.36f, 0.94f));
        volumeSlider.fillRect = fill.rectTransform;

        var handleArea = new GameObject("HandleArea", typeof(RectTransform)).GetComponent<RectTransform>();
        handleArea.SetParent(sliderObject.transform, false);
        handleArea.anchorMin = Vector2.zero;
        handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = new Vector2(20f, 0f);
        handleArea.offsetMax = new Vector2(-20f, 0f);
        var handle = CreateOptionImage("Handle", handleArea, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), Color.white);
        handle.rectTransform.sizeDelta = new Vector2(48f, 48f);
        handle.sprite = template.image.sprite;
        handle.preserveAspect = true;
        handle.raycastTarget = true;
        volumeSlider.handleRect = handle.rectTransform;
        volumeSlider.targetGraphic = handle;
        // A transparent hit area lets clicks anywhere along the row move the slider.
        var hitArea = sliderObject.AddComponent<Image>();
        hitArea.color = Color.clear;
        volumeSlider.onValueChanged.AddListener(value =>
        {
            masterVolume = value;
            SaveAudioOptions();
        });

        var toggleObject = new GameObject("Toggle_Sound", typeof(RectTransform), typeof(Toggle));
        toggleObject.transform.SetParent(options.transform, false);
        PositionOption((RectTransform)toggleObject.transform, -65f);
        soundToggle = toggleObject.GetComponent<Toggle>();
        var box = CreateOptionImage("Box", toggleObject.transform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Color(0.24f, 0.19f, 0.3f));
        box.rectTransform.anchoredPosition = new Vector2(35f, 0f);
        box.rectTransform.sizeDelta = new Vector2(42f, 42f);
        var check = CreateOptionImage("Check", box.transform, Vector2.zero, Vector2.one,
            new Color(0.76f, 0.36f, 0.94f));
        check.rectTransform.offsetMin = new Vector2(8f, 8f);
        check.rectTransform.offsetMax = new Vector2(-8f, -8f);
        soundToggle.targetGraphic = box;
        soundToggle.graphic = check;
        var toggleHitArea = toggleObject.AddComponent<Image>();
        toggleHitArea.color = Color.clear;
        var soundLabel = CreateOptionLabel(template, "Txt_Sound", "Sound enabled", 0f);
        soundLabel.transform.SetParent(toggleObject.transform, false);
        soundLabel.rectTransform.anchoredPosition = new Vector2(30f, 0f);
        soundLabel.rectTransform.sizeDelta = new Vector2(260f, 80f);
        soundToggle.onValueChanged.AddListener(enabled =>
        {
            muted = !enabled;
            SaveAudioOptions();
        });
        CreateOptionButton(template, "Button_Back", -190f, CloseOptions).text = "Back";
    }

    TMP_Text CreateOptionLabel(Button template, string name, string text, float y)
    {
        var label = Instantiate(template.GetComponentInChildren<TMP_Text>(), options.transform);
        label.name = name;
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        label.enableAutoSizing = true;
        label.fontSizeMin = 18f;
        label.fontSizeMax = 32f;
        PositionOption(label.rectTransform, y);
        return label;
    }

    static Image CreateOptionImage(string name, Transform parent, Vector2 min, Vector2 max, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.rectTransform.anchorMin = min;
        image.rectTransform.anchorMax = max;
        image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    TMP_Text CreateOptionButton(Button template, string name, float y,
        UnityEngine.Events.UnityAction action)
    {
        var button = Instantiate(template, options.transform);
        button.name = name;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        PositionOption((RectTransform)button.transform, y);
        return button.GetComponentInChildren<TMP_Text>();
    }

    static void PositionOption(RectTransform rect, float y)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        rect.anchoredPosition = new Vector2(0f, y);
        rect.sizeDelta = new Vector2(360f, 80f);
    }

    void SaveAudioOptions()
    {
        PlayerPrefs.SetFloat(VolumeKey, masterVolume);
        PlayerPrefs.SetInt(MutedKey, muted ? 1 : 0);
        PlayerPrefs.Save();
        ApplyAudioOptions();
        RefreshOptions();
    }

    void ApplyAudioOptions()
    {
        AudioListener.volume = muted ? 0f : masterVolume;
    }

    void RefreshOptions()
    {
        volumeLabel.text = $"Volume: {Mathf.RoundToInt(masterVolume * 100f)}%";
        volumeSlider.SetValueWithoutNotify(masterVolume);
        soundToggle.SetIsOnWithoutNotify(!muted);
    }

    void OnPause()
    {
        Time.timeScale = 0f;
        pause.SetActive(true);
    }

    void OnResume()
    {
        Time.timeScale = 1f;
        pause.SetActive(false);
    }

    void OnExit()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    void OnPlayerGameOver(int score, float survivalTime)
    {
        Time.timeScale = 0f;
        Show(gameOver);

        int rank = Leaderboard.Submit(survivalTime);

        // Txt_Score is the body text of the Leaderboard prefab
        Transform label = FindDeep(gameOver.transform, "Txt_Score");
        if (label != null && label.TryGetComponent(out TMP_Text text))
            text.text = BuildLeaderboardText(survivalTime, rank);
    }

    static string BuildLeaderboardText(float? time = null, int rank = -1)
    {
        var sb = new System.Text.StringBuilder();
        if (time.HasValue)
        {
            sb.AppendLine($"Time: {Leaderboard.FormatTime(time.Value)}");
            sb.AppendLine();
        }
        var entries = Leaderboard.Load();
        if (entries.Count == 0) sb.AppendLine("No scores yet");
        for (int i = 0; i < entries.Count; i++)
        {
            string line = $"{i + 1}. {Leaderboard.FormatTime(entries[i].time)}";
            sb.AppendLine(i == rank ? $"<color=#FFD54A>{line}  <  you</color>" : line);
        }
        return sb.ToString();
    }

    void OnBackToMenu()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    /// <summary>Shows only the given canvas, hides the other ones.</summary>
    void Show(GameObject target)
    {
        if (options != null) options.SetActive(false);
        if (target == menuHome)
        {
            Transform label = FindDeep(menuHome.transform, "Txt_Score");
            if (label != null && label.TryGetComponent(out TMP_Text text))
                text.text = BuildLeaderboardText();
        }

        menuHome.SetActive(target == menuHome);
        hud.SetActive(target == hud);
        pause.SetActive(false);
        gameOver.SetActive(target == gameOver);
    }

    static void Bind(GameObject canvas, string buttonName, UnityEngine.Events.UnityAction action)
    {
        Transform t = FindDeep(canvas.transform, buttonName);
        if (t != null && t.TryGetComponent(out Button button))
            button.onClick.AddListener(action);
        else
            Debug.LogWarning($"UIManager: button '{buttonName}' not found in '{canvas.name}'");
    }

    static Transform FindDeep(Transform root, string childName)
    {
        foreach (Transform child in root)
        {
            if (child.name == childName) return child;
            Transform found = FindDeep(child, childName);
            if (found != null) return found;
        }
        return null;
    }
}
