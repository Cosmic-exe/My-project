using UnityEngine;

/// <summary>
/// WebRush - SwingPlanner (Milestone 4, stage 4D: web anchors in the endless level)
///
/// A small, fast "what if" simulation used by RooftopGenerator BEFORE it places a web anchor.
/// It answers: "If the player attaches to this anchor on the take-off roof, runs to the edge
/// and swings, is there a moment to let go that lands them on the next roof?"
///
/// It copies the rules of the real swing (WebSwing + PlayerController) in simplified form:
///   - the rope tightens at the roof edge (WebSwing 'Take Up Slack'),
///   - gravity and the rope make a pendulum, with the small 'Swing Assist' on the downswing,
///   - after letting go: normal jump physics (stronger fall gravity, fall-speed cap,
///     speeding up to run speed in the air if slower),
///   - the player is a box (1 x 1.5) that can hit the far building's wall.
/// For every 0.02 s step of the swing it tests "let go now" and adds up how much of the
/// swing time leads to a safe landing. That total is the RELEASE WINDOW (seconds).
///
/// IMPORTANT: this is an ESTIMATE, not Unity's physics engine. It is deliberately simple so
/// it can run many times while the level is generated. Real results must be confirmed by
/// playing (GDD test T4.13).
/// </summary>
public static class SwingPlanner
{
    /// <summary>Player and web values the simulation needs (read from the real components).</summary>
    public struct Settings
    {
        public float swingGravity;        // Gravity while swinging (units/s²)
        public float riseGravity;         // Gravity while rising after letting go
        public float fallGravity;         // Gravity while falling after letting go
        public float maxFallSpeed;
        public float runSpeed;
        public float runAcceleration;     // Speeding up towards run speed in the air
        public float swingAssist;
        public float maxSwingSpeed;
        public float minRopeLength;
        public float detachBelowAnchorHeight;
        public Vector2 handOffset;        // Rope start relative to the player's centre
        public Vector2 halfSize;          // Half the player's collider size
        public float groundCheckHalfWidth;
    }

    /// <summary>The take-off edge and the next rooftop.</summary>
    public struct Gap
    {
        public float takeoffEdgeX;        // Right edge of the roof the player leaves
        public float takeoffY;            // Its surface height
        public float landingLeftX;        // Left edge of the next roof
        public float landingY;            // Its surface height
    }

    private const float Step = 0.02f;
    private const float MaxSwingTime = 3f;
    private const float MaxFlightTime = 3f;

    private enum Contact { None, Landed, Blocked }

