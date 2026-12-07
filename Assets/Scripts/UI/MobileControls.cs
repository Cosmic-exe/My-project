using UnityEngine;

/// <summary>
/// WebRush - MobileControls (Milestone 4, stage 4C)
///
/// Sits on the "Mobile Controls" canvas (Web joystick, Jump and Slide buttons).
/// Its only job is to optionally hide the on-screen controls on PC, where the keyboard
/// (Space / Down Arrow / J) is used. By default the controls are SHOWN everywhere, so they
/// can be tested with the mouse in the Unity Editor.
/// </summary>
public class MobileControls : MonoBehaviour
{
    [Tooltip("Hide the on-screen controls when NOT running on a phone or tablet (e.g. in a PC build). " +
             "Leave off to test them with the mouse in the Editor.")]
    [SerializeField] private bool hideOnDesktop = false;

    private void Awake()
    {
        if (hideOnDesktop && !Application.isMobilePlatform)
        {
            gameObject.SetActive(false);
        }
    }
}
