using UnityEngine;
using TMPro;

public class GameUI : MonoBehaviour
{
    public PlayerBacteria player;
    public TextMeshProUGUI timerText;

    float timeRemaining;

    void Awake()
    {
        if (timerText == null)
            timerText = GetComponentInChildren<TextMeshProUGUI>();
    }

    void Update()
    {
        if (player == null) return;
        timeRemaining = Mathf.Max(0f, player.TimeSinceLastConsumption);
        timerText.text = $"Survive: {timeRemaining:F1}s";
        timerText.color = timeRemaining < 2f ? Color.red : Color.white;
    }
}
