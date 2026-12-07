using System;
using UnityEngine;

/// <summary>
/// WebRush - WebSwing (Milestone 4, stage 4A + swing-distance fix)
///
/// Real pendulum web swinging. Put this on the Player (next to PlayerController).
///
/// Controls:
///   Keyboard (J key, via PlayerInputHandler) - automatic aim at the default angle:
///     WebPressed()  - J goes DOWN:  not attached -> start aiming;  attached -> let go
///     WebReleased() - J goes UP:    aiming -> shoot the web at the targeted anchor
///   Touch joystick (WebAimJoystick) - the player chooses the direction (all 360 degrees):
///     BeginManualAim()     - finger DOWN on the Web button: start aiming (no direction yet),
///                            or let go if already attached
///     SetManualAim(dir)    - while dragging: the joystick direction (zero = inside the dead zone)
///     ReleaseManualAim()   - finger UP: shoot in the last direction, or cancel if no direction
///                            was chosen (released inside the dead zone)
///     CancelAim(reason)    - touch cancelled / app paused: stop aiming without shooting
///   Both use the SAME anchor search, shot, rope and swing below - there is only one system.
///
/// How the swing works:
///   1. While aiming, the best valid anchor is chosen (in range, above, ahead, clear line
///      of sight, closest to the aim direction). It turns cyan.
///   2. On release, a DistanceJoint2D is switched on. It connects the player to the anchor's
///      world position. "Max Distance Only" makes it a ROPE: it can never get longer than
///      the rope length, but it CAN go slack (shorter), exactly like a real rope.
///   3. PlayerController.TryEnterSwing() stops it controlling horizontal speed, so only
///      gravity and the rope move the player. Gravity pulls the player down, the rope keeps
///      them on a circle around the anchor -> they swing through an arc, speeding up on the
///      way down and slowing on the way up. That is a pendulum.
///   3b. Taking up slack: if the player moves CLOSER to the anchor (e.g. running towards
///      it on the roof), the rope is shortened to stay tight, like a web reeling in its
///      slack. It never pulls the player - it only follows them. Without this the rope
///      goes slack, the player runs under the anchor and drops, and the rope only snaps
///      tight at the bottom of the arc: the fall speed is absorbed and there is no
///      downswing, so the swing is far too short (found in stage 4A testing).
///   3c. Rope catch: if the rope does snap tight while the player is moving outwards
///      (e.g. attaching while falling), most of that speed is turned along the arc instead
///      of being absorbed, like a slightly elastic web. 0 = pure rigid-rope physics.
///   4. On detach the joint is switched off. The Rigidbody2D velocity is left untouched, so
///      the player flies off in the direction they were swinging.
///
/// Safety detaches (only things that cannot happen in a normal swing):
///   - the player rises to the anchor's height (they would otherwise go over the top),
///   - the player has landed on a roof PAST the anchor,
///   - the rope has been blocked by a building/obstacle for a short time,
///   - the anchor disappears.
/// </summary>
[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(Rigidbody2D))]
public class WebSwing : MonoBehaviour
{
    public enum State
    {
        Idle,
        Aiming,
        Attached
    }

    // ----------------------------------------------------------------------
    // Inspector settings
    // ----------------------------------------------------------------------

    [Header("Range and Aim")]
    [Tooltip("Furthest an anchor can be from the player's hand (units). This is also the longest possible rope.")]
    [SerializeField, Min(1f)] private float webRange = 10f;

    [Tooltip("An anchor must be at least this much higher than the player's hand (units). " +
             "Ensures the player always hangs BELOW the anchor.")]
    [SerializeField, Min(0f)] private float minAnchorHeightAbovePlayer = 1.5f;

    [Tooltip("How far BEHIND the player an anchor may be while in the air (units). On the ground anchors must be ahead. " +
             "Small values keep swings going forward.")]
    [SerializeField, Min(0f)] private float maxAnchorBehind = 1f;

    [Tooltip("Default aim direction, in degrees above the horizontal, pointing forward.")]
    [SerializeField, Range(0f, 90f)] private float defaultAimAngle = 55f;

    [Tooltip("Aim assist for the KEYBOARD (fixed default aim): anchors within this many degrees of the aim " +
             "direction can be selected.")]
    [SerializeField, Range(5f, 90f)] private float aimAssistAngle = 50f;

