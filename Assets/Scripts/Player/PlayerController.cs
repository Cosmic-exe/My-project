using System;
using UnityEngine;

/// <summary>
/// WebRush - PlayerController (Milestones 1-4)
///
/// This script MOVES the player. It does not read any input itself:
/// PlayerInputHandler reads touch/keyboard and calls RequestJump() / RequestSlide().
/// Keeping input and movement separate means there is only ONE place that reads input,
/// and later milestones (web swing, slash) can reuse the same movement code.
///
/// Features:
///   Milestone 1 - automatic running with smooth acceleration, ground check.
///   Milestone 2 - jumping (with coyote time and jump buffering), faster falling,
///                 sliding (smaller collider, cannot stand up under a ceiling),
///                 swipe down in the air = fast fall, then slide on landing.
///   Milestone 3 - falling into rooftop gaps: the player simply falls with gravity
///                 (no teleport, no restart). A FellIntoGap event is raised once so a
///                 Game Over screen can be added in Milestone 6. CalculateJumpDistance()
///                 lets the level generator make sure every gap can be jumped.
///   Milestone 4 - web swinging: WebSwing calls TryEnterSwing() / ExitSwing(). While
///                 swinging this script STOPS controlling horizontal speed, extra fall
///                 gravity and the fall-speed cap, so only gravity and the rope joint move
///                 the player (a real pendulum). Jump and slide are ignored while attached.
///                 After letting go, speed above Run Speed is kept in the air and only
///                 eased back to Run Speed after landing, so the launch is not lost.
///
/// All physics changes happen in FixedUpdate, in step with Unity's physics engine.
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(BoxCollider2D))]
public class PlayerController : MonoBehaviour
{
    // Used for "this has not happened yet" timestamps.
    private const float Never = -1000f;

    // After jumping we ignore the ground for a moment, because the feet are still
    // touching the ground in the first physics step. This stops double jumps.
    private const float GroundIgnoreTimeAfterJump = 0.1f;

    // Small gap used in overlap checks so that merely touching a surface is not a hit.
    private const float Skin = 0.02f;

    // ----------------------------------------------------------------------
    // Inspector settings
    // ----------------------------------------------------------------------

    [Header("Running")]
    [Tooltip("Top horizontal speed in Unity units per second.")]
    [SerializeField] private float runSpeed = 7f;

    [Tooltip("How quickly the player reaches Run Speed (units per second, per second). " +
             "Higher = snappier start, lower = smoother start.")]
    [SerializeField] private float acceleration = 20f;

    [Header("Jumping")]
    [Tooltip("Height of a jump in Unity units, measured from the feet. The player is 1.5 units tall. " +
             "The script calculates the launch speed needed to reach this height.")]
    [SerializeField, Min(0.1f)] private float jumpHeight = 2.5f;

    [Tooltip("Gravity multiplier while falling. 1 = same as going up. " +
             "Higher values make the fall quicker and the jump feel less floaty. " +
             "(The base gravity is the Rigidbody 2D Gravity Scale when the game starts.)")]
    [SerializeField, Min(1f)] private float fallGravityMultiplier = 1.6f;

    [Tooltip("Fastest the player can fall, in units per second.")]
    [SerializeField, Min(1f)] private float maxFallSpeed = 20f;

    [Tooltip("'Coyote time': seconds after running off an edge during which a jump still works. " +
             "Makes jumping feel fair.")]
    [SerializeField, Range(0f, 0.3f)] private float coyoteTime = 0.1f;

    [Tooltip("'Jump buffer': if jump is pressed this many seconds BEFORE landing, " +
             "the jump still happens as soon as the player lands.")]
    [SerializeField, Range(0f, 0.3f)] private float jumpBufferTime = 0.12f;

    [Header("Sliding")]
    [Tooltip("How long a slide lasts in seconds (longer if something is above the player's head).")]
    [SerializeField, Min(0.1f)] private float slideDuration = 0.6f;

