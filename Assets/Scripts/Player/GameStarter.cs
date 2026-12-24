using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The player starts disabled in the scene (entities are already running).
/// Press any key or click to enable the player and start the game.
/// In scenes with a UIManager, its Play button owns starting the game instead.
/// </summary>
public class GameStarter : MonoBehaviour
{
    [SerializeField] GameObject player;

    void Start()
    {
        // Menu clicks and keyboard navigation must never activate the player.
        // Keep the any-input shortcut only for scenes without a menu manager.
        if (FindAnyObjectByType<UIManager>() != null)
            enabled = false;
    }

    void Update()
    {
        if (player == null || player.activeSelf) return;

        bool pressed = (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                    || (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame);
        if (pressed)
            player.SetActive(true);
    }
}