    [Tooltip("Aim assist for the TOUCH JOYSTICK (player-chosen aim): anchors within this many degrees of the " +
             "joystick direction can be selected. Smaller than the keyboard value because the player aims precisely.")]
    [SerializeField, Range(5f, 90f)] private float manualAimAssistAngle = 20f;

    [Header("Rope")]
    [Tooltip("Shortest rope (units). If the anchor is closer than this, the rope starts slack.")]
    [SerializeField, Min(0.5f)] private float minRopeLength = 2f;

    [Tooltip("Shorten the rope automatically when it goes slack while the player is moving towards the anchor " +
             "(before passing under it), so the swing starts from where the player leaves the roof. " +
             "It never pulls the player. Strongly recommended.")]
    [SerializeField] private bool takeUpSlack = true;

    [Tooltip("When a slack rope snaps tight, the share (0-1) of the outward speed that is turned along the swing " +
             "instead of being absorbed. 0 = rigid rope (speed lost), 1 = fully elastic (no loss).")]
    [SerializeField, Range(0f, 1f)] private float ropeCatchSpeedKept = 0.85f;

    [Tooltip("Where the rope leaves the player, relative to the player's centre (the 'hand').")]
    [SerializeField] private Vector2 ropeOrigin = new Vector2(0.2f, 0.4f);

    [Tooltip("Physics layers the rope cannot pass through (buildings and obstacles). " +
             "If 'Nothing', the Ground and Obstacle layers are used.")]
    [SerializeField] private LayerMask blockingLayers;

    [Header("Swing Feel")]
    [Tooltip("Extra push along the swing on the way DOWN (units/s per second), so swings feel lively and " +
             "make up for energy lost in the physics engine. 0 = pure gravity.")]
    [SerializeField, Min(0f)] private float swingAssist = 6f;

    [Tooltip("Fastest the player can move while swinging (units/s).")]
    [SerializeField, Min(1f)] private float maxSwingSpeed = 25f;

    [Header("Safety Detach")]
    [Tooltip("Let go automatically when the hand gets this close (units) to the anchor's height, " +
             "so the player never swings over the top. Normal swings stay well below this.")]
    [SerializeField, Min(0f)] private float detachBelowAnchorHeight = 0.25f;

    [Tooltip("Let go automatically if the rope is blocked by a building/obstacle for this long (seconds).")]
    [SerializeField, Range(0f, 0.5f)] private float blockedRopeTime = 0.1f;

    [Header("Rope Visual")]
    [Tooltip("Colour of the web line.")]
    [SerializeField] private Color ropeColour = Color.white;

    [Tooltip("Thickness of the web line (units).")]
    [SerializeField, Min(0.01f)] private float ropeWidth = 0.06f;

    [Tooltip("How long the web takes to visibly shoot out to the anchor (seconds). The physics attach instantly.")]
    [SerializeField, Range(0f, 0.3f)] private float shootDuration = 0.06f;

    [Header("Debugging")]
    [Tooltip("Print web events (attach, detach and why, misses) in the Console.")]
    [SerializeField] private bool logWeb = true;

    // ----------------------------------------------------------------------
    // Events (stage 4B uses these for effects)
    // ----------------------------------------------------------------------

    public event Action<WebAnchor> Attached;
    public event Action<WebAnchor, string> Detached;
    public event Action Missed;

    // ----------------------------------------------------------------------
    // Public read-only information
    // ----------------------------------------------------------------------

    public State CurrentState { get; private set; } = State.Idle;

    /// <summary>The anchor the web is attached to (null if not attached).</summary>
    public WebAnchor CurrentAnchor { get; private set; }

    /// <summary>The anchor that would be used if the web were shot now (only while aiming).</summary>
    public WebAnchor TargetAnchor { get; private set; }

    /// <summary>Current aim direction (normalised).</summary>
    public Vector2 AimDirection { get; private set; }

    /// <summary>True while the aim comes from the touch joystick instead of the keyboard default.</summary>
    public bool IsManualAim { get; private set; }

    /// <summary>
    /// False while the joystick is still inside its dead zone (no direction chosen yet).
    /// Always true for keyboard aiming. No anchor is targeted and nothing is shot without a direction.
    /// </summary>
    public bool HasAimDirection { get; private set; } = true;

    /// <summary>World position of the player's hand, where the rope starts.</summary>
    public Vector2 RopeStart => transform.TransformPoint(ropeOrigin);

    public float WebRange => webRange;

    // Read-only values for WebSwingDiagnostics (temporary debugging). They change nothing.
    /// <summary>Current rope length of the joint (0 if no joint).</summary>
    public float RopeLength => joint != null ? joint.distance : 0f;