    [Tooltip("Collider height while sliding, as a fraction of the normal height (0.5 = half height).")]
    [SerializeField, Range(0.2f, 0.9f)] private float slideHeightRatio = 0.5f;

    [Tooltip("Swiping down in the AIR pushes the player down at this speed, and the slide starts on landing. " +
             "Set to 0 to turn the fast fall off.")]
    [SerializeField, Min(0f)] private float fastFallSpeed = 15f;

    [Header("Ground and Ceiling Checks")]
    [Tooltip("Which physics layers count as 'ground'. Should be set to the Ground layer.")]
    [SerializeField] private LayerMask groundLayer;

    [Tooltip("How far below the player's feet we look for ground.")]
    [SerializeField] private float groundCheckDistance = 0.1f;

    [Tooltip("Layers that stop the player standing up after a slide (anything solid overhead). " +
             "If left as 'Nothing', the Ground Layer plus the 'Obstacle' layer are used.")]
    [SerializeField] private LayerMask solidLayers;

    [Header("Visuals")]
    [Tooltip("Child object that holds the player's SpriteRenderer. It is squashed while sliding. " +
             "If empty, a child called 'Visual' is used if one exists.")]
    [SerializeField] private Transform visual;

    [Header("Swinging and Momentum (Milestone 4)")]
    [Tooltip("Gravity multiplier while hanging on the web. 1 = same gravity as jumping (Rigidbody Gravity Scale). " +
             "Higher = faster, snappier swings; lower = slower, floatier swings.")]
    [SerializeField, Min(0.1f)] private float swingGravityMultiplier = 1f;

    [Tooltip("In the AIR, how quickly speed above Run Speed (e.g. from a swing launch) is reduced (units/s per second). " +
             "0 = keep all of the launch speed until landing.")]
    [SerializeField, Min(0f)] private float airDragAboveRunSpeed = 0f;

    [Tooltip("On the GROUND, how quickly speed above Run Speed is reduced back to Run Speed after landing (units/s per second).")]
    [SerializeField, Min(0.1f)] private float landingDeceleration = 12f;

    [Header("Falling")]
    [Tooltip("When the player's position drops below this height they count as having fallen into a gap. " +
             "Nothing is reset: the player keeps falling with gravity. The FellIntoGap event is raised once " +
             "(for the Game Over screen in Milestone 6). Keep this below the lowest rooftop.")]
    [SerializeField] private float fallenBelowY = -3f;

    // ----------------------------------------------------------------------
    // Events other scripts can listen to (animation, sound, effects, game over)
    // ----------------------------------------------------------------------

    public event Action Jumped;
    public event Action SlideStarted;
    public event Action SlideEnded;
    public event Action<Collision2D> HitObstacle;
    public event Action FellIntoGap;

    // ----------------------------------------------------------------------
    // Public read-only information
    // ----------------------------------------------------------------------

    /// <summary>True while the player's feet are touching something on the Ground layer.</summary>
    public bool IsGrounded { get; private set; }

    /// <summary>True while automatic running is switched on.</summary>
    public bool IsRunning { get; private set; } = true;

    /// <summary>True while the player is sliding (collider is reduced).</summary>
    public bool IsSliding { get; private set; }

    /// <summary>True once the player has dropped below 'Fallen Below Y' (fell into a gap).</summary>
    public bool HasFallen { get; private set; }

    /// <summary>True while hanging on a web (set by WebSwing).</summary>
    public bool IsSwinging { get; private set; }

    /// <summary>Current speed setting (used later for score and difficulty).</summary>
    public float RunSpeed => runSpeed;

    // Read-only sizes in world units. The level generator uses these to check that every
    // obstacle can be jumped over or slid under. They do not change how the player moves.
    // (Valid after Awake.)

    /// <summary>Collider height while standing.</summary>
    public float StandingHeight => standingSize.y * Mathf.Abs(transform.lossyScale.y);

