using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// WebRush - CheckpointManager (spawn points, checkpoints, falling, respawn, Game Over, restart)
///
/// One per scene (WebRush_Main). It:
///   1. SPAWN: at the start of a run, puts the player on the initial SpawnPoint (or where the
///      player starts in the scene) after checking the spot is clear of buildings/obstacles.
///   2. CHECKPOINTS: remembers the latest activated checkpoint (Checkpoint flags call Activate()).
///      Until the first one, the respawn point is the initial spawn point.
///   3. FALLS: listens to PlayerController.FellIntoGap - raised ONCE per fall by the existing fall
///      line ('Fallen Below Y') or by a GapTrigger zone. A fall that happens while a respawn or
///      Game Over is already in progress is ignored, so there is never a double respawn.
///   4. RESPAWN (while lives are left): fade to black, let go of the web / cancel aiming,
///      PlayerController.RespawnAt (no velocity, no slide/swing state, buffered jump/slide
///      cleared, running again), snap the camera, fade back in, show "RESPAWNED".
///   5. GAME OVER (when 'Lives Per Run' falls have been used): stops the game (time scale 0) and
///      shows the Game Over screen with a Restart button (also R / Enter on the keyboard).
///   6. RESTART: reloads the scene. Everything - rooftops, anchors, checkpoints, lives, listeners -
///      starts again from scratch at the initial spawn point, so nothing is duplicated.
///      (The scene must be in File > Build Settings; WebRush > 2 adds it.)
///
/// RooftopGenerator reads RespawnPosition so it never deletes the rooftop the player would
/// respawn on, or any rooftop after it.
/// Without a CheckpointManager in a scene (e.g. the test scenes) the player just keeps falling.
/// </summary>
public class CheckpointManager : MonoBehaviour
{
    [Header("References")]
    [Tooltip("The player. If empty, the first PlayerController in the scene is used.")]
    [SerializeField] private PlayerController player;

    [Tooltip("The player's WebSwing (optional). If empty, it is taken from the player.")]
    [SerializeField] private WebSwing webSwing;

    [Tooltip("The camera's CameraFollow (optional). If empty, it is taken from the Main Camera.")]
    [SerializeField] private CameraFollow cameraFollow;

    [Tooltip("Initial spawn point (start of the level). If empty, the player's starting position is used.")]
    [SerializeField] private Transform spawnPoint;

    [Header("Respawn")]
    [Tooltip("Seconds between the fall being detected and the respawn (the screen fades out during this time).")]
    [SerializeField, Range(0f, 3f)] private float respawnDelay = 0.75f;

    [Tooltip("Seconds for the screen to fade back in after respawning.")]
    [SerializeField, Range(0f, 2f)] private float fadeInTime = 0.3f;

    [Tooltip("Falls allowed per run. The last one ends the run with the Game Over screen. 0 = unlimited (never Game Over).")]
    [SerializeField, Min(0)] private int livesPerRun = 3;

    [Tooltip("Layers a spawn position must not overlap (Ground and Obstacle). Used to check spawn points are safe.")]
    [SerializeField] private LayerMask solidLayers;

    [Header("Indicators (optional UI)")]
    [Tooltip("Text for 'CHECKPOINT SAVED' / 'RESPAWNED'. Raycast Target should be off so it never blocks touches.")]
    [SerializeField] private Text messageText;

    [Tooltip("How long (seconds) a message stays on screen, including its fade.")]
    [SerializeField, Min(0.1f)] private float messageDuration = 1.5f;

    [Tooltip("Text showing the remaining lives (hidden when lives are unlimited).")]
    [SerializeField] private Text livesText;

    [Tooltip("Full-screen black image used for the respawn fade. Raycast Target should be off.")]
    [SerializeField] private Image fadeImage;

    [Tooltip("The Game Over screen (shown when the run ends).")]
    [SerializeField] private GameOverScreen gameOverScreen;

    [Tooltip("Print checkpoint, respawn and Game Over events in the Console.")]
    [SerializeField] private bool logCheckpoints = true;

    private Vector2 initialSpawn;
    private Vector2 respawnPosition;
    private Checkpoint activeCheckpoint;
    private Coroutine messageRoutine;

    public PlayerController Player => player;

    /// <summary>Where the player will respawn now (player centre).</summary>
    public Vector2 RespawnPosition => respawnPosition;

    /// <summary>Where every run starts (player centre).</summary>
    public Vector2 InitialSpawnPosition => initialSpawn;

    /// <summary>True between a fall and the respawn.</summary>
    public bool IsRespawning { get; private set; }

    /// <summary>True once the run has ended (Game Over screen shown).</summary>
    public bool IsGameOver { get; private set; }

    /// <summary>Checkpoints may only activate while the run is being played normally.</summary>
    public bool CanActivateCheckpoints => !IsRespawning && !IsGameOver;