    /// <summary>True while the rope joint is switched on.</summary>
    public bool IsJointEnabled => joint != null && joint.enabled;

    /// <summary>Hand offset from the player's centre, in local space.</summary>
    public Vector2 RopeOriginOffset => ropeOrigin;

    // Read-only settings for the level generator, which only places anchors this web can use.
    public float MinAnchorHeightAbovePlayer => minAnchorHeightAbovePlayer;
    public float MinRopeLength => minRopeLength;
    public float SwingAssist => swingAssist;
    public float MaxSwingSpeed => maxSwingSpeed;
    public float DetachBelowAnchorHeight => detachBelowAnchorHeight;

    /// <summary>Layers the rope cannot pass through (Ground + Obstacle by default).</summary>
    public LayerMask BlockingLayers
    {
        get
        {
            if (blockingLayers.value != 0)
            {
                return blockingLayers;
            }

            int mask = 0;
            int ground = LayerMask.NameToLayer("Ground");
            int obstacle = LayerMask.NameToLayer("Obstacle");
            if (ground >= 0) mask |= 1 << ground;
            if (obstacle >= 0) mask |= 1 << obstacle;
            return mask;
        }
    }

    // ----------------------------------------------------------------------
    // Private state
    // ----------------------------------------------------------------------

    private PlayerController player;
    private Rigidbody2D rb;
    private DistanceJoint2D joint;
    private LineRenderer rope;
    private float attachTime;
    private float blockedTimer;
    private bool ignoreNextRelease;

    // ======================================================================
    // Unity messages
    // ======================================================================

    private void Awake()
    {
        player = GetComponent<PlayerController>();
        rb = GetComponent<Rigidbody2D>();

        if (blockingLayers.value == 0)
        {
            int mask = 0;
            int ground = LayerMask.NameToLayer("Ground");
            int obstacle = LayerMask.NameToLayer("Obstacle");
            if (ground >= 0) mask |= 1 << ground;
            if (obstacle >= 0) mask |= 1 << obstacle;
            blockingLayers = mask;
        }

        ResetAimDirection();
        CreateJoint();
        CreateRopeLine();
    }

    private void OnDisable()
    {
        if (CurrentState == State.Attached)
        {
            Detach("web disabled");
        }

        ClearTarget();
        CurrentState = State.Idle;
    }

    private void Update()
    {
        if (CurrentState == State.Aiming)
        {
            SetTarget(HasAimDirection ? FindBestAnchor() : null);
        }
    }

    private void FixedUpdate()
    {
        if (CurrentState == State.Attached)
        {
            SwingStep();
        }
    }

    private void LateUpdate()
    {
        UpdateRopeLine();
    }

    // ======================================================================
    // Input commands (called by PlayerInputHandler for J, and the Web button in 4C)
    // ======================================================================

    /// <summary>Web input pressed: start aiming, or let go if already swinging.</summary>
    public void WebPressed()
    {
        if (CurrentState == State.Attached)
        {
            Detach("player let go");
            ignoreNextRelease = true;   // This press only detaches; its release must not shoot.
            return;
        }

        if (CurrentState == State.Idle)
        {
            // Keyboard: aim straight away in the default direction.
            ResetAimDirection();
            CurrentState = State.Aiming;
            SetTarget(FindBestAnchor());
        }
    }

    /// <summary>
    /// Touch joystick pressed. If already swinging, this press lets go (and returns false).
    /// Otherwise starts aiming WITHOUT a direction until the thumb leaves the dead zone
    /// (returns true). Returns false if aiming could not start (e.g. keyboard is already aiming).
    /// </summary>
    public bool BeginManualAim()
    {
        if (CurrentState == State.Attached)
        {
            Detach("player let go (Web button)");
            return false;
        }

        if (CurrentState != State.Idle)
        {
            return false;
        }

        CurrentState = State.Aiming;
        IsManualAim = true;
        HasAimDirection = false;
        ClearTarget();
        return true;
    }

    /// <summary>
    /// Joystick direction while aiming (screen and world directions match: the camera is not
    /// rotated). Vector2.zero means "inside the dead zone": no direction, nothing targeted.
    /// </summary>
    public void SetManualAim(Vector2 direction)
    {
        if (CurrentState != State.Aiming || !IsManualAim)
        {
            return;
        }

        if (direction.sqrMagnitude < 0.0001f)
        {
            HasAimDirection = false;
            ClearTarget();
            return;
        }

        AimDirection = direction.normalized;
        HasAimDirection = true;
    }

