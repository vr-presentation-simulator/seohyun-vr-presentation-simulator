using System.Linq;
using InterviewSim;
using Oculus.Interaction.Input;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 맨손으로 ClickTarget(의자 등)을 누르는 레이. 팀의 ControllerRayClicker(오른손 컨트롤러 트리거)의 손 버전.
    /// 손바닥을 앞으로 향해 가리키고 엄지·검지를 꼬집으면(핀치) Click().
    /// Meta 레이·포크가 붙은 캔버스의 UI 버튼은 Interaction SDK가 처리하므로 건너뜀.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class HandRayClicker : MonoBehaviour
    {
        [SerializeField] private Handedness _handedness = Handedness.Right;
        [SerializeField] private float _maxDistance = 6f;
        [SerializeField] private LayerMask _layers = ~0;
        [SerializeField] private Color _hoverColor = new Color(0.2f, 0.75f, 1f, 0.9f);

        private IHand _hand;
        private LineRenderer _line;
        private bool _wasPinching;
        private float _nextFind;

        private void Awake()
        {
            _line = GetComponent<LineRenderer>();
            _line.positionCount = 2;
            _line.useWorldSpace = true;
            _line.startWidth = 0.006f;
            _line.endWidth = 0.002f;
            _line.startColor = _line.endColor = _hoverColor;
            if (_line.sharedMaterial == null) _line.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            _line.enabled = false;
        }

        private void Update()
        {
            if (_hand == null)
            {
                if (Time.unscaledTime >= _nextFind) { FindHand(); _nextFind = Time.unscaledTime + 1f; }
                return;
            }

            ClickTarget hovered = null;
            Vector3 origin = default, end = default;
            if (_hand.IsConnected && _hand.IsTrackedDataValid && _hand.GetPointerPose(out Pose pointer))
            {
                origin = pointer.position;
                Vector3 dir = pointer.forward;
                end = origin + dir * _maxDistance;
                if (Physics.Raycast(origin, dir, out var hit, _maxDistance, _layers, QueryTriggerInteraction.Collide))
                {
                    hovered = hit.collider.GetComponentInParent<ClickTarget>();
                    if (hovered != null && (!hovered.interactable || hovered.button != null)) hovered = null; // UI 버튼은 Meta 레이가 처리
                    end = hit.point;
                }
            }

            _line.enabled = hovered != null;
            if (hovered != null) { _line.SetPosition(0, origin); _line.SetPosition(1, end); }

            bool pinching = _hand.IsConnected && _hand.GetIndexFingerIsPinching();
            if (pinching && !_wasPinching && hovered != null) hovered.Click();
            _wasPinching = pinching;
        }

        private void FindHand()
        {
            var hands = FindObjectsByType<Hand>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(h => h.Handedness == _handedness).ToList();
            _hand = hands.FirstOrDefault(h => !h.name.Contains("Synthetic")) ?? hands.FirstOrDefault();
        }
    }
}
