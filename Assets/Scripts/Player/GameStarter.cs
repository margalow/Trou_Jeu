using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The player starts disabled in the scene (entities are already running).
/// Press any key or click to enable the player and start the game.
/// Use only in scenes without a menu; menu scenes start through their Play button.
/// </summary>
public class GameStarter : MonoBehaviour
{
    [SerializeField] GameObject player;

    void Update()
    {
        if (player == null || player.activeSelf) return;

        bool pressed = (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                    || (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                    || (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame);
        if (pressed)
            player.SetActive(true);
    }
}