    /// <summary>
    /// Seconds of the swing during which letting go lands on the next roof (0 = impossible).
    /// Staying on the rope until the player swings onto the next roof also counts (0.2 s).
    /// 'stopAt': return as soon as the window reaches this value (saves time when the caller
    /// only needs to know "at least this much").
    /// </summary>
    public static float ReleaseWindow(Settings s, Gap g, Vector2 anchor, float stopAt = float.MaxValue)
    {
        // The player leaves the roof edge running, with the rope already tight.
        Vector2 position = new Vector2(g.takeoffEdgeX + s.groundCheckHalfWidth, g.takeoffY + s.halfSize.y);
        Vector2 velocity = new Vector2(s.runSpeed, 0f);

        Vector2 hand = position + s.handOffset;
        if (hand.x >= anchor.x)
        {
            return 0f;   // The anchor must be ahead of the take-off point.
        }

        float rope = Mathf.Max(Vector2.Distance(hand, anchor), s.minRopeLength);
        float window = 0f;

        for (float time = 0f; time < MaxSwingTime; time += Step)
        {
            // 1. Would letting go right now land on the next roof?
            if (FlightLands(s, g, position, velocity))
            {
                window += Step;
                if (window >= stopAt)
                {
                    return window;
                }
            }

            // 2. Otherwise keep swinging for one more step.
            hand = position + s.handOffset;
            if (hand.y > anchor.y - s.detachBelowAnchorHeight)
            {
                break;   // WebSwing would let go automatically here (already tested in step 1).
            }

            Vector2 toAnchor = anchor - hand;
            float distance = toAnchor.magnitude;
            bool beforeAnchor = hand.x < anchor.x;

            if (beforeAnchor && distance < rope - 0.05f)
            {
                rope = Mathf.Max(distance, s.minRopeLength);   // Take up slack.
            }

            velocity.y -= s.swingGravity * Step;

            if (beforeAnchor && velocity.x > 0f && distance >= rope - 0.05f && distance > 0.001f)
            {
                Vector2 alongArc = new Vector2(toAnchor.y, -toAnchor.x) / distance;
                if (alongArc.x < 0f)
                {
                    alongArc = -alongArc;
                }
                velocity += alongArc * s.swingAssist * Step;   // Swing assist on the downswing.
            }

            if (velocity.magnitude > s.maxSwingSpeed)
            {
                velocity = velocity.normalized * s.maxSwingSpeed;
            }

            Vector2 next = position + velocity * Step;

            // The rope: never longer than 'rope'; outward speed is removed (like the joint).
            Vector2 fromAnchor = next + s.handOffset - anchor;
            float stretch = fromAnchor.magnitude;
            if (stretch > rope)
            {
                Vector2 outward = fromAnchor / stretch;
                next = anchor + outward * rope - s.handOffset;
                float outwardSpeed = Vector2.Dot(velocity, outward);
                if (outwardSpeed > 0f)
                {
                    velocity -= outward * outwardSpeed;
                }
            }

            Contact contact = CheckContact(s, g, position, next);
            if (contact == Contact.Landed)
            {
                return Mathf.Max(window, 0.2f);   // Swung onto the next roof while holding on.
            }

            if (contact == Contact.Blocked)
            {
                break;   // Swung into a wall: later release moments are not reachable.
            }

            position = next;

            if (velocity.x < 0f && position.x + s.handOffset.x < anchor.x)
            {
                break;   // The swing has turned back: stop checking.
            }
        }

        return window;
    }

    /// <summary>Free flight after letting go. True if it ends on top of the next roof.</summary>
    private static bool FlightLands(Settings s, Gap g, Vector2 position, Vector2 velocity)
    {
        for (float time = 0f; time < MaxFlightTime; time += Step)
        {
            if (velocity.x < s.runSpeed)
            {
                velocity.x = Mathf.Min(s.runSpeed, velocity.x + s.runAcceleration * Step);
            }

            velocity.y -= (velocity.y < 0f ? s.fallGravity : s.riseGravity) * Step;
            if (velocity.y < -s.maxFallSpeed)
            {
                velocity.y = -s.maxFallSpeed;
            }

            Vector2 next = position + velocity * Step;

            // Landed back on the take-off roof: that is not a crossing.
            if (next.x - s.groundCheckHalfWidth <= g.takeoffEdgeX &&
                next.y - s.halfSize.y <= g.takeoffY && position.y - s.halfSize.y >= g.takeoffY - 0.02f)
            {
                return false;
            }

            Contact contact = CheckContact(s, g, position, next);
            if (contact == Contact.Landed)
            {
                return true;
            }

            if (contact == Contact.Blocked || next.y < Mathf.Min(g.takeoffY, g.landingY) - 10f)
            {
                return false;
            }

            position = next;
        }

        return false;
    }

    /// <summary>Does moving from 'position' to 'next' land on, or hit, a building?</summary>
    private static Contact CheckContact(Settings s, Gap g, Vector2 position, Vector2 next)
    {
        float feetNow = position.y - s.halfSize.y;
        float feetNext = next.y - s.halfSize.y;

        // Far building (the next roof).
        if (next.x + s.halfSize.x > g.landingLeftX)
        {
            if (feetNow >= g.landingY - 0.02f && feetNext <= g.landingY)
            {
                return Contact.Landed;   // Came down onto the roof surface.
            }

            if (feetNext > g.landingY)
            {
                return Contact.None;     // Still above the roof.
            }

            return Contact.Blocked;      // Below the roof edge: hits the wall.
        }

        // Near building (the take-off roof), with a little tolerance at the edge itself.
        if (next.x - s.halfSize.x < g.takeoffEdgeX - 0.15f && feetNext < g.takeoffY - 0.05f)
        {
            return Contact.Blocked;
        }

        return Contact.None;
    }
}