    /// <summary>Joystick released: shoot in the chosen direction, or cancel if none was chosen.</summary>
    public void ReleaseManualAim()
    {
        if (CurrentState != State.Aiming || !IsManualAim)
        {
            return;
        }

        if (HasAimDirection)
        {
            Shoot();
        }
        else
        {
            CancelAim("released inside the dead zone");
        }
    }

    /// <summary>Stops aiming without shooting (touch cancelled, app paused, dead-zone release).</summary>
    public void CancelAim(string reason)
    {
        if (CurrentState != State.Aiming)
        {
            return;
        }

        ClearTarget();
        CurrentState = State.Idle;
        ResetAimDirection();

        if (logWeb)
        {
            Debug.Log("WebSwing: aim cancelled (" + reason + "), no web shot.", this);
        }
    }

    /// <summary>Web input released: shoot the web if aiming.</summary>
    public void WebReleased()
    {
        if (ignoreNextRelease)
        {
            ignoreNextRelease = false;
            return;
        }

        if (CurrentState == State.Aiming)
        {
            Shoot();
        }
    }

    /// <summary>Sets the aim direction (world space). Used by the touch Web button in stage 4C.</summary>
    public void SetAimDirection(Vector2 direction)
    {
        if (direction.sqrMagnitude > 0.0001f)
        {
            AimDirection = direction.normalized;
        }
    }

    /// <summary>Puts the aim back to the default (keyboard) angle.</summary>
    public void ResetAimDirection()
    {
        float radians = defaultAimAngle * Mathf.Deg2Rad;
        AimDirection = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        IsManualAim = false;
        HasAimDirection = true;
    }

    // ======================================================================
    // Finding anchors
    // ======================================================================

    /// <summary>
    /// Best anchor for the current aim. Valid = in range, high enough above the hand, not too
    /// far behind, inside the aim-assist cone, with nothing solid in the way. Among valid
    /// anchors, the one closest to the aim direction wins (distance breaks ties).
    /// </summary>
    public WebAnchor FindBestAnchor()
    {
        Vector2 start = RopeStart;
        WebAnchor best = null;
        float bestScore = float.MaxValue;

        foreach (WebAnchor anchor in WebAnchor.All)
        {
            if (anchor == null)
            {
                continue;
            }

            Vector2 toAnchor = anchor.Position - start;
            float distance = toAnchor.magnitude;

            if (distance > webRange || distance < 0.1f)
            {
                continue;
            }

            // On the ground the anchor must be ahead (or straight above): a rope pulling
            // backwards would fight the run. In the air a little behind is allowed.
            float behindLimit = player.IsGrounded ? 0f : maxAnchorBehind;
            if (toAnchor.y < minAnchorHeightAbovePlayer || toAnchor.x < -behindLimit)
            {
                continue;
            }

            float angle = Vector2.Angle(AimDirection, toAnchor);
            float assistAngle = IsManualAim ? manualAimAssistAngle : aimAssistAngle;
            if (angle > assistAngle)
            {
                continue;
            }

            if (!HasClearLine(start, anchor.Position))
            {
                continue;
            }

            // Lower score = better. 1 unit of distance counts like 2 degrees of aim error.
            float score = angle + distance * 2f;
            if (score < bestScore)
            {
                bestScore = score;
                best = anchor;
            }
        }

        return best;
    }

    /// <summary>True if no building or obstacle collider lies on the straight line between two points.</summary>
    private bool HasClearLine(Vector2 from, Vector2 to)
    {
        return Physics2D.Linecast(from, to, blockingLayers).collider == null;
    }

    private void SetTarget(WebAnchor anchor)
    {
        if (TargetAnchor == anchor)
        {
            return;
        }

        if (TargetAnchor != null && TargetAnchor != CurrentAnchor)
        {
            TargetAnchor.SetState(WebAnchor.DisplayState.Idle);
        }

        TargetAnchor = anchor;

        if (TargetAnchor != null)
        {
            TargetAnchor.SetState(WebAnchor.DisplayState.Targeted);
        }
    }

    private void ClearTarget()
    {
        SetTarget(null);
    }

    // ======================================================================
    // Shooting, attaching and detaching
    // ======================================================================

