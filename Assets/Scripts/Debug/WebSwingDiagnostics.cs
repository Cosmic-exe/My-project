using System.Collections;
using UnityEngine;

/// <summary>
/// WebRush - WebSwingDiagnostics (TEMPORARY debugging tool for Milestone 4)
///
/// Add this to the Player (Add Component > Web Swing Diagnostics) to trace one swing in the
/// Console. It only READS values; it never changes velocity, gravity or the rope.
/// Remove it once the swing problem is solved.
///
/// Every line starts with [SwingDiag] so you can type "SwingDiag" in the Console search box.
///
/// What it reports:
///   1. Velocity just before the web attaches (last physics step before attaching).
///   2. Velocity at the moment of attaching, and after the first physics step with the rope.
///   3. Rope length at attach, every time Take Up Slack shortens it, and whether the rope is
///      slack (rope length minus the real hand-to-anchor distance) - as a summary.
///   4. Velocity and position at the bottom of the swing (lowest hand height).
///   5. Velocity just before detaching.
///   6. Velocity right after detaching, after 1 physics step and after 0.1 s.
///   7. Any time a SCRIPT changes the Rigidbody2D velocity during FixedUpdate while attached
///      (compares velocity before all scripts' FixedUpdate with velocity after them).
///   + where the hand is compared with the next roof when you let go.
///
/// How it measures #7: this script runs FIRST in each physics step (execution order -1000)
/// and its partner WebSwingDiagnosticsLate runs LAST (order +1000), both before Unity's
/// physics. Any difference between the two readings was made by a script.
/// </summary>
[DefaultExecutionOrder(-1000)]
[RequireComponent(typeof(WebSwing))]
public class WebSwingDiagnostics : MonoBehaviour
{
    [Tooltip("Also print one line for EVERY physics step while attached (very long logs).")]
    [SerializeField] private bool logEveryStep = false;

    [Tooltip("Height of the roof surface the player is trying to reach (the swing test scene uses 0).")]
    [SerializeField] private float nextRoofSurfaceY = 0f;

    [Tooltip("Print at most this many 'script changed velocity' lines per swing (the total is always in the summary).")]
    [SerializeField, Min(0)] private int maxScriptChangeLines = 10;

    private Rigidbody2D rb;
    private WebSwing swing;
    private PlayerController player;

    // Readings for the current physics step.
    private Vector2 velocityAtStepStart;
    private Vector2 velocityAfterLastPhysicsStep;
    private Vector2 lastVelocityBeforeAttach;
    private int stepsSinceAttach = -1;
    private int stepsSinceDetach = -1;
    private float detachTime = -1f;
    private bool loggedDetachLater;

    // Per-swing summary.
    private float attachTime;
    private float lowestHandY;
    private Vector2 velocityAtBottom;
    private Vector2 positionAtBottom;
    private float maxSpeed;
    private float maxSlack;
    private int slackSteps;
    private int attachedSteps;
    private int scriptChangeCount;
    private float lastRopeLength;
    private bool wasGroundedWhileAttached;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        swing = GetComponent<WebSwing>();
        player = GetComponent<PlayerController>();

