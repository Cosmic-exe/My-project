using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// WebRush - WebAimJoystick (Milestone 4, stage 4C: mobile Web control)
///
/// Put this on the on-screen WEB BUTTON (bottom-left). It turns the button into a
/// FLOATING AIM JOYSTICK for the web:
///
///   1. Finger DOWN on the Web button
///        - already swinging?  -> let go of the web (momentum is kept). No joystick.
///        - otherwise          -> the joystick appears exactly where the finger touched.
///   2. DRAG
///        - the joystick base stays where it appeared; the thumb follows the finger but
///          never leaves the circle (radius below);
///        - the aim direction is the thumb's direction - any of 360 degrees;
///        - inside the small DEAD ZONE no direction is chosen (no aim line, nothing targeted).
///   3. Finger UP
///        - the joystick hides and the web is shot in the final direction;
///        - released inside the dead zone -> nothing is shot (prevents accidental shots);
///        - touch CANCELLED by the system (call, notification) -> nothing is shot.
///
/// It only sends commands to WebSwing (BeginManualAim / SetManualAim / ReleaseManualAim /
/// CancelAim). Anchor detection, the rope and the swing are all the existing WebSwing code.
///
/// Input: uses Unity's UI event system (EventSystem + StandaloneInputModule), which works
/// with the project's old Input Manager for both touch (phone) and mouse (Editor). Each
/// finger has its own pointer id, so Jump and Slide buttons work at the same time.
/// Only ONE finger controls the joystick; a second finger on the Web button is ignored,
/// so one touch can never fire more than one shot.
/// </summary>
public class WebAimJoystick : MonoBehaviour,
    IPointerDownHandler, IPointerUpHandler, IDragHandler, IInitializePotentialDragHandler
{
    [Header("References")]
    [Tooltip("The player's WebSwing component. If empty, the first one in the scene is used.")]
    [SerializeField] private WebSwing webSwing;

    [Tooltip("Joystick base (outer ring). Should be a child of the canvas, NOT of this button, so it can appear anywhere.")]
    [SerializeField] private RectTransform joystickBase;

    [Tooltip("Joystick thumb (inner circle). A child of the joystick base, centred.")]
    [SerializeField] private RectTransform thumb;

    [Header("Feel")]
    [Tooltip("How far the thumb can move from the centre, in canvas units (scaled with the screen by the Canvas Scaler).")]
    [SerializeField, Min(10f)] private float radius = 110f;

    [Tooltip("Dead zone as a fraction of the radius (0.2 = the first 20%). Inside it no direction is chosen, " +
             "and releasing there shoots nothing.")]
    [SerializeField, Range(0f, 0.9f)] private float deadZone = 0.2f;

    [Tooltip("Print joystick events in the Console (testing).")]
    [SerializeField] private bool logJoystick = false;

    private const int NoPointer = int.MinValue;

    private Canvas canvas;
    private int activePointerId = NoPointer;
    private bool joystickShown;
    private Vector2 pressScreenPosition;

    // ----------------------------------------------------------------------
    // Setup
    // ----------------------------------------------------------------------

    private void Awake()
    {
        canvas = GetComponentInParent<Canvas>();

        if (webSwing == null)
        {
            webSwing = FindObjectOfType<WebSwing>();
        }

        if (webSwing == null)
        {
            Debug.LogWarning("WebAimJoystick: no WebSwing found in the scene, so the Web button does nothing.", this);
        }

        HideJoystick();
    }

    private void OnDisable()
    {
        Cancel("joystick disabled");
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
        {
            Cancel("app paused");
        }
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused)
        {
            Cancel("app lost focus");
        }
    }

    // Safety net: if the finger disappears without a "pointer up" event, or something else
    // (e.g. the keyboard) ended the aim, tidy up so the joystick never gets stuck on screen.
    private void Update()
    {
        if (activePointerId == NoPointer)
        {
            return;
        }

        if (!PointerStillDown(activePointerId))
        {
            Cancel("finger lost");
            return;
        }

        if (joystickShown && webSwing != null && webSwing.CurrentState != WebSwing.State.Aiming)
        {
            HideJoystick();
            activePointerId = NoPointer;
        }
    }

    // ----------------------------------------------------------------------
    // Pointer events (sent by the EventSystem)
    // ----------------------------------------------------------------------

    // Start "dragging" immediately, without Unity's default 10-pixel drag threshold,
    // so the thumb follows the finger from the very first movement.
    public void OnInitializePotentialDrag(PointerEventData eventData)
    {
        eventData.useDragThreshold = false;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (webSwing == null || activePointerId != NoPointer)
        {
            return;   // Another finger already owns the Web button.
        }

        activePointerId = eventData.pointerId;

        // BeginManualAim lets go of the web if the player is already swinging (returns false).
        if (!webSwing.BeginManualAim())
        {
            Log("press used to let go (or aiming not possible)");
            return;   // Keep the pointer id so the matching "up" is ignored.
        }

        pressScreenPosition = eventData.position;
        ShowJoystickAt(eventData.position, eventData.pressEventCamera);
        Log("aim started");
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.pointerId != activePointerId || !joystickShown)
        {
            return;
        }

        UpdateStick(eventData.position);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId != activePointerId)
        {
            return;
        }

        if (joystickShown)
        {
            UpdateStick(eventData.position);   // Use the exact final finger position.

            if (WasTouchCancelled(eventData.pointerId))
            {
                webSwing.CancelAim("touch cancelled by the system");
            }
            else
            {
                webSwing.ReleaseManualAim();   // Shoots, or cancels if still in the dead zone.
                Log("released, direction " + webSwing.AimDirection.ToString("0.00"));
            }
        }

        HideJoystick();
        activePointerId = NoPointer;
    }

    // ----------------------------------------------------------------------
    // Joystick logic
    // ----------------------------------------------------------------------

    private void UpdateStick(Vector2 screenPosition)
    {
        // Finger movement in canvas units, so the radius means the same on every screen size.
        float scale = canvas != null ? canvas.scaleFactor : 1f;
        Vector2 offset = (screenPosition - pressScreenPosition) / Mathf.Max(scale, 0.0001f);
        Vector2 clamped = Vector2.ClampMagnitude(offset, radius);

        if (thumb != null)
        {
            thumb.anchoredPosition = clamped;
        }

        bool insideDeadZone = clamped.magnitude < radius * deadZone;
        webSwing.SetManualAim(insideDeadZone ? Vector2.zero : clamped);
    }

    private void ShowJoystickAt(Vector2 screenPosition, Camera eventCamera)
    {
        if (joystickBase == null)
        {
            return;
        }

        RectTransform parent = joystickBase.parent as RectTransform;
        if (parent != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenPosition, eventCamera, out Vector2 local))
        {
            joystickBase.localPosition = local;
        }

        if (thumb != null)
        {
            thumb.anchoredPosition = Vector2.zero;
        }

        joystickBase.gameObject.SetActive(true);
        joystickShown = true;
    }

    private void HideJoystick()
    {
        if (joystickBase != null)
        {
            joystickBase.gameObject.SetActive(false);
        }

        joystickShown = false;
    }

    /// <summary>Stops aiming without shooting and hides the joystick.</summary>
    private void Cancel(string reason)
    {
        if (activePointerId == NoPointer)
        {
            return;
        }

        if (joystickShown && webSwing != null)
        {
            webSwing.CancelAim(reason);
        }

        HideJoystick();
        activePointerId = NoPointer;
        Log("cancelled: " + reason);
    }

    // ----------------------------------------------------------------------
    // Pointer helpers (old Input Manager)
    // ----------------------------------------------------------------------

    /// <summary>Mouse pointers have negative ids in the EventSystem; touches use the finger id.</summary>
    private static bool PointerStillDown(int pointerId)
    {
        if (pointerId < 0)
        {
            return Input.GetMouseButton(0) || Input.GetMouseButtonUp(0);
        }

        for (int i = 0; i < Input.touchCount; i++)
        {
            if (Input.GetTouch(i).fingerId == pointerId)
            {
                return true;
            }
        }

        return false;
    }

    private static bool WasTouchCancelled(int pointerId)
    {
        if (pointerId < 0)
        {
            return false;
        }

        for (int i = 0; i < Input.touchCount; i++)
        {
            Touch touch = Input.GetTouch(i);
            if (touch.fingerId == pointerId)
            {
                return touch.phase == TouchPhase.Canceled;
            }
        }

        return false;
    }

    private void Log(string message)
    {
        if (logJoystick)
        {
            Debug.Log("WebAimJoystick: " + message, this);
        }
    }
}