    private void Shoot()
    {
        // Re-check at the moment of release: things may have moved since the last frame.
        WebAnchor target = FindBestAnchor();
        Vector2 shotDirection = AimDirection;
        ClearTarget();
        CurrentState = State.Idle;
        ResetAimDirection();

        if (target == null)
        {
            Miss("no valid anchor in range / in the aim direction " + shotDirection.ToString("0.00") + " / in line of sight");
            return;
        }

        if (!player.TryEnterSwing())
        {
            Miss("no room to stand up from the slide");
            return;
        }

        Attach(target);
    }

    private void Attach(WebAnchor anchor)
    {
        float distance = Vector2.Distance(RopeStart, anchor.Position);

        joint.connectedAnchor = anchor.Position;   // connectedBody is null, so this is a WORLD position.
        joint.distance = Mathf.Max(distance, minRopeLength);
        joint.enabled = true;

        CurrentAnchor = anchor;
        CurrentAnchor.SetState(WebAnchor.DisplayState.Attached);
        CurrentState = State.Attached;
        attachTime = Time.time;
        blockedTimer = 0f;

        if (logWeb)
        {
            Debug.Log("WebSwing: attached to '" + anchor.name + "', rope length " + joint.distance.ToString("0.00") + ".", anchor);
        }

        Attached?.Invoke(anchor);
    }

    /// <summary>Lets go of the web. The player's velocity is kept exactly as it is.</summary>
    public void Detach(string reason)
    {
        if (CurrentState != State.Attached)
        {
            return;
        }

        joint.enabled = false;
        player.ExitSwing();

        WebAnchor anchor = CurrentAnchor;
        if (anchor != null)
        {
            anchor.SetState(WebAnchor.DisplayState.Idle);
        }

        CurrentAnchor = null;
        CurrentState = State.Idle;
        ResetAimDirection();

        if (logWeb)
        {
            Debug.Log("WebSwing: detached (" + reason + "), velocity " + rb.velocity.ToString("0.0") + ".", this);
        }

        Detached?.Invoke(anchor, reason);
    }

    private void Miss(string reason)
    {
        if (logWeb)
        {
            Debug.Log("WebSwing: missed (" + reason + ").", this);
        }

        Missed?.Invoke();
    }

    // ======================================================================
    // While swinging
    // ======================================================================

    private void SwingStep()
    {
        if (CurrentAnchor == null || !CurrentAnchor.isActiveAndEnabled)
        {
            Detach("anchor removed");
            return;
        }

        Vector2 start = RopeStart;
        Vector2 anchorPosition = CurrentAnchor.Position;
        Vector2 toAnchor = anchorPosition - start;

        // --- Safety detaches ---
        if (start.y > anchorPosition.y - detachBelowAnchorHeight)
        {
            Detach("reached anchor height");
            return;
        }

        if (player.IsGrounded && start.x > anchorPosition.x + 0.5f)
        {
            Detach("landed past the anchor");
            return;
        }

        if (!HasClearLine(start, anchorPosition))
        {
            blockedTimer += Time.fixedDeltaTime;
            if (blockedTimer >= blockedRopeTime)
            {
                Detach("rope blocked by a building or obstacle");
                return;
            }
        }
        else
        {
            blockedTimer = 0f;
        }

        float distance = toAnchor.magnitude;
        bool beforeAnchor = start.x < anchorPosition.x;

        // --- Take up slack (never pulls: only shortens a rope that is already loose) ---
        if (takeUpSlack && beforeAnchor && distance < joint.distance - 0.05f)
        {
            joint.distance = Mathf.Max(distance, minRopeLength);
        }

        // --- Rope catch: about to snap tight while moving outwards? Turn that speed along the arc ---
        CatchRope(start, anchorPosition, toAnchor, distance);

        // --- Swing assist: a small push forward along the arc on the way down ---
        bool ropeIsTight = distance >= joint.distance - 0.05f;
        bool onTheWayDown = beforeAnchor;   // Behind the anchor = descending part of the arc.
        if (swingAssist > 0f && ropeIsTight && onTheWayDown && rb.velocity.x > 0f)
        {
            // The direction along the circle (90 degrees to the rope), pointing forward.
            Vector2 alongArc = new Vector2(toAnchor.y, -toAnchor.x).normalized;
            if (alongArc.x < 0f)
            {
                alongArc = -alongArc;
            }

            rb.AddForce(alongArc * swingAssist * rb.mass);
        }

        // --- Speed limit ---
        if (rb.velocity.magnitude > maxSwingSpeed)
        {
            rb.velocity = rb.velocity.normalized * maxSwingSpeed;
        }
    }

