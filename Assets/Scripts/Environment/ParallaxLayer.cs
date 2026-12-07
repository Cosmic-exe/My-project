using UnityEngine;

/// <summary>
/// WebRush - ParallaxLayer (Milestone 3)
///
/// Makes a background layer move more slowly than the camera, which creates depth:
/// far-away buildings seem to drift slowly, near ones move faster.
///
/// "Follow Factor" decides how much the layer moves WITH the camera:
///   1.0 = moves exactly with the camera (looks infinitely far away, like the sky)
///   0.0 = does not move at all (same as the rooftops the player runs on)
///
/// The layer loops forever: its children must form a pattern that repeats every
/// "Tile Width" units, with copies to the left and right. When the camera has moved one
/// tile width past the layer, the layer jumps forward by exactly one tile. Because the
/// pattern repeats, the jump cannot be seen.
///
/// [DefaultExecutionOrder(100)] makes this run AFTER CameraFollow (order 0), so the layer
/// uses this frame's camera position. Otherwise the background would jitter.
/// </summary>
[DefaultExecutionOrder(100)]
public class ParallaxLayer : MonoBehaviour
{
    [Tooltip("The camera to follow. If empty, the Main Camera is used.")]
    [SerializeField] private Transform cameraTransform;

    [Tooltip("How much the layer moves with the camera horizontally. 1 = with the camera (very far away), 0 = not at all.")]
    [SerializeField, Range(0f, 1f)] private float followFactor = 0.6f;

    [Tooltip("How much the layer moves with the camera vertically (e.g. while falling into a gap).")]
    [SerializeField, Range(0f, 1f)] private float verticalFollowFactor = 0.8f;

    [Tooltip("Width (units) after which this layer's pattern repeats. Must match how the children are laid out.")]
    [SerializeField, Min(1f)] private float tileWidth = 40f;

    private Vector3 startPosition;
    private Vector3 cameraStartPosition;

    private void Start()
    {
        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }

        if (cameraTransform == null)
        {
            Debug.LogWarning("ParallaxLayer: no camera found, so this layer will not move.", this);
            enabled = false;
            return;
        }

        startPosition = transform.position;
        cameraStartPosition = cameraTransform.position;
    }

    private void LateUpdate()
    {
        Vector3 cameraMoved = cameraTransform.position - cameraStartPosition;

        // Move part of the way the camera moved.
        float x = startPosition.x + cameraMoved.x * followFactor;
        float y = startPosition.y + cameraMoved.y * verticalFollowFactor;

        // How far the camera has got ahead of the layer. Every full tile, step the layer
        // forward by one tile so it is always around the camera.
        float cameraAheadOfLayer = cameraMoved.x * (1f - followFactor);
        float tilesPassed = Mathf.Floor(cameraAheadOfLayer / tileWidth);
        x += tilesPassed * tileWidth;

        transform.position = new Vector3(x, y, startPosition.z);
    }
}
