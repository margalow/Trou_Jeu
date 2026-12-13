using UnityEngine;

/// <summary>
/// Plays the music once the player is enabled (after Start) and speeds it up
/// while the bacteria is in danger (same DangerLevel as the camera shake).
/// Put it on an object that is always active (NOT on the player) with an AudioSource.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class MusicController : MonoBehaviour
{
    [SerializeField] PlayerBacteria player;   // can be inactive at start, that's fine
    [SerializeField] float normalPitch = 1f;
    [SerializeField] float maxPitch = 1.5f;
    [SerializeField] float pitchSmoothSpeed = 1f; // pitch change per second

    AudioSource music;
    bool started;

    void Awake()
    {
        music = GetComponent<AudioSource>();
        music.playOnAwake = false;
        music.loop = true;
        music.pitch = normalPitch;
        music.Stop(); // in case "Play On Awake" already started it

        // Empty or pointing to a prefab asset: look for the player in the scene (inactive ones included)
        if (player == null || !player.gameObject.scene.IsValid())
            player = FindAnyObjectByType<PlayerBacteria>(FindObjectsInactive.Include);
        if (player == null)
            Debug.LogWarning("MusicController: no PlayerBacteria found in the scene.", this);
    }

    void Update()
    {
        if (player == null) return;

        // Wait for the game to start
        if (!started)
        {
            if (!player.gameObject.activeInHierarchy) return;
            started = true;
            Debug.Log($"MusicController: playing '{(music.clip != null ? music.clip.name : "NO CLIP")}'", this);
            music.Play();
        }

        // Game over: PlayerBacteria disables itself, stop the music
        if (!player.enabled)
        {
            music.Stop();
            return;
        }

        // Pause menu: Time.timeScale is 0, but the AudioSource pitch ignores it
        if (Time.timeScale == 0f)
        {
            music.Pause();
            return;
        }
        music.UnPause();

        float targetPitch = Mathf.Lerp(normalPitch, maxPitch, player.DangerLevel);
        music.pitch = Mathf.MoveTowards(music.pitch, targetPitch, pitchSmoothSpeed * Time.deltaTime);
    }
}
