using UnityEngine;
using UnityEngine.InputSystem;

namespace InterviewSim
{
    /// <summary>
    /// 헤드셋 없이 PC에서 시험하는 1인칭 플레이어.
    /// WASD 이동, 마우스 둘러보기(오른쪽 버튼을 누른 채로), E 키 또는 마우스 왼쪽으로 가리킨 대상 조작
    /// (ClickTarget 누르기, HingedDoor 열고 닫기). 화면 가운데 점이 조준점이다.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class DesktopPlayer : MonoBehaviour
    {
        [SerializeField] Transform head;
        [SerializeField] float moveSpeed = 1.6f;
        [SerializeField] float lookSensitivity = 0.12f;
        [SerializeField] float reach = 2.5f;
        [SerializeField] float standingEyeHeight = 1.6f;

        CharacterController body;
        float pitch, yaw;
        string hint;
        bool locomotionEnabled = true;
        float verticalVelocity;

        public Transform Head => head;

        void Awake()
        {
            body = GetComponent<CharacterController>();
            body.height = 1.75f; body.radius = 0.25f; body.center = new Vector3(0, 0.875f, 0);
            if (head != null) head.localPosition = new Vector3(0, standingEyeHeight, 0);
            yaw = transform.eulerAngles.y;
        }

        public void SetLocomotion(bool enabled) => locomotionEnabled = enabled;

        /// <summary>몸을 pos에 두고 forward 방향을 보게 한다. 앉을 때는 eyeHeight를 낮춘다.</summary>
        public void Place(Vector3 floorPos, Vector3 forward, float eyeHeight)
        {
            body.enabled = false;
            transform.position = floorPos;
            var f = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (f.sqrMagnitude > 1e-4f) yaw = Quaternion.LookRotation(f).eulerAngles.y;
            pitch = 0f;
            transform.rotation = Quaternion.Euler(0, yaw, 0);
            if (head != null) { head.localPosition = new Vector3(0, eyeHeight, 0); head.localRotation = Quaternion.identity; }
            body.enabled = true;
        }

        public void ResetEyeHeight() { if (head != null) head.localPosition = new Vector3(0, standingEyeHeight, 0); }

        void Update()
        {
            var kb = Keyboard.current; var mouse = Mouse.current;
            if (kb == null || mouse == null || head == null) return;

            if (mouse.rightButton.isPressed)
            {
                var d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x; pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
            }
            transform.rotation = Quaternion.Euler(0, yaw, 0);
            head.localRotation = Quaternion.Euler(pitch, 0, 0);

            if (locomotionEnabled)
            {
                var input = new Vector2((kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0), (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0));
                var move = transform.TransformDirection(new Vector3(input.x, 0, input.y)) * moveSpeed;
                verticalVelocity = body.isGrounded ? -0.5f : verticalVelocity - 9.8f * Time.deltaTime;
                move.y = verticalVelocity;
                body.Move(move * Time.deltaTime);
            }

            // 조준 대상
            hint = null;
            var ray = new Ray(head.position, head.forward);
            if (Physics.Raycast(ray, out var hit, reach, ~0, QueryTriggerInteraction.Collide))
            {
                var target = hit.collider.GetComponentInParent<ClickTarget>();
                var door = hit.collider.GetComponentInParent<HingedDoor>();
                if (target != null && target.interactable) hint = $"[E] {target.hint}";
                else if (door != null) hint = door.IsLocked ? "잠겨 있습니다" : (door.IsOpen ? "[E] 문 닫기" : "[E] 문 열기");

                if (kb.eKey.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame)
                {
                    if (target != null) target.Click();
                    else if (door != null) door.Toggle();
                }
            }
        }

        void OnGUI()
        {
            var c = new Vector2(Screen.width / 2f, Screen.height / 2f);
            GUI.Label(new Rect(c.x - 4, c.y - 10, 20, 20), "·");
            if (!string.IsNullOrEmpty(hint))
            {
                var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
                GUI.Label(new Rect(c.x - 200, c.y + 20, 400, 30), hint, style);
            }
            GUI.Label(new Rect(10, Screen.height - 30, 600, 24), "PC 모드: WASD 이동 / 오른쪽 버튼 끌기로 둘러보기 / E 또는 왼쪽 클릭으로 조작");
        }
    }
}