    /// <summary>
    /// The physics joint stops a rope from stretching by simply deleting the outward part of
    /// the velocity. That is correct for a rigid rope, but when a slack rope snaps tight
    /// during a fall, almost all the fall speed is outward and would vanish. Here we act one
    /// physics step early: keep the sideways (along-the-arc) part and add back a share of the
    /// outward speed in that same direction. Total speed never increases.
    /// </summary>
    private void CatchRope(Vector2 start, Vector2 anchorPosition, Vector2 toAnchor, float distance)
    {
        if (ropeCatchSpeedKept <= 0f || distance < 0.01f)
        {
            return;
        }

        Vector2 outward = -toAnchor / distance;              // From the anchor towards the hand.
        Vector2 velocity = rb.velocity;
        float outwardSpeed = Vector2.Dot(velocity, outward);

        bool willSnapTight = outwardSpeed > 0.5f &&
                             distance + outwardSpeed * Time.fixedDeltaTime >= joint.distance - 0.02f;
        if (!willSnapTight)
        {
            return;
        }

        Vector2 alongArc = velocity - outward * outwardSpeed;
        if (alongArc.sqrMagnitude < 0.0001f)
        {
            // Falling straight down the rope: pick the forward direction around the circle.
            alongArc = new Vector2(-outward.y, outward.x);
            if (alongArc.x < 0f)
            {
                alongArc = -alongArc;
            }
            alongArc *= 0.001f;
        }

        float keptOutward = outwardSpeed * ropeCatchSpeedKept;
        float newSpeed = Mathf.Sqrt(alongArc.sqrMagnitude + keptOutward * keptOutward);
        Vector2 newVelocity = alongArc.normalized * newSpeed;

        if (logWeb)
        {
            Debug.Log("WebSwing: rope caught - speed " + velocity.magnitude.ToString("0.0") + " -> " +
                      newSpeed.ToString("0.0") + " along the swing.", this);
        }

        rb.velocity = newVelocity;
    }

    // ======================================================================
    // Setup and visuals
    // ======================================================================

    private void CreateJoint()
    {
        joint = GetComponent<DistanceJoint2D>();
        if (joint == null)
        {
            joint = gameObject.AddComponent<DistanceJoint2D>();
        }

        joint.connectedBody = null;                 // Attach to a fixed point in the world.
        joint.autoConfigureConnectedAnchor = false;
        joint.autoConfigureDistance = false;
        joint.maxDistanceOnly = true;               // ROPE, not a rod: it may go slack.
        joint.anchor = ropeOrigin;                  // The rope pulls on the player's hand.
        joint.enableCollision = true;
        joint.enabled = false;
    }

    private void CreateRopeLine()
    {
        GameObject ropeObject = new GameObject("Web Rope");
        ropeObject.transform.SetParent(transform, false);

        rope = ropeObject.AddComponent<LineRenderer>();
        rope.positionCount = 2;
        rope.useWorldSpace = true;
        rope.widthMultiplier = ropeWidth;
        rope.numCapVertices = 2;
        rope.material = new Material(Shader.Find("Sprites/Default"));
        rope.startColor = ropeColour;
        rope.endColor = ropeColour;
        rope.sortingOrder = 9;   // Just behind the player sprite (10).
        rope.enabled = false;
    }

    private void UpdateRopeLine()
    {
        if (CurrentState != State.Attached || CurrentAnchor == null)
        {
            rope.enabled = false;
            return;
        }

        Vector2 start = RopeStart;
        Vector2 end = CurrentAnchor.Position;

        // Short shooting animation: the line grows from the hand to the anchor.
        if (shootDuration > 0f)
        {
            float t = Mathf.Clamp01((Time.time - attachTime) / shootDuration);
            end = Vector2.Lerp(start, end, t);
        }

        rope.enabled = true;
        rope.SetPosition(0, start);
        rope.SetPosition(1, end);
    }

    // Scene view helpers when the Player is selected: web range and current rope/target.
    private void OnDrawGizmosSelected()
    {
        Vector3 start = transform.TransformPoint(ropeOrigin);
        Gizmos.color = new Color(0f, 1f, 1f, 0.4f);
        Gizmos.DrawWireSphere(start, webRange);

        if (CurrentAnchor != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawLine(start, CurrentAnchor.Position);
        }
        else if (TargetAnchor != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(start, TargetAnchor.Position);
        }
    }
}
