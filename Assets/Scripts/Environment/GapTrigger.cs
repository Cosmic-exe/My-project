using UnityEngine;

/// <summary>
/// WebRush - GapTrigger (fall detection zone inside a rooftop gap)
///
/// RooftopGenerator creates one of these in EVERY gap it generates (normal jumpable gaps and
/// wide web-swing gaps). It is a trigger box that fills the gap from a little BELOW the lower
/// roof's surface downwards. When the player enters it, the player has fallen into the gap,
/// so it reports the fall through PlayerController.ReportFall - the same path as the existing
/// fall line - and the CheckpointManager respawns them (or shows Game Over).
///
/// It cannot fire when it should not:
///   - running or jumping over the gap: the box starts 'Depth Below Roof' under the roof
///     surface, so the player is never inside it while above the gap;
///   - swinging through the gap: the bottom of a swing stays above it, and ReportFall also
///     ignores the player while they hang on the web;
///   - one fall = one report: ReportFall ignores the player until they have respawned.
///
/// Its collider is on the "LevelTrigger" layer. All of the game's physics checks (ground,
/// headroom, web line of sight) only look at the Ground and Obstacle layers, so this zone can
/// never be mistaken for ground or block the web. It is a child of the rooftop before the gap,
/// so it is removed together with that rooftop.
/// </summary>
[RequireComponent(typeof(BoxCollider2D))]
public class GapTrigger : MonoBehaviour
{
    /// <summary>Name of the physics layer used for trigger zones.</summary>
    public const string LayerName = "LevelTrigger";

    private void Awake()
    {
        GetComponent<BoxCollider2D>().isTrigger = true;
        AssignTriggerLayer(gameObject);
    }

    /// <summary>
    /// Sets up the zone: 'left'/'right' are the gap's edges, 'top' the zone's upper edge.
    /// The zone goes 'depth' units further down.
    /// </summary>
    public void Setup(float left, float right, float top, float depth)
    {
        transform.position = new Vector3((left + right) * 0.5f, top - depth * 0.5f, 0f);
        BoxCollider2D box = GetComponent<BoxCollider2D>();
        box.isTrigger = true;
        box.offset = Vector2.zero;
        box.size = new Vector2(Mathf.Max(0.1f, right - left), depth);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        CheckForFall(other);
    }

    // Also checked while inside, e.g. a player who let go of the web while already in the zone.
    private void OnTriggerStay2D(Collider2D other)
    {
        CheckForFall(other);
    }

    private static void CheckForFall(Collider2D other)
    {
        Rigidbody2D body = other.attachedRigidbody;
        PlayerController player = body != null ? body.GetComponent<PlayerController>() : null;
        if (player != null && !player.HasFallen && !player.IsSwinging)
        {
            player.ReportFall("fell into a gap (gap trigger)");
        }
    }

    /// <summary>Puts an object on the LevelTrigger layer, or Ignore Raycast if that layer is missing.</summary>
    public static void AssignTriggerLayer(GameObject target)
    {
        int layer = LayerMask.NameToLayer(LayerName);
        if (layer < 0)
        {
            layer = LayerMask.NameToLayer("Ignore Raycast");
        }

        if (layer >= 0)
        {
            target.layer = layer;
        }
    }

    private void OnDrawGizmos()
    {
        BoxCollider2D box = GetComponent<BoxCollider2D>();
        if (box == null)
        {
            return;
        }

        Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.35f);
        Gizmos.DrawCube(transform.position + (Vector3)box.offset, box.size);
    }
}
