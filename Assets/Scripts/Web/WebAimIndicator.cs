using UnityEngine;

/// <summary>
/// WebRush - WebAimIndicator (Milestone 4: aiming visualisation)
///
/// Put this on the Player next to WebSwing. While the web is being aimed (Web joystick or
/// J key) it draws:
///   - an AIM LINE from the player's hand in the aim direction, updated every frame;
///   - VALID target: the line snaps to the anchor, turns CYAN, and a ring appears around the
///     anchor (the anchor itself also turns cyan - WebSwing does that);
///   - NO valid target: the line is RED, points in the aim direction and is as long as the
///     web range, and there is NO ring - so it never looks like a successful attachment.
/// Nothing is shown while the joystick is inside its dead zone or when not aiming.
///
/// It only READS WebSwing (AimDirection, TargetAnchor, WebRange) - it never changes aiming,
/// shooting or physics.
/// </summary>
[RequireComponent(typeof(WebSwing))]
public class WebAimIndicator : MonoBehaviour
{
    [Tooltip("Aim line colour when a valid anchor is targeted.")]
    [SerializeField] private Color validColour = new Color(0.2f, 1f, 1f, 0.9f);

    [Tooltip("Aim line colour when no valid anchor is in the aim direction.")]
    [SerializeField] private Color invalidColour = new Color(1f, 0.3f, 0.3f, 0.6f);

    [Tooltip("Thickness of the aim line (units).")]
    [SerializeField, Min(0.01f)] private float lineWidth = 0.05f;

    [Tooltip("Radius of the ring drawn around a valid target anchor (units).")]
    [SerializeField, Min(0.1f)] private float ringRadius = 0.5f;

    private const int RingSegments = 24;

    private WebSwing webSwing;
    private LineRenderer aimLine;
    private LineRenderer targetRing;

    private void Awake()
    {
        webSwing = GetComponent<WebSwing>();
        Material material = new Material(Shader.Find("Sprites/Default"));
        aimLine = CreateLine("Web Aim Line", material, 2, false);
        targetRing = CreateLine("Web Target Ring", material, RingSegments, true);
    }

    private void OnDisable()
    {
        if (aimLine != null) aimLine.enabled = false;
        if (targetRing != null) targetRing.enabled = false;
    }

    // LateUpdate: WebSwing has already chosen this frame's target in its Update.
    private void LateUpdate()
    {
        bool aiming = webSwing.CurrentState == WebSwing.State.Aiming && webSwing.HasAimDirection;
        if (!aiming)
        {
            aimLine.enabled = false;
            targetRing.enabled = false;
            return;
        }

        Vector2 start = webSwing.RopeStart;
        WebAnchor target = webSwing.TargetAnchor;
        bool valid = target != null;

        Vector2 end = valid ? target.Position : start + webSwing.AimDirection * webSwing.WebRange;
        Color colour = valid ? validColour : invalidColour;

        aimLine.enabled = true;
        aimLine.startColor = colour;
        aimLine.endColor = new Color(colour.r, colour.g, colour.b, colour.a * (valid ? 1f : 0.2f));
        aimLine.SetPosition(0, start);
        aimLine.SetPosition(1, end);

        targetRing.enabled = valid;
        if (valid)
        {
            targetRing.startColor = validColour;
            targetRing.endColor = validColour;
            for (int i = 0; i < RingSegments; i++)
            {
                float angle = i * Mathf.PI * 2f / RingSegments;
                targetRing.SetPosition(i, end + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * ringRadius);
            }
        }
    }

    private LineRenderer CreateLine(string objectName, Material material, int points, bool loop)
    {
        GameObject lineObject = new GameObject(objectName);
        lineObject.transform.SetParent(transform, false);

        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.positionCount = points;
        line.loop = loop;
        line.useWorldSpace = true;
        line.widthMultiplier = lineWidth;
        line.numCapVertices = 2;
        line.material = material;
        line.sortingOrder = 11;   // In front of the player (10) so it is always visible.
        line.enabled = false;
        return line;
    }
}
