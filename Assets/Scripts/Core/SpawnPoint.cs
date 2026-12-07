using UnityEngine;

/// <summary>
/// WebRush - SpawnPoint (initial spawn position)
///
/// Marks where the player starts every run (and every Restart). Place it on the start rooftop
/// at the player's standing height (the player's CENTRE: roof surface + 0.75 for the default
/// 1.5-unit-tall player). CheckpointManager uses it as the respawn point until the first
/// checkpoint is reached. Without one, the player's position at the start of the scene is used.
///
/// It is only a marker: it shows a gizmo in the Scene view and does nothing in play.
/// </summary>
public class SpawnPoint : MonoBehaviour
{
    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.9f);
        Gizmos.DrawWireCube(transform.position, new Vector3(1f, 1.5f, 0f));
        Gizmos.DrawLine(transform.position + Vector3.down * 0.75f, transform.position + Vector3.down * 1.25f);
    }
}
