using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WebRush - WebAnchor (Milestone 4)
///
/// A fixed point the player's web can attach to (on a crane arm, sign, water-tower frame...).
/// Put this on an empty GameObject at the exact attach point. A child SpriteRenderer shows it.
///
/// Every enabled anchor adds itself to a shared list (WebAnchor.All). WebSwing looks through
/// that list to find the best anchor, so anchors need no collider and cannot get in the way
/// of the player or the rope.
///
/// The colour shows the anchor's state:
///   Idle     - just an anchor
///   Targeted - the anchor your web will attach to if you release the Web button now
///   Attached - your web is attached to it
/// </summary>
public class WebAnchor : MonoBehaviour
{
    public enum DisplayState
    {
        Idle,
        Targeted,
        Attached
    }

    // All anchors that are currently active in the scene.
    private static readonly List<WebAnchor> all = new List<WebAnchor>();

    /// <summary>Every enabled anchor in the scene.</summary>
    public static IReadOnlyList<WebAnchor> All => all;

    [Tooltip("The sprite that shows the anchor. If empty, the first SpriteRenderer in the children is used.")]
    [SerializeField] private SpriteRenderer visual;

    [Tooltip("Colour when nothing is happening.")]
    [SerializeField] private Color idleColour = new Color(0.85f, 0.95f, 1f);

    [Tooltip("Colour when the anchor is the current target while aiming.")]
    [SerializeField] private Color targetedColour = new Color(0.2f, 1f, 1f);

    [Tooltip("Colour while the web is attached to this anchor.")]
    [SerializeField] private Color attachedColour = new Color(0.4f, 1f, 0.4f);

    /// <summary>World position the rope attaches to.</summary>
    public Vector2 Position => transform.position;

    public DisplayState State { get; private set; }

    private void Awake()
    {
        if (visual == null)
        {
            visual = GetComponentInChildren<SpriteRenderer>();
        }

        SetState(DisplayState.Idle);
    }

    private void OnEnable()
    {
        all.Add(this);
    }

    private void OnDisable()
    {
        all.Remove(this);
    }

    /// <summary>Changes how the anchor looks (called by WebSwing).</summary>
    public void SetState(DisplayState state)
    {
        State = state;

        if (visual == null)
        {
            return;
        }

        switch (state)
        {
            case DisplayState.Targeted:
                visual.color = targetedColour;
                break;
            case DisplayState.Attached:
                visual.color = attachedColour;
                break;
            default:
                visual.color = idleColour;
                break;
        }
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, 0.3f);
    }
}
