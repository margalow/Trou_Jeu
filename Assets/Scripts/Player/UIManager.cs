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

    [Header("Options UI asset")]
    [SerializeField] GameObject optionsPrefab;

    const string VolumeKey = "Options.MasterVolume";
    const string MutedKey = "Options.Muted";
    GameObject options;
    GameObject optionsOwner;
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
        Bind(pause, "Button_Option", OnOptions);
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
        if (options == null)
        {
            if (optionsPrefab == null)
            {
                Debug.LogError("UIManager: assign the options UI prefab in the Inspector", this);
                return;
            }
            CreateOptions();
        }
        optionsOwner = pause.activeSelf ? pause : menuHome;
        options.transform.SetParent(optionsOwner.transform, false);
        options.transform.SetAsLastSibling();
        options.SetActive(true);
        RefreshOptions();
        volumeSlider.Select();
    }

    void CloseOptions()
    {
        options.SetActive(false);
        FindDeep(optionsOwner.transform, "Button_Option").GetComponent<Button>().Select();
    }

    void CreateOptions()
    {
        // Layout, sprites, colors and typography are authored in the prefab.
        options = Instantiate(optionsPrefab, menuHome.transform, false);
        volumeLabel = FindDeep(options.transform, "Txt_Volume").GetComponent<TMP_Text>();
        volumeSlider = FindDeep(options.transform, "Slider_Volume").GetComponent<Slider>();
        soundToggle = FindDeep(options.transform, "Toggle_Sound").GetComponent<Toggle>();
        Bind(options, "Button_Back", CloseOptions);
        volumeSlider.onValueChanged.AddListener(value =>
        {
            masterVolume = value;
            SaveAudioOptions();
        });

        soundToggle.onValueChanged.AddListener(enabled =>
        {
            muted = !enabled;
            SaveAudioOptions();
        });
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
