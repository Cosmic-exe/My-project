using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// WebRush - MobileActionButton (Milestone 4, stage 4C: mobile controls)
///
/// An on-screen button (bottom-right) that triggers JUMP or SLIDE the moment it is touched.
/// It calls the same PlayerController methods as the keyboard (Space / Down Arrow), so all
/// existing rules still apply: no mid-air jumps, coyote time, jump buffer, slide only on the
/// ground (or fast fall in the air), and both are ignored while swinging.
///
/// Each finger is handled separately by the EventSystem, so this button works at the same
/// time as the Web joystick and the other action button.
/// The button only reacts to the press (not the release), so one touch = one action.
/// </summary>
public class MobileActionButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    public enum ButtonAction
    {
        Jump,
        Slide
    }

    [Tooltip("What this button does.")]
    [SerializeField] private ButtonAction action = ButtonAction.Jump;

    [Tooltip("The player. If empty, the first PlayerController in the scene is used.")]
    [SerializeField] private PlayerController player;

    [Tooltip("Size of the button while it is held down (1 = no change). Simple press feedback.")]
    [SerializeField, Range(0.7f, 1f)] private float pressedScale = 0.9f;

    private Vector3 normalScale;
    private int pressCount;   // Number of fingers currently on this button.

    private void Awake()
    {
        normalScale = transform.localScale;

        if (player == null)
        {
            player = FindObjectOfType<PlayerController>();
        }

        if (player == null)
        {
            Debug.LogWarning("MobileActionButton: no PlayerController found, so the " + action + " button does nothing.", this);
        }
    }

    private void OnDisable()
    {
        pressCount = 0;
        transform.localScale = normalScale;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        pressCount++;
        transform.localScale = normalScale * pressedScale;

        if (player == null)
        {
            return;
        }

        if (action == ButtonAction.Jump)
        {
            player.RequestJump();
        }
        else
        {
            player.RequestSlide();
        }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        pressCount = Mathf.Max(0, pressCount - 1);
        if (pressCount == 0)
        {
            transform.localScale = normalScale;
        }
    }
}