        if (GetComponent<WebSwingDiagnosticsLate>() == null)
        {
            gameObject.AddComponent<WebSwingDiagnosticsLate>();
        }
    }

    private void OnEnable()
    {
        swing.Attached += OnAttached;
        swing.Detached += OnDetached;
        swing.Missed += OnMissed;
        StartCoroutine(AfterPhysicsLoop());
        Log("diagnostics ON. Interpolation = " + rb.interpolation + ", gravity scale now = " + rb.gravityScale +
            ", Physics2D.gravity = " + Physics2D.gravity + ", fixed step = " + Time.fixedDeltaTime + " s.");
    }

    private void OnDisable()
    {
        swing.Attached -= OnAttached;
        swing.Detached -= OnDetached;
        swing.Missed -= OnMissed;
    }

    // ----------------------------------------------------------------------
    // Start of every physics step (before any other script's FixedUpdate)
    // ----------------------------------------------------------------------

    private void FixedUpdate()
    {
        velocityAtStepStart = rb.velocity;

        if (!swing.IsJointEnabled)
        {
            lastVelocityBeforeAttach = rb.velocity;
            return;
        }

        attachedSteps++;
        WebAnchor anchor = swing.CurrentAnchor;
        if (anchor == null)
        {
            return;
        }

        // Real hand position from the physics body (not the interpolated Transform).
        Vector2 hand = rb.position + (Vector2)(rb.transform.rotation * swing.RopeOriginOffset);
        float distance = Vector2.Distance(hand, anchor.Position);
        float slack = swing.RopeLength - distance;

        if (slack > 0.05f)
        {
            slackSteps++;
        }
        maxSlack = Mathf.Max(maxSlack, slack);
        maxSpeed = Mathf.Max(maxSpeed, rb.velocity.magnitude);

        if (hand.y < lowestHandY)
        {
            lowestHandY = hand.y;
            velocityAtBottom = rb.velocity;
            positionAtBottom = rb.position;
        }

        if (!Mathf.Approximately(swing.RopeLength, lastRopeLength))
        {
            Log("rope length changed " + lastRopeLength.ToString("0.00") + " -> " + swing.RopeLength.ToString("0.00") +
                " (Take Up Slack) at x " + rb.position.x.ToString("0.00") + ", grounded " + player.IsGrounded + ".");
            lastRopeLength = swing.RopeLength;
        }

        if (wasGroundedWhileAttached && !player.IsGrounded)
        {
            Log("left the roof while attached at x " + rb.position.x.ToString("0.00") + ": velocity " + V(rb.velocity) +
                ", rope " + swing.RopeLength.ToString("0.00") + ", hand-anchor distance " + distance.ToString("0.00") +
                ", slack " + slack.ToString("0.00") + ".");
        }
        wasGroundedWhileAttached = player.IsGrounded;

        Vector2 transformHand = swing.RopeStart;
        if (logEveryStep)
        {
            Log("step " + attachedSteps + ": pos " + V(rb.position) + " vel " + V(rb.velocity) +
                " |v| " + rb.velocity.magnitude.ToString("0.00") + " rope " + swing.RopeLength.ToString("0.00") +
                " dist " + distance.ToString("0.00") + " slack " + slack.ToString("0.00") +
                " grounded " + player.IsGrounded + " gravScale " + rb.gravityScale.ToString("0.00") +
                " transform-vs-body hand offset " + (transformHand - hand).magnitude.ToString("0.000"));
        }
    }

    /// <summary>Called by WebSwingDiagnosticsLate after every other script's FixedUpdate.</summary>
    public void OnLateFixedUpdate()
    {
        if (!swing.IsJointEnabled)
        {
            return;
        }

        Vector2 change = rb.velocity - velocityAtStepStart;
        if (change.magnitude > 0.001f)
        {
            scriptChangeCount++;
            if (scriptChangeCount <= maxScriptChangeLines)
            {
                Log("a SCRIPT changed velocity this physics step: " + V(velocityAtStepStart) + " -> " + V(rb.velocity) +
                    " (speed " + velocityAtStepStart.magnitude.ToString("0.00") + " -> " + rb.velocity.magnitude.ToString("0.00") +
                    ", grounded " + player.IsGrounded + "). Possible writers: PlayerController run speed (only when grounded), " +
                    "WebSwing rope catch, WebSwing speed limit.");
            }
        }
    }

    // ----------------------------------------------------------------------
    // After Unity's physics step
    // ----------------------------------------------------------------------

    private IEnumerator AfterPhysicsLoop()
    {
        WaitForFixedUpdate wait = new WaitForFixedUpdate();
        while (true)
        {
            yield return wait;
            velocityAfterLastPhysicsStep = rb.velocity;

            if (stepsSinceAttach >= 0)
            {
                stepsSinceAttach++;
                if (stepsSinceAttach == 1)
                {
                    Log("after the FIRST physics step with the rope: velocity " + V(rb.velocity) +
                        " |v| " + rb.velocity.magnitude.ToString("0.00") + ".");
                    stepsSinceAttach = -1;
                }
            }

            if (stepsSinceDetach >= 0)
            {
                stepsSinceDetach++;
                if (stepsSinceDetach == 1)
                {
                    Log("after 1 physics step free: velocity " + V(rb.velocity) + ", gravity scale " +
                        rb.gravityScale.ToString("0.00") + ".");
                }
            }

            if (detachTime >= 0f && !loggedDetachLater && Time.time - detachTime >= 0.1f)
            {
                loggedDetachLater = true;
                stepsSinceDetach = -1;
                Log("0.1 s after letting go: position " + V(rb.position) + ", velocity " + V(rb.velocity) +
                    ", gravity scale " + rb.gravityScale.ToString("0.00") + " (PlayerController's normal air rules apply).");
            }
        }
    }

    // ----------------------------------------------------------------------
    // Web events
    // ----------------------------------------------------------------------

    private void OnAttached(WebAnchor anchor)
    {
        attachTime = Time.time;
        lowestHandY = float.MaxValue;
        maxSpeed = 0f;
        maxSlack = 0f;
        slackSteps = 0;
        attachedSteps = 0;
        scriptChangeCount = 0;
        lastRopeLength = swing.RopeLength;
        wasGroundedWhileAttached = player.IsGrounded;
        stepsSinceAttach = 0;

        Vector2 hand = rb.position + (Vector2)(rb.transform.rotation * swing.RopeOriginOffset);
        Log("ATTACH to '" + anchor.name + "' at anchor position " + V(anchor.Position) +
            ". Player position " + V(rb.position) + ", grounded " + player.IsGrounded + ".");
        Log("  velocity just BEFORE attaching (last physics step): " + V(lastVelocityBeforeAttach) +
            " |v| " + lastVelocityBeforeAttach.magnitude.ToString("0.00"));
        Log("  velocity at the moment of attaching: " + V(rb.velocity) + " |v| " + rb.velocity.magnitude.ToString("0.00"));
        Log("  rope length " + swing.RopeLength.ToString("0.00") + ", real hand-anchor distance " +
            Vector2.Distance(hand, anchor.Position).ToString("0.00") + ", hand from Transform vs body differs by " +
            (swing.RopeStart - hand).magnitude.ToString("0.000") + ".");
    }

    private void OnDetached(WebAnchor anchor, string reason)
    {
        Vector2 hand = rb.position + (Vector2)(rb.transform.rotation * swing.RopeOriginOffset);
        float feetY = rb.position.y - player.StandingHeight * 0.5f;

        Log("DETACH (" + reason + ") after " + (Time.time - attachTime).ToString("0.00") + " s.");
        Log("  velocity just BEFORE detaching (after the last physics step with the rope): " + V(velocityAfterLastPhysicsStep) +
            " |v| " + velocityAfterLastPhysicsStep.magnitude.ToString("0.00"));
        Log("  velocity right AFTER detaching (WebSwing does not touch it): " + V(rb.velocity) +
            " |v| " + rb.velocity.magnitude.ToString("0.00"));
        Log("  position " + V(rb.position) + ", feet at y " + feetY.ToString("0.00") + " (next roof surface y " +
            nextRoofSurfaceY.ToString("0.00") + " -> feet are " + (feetY >= nextRoofSurfaceY ? "ABOVE" : "BELOW") +
            " roof level), moving " + (rb.velocity.y >= 0f ? "UP" : "DOWN") + ".");
        Log("SWING SUMMARY: " + attachedSteps + " physics steps attached; rope slack (>0.05) in " + slackSteps +
            " steps, max slack " + maxSlack.ToString("0.00") + "; bottom of swing: hand y " + lowestHandY.ToString("0.00") +
            " at x " + positionAtBottom.x.ToString("0.00") + ", velocity " + V(velocityAtBottom) + " |v| " +
            velocityAtBottom.magnitude.ToString("0.00") + "; top speed " + maxSpeed.ToString("0.00") +
            "; scripts changed velocity in " + scriptChangeCount + " steps; final rope length " + swing.RopeLength.ToString("0.00") + ".");

        detachTime = Time.time;
        loggedDetachLater = false;
        stepsSinceDetach = 0;
    }

    private void OnMissed()
    {
        Log("MISS (no attachment). Player position " + V(rb.position) + ", velocity " + V(rb.velocity) + ".");
    }

    private static string V(Vector2 v)
    {
        return "(" + v.x.ToString("0.00") + ", " + v.y.ToString("0.00") + ")";
    }

    private void Log(string message)
    {
        Debug.Log("[SwingDiag] t=" + Time.time.ToString("0.000") + " " + message, this);
    }
}