    /// <summary>Collider height while sliding.</summary>
    public float SlideHeight => StandingHeight * slideHeightRatio;

    /// <summary>Collider width.</summary>
    public float StandingWidth => standingSize.x * Mathf.Abs(transform.lossyScale.x);

    // Read-only physics values for the level generator's swing check (SwingPlanner).
    // They report the Inspector settings; they do not change how the player moves.

    /// <summary>Gravity while rising after a jump or a web release (units/s²).</summary>
    public float RiseGravity => Mathf.Abs(Physics2D.gravity.y) * CurrentBaseGravityScale;

    /// <summary>Gravity while falling (rise gravity x Fall Gravity Multiplier).</summary>
    public float FallGravity => RiseGravity * fallGravityMultiplier;

    /// <summary>Gravity while hanging on the web (rise gravity x Swing Gravity Multiplier).</summary>
    public float SwingGravity => RiseGravity * swingGravityMultiplier;

    public float MaxFallSpeed => maxFallSpeed;
    public float RunAcceleration => acceleration;

    private float CurrentBaseGravityScale => rb != null ? baseGravityScale : GetComponent<Rigidbody2D>().gravityScale;

    // ----------------------------------------------------------------------
    // Private state
    // ----------------------------------------------------------------------

    private Rigidbody2D rb;
    private BoxCollider2D boxCollider;
    private Vector3 startPosition;
    private float baseGravityScale;
    private int obstacleLayer;

    // Original collider shape, restored when the slide ends.
    private Vector2 standingSize;
    private Vector2 standingOffset;

    // Original visual transform, restored when the slide ends.
    private Vector3 visualStartScale;
    private Vector3 visualStartPosition;

    // Timestamps (in seconds, from Time.time).
    private float lastGroundedTime = Never;
    private float lastJumpRequestTime = Never;
    private float lastJumpTime = Never;
    private float slideEndTime;

    // Slide requests are stored here and handled in FixedUpdate.
    private bool slideRequested;
    private bool slideQueuedForLanding;

    // ======================================================================
    // Unity messages
    // ======================================================================

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        boxCollider = GetComponent<BoxCollider2D>();

        rb.freezeRotation = true;
        baseGravityScale = rb.gravityScale;
        startPosition = transform.position;

        standingSize = boxCollider.size;
        standingOffset = boxCollider.offset;

        if (groundLayer.value == 0)
        {
            Debug.LogWarning("PlayerController: 'Ground Layer' is not set in the Inspector, " +
                             "so the player will never be grounded.", this);
        }

        // NameToLayer returns -1 if the layer does not exist.
        obstacleLayer = LayerMask.NameToLayer("Obstacle");

        if (solidLayers.value == 0)
        {
            int mask = groundLayer.value;
            if (obstacleLayer >= 0)
            {
                mask |= 1 << obstacleLayer;
            }
            solidLayers = mask;
        }

        if (visual == null)
        {
            visual = transform.Find("Visual");
        }

