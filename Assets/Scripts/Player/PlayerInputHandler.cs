using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// WebRush - PlayerInputHandler (Milestones 2 and 4)
///
/// Reads the KEYBOARD and SCREEN GESTURES and passes them to PlayerController / WebSwing.
/// (The on-screen Web, Jump and Slide buttons are read by their own UI scripts,
/// WebAimJoystick and MobileActionButton, which call the same commands.)
///
///   Touch (phone)            Mouse (Editor)              Keyboard (Editor)
///   -------------            --------------              -----------------
///   Tap         -> Jump      Click         -> Jump       Space      -> Jump
///   Swipe down  -> Slide     Drag down     -> Slide      Down arrow -> Slide
///   On-screen buttons (4C): handled by their own scripts  Hold J     -> aim web
///   (WebAimJoystick, MobileActionButton), not here
///                                                        Release J  -> shoot / attach
///                                                        Press J while swinging -> let go
///
/// How a tap and a swipe are told apart (so one gesture never does both):
///   - A SWIPE DOWN is recognised as soon as the finger has moved far enough downwards.
///     The slide starts immediately and the rest of that gesture is ignored.
///   - A TAP is only recognised when the finger is LIFTED, and only if it was short
///     and the finger barely moved. A swipe can therefore never also be a tap.
///   - Anything else (long press, swipe up/left/right) does nothing for now. These are
///     kept free for web swinging (Milestone 4) and slashing (Milestone 5).
///
/// Touches (and mouse clicks) that START on an on-screen button are ignored here, so pressing
/// the Web, Jump or Slide button never also counts as a screen tap or swipe.
///
/// Uses Unity's built-in Input Manager (already enabled in this project), so no extra
/// packages are needed.
/// </summary>
[RequireComponent(typeof(PlayerController))]
public class PlayerInputHandler : MonoBehaviour
{
    [Header("Touch Gestures")]
    [Tooltip("How far the finger must move to count as a swipe, as a fraction of the screen HEIGHT " +
             "(0.08 = 8%). Using a fraction makes it work the same on every screen size.")]
    [SerializeField, Range(0.02f, 0.3f)] private float swipeDistance = 0.08f;

    [Tooltip("Longest a touch can last (seconds) and still count as a tap.")]
    [SerializeField, Range(0.05f, 0.6f)] private float maxTapDuration = 0.3f;

    [Tooltip("Tap anywhere = jump, swipe down anywhere = slide (Milestone 2 gestures). Untick to use ONLY the " +
             "on-screen Jump and Slide buttons on mobile. Touches on on-screen buttons are never treated as gestures.")]
    [SerializeField] private bool useScreenGestures = true;

    [Header("Editor Testing")]
    [Tooltip("Lets the mouse act like a finger in the Editor (click = tap, drag down = swipe down). " +
             "Automatically ignored on phones, where touches already create mouse events.")]
    [SerializeField] private bool mouseActsAsTouch = true;

    [Tooltip("Keyboard key for jumping (testing in the Editor).")]
    [SerializeField] private KeyCode jumpKey = KeyCode.Space;

    [Tooltip("Keyboard key for sliding (testing in the Editor).")]
    [SerializeField] private KeyCode slideKey = KeyCode.DownArrow;

    [Tooltip("Keyboard key for the web (Milestone 4): hold to aim, release to shoot, press again to let go.")]
    [SerializeField] private KeyCode webKey = KeyCode.J;

    [Tooltip("Print every recognised gesture in the Console. Useful while testing.")]
    [SerializeField] private bool logGestures = false;

    private PlayerController player;
    private WebSwing webSwing;   // Optional: only present once Milestone 4 is set up.

    // State of the gesture currently being tracked.
    private bool isTracking;
    private int trackedFingerId;
    private Vector2 gestureStartPosition;
    private float gestureStartTime;
    private bool gestureUsed;   // True once this gesture has triggered an action.

    // Finger id used for the mouse (real finger ids are 0 or higher).
    private const int MouseId = -1;

    // Reused list for UI raycasts (avoids creating garbage every touch).
    private readonly List<RaycastResult> uiHits = new List<RaycastResult>();

    private void Awake()
    {
        player = GetComponent<PlayerController>();
        webSwing = GetComponent<WebSwing>();
    }

    private void Update()
    {
        ReadKeyboard();

        if (!useScreenGestures)
        {
            isTracking = false;
            return;
        }

        if (Input.touchCount > 0)
        {
            ReadTouches();
        }
        else if (mouseActsAsTouch && !Application.isMobilePlatform)
        {
            // On phones Unity also turns touches into mouse clicks. Skipping the mouse
            // there avoids every tap being handled twice.
            ReadMouse();
        }
    }

    private void OnDisable()
    {
        isTracking = false;
    }

    // ----------------------------------------------------------------------
    // Keyboard
    // ----------------------------------------------------------------------

