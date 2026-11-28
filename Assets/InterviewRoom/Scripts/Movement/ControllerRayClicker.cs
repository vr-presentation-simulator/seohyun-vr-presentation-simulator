using UnityEngine;
using UnityEngine.InputSystem;

namespace InterviewSim
{
    /// <summary>
    /// Quest 컨트롤러에서 레이를 쏘고 트리거를 당기면 ClickTarget을 누른다 (UI 버튼, 의자).
    /// 컨트롤러 앵커(OVRCameraRig의 RightControllerAnchor 등) 아래에 둔다. 입력은 Input System의 XR 바인딩이라 OpenXR에서 동작한다.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class ControllerRayClicker : MonoBehaviour
    {
        [SerializeField] float maxDistance = 6f;
        [SerializeField] LayerMask layers = ~0;
        [SerializeField] InputActionProperty trigger = new InputActionProperty(new InputAction("Trigger", InputActionType.Button,
            "<XRController>{RightHand}/triggerPressed"));
        [SerializeField] Color idleColor = new Color(1f, 1f, 1f, 0.25f);
        [SerializeField] Color hoverColor = new Color(0.2f, 0.75f, 1f, 0.9f);

        LineRenderer line;
        ClickTarget hovered;

        void Awake()
        {
            line = GetComponent<LineRenderer>();
            line.positionCount = 2; line.useWorldSpace = true;
            line.startWidth = 0.006f; line.endWidth = 0.002f;
        }

        void OnEnable() => trigger.action?.Enable();
        void OnDisable() => trigger.action?.Disable();

        void Update()
        {
            var origin = transform.position; var dir = transform.forward;
            float len = maxDistance;
            hovered = null;
            if (Physics.Raycast(origin, dir, out var hit, maxDistance, layers, QueryTriggerInteraction.Collide))
            {
                hovered = hit.collider.GetComponentInParent<ClickTarget>();
                if (hovered != null && !hovered.interactable) hovered = null;
                len = hit.distance;
            }
            line.SetPosition(0, origin); line.SetPosition(1, origin + dir * len);
            var c = hovered != null ? hoverColor : idleColor; line.startColor = c; line.endColor = c;
            line.enabled = hovered != null || len < maxDistance;

            if (hovered != null && trigger.action != null && trigger.action.WasPressedThisFrame()) hovered.Click();
        }
    }
}
