using UnityEngine;

/// <summary>
/// WebRush - Checkpoint (automatic checkpoints)
///
/// One checkpoint flag standing on a rooftop. RooftopGenerator spawns it (from the
/// Checkpoint prefab) on a safe rooftop every few rooftops and calls Setup().
///
/// It activates AUTOMATICALLY when the player REACHES OR PASSES it - running, jumping or even
/// swinging over its rooftop - as long as they have not fallen. The respawn point is always the
/// safe spot on the roof surface at the flag, wherever the player was when it activated.
///
/// Detection: a tall trigger box (created automatically in Awake) on the "LevelTrigger" layer,
/// plus a simple "has the player passed the flag?" check every frame as a backup for very fast
/// movement. The trigger layer is ignored by the ground, headroom and web checks, so it never
/// affects movement.
///
/// When activated it tells the CheckpointManager (which saves the respawn point) and changes
/// colour with a short "pop" so the player can see the checkpoint was saved.
/// The flag is a child of its rooftop, so it is removed together with that rooftop.
/// </summary>
public class Checkpoint : MonoBehaviour
{
    [Tooltip("The flag sprite that changes colour when activated. If empty, the first SpriteRenderer in the children is used.")]
    [SerializeField] private SpriteRenderer flag;

    [Tooltip("Flag colour before the player reaches it.")]
    [SerializeField] private Color inactiveColour = new Color(0.6f, 0.6f, 0.65f);

    [Tooltip("Flag colour once this checkpoint is the saved respawn point.")]
    [SerializeField] private Color activeColour = new Color(0.2f, 1f, 0.35f);

    [Tooltip("Flag colour of an older checkpoint after a newer one has been saved.")]
    [SerializeField] private Color usedColour = new Color(0.2f, 0.55f, 0.3f);

    [Tooltip("Length (seconds) of the 'pop' when the checkpoint activates.")]
    [SerializeField, Min(0f)] private float popDuration = 0.35f;

    [Tooltip("Height (units) of the activation trigger above the roof surface, so swinging high over it still counts.")]
    [SerializeField, Min(1f)] private float triggerHeight = 12f;

    private CheckpointManager manager;
    private float surfaceY;
    private float rooftopRightEdge;
    private bool activated;
    private float popStartTime = -100f;
    private Vector3 flagStartScale = Vector3.one;

    /// <summary>Where the player respawns: on the roof surface at the flag (player centre).</summary>
    public Vector2 RespawnPoint { get; private set; }

    public bool IsActivated => activated;

    private void Awake()
    {
        if (flag == null)
        {
            flag = GetComponentInChildren<SpriteRenderer>();
        }

        if (flag != null)
        {
            flagStartScale = flag.transform.localScale;
            flag.color = inactiveColour;
        }

        CreateTrigger();
    }

    /// <summary>A tall, thin trigger box from the roof surface upwards (works with older prefabs too).</summary>
    private void CreateTrigger()
    {
        BoxCollider2D box = GetComponent<BoxCollider2D>();
        if (box == null)
        {
            box = gameObject.AddComponent<BoxCollider2D>();
        }

        box.isTrigger = true;
        box.size = new Vector2(0.6f, triggerHeight);
        box.offset = new Vector2(0f, triggerHeight * 0.5f);
        GapTrigger.AssignTriggerLayer(gameObject);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!activated && manager != null && other.attachedRigidbody != null &&
            other.attachedRigidbody.GetComponent<PlayerController>() == manager.Player)
        {
            TryActivate(true);
        }
    }

    /// <summary>Called by RooftopGenerator right after spawning the checkpoint.</summary>
    public void Setup(CheckpointManager checkpointManager, float roofSurfaceY, float roofRightEdge, float playerHalfHeight)
    {
        manager = checkpointManager;
        surfaceY = roofSurfaceY;
        rooftopRightEdge = roofRightEdge;
        RespawnPoint = new Vector2(transform.position.x, roofSurfaceY + playerHalfHeight + 0.05f);
    }

    private void Update()
    {
        if (!activated && manager != null)
        {
            TryActivate(false);
        }

        AnimatePop();
    }

    /// <summary>
    /// Activates if the player has reached/passed the flag ABOVE the roof surface (not in a gap)
    /// and has not fallen. 'fromTrigger' = the trigger box was touched (so the player is at the flag).
    /// </summary>
    private void TryActivate(bool fromTrigger)
    {
        PlayerController player = manager.Player;
        if (player == null || player.HasFallen || !manager.CanActivateCheckpoints)
        {
            return;
        }

        Vector2 position = player.transform.position;
        bool reachedFlag = fromTrigger || position.x >= transform.position.x - 0.3f;
        bool aboveRoof = position.y > surfaceY;
        bool notFarBeyond = position.x <= rooftopRightEdge + 15f;   // Backup check only near this roof.

        if (reachedFlag && aboveRoof && notFarBeyond)
        {
            manager.Activate(this);
        }
    }

    /// <summary>Called by the manager when this becomes the saved respawn point.</summary>
    public void MarkActivated()
    {
        activated = true;
        popStartTime = Time.time;
        if (flag != null)
        {
            flag.color = activeColour;
        }
    }

    /// <summary>Called by the manager when a newer checkpoint has been saved.</summary>
    public void MarkUsed()
    {
        if (flag != null)
        {
            flag.color = usedColour;
        }
    }

    private void AnimatePop()
    {
        if (flag == null || popDuration <= 0f)
        {
            return;
        }

        float t = (Time.time - popStartTime) / popDuration;
        if (t >= 0f && t <= 1f)
        {
            // Grow to 160% and settle back: a quick, visible "saved!" signal.
            float scale = 1f + 0.6f * Mathf.Sin(t * Mathf.PI);
            flag.transform.localScale = flagStartScale * scale;
        }
        else if (t > 1f && t < 2f)
        {
            flag.transform.localScale = flagStartScale;
        }
    }
}
