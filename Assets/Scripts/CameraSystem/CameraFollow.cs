using UnityEngine;

/// <summary>
/// WebRush - CameraFollow
///
/// Keeps the camera on the player in a side-scrolling runner:
///   - X follows the player with an offset so the player sits on the LEFT of the
///     screen. That leaves more room on the right to see what is coming.
///   - Y follows smoothly (SmoothDamp) so jumps and swings do not shake the view.
///   - Milestone 3: when the player falls into a gap, the camera follows them down
///     (Min Y is ignored), and the player is never allowed to leave the screen.
///
/// Put this on the Main Camera and drag the Player from the HIERARCHY (not from the
/// Project window) into the "Target" field.
/// </summary>
public class CameraFollow : MonoBehaviour
{
    [Tooltip("The object to follow. Drag the Player from the Hierarchy, not the Player prefab from the Project window.")]
    [SerializeField] private Transform target;

    [Header("Horizontal")]
    [Tooltip("How far ahead of the player the camera centre sits. Positive = player appears on the left.")]
    [SerializeField] private float xOffset = 4f;

    [Tooltip("0 = camera X locks exactly to the player (recommended for a runner; the Player's " +
             "Rigidbody2D interpolation already makes this smooth). Values above 0 soften the follow, " +
             "but the camera then trails slightly behind the offset while running fast.")]
    [SerializeField] private float xSmoothTime = 0f;

    [Header("Vertical")]
    [Tooltip("Turn off to keep the camera at a fixed height.")]
    [SerializeField] private bool followY = true;

    [Tooltip("Camera height above the player.")]
    [SerializeField] private float yOffset = 2f;

    [Tooltip("Approximate time (seconds) the camera takes to catch up vertically.")]
    [SerializeField] private float ySmoothTime = 0.25f;

    [Tooltip("The camera will never go lower than this while the player is on the rooftops, so the ground stays on screen.")]
    [SerializeField] private float minY = 2f;

    [Header("Falling")]
    [Tooltip("If the player drops below this height (into a gap), Min Y is ignored so the camera follows them down. " +
             "Keep it a little below the lowest rooftop.")]
    [SerializeField] private float fallFollowBelowY = -1.5f;

    [Tooltip("The player is always kept at least this many units inside the top and bottom of the screen, " +
             "even when falling fast. Needs an orthographic Camera on this object.")]
    [SerializeField, Min(0f)] private float verticalScreenMargin = 1f;

    // SmoothDamp needs variables to store the current speed between frames.
    private float xVelocity;
    private float yVelocity;
    private Camera cam;

    private void Awake()
    {
        cam = GetComponent<Camera>();
    }

    private void Start()
    {
        ValidateTarget();

        // Start already lined up with the player, so the camera does not "swoop" in.
        if (target != null)
        {
            Vector3 position = transform.position;
            position.x = target.position.x + xOffset;
            transform.position = position;
        }
    }

    // LateUpdate runs after all Update calls, so the player has already moved
    // this frame. This avoids the camera lagging one frame behind (jitter).
    private void LateUpdate()
    {
        if (target == null)
        {
            return;
        }

        Vector3 position = transform.position;

        // ---- Horizontal ----
        float desiredX = target.position.x + xOffset;

        if (xSmoothTime > 0f)
        {
            position.x = Mathf.SmoothDamp(position.x, desiredX, ref xVelocity, xSmoothTime);
        }
        else
        {
            position.x = desiredX;
        }

        // ---- Vertical (unchanged behaviour) ----
        if (followY)
        {
            float desiredY = target.position.y + yOffset;

            // On the rooftops: do not go below Min Y. In a gap: follow the player down.
            bool playerIsFalling = target.position.y < fallFollowBelowY;
            if (!playerIsFalling)
            {
                desiredY = Mathf.Max(minY, desiredY);
            }

            position.y = Mathf.SmoothDamp(position.y, desiredY, ref yVelocity, ySmoothTime);

            // Smoothing makes the camera trail behind a fast fall. This hard limit makes sure
            // the player can never drop off the bottom (or top) of the screen.
            if (cam != null && cam.orthographic)
            {
                float limit = Mathf.Max(0f, cam.orthographicSize - verticalScreenMargin);
                position.y = Mathf.Clamp(position.y, target.position.y - limit, target.position.y + limit);
            }
        }

        // Z is left unchanged (a 2D camera usually sits at z = -10).
        transform.position = position;
    }

    /// <summary>
    /// Jumps the camera straight to its normal place next to the target, with no smoothing.
    /// Used after a respawn, so the camera does not slowly glide up from the bottom of a gap.
    /// </summary>
    public void SnapToTarget()
    {
        if (target == null)
        {
            return;
        }

        Vector3 position = transform.position;
        position.x = target.position.x + xOffset;
        if (followY)
        {
            position.y = Mathf.Max(minY, target.position.y + yOffset);
        }

        transform.position = position;
        xVelocity = 0f;
        yVelocity = 0f;
    }

    /// <summary>Lets other scripts change what the camera follows.</summary>
    public void SetTarget(Transform newTarget)
    {
        target = newTarget;
        ValidateTarget();
    }

    /// <summary>
    /// Checks the target is usable.
    ///
    /// The most common mistake is assigning the Player PREFAB (from the Project window)
    /// instead of the Player OBJECT in the scene. A prefab asset is not in any scene and
    /// never moves, so the camera would stay still. We detect that and switch to the
    /// scene object with the same name, with a warning so it can be fixed in the Inspector.
    /// </summary>
    private void ValidateTarget()
    {
        if (target == null)
        {
            Debug.LogWarning("CameraFollow: no Target assigned, so the camera will not move.", this);
            return;
        }

        if (target == transform)
        {
            Debug.LogWarning("CameraFollow: the camera cannot follow itself. Assign the Player as Target.", this);
            target = null;
            return;
        }

        // Objects in a scene have a valid scene; prefab assets do not.
        if (!target.gameObject.scene.IsValid())
        {
            GameObject sceneObject = GameObject.Find(target.name);

            if (sceneObject != null && sceneObject.scene.IsValid())
            {
                Debug.LogWarning("CameraFollow: Target was the '" + target.name + "' prefab asset, not the object " +
                                 "in the scene. Using the scene object instead. Fix this by dragging '" + target.name +
                                 "' from the Hierarchy into the Target field.", this);
                target = sceneObject.transform;
            }
            else
            {
                Debug.LogWarning("CameraFollow: Target is a prefab asset and no scene object called '" + target.name +
                                 "' was found, so the camera will not follow anything.", this);
                target = null;
            }
        }
    }
}
