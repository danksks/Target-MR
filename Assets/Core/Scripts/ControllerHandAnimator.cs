using UnityEngine;
using UnityEngine.InputSystem;

public class ControllerHandAnimator : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private InputActionReference grip;
    [SerializeField] private InputActionReference trigger;

    private static readonly int Grip = Animator.StringToHash("Grip");
    private static readonly int Trigger = Animator.StringToHash("Trigger");

    private void Update()
    {
        animator.SetFloat(Grip, grip.action.ReadValue<float>());
        animator.SetFloat(Trigger, trigger.action.ReadValue<float>());
    }
}