        if (visual != null)
        {
            visualStartScale = visual.localScale;
            visualStartPosition = visual.localPosition;
        }
        else
        {
            Debug.LogWarning("PlayerController: no 'Visual' child found, so the sprite will not shrink while " +
                             "sliding (the collider still does). Run WebRush > Upgrade Player Prefab to fix this.", this);
        }
    }

    private void Update()
    {
        // Milestone 3: falling is part of the game. We only REPORT the fall (once).
        // The player is not moved; Rigidbody2D gravity keeps pulling them down.
        // (Not while swinging: the bottom of a swing can dip low without being a fall.)
        if (!HasFallen && !IsSwinging && transform.position.y < fallenBelowY)
        {
            ReportFall("dropped below 'Fallen Below Y'");
        }
    }

    /// <summary>
    /// The ONE place a fall is recorded. Called by the fall line above and by GapTrigger zones.
    /// Raises FellIntoGap only once per fall (until RespawnAt clears HasFallen), and never while
    /// hanging on the web, so a swing dipping into a gap is never treated as a fall.
    /// </summary>
    public void ReportFall(string reason)
    {
        if (HasFallen || IsSwinging)
        {
            return;
        }

        HasFallen = true;
        Debug.Log("PlayerController: player fell (" + reason + ").", this);
        FellIntoGap?.Invoke();
    }

    private void FixedUpdate()
    {
        UpdateGrounded();

        if (IsSwinging)
        {
            // The rope joint and gravity are in charge. We only:
            //  - use normal (not extra fall) gravity, so the pendulum is symmetrical,
            //  - keep running if the feet are still on a roof (slack rope before the edge),
            //    but never brake, so swing speed is never taken away.
            rb.gravityScale = baseGravityScale * swingGravityMultiplier;
            if (IsGrounded && IsRunning && rb.velocity.x < runSpeed)
            {
                ApplyRunSpeed();
            }
            return;
        }

        HandleSlide();
        HandleJump();

        if (IsRunning)
        {
            ApplyRunSpeed();
        }

        ApplyFallGravity();
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (obstacleLayer >= 0 && collision.gameObject.layer == obstacleLayer)
        {
            // Milestone 2: just report it. Game Over is added in Milestone 6.
            Debug.Log("PlayerController: hit obstacle '" + collision.gameObject.name + "'.", collision.gameObject);
            HitObstacle?.Invoke(collision);
        }
    }

    // ======================================================================
    // Public commands (called by PlayerInputHandler or other scripts)
    // ======================================================================

    /// <summary>
    /// Asks for a jump. The jump happens in the next physics step if the player is on the
    /// ground (or just left it). If the player is in the air, the request is remembered for
    /// a short time (jump buffer) so it still works if pressed just before landing.
    /// </summary>
    public void RequestJump()
    {
        // Milestone 4: jumping is ignored while attached to a web (the Web button detaches).
        if (IsSwinging)
        {
            return;
        }

        lastJumpRequestTime = Time.time;
    }

    /// <summary>
    /// Asks for a slide. On the ground the slide starts in the next physics step.
    /// In the air the player fast-falls and slides when they land.
    /// </summary>
    public void RequestSlide()
    {
        // Sliding is ignored while attached to a web.
        if (IsSwinging)
        {
            return;
        }

        slideRequested = true;
    }

    /// <summary>
    /// Called by WebSwing just before the rope attaches. Hands movement over to physics.
    /// Returns false (and nothing changes) if the player is sliding under something and
    /// cannot stand up, because swinging from there would pull them through the ceiling.
    /// </summary>
    public bool TryEnterSwing()
    {
        if (IsSwinging)
        {
            return true;
        }

        if (IsSliding)
        {
            if (!CanStandUp())
            {
                return false;
            }

            EndSlide();
        }

        IsSwinging = true;
        slideRequested = false;
        slideQueuedForLanding = false;
        lastJumpRequestTime = Never;
        rb.gravityScale = baseGravityScale * swingGravityMultiplier;
        return true;
    }

    /// <summary>
    /// Called by WebSwing when the rope is released. The Rigidbody2D velocity is NOT changed,
    /// so the player keeps the speed and direction of the swing and launches forward.
    /// </summary>
    public void ExitSwing()
    {
        if (!IsSwinging)
        {
            return;
        }

        IsSwinging = false;
        lastJumpRequestTime = Never;
        lastGroundedTime = Never;   // No "coyote" jump straight after letting go.
    }

    /// <summary>Stops the automatic run (e.g. while swinging or after game over).</summary>
    public void StopRunning()
    {
        IsRunning = false;
    }

    /// <summary>Starts the automatic run again.</summary>
    public void StartRunning()
    {
        IsRunning = true;
    }

    /// <summary>
    /// Puts the player back at the start position with no velocity.
    /// Not called automatically any more (Milestone 3: no automatic restart).
    /// Kept for the restart button that Milestone 6 will add.
    /// </summary>
    public void ResetToStart()
    {
        RespawnAt(startPosition);
    }

    /// <summary>
    /// Puts the player at 'position' (their centre), standing still and ready to run again:
    /// no slide, no swinging state, no buffered jump/slide, zero velocity, normal gravity,
    /// automatic running on, and the fall flag cleared so a new fall can be detected.
    /// Used by CheckpointManager. The web itself must be detached by WebSwing first.
    /// </summary>
    public void RespawnAt(Vector2 position)
    {
        IsSwinging = false;

        if (IsSliding)
        {
            EndSlide();
        }

        slideRequested = false;
        slideQueuedForLanding = false;
        lastJumpRequestTime = Never;
        lastGroundedTime = Never;

        lastJumpTime = Never;
        IsGrounded = false;

        rb.velocity = Vector2.zero;
        rb.angularVelocity = 0f;
        rb.gravityScale = baseGravityScale;
        rb.position = position;
        transform.position = position;   // Also move the Transform, so interpolation does not draw the old spot.
        IsRunning = true;
        HasFallen = false;
    }

    /// <summary>Where the player started the run (centre position).</summary>
    public Vector2 StartPosition => startPosition;

    /// <summary>
    /// How far (in units, horizontally) one jump carries the player at full run speed,
    /// when landing on a surface 'landingHeightDifference' units higher (+) or lower (-)
    /// than the take-off point. Returns 0 if that height cannot be reached.
    ///
    /// The level generator uses this so it never creates a gap the player cannot jump.
    /// It uses the same physics values as the real jump, so if you change Jump Height,
    /// Run Speed, Gravity Scale or Fall Gravity Multiplier, the gaps adjust automatically.
    /// Call it after Awake (e.g. from another script's Start).
    /// </summary>
    public float CalculateJumpDistance(float landingHeightDifference)
    {
        float gravityScale = rb != null ? baseGravityScale : GetComponent<Rigidbody2D>().gravityScale;
        float riseGravity = Mathf.Abs(Physics2D.gravity.y) * gravityScale;
        float fallGravity = riseGravity * fallGravityMultiplier;

        // Can we even get high enough? (The feet must rise above the landing surface.)
        float fallHeight = jumpHeight - landingHeightDifference;
        if (fallHeight <= 0f || riseGravity <= 0f)
        {
            return 0f;
        }

        // Going up: v = sqrt(2gh), time to the top = v / g.
        float jumpVelocity = Mathf.Sqrt(2f * riseGravity * jumpHeight);
        float timeUp = jumpVelocity / riseGravity;

        // Coming down with the stronger fall gravity, limited by Max Fall Speed.
        float distanceToReachMaxSpeed = (maxFallSpeed * maxFallSpeed) / (2f * fallGravity);
        float timeDown;
        if (fallHeight <= distanceToReachMaxSpeed)
        {
            timeDown = Mathf.Sqrt(2f * fallHeight / fallGravity);
        }
        else
        {
            timeDown = maxFallSpeed / fallGravity + (fallHeight - distanceToReachMaxSpeed) / maxFallSpeed;
        }

        return runSpeed * (timeUp + timeDown);
    }

    // ======================================================================
    // Running
    // ======================================================================

    private void ApplyRunSpeed()
    {
        // We only control the horizontal (x) speed. Gravity and jumping handle y.
        Vector2 velocity = rb.velocity;

        if (velocity.x > runSpeed)
        {
            // Faster than running (only happens after a swing launch, Milestone 4).
            // In the air: keep the momentum (optionally a little drag).
            // On the ground: ease back down to Run Speed.
            float slowDown = IsGrounded ? landingDeceleration : airDragAboveRunSpeed;
            velocity.x = Mathf.MoveTowards(velocity.x, runSpeed, slowDown * Time.fixedDeltaTime);
        }
        else
        {
            // Normal running (unchanged since Milestone 1): MoveTowards changes the value by
            // at most (acceleration * time) each step, a smooth speed-up to Run Speed.
            velocity.x = Mathf.MoveTowards(velocity.x, runSpeed, acceleration * Time.fixedDeltaTime);
        }

        rb.velocity = velocity;
    }

    // ======================================================================
    // Ground check
    // ======================================================================

    private void UpdateGrounded()
    {
        bool justJumped = Time.time - lastJumpTime < GroundIgnoreTimeAfterJump;
        IsGrounded = !justJumped && CheckGrounded();

        if (IsGrounded)
        {
            lastGroundedTime = Time.time;
        }
    }

    /// <summary>
    /// Checks for ground using a thin box just under the player's feet.
    /// The box is slightly narrower than the player so that touching
    /// the side of a wall does not count as "standing on ground".
    /// </summary>
    private bool CheckGrounded()
    {
        GetGroundCheckBox(out Vector2 centre, out Vector2 size);
        return Physics2D.OverlapBox(centre, size, 0f, groundLayer) != null;
    }

    private void GetGroundCheckBox(out Vector2 centre, out Vector2 size)
    {
        Bounds bounds = boxCollider.bounds;
        centre = new Vector2(bounds.center.x, bounds.min.y - groundCheckDistance * 0.5f);
        size = new Vector2(bounds.size.x * 0.9f, groundCheckDistance);
    }

    // ======================================================================
    // Jumping
    // ======================================================================

    private void HandleJump()
    {
        bool jumpWasPressedRecently = Time.time - lastJumpRequestTime <= jumpBufferTime;
        bool wasOnGroundRecently = Time.time - lastGroundedTime <= coyoteTime;

        if (!jumpWasPressedRecently || !wasOnGroundRecently)
        {
            return;
        }

        if (IsSliding)
        {
            // Jumping cancels a slide, but only if there is room to stand up.
            // Otherwise the request stays buffered for a moment and is tried again.
            if (!CanStandUp())
            {
                return;
            }

            EndSlide();
        }

        Jump();
    }

    private void Jump()
    {
        // Physics formula: to reach height h under gravity g, launch speed v = sqrt(2 * g * h).
        // This lets us set the jump in units of HEIGHT, which is easier to design with than force.
        float gravity = Mathf.Abs(Physics2D.gravity.y) * baseGravityScale;
        float jumpVelocity = Mathf.Sqrt(2f * gravity * jumpHeight);

        Vector2 velocity = rb.velocity;
        velocity.y = jumpVelocity;   // Setting (not adding) gives the same height every time.
        rb.velocity = velocity;
        rb.gravityScale = baseGravityScale;

        // Use up the jump: clear the buffer and the coyote time so it cannot fire twice.
        lastJumpTime = Time.time;
        lastJumpRequestTime = Never;
        lastGroundedTime = Never;
        IsGrounded = false;
        slideQueuedForLanding = false;

        Jumped?.Invoke();
    }

    /// <summary>Makes falling faster than rising, and limits the top fall speed.</summary>
    private void ApplyFallGravity()
    {
        Vector2 velocity = rb.velocity;
        bool falling = velocity.y < 0f && !IsGrounded;

        rb.gravityScale = falling ? baseGravityScale * fallGravityMultiplier : baseGravityScale;

        if (velocity.y < -maxFallSpeed)
        {
            velocity.y = -maxFallSpeed;
            rb.velocity = velocity;
        }
    }

    // ======================================================================
    // Sliding
    // ======================================================================

    private void HandleSlide()
    {
        // 1. A new slide request from input.
        if (slideRequested)
        {
            slideRequested = false;

            if (!IsSliding)
            {
                if (IsGrounded)
                {
                    StartSlide();
                }
                else
                {
                    // In the air: fall quickly and slide as soon as we land.
                    slideQueuedForLanding = true;

                    if (fastFallSpeed > 0f)
                    {
                        Vector2 velocity = rb.velocity;
                        velocity.y = Mathf.Min(velocity.y, -fastFallSpeed);
                        rb.velocity = velocity;
                    }
                }
            }
        }

        // 2. A slide that was requested in the air starts on landing.
        if (slideQueuedForLanding && IsGrounded && !IsSliding)
        {
            slideQueuedForLanding = false;
            StartSlide();
        }

        // 3. End the slide when time is up, but only if there is room to stand.
        //    If something is overhead, keep sliding until the player is clear.
        if (IsSliding && Time.time >= slideEndTime && CanStandUp())
        {
            EndSlide();
        }
    }

    private void StartSlide()
    {
        IsSliding = true;
        slideEndTime = Time.time + slideDuration;

        // Make the collider shorter but keep its BOTTOM in the same place,
        // so the player stays on the ground instead of dropping.
        float slideHeight = standingSize.y * slideHeightRatio;
        float heightLost = standingSize.y - slideHeight;

        boxCollider.size = new Vector2(standingSize.x, slideHeight);
        boxCollider.offset = new Vector2(standingOffset.x, standingOffset.y - heightLost * 0.5f);

        // Squash the sprite the same way so what you see matches the collider.
        if (visual != null)
        {
            visual.localScale = new Vector3(visualStartScale.x, visualStartScale.y * slideHeightRatio, visualStartScale.z);
            visual.localPosition = visualStartPosition + Vector3.down * (heightLost * 0.5f);
        }

        SlideStarted?.Invoke();
    }

    private void EndSlide()
    {
        IsSliding = false;

        boxCollider.size = standingSize;
        boxCollider.offset = standingOffset;

        if (visual != null)
        {
            visual.localScale = visualStartScale;
            visual.localPosition = visualStartPosition;
        }

        SlideEnded?.Invoke();
    }

    /// <summary>
    /// Returns true if nothing solid is in the space the player's upper body
    /// would fill when standing up. Prevents standing up inside a low ceiling.
    /// </summary>
    private bool CanStandUp()
    {
        if (!GetHeadroomBox(out Vector2 centre, out Vector2 size))
        {
            return true;
        }

        return Physics2D.OverlapBox(centre, size, 0f, solidLayers) == null;
    }

    /// <summary>The area between the top of the sliding collider and the top of the standing collider.</summary>
    private bool GetHeadroomBox(out Vector2 centre, out Vector2 size)
    {
        Bounds bounds = boxCollider.bounds;
        float standingTop = bounds.min.y + standingSize.y * Mathf.Abs(transform.lossyScale.y);
        float height = standingTop - bounds.max.y - Skin;

        centre = new Vector2(bounds.center.x, bounds.max.y + height * 0.5f);
        size = new Vector2(bounds.size.x * 0.9f, Mathf.Max(height, 0f));
        return height > 0f;
    }

    // ======================================================================
    // Debug drawing
    // ======================================================================

    // Draws the checks in the Scene view when the Player is selected.
    //   Ground check:   green = grounded, red = in the air.
    //   Headroom check: yellow while sliding (the space needed to stand up).
    private void OnDrawGizmosSelected()
    {
        if (boxCollider == null)
        {
            boxCollider = GetComponent<BoxCollider2D>();
            if (boxCollider == null)
            {
                return;
            }
        }

        GetGroundCheckBox(out Vector2 groundCentre, out Vector2 groundSize);
        Gizmos.color = IsGrounded ? Color.green : Color.red;
        Gizmos.DrawWireCube(groundCentre, groundSize);

        if (IsSliding && GetHeadroomBox(out Vector2 headCentre, out Vector2 headSize))
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(headCentre, headSize);
        }
    }
}
