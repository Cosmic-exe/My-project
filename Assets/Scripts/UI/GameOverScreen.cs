using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// WebRush - GameOverScreen
///
/// The panel shown when a run ends (CheckpointManager calls Show()). It shows the distance and
/// checkpoints reached and a RESTART button. Restart works with:
///   - mouse click or touch on the button (Unity UI, so it works in the Editor, on phones and in WebGL),
///   - the keyboard: R, Enter or Keypad Enter.
/// Restart asks the CheckpointManager to start a brand-new run (scene reload), so the player
/// starts again at the initial spawn point - not at the last checkpoint.
///
/// The button listener is added in code once in Awake. Because restarting reloads the scene,
/// this object (and its listener) is destroyed and created fresh each run: no duplicates.
/// The panel covers the whole screen, so while it is visible touches cannot reach the WEB,
/// JUMP and SLIDE buttons underneath.
/// </summary>
public class GameOverScreen : MonoBehaviour
{
    [Tooltip("The panel to show and hide (usually a child of this object). If empty, this object's first child is used.")]
    [SerializeField] private GameObject panel;

    [Tooltip("Text for the run summary (distance, checkpoints).")]
    [SerializeField] private Text summaryText;

    [Tooltip("The Restart button.")]
    [SerializeField] private Button restartButton;

    private CheckpointManager manager;
    private bool restarting;

    public bool IsShowing => panel != null && panel.activeSelf;

    private void Awake()
    {
        if (panel == null && transform.childCount > 0)
        {
            panel = transform.GetChild(0).gameObject;
        }

        if (restartButton != null)
        {
            restartButton.onClick.RemoveListener(OnRestartPressed);
            restartButton.onClick.AddListener(OnRestartPressed);
        }

        if (panel != null)
        {
            panel.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        if (restartButton != null)
        {
            restartButton.onClick.RemoveListener(OnRestartPressed);
        }
    }

    /// <summary>Shows the Game Over panel with the run's results.</summary>
    public void Show(CheckpointManager checkpointManager, float distance, int checkpoints)
    {
        manager = checkpointManager;
        restarting = false;

        if (summaryText != null)
        {
            summaryText.text = "Distance: " + distance.ToString("0") + "\nCheckpoints: " + checkpoints;
        }

        if (panel != null)
        {
            panel.SetActive(true);
        }
    }

    // Input still works while the game is paused (time scale 0): Input and UI use unscaled time.
    private void Update()
    {
        if (!IsShowing)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            OnRestartPressed();
        }
    }

    private void OnRestartPressed()
    {
        if (restarting || manager == null)
        {
            return;   // One press = one restart.
        }

        restarting = true;
        manager.RestartRun();
    }
}