    public int CheckpointsReached { get; private set; }

    /// <summary>Falls left before Game Over (meaningless when lives are unlimited).</summary>
    public int LivesLeft { get; private set; }

    public bool HasUnlimitedLives => livesPerRun <= 0;

    // ----------------------------------------------------------------------
    // Setup
    // ----------------------------------------------------------------------

    private void Awake()
    {
        // A previous run may have ended with the game paused on the Game Over screen.
        Time.timeScale = 1f;

        if (player == null)
        {
            player = FindObjectOfType<PlayerController>();
        }

        if (player != null && webSwing == null)
        {
            webSwing = player.GetComponent<WebSwing>();
        }

        if (cameraFollow == null && Camera.main != null)
        {
            cameraFollow = Camera.main.GetComponent<CameraFollow>();
        }

        if (solidLayers.value == 0)
        {
            int ground = LayerMask.NameToLayer("Ground");
            int obstacle = LayerMask.NameToLayer("Obstacle");
            int mask = 0;
            if (ground >= 0) mask |= 1 << ground;
            if (obstacle >= 0) mask |= 1 << obstacle;
            solidLayers = mask;
        }

        if (messageText != null) messageText.gameObject.SetActive(false);
        SetFade(0f);
    }

    private void OnEnable()
    {
        if (player != null)
        {
            player.FellIntoGap += OnPlayerFell;
        }
    }

    private void OnDisable()
    {
        if (player != null)
        {
            player.FellIntoGap -= OnPlayerFell;
        }
    }

    private void Start()
    {
        if (player == null)
        {
            Debug.LogError("CheckpointManager: no PlayerController found, so spawning, checkpoints and respawning are disabled.", this);
            enabled = false;
            return;
        }

        initialSpawn = MakeSafe(spawnPoint != null ? (Vector2)spawnPoint.position : player.StartPosition, "initial spawn point");
        respawnPosition = initialSpawn;
        LivesLeft = livesPerRun;
        UpdateLivesText();

        // Every run starts on the initial spawn point.
        player.RespawnAt(initialSpawn);
        if (cameraFollow != null)
        {
            cameraFollow.SnapToTarget();
        }
    }

    private void OnDestroy()
    {
        // Never leave the game paused if this scene is unloaded while Game Over is showing.
        if (IsGameOver)
        {
            Time.timeScale = 1f;
        }
    }

    // ----------------------------------------------------------------------
    // Checkpoints
    // ----------------------------------------------------------------------

    /// <summary>Called by a Checkpoint when the player reaches or passes it. Only further checkpoints count.</summary>
    public void Activate(Checkpoint checkpoint)
    {
        if (checkpoint == null || checkpoint == activeCheckpoint || !CanActivateCheckpoints)
        {
            return;
        }

        if (activeCheckpoint != null && checkpoint.RespawnPoint.x <= activeCheckpoint.RespawnPoint.x)
        {
            return;   // Never go back to an older checkpoint.
        }

        if (activeCheckpoint != null)
        {
            activeCheckpoint.MarkUsed();
        }

        activeCheckpoint = checkpoint;
        respawnPosition = MakeSafe(checkpoint.RespawnPoint, "checkpoint");
        checkpoint.MarkActivated();
        CheckpointsReached++;

        ShowMessage("CHECKPOINT SAVED");
        Log("checkpoint " + CheckpointsReached + " saved at " + respawnPosition.ToString("0.0") + ".");
    }

    // ----------------------------------------------------------------------
    // Falling, respawning and Game Over
    // ----------------------------------------------------------------------

    private void OnPlayerFell()
    {
        if (IsRespawning || IsGameOver || !isActiveAndEnabled)
        {
            return;   // Already handling a fall: never twice.
        }

        if (!HasUnlimitedLives)
        {
            LivesLeft = Mathf.Max(0, LivesLeft - 1);
            UpdateLivesText();
        }

        StartCoroutine(HandleFall());
    }

    private IEnumerator HandleFall()
    {
        IsRespawning = true;
        bool runOver = !HasUnlimitedLives && LivesLeft <= 0;

        // Fade out while the fall is still visible.
        float start = Time.time;
        while (Time.time - start < respawnDelay)
        {
            SetFade((Time.time - start) / respawnDelay);
            yield return null;
        }

        if (runOver)
        {
            IsRespawning = false;
            ShowGameOver();
            yield break;
        }

        Respawn();
        IsRespawning = false;

        // Fade back in.
        start = Time.time;
        while (fadeInTime > 0f && Time.time - start < fadeInTime)
        {
            SetFade(1f - (Time.time - start) / fadeInTime);
            yield return null;
        }

        SetFade(0f);
    }

