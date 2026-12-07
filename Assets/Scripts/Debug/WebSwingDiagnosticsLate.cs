using UnityEngine;

/// <summary>
/// WebRush - WebSwingDiagnosticsLate (TEMPORARY, partner of WebSwingDiagnostics)
///
/// Runs LAST in every physics step (execution order +1000), after PlayerController and
/// WebSwing, but before Unity's physics. It tells WebSwingDiagnostics to compare the velocity
/// now with the velocity at the start of the step, which reveals any script that changed it.
/// Added automatically by WebSwingDiagnostics; read-only; remove together with it.
/// </summary>
[DefaultExecutionOrder(1000)]
public class WebSwingDiagnosticsLate : MonoBehaviour
{
    private WebSwingDiagnostics diagnostics;

    private void Awake()
    {
        diagnostics = GetComponent<WebSwingDiagnostics>();
    }

    private void FixedUpdate()
    {
        if (diagnostics != null && diagnostics.isActiveAndEnabled)
        {
            diagnostics.OnLateFixedUpdate();
        }
    }
}