    private void ReadKeyboard()
    {
        if (Input.GetKeyDown(jumpKey))
        {
            Jump("key " + jumpKey);
        }

        if (Input.GetKeyDown(slideKey))
        {
            Slide("key " + slideKey);
        }

        if (webSwing != null)
        {
            if (Input.GetKeyDown(webKey))
            {
                webSwing.WebPressed();
            }

            if (Input.GetKeyUp(webKey))
            {
                webSwing.WebReleased();
            }
        }
    }

    // ----------------------------------------------------------------------
    // Touch
    // ----------------------------------------------------------------------

    private void ReadTouches()
    {
        for (int i = 0; i < Input.touchCount; i++)
        {
            Touch touch = Input.GetTouch(i);

            // Start tracking the first finger that touches the screen, unless it touched an
            // on-screen button. Other fingers are ignored while one is being tracked.
            if (!isTracking && touch.phase == TouchPhase.Began)
            {
                if (!IsOverUI(touch.position))
                {
                    BeginGesture(touch.fingerId, touch.position);
                }
                continue;
            }

            if (!isTracking || touch.fingerId != trackedFingerId)
            {
                continue;
            }

            switch (touch.phase)
            {
                case TouchPhase.Moved:
                case TouchPhase.Stationary:
                    UpdateGesture(touch.position);
                    break;

                case TouchPhase.Ended:
                    UpdateGesture(touch.position);
                    EndGesture(touch.position);
                    break;

                case TouchPhase.Canceled:
                    // The system interrupted the touch (e.g. a notification). Do nothing.
                    isTracking = false;
                    break;
            }
        }
    }

    // ----------------------------------------------------------------------
    // Mouse (Editor only)
    // ----------------------------------------------------------------------

    private void ReadMouse()
    {
        Vector2 mousePosition = Input.mousePosition;

        if (Input.GetMouseButtonDown(0))
        {
            if (!IsOverUI(mousePosition))
            {
                BeginGesture(MouseId, mousePosition);
            }
        }
        else if (isTracking && trackedFingerId == MouseId)
        {
            if (Input.GetMouseButton(0))
            {
                UpdateGesture(mousePosition);
            }
            else if (Input.GetMouseButtonUp(0))
            {
                UpdateGesture(mousePosition);
                EndGesture(mousePosition);
            }
            else
            {
                // Button released while the window was not focused, etc.
                isTracking = false;
            }
        }
    }

    // ----------------------------------------------------------------------
    // Gesture recognition (shared by touch and mouse)
    // ----------------------------------------------------------------------

    private void BeginGesture(int fingerId, Vector2 screenPosition)
    {
        isTracking = true;
        trackedFingerId = fingerId;
        gestureStartPosition = screenPosition;
        gestureStartTime = Time.unscaledTime;
        gestureUsed = false;
    }

    /// <summary>Called while the finger is down. Detects a swipe down as soon as it happens.</summary>
    private void UpdateGesture(Vector2 screenPosition)
    {
        if (gestureUsed)
        {
            return;
        }

        Vector2 movement = screenPosition - gestureStartPosition;
        float threshold = SwipeThresholdPixels();

        bool movedFarEnoughDown = movement.y <= -threshold;
        bool mostlyVertical = Mathf.Abs(movement.y) > Mathf.Abs(movement.x);

        if (movedFarEnoughDown && mostlyVertical)
        {
            gestureUsed = true;
            Slide("swipe down");
        }
    }

    /// <summary>Called when the finger is lifted. A short touch that did not move is a tap.</summary>
    private void EndGesture(Vector2 screenPosition)
    {
        isTracking = false;

        if (gestureUsed)
        {
            return;
        }

        float duration = Time.unscaledTime - gestureStartTime;
        float distance = (screenPosition - gestureStartPosition).magnitude;

        if (duration <= maxTapDuration && distance < SwipeThresholdPixels())
        {
            Jump("tap");
        }
        else if (logGestures)
        {
            Debug.Log("PlayerInputHandler: gesture ignored (duration " + duration.ToString("0.00") +
                      " s, moved " + distance.ToString("0") + " px).");
        }
    }

    private float SwipeThresholdPixels()
    {
        return swipeDistance * Screen.height;
    }

    /// <summary>
    /// True if a screen position is over an on-screen UI element that receives touches
    /// (Web, Jump, Slide buttons). Uses a direct UI raycast, which is reliable even in the
    /// first frame of a touch (EventSystem.IsPointerOverGameObject can lag one frame).
    /// </summary>
    private bool IsOverUI(Vector2 screenPosition)
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            return false;
        }

        PointerEventData pointer = new PointerEventData(eventSystem) { position = screenPosition };
        uiHits.Clear();
        eventSystem.RaycastAll(pointer, uiHits);
        return uiHits.Count > 0;
    }

    // ----------------------------------------------------------------------
    // Actions
    // ----------------------------------------------------------------------

    private void Jump(string source)
    {
        if (logGestures)
        {
            Debug.Log("PlayerInputHandler: JUMP (" + source + ")");
        }

        player.RequestJump();
    }

    private void Slide(string source)
    {
        if (logGestures)
        {
            Debug.Log("PlayerInputHandler: SLIDE (" + source + ")");
        }

        player.RequestSlide();
    }
}