    /// <summary>Puts the player back at the latest checkpoint (or the initial spawn point).</summary>
    public void Respawn()
    {
        ClearWeb("respawn");
        player.RespawnAt(respawnPosition);

        if (cameraFollow != null)
        {
            cameraFollow.SnapToTarget();
        }

        ShowMessage("RESPAWNED");
        Log("respawned at " + (activeCheckpoint != null ? "checkpoint " : "the initial spawn point ") +
            respawnPosition.ToString("0.0") + (HasUnlimitedLives ? "." : " (" + LivesLeft + " lives left)."));
    }

    private void ShowGameOver()
    {
        IsGameOver = true;
        ClearWeb("game over");
        SetFade(0.6f);

        float distance = player.transform.position.x - initialSpawn.x;
        Log("GAME OVER - distance " + distance.ToString("0") + ", checkpoints " + CheckpointsReached + ".");

        if (gameOverScreen != null)
        {
            gameOverScreen.Show(this, Mathf.Max(0f, distance), CheckpointsReached);
            Time.timeScale = 0f;   // Freeze the game behind the Game Over screen.
        }
        else
        {
            Debug.LogWarning("CheckpointManager: no Game Over Screen assigned, so the run restarts straight away.", this);
            RestartRun();
        }
    }

    /// <summary>
    /// Starts a completely new run: reloads this scene, so rooftops, anchors, checkpoints, lives
    /// and all event listeners are created fresh, and the player starts at the initial spawn point.
    /// </summary>
    public void RestartRun()
    {
        Time.timeScale = 1f;
        Scene scene = SceneManager.GetActiveScene();

        if (scene.buildIndex >= 0)
        {
            Log("restarting the run.");
            SceneManager.LoadScene(scene.buildIndex);
        }
        else
        {
            Debug.LogError("CheckpointManager: '" + scene.name + "' is not in File > Build Settings, so it cannot be " +
                           "reloaded. Add it (WebRush > 2 does this) and try again.", this);
        }
    }

    /// <summary>No rope or aiming may survive a respawn or Game Over.</summary>
    private void ClearWeb(string reason)
    {
        if (webSwing == null)
        {
            return;
        }

        if (webSwing.CurrentState == WebSwing.State.Attached)
        {
            webSwing.Detach(reason);
        }
        else if (webSwing.CurrentState == WebSwing.State.Aiming)
        {
            webSwing.CancelAim(reason);
        }
    }

    /// <summary>
    /// Makes sure a spawn position does not overlap a building or obstacle. If it does, the
    /// position is moved up in small steps until the player fits (with a warning).
    /// </summary>
    private Vector2 MakeSafe(Vector2 position, string what)
    {
        Vector2 size = new Vector2(player.StandingWidth, player.StandingHeight) * 0.95f;
        for (int step = 0; step <= 16; step++)
        {
            Vector2 test = position + Vector2.up * (step * 0.25f);
            if (Physics2D.OverlapBox(test, size, 0f, solidLayers) == null)
            {
                if (step > 0)
                {
                    Debug.LogWarning("CheckpointManager: " + what + " overlapped something solid; moved up " +
                                     (step * 0.25f).ToString("0.00") + " units.", this);
                }
                return test;
            }
        }

        Debug.LogWarning("CheckpointManager: could not find a clear spot for the " + what + "; using it as it is.", this);
        return position;
    }

    // ----------------------------------------------------------------------
    // Indicators
    // ----------------------------------------------------------------------

    private void UpdateLivesText()
    {
        if (livesText == null)
        {
            return;
        }

        livesText.gameObject.SetActive(!HasUnlimitedLives);
        livesText.text = "LIVES " + LivesLeft;
    }

    private void SetFade(float alpha)
    {
        if (fadeImage == null)
        {
            return;
        }

        Color colour = fadeImage.color;
        colour.a = Mathf.Clamp01(alpha);
        fadeImage.color = colour;
        fadeImage.gameObject.SetActive(colour.a > 0.001f);
    }

    private void ShowMessage(string message)
    {
        if (messageText == null)
        {
            return;
        }

        if (messageRoutine != null)
        {
            StopCoroutine(messageRoutine);
        }

        messageRoutine = StartCoroutine(MessageRoutine(message));
    }

    private IEnumerator MessageRoutine(string message)
    {
        messageText.text = message;
        messageText.gameObject.SetActive(true);
        Color colour = messageText.color;

        float fadeTime = messageDuration * 0.3f;
        float start = Time.unscaledTime;
        while (Time.unscaledTime - start < messageDuration)
        {
            float remaining = messageDuration - (Time.unscaledTime - start);
            colour.a = remaining < fadeTime ? remaining / fadeTime : 1f;
            messageText.color = colour;
            yield return null;
        }

        colour.a = 1f;
        messageText.color = colour;
        messageText.gameObject.SetActive(false);
        messageRoutine = null;
    }

    private void Log(string message)
    {
        if (logCheckpoints)
        {
            Debug.Log("CheckpointManager: " + message, this);
        }
    }
}
