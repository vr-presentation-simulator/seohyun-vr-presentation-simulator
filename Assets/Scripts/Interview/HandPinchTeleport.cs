using System.Linq;
using InterviewSim;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using Oculus.Interaction.Input;
using Oculus.Interaction.Locomotion;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 맨손 텔레포트. 손을 앞으로 내밀어 바닥(아래쪽)을 가리킨 채 엄지·검지를 꼬집고 있으면 포물선이 나오고,
    /// 놓으면 그 자리로 이동. 버튼·의자·문을 누르는 핀치와 겹치지 않도록
    /// 손이 아래쪽을 가리킬 때만, 그리고 문 등을 잡고 있지 않을 때만 켜짐. 의자에 앉아 있는 동안은 꺼짐.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class HandPinchTeleport : MonoBehaviour
    {
        [SerializeField] private Handedness _handedness = Handedness.Right;
        [SerializeField] private FirstPersonLocomotor _locomotor;

        [Header("조준")]
        [Tooltip("손 방향이 수평보다 이 각도(도) 이상 아래를 향해야 텔레포트 조준 시작")]
        [SerializeField] private float _minDownAngle = 15f;
        [SerializeField] private float _launchSpeed = 7f;
        [SerializeField] private float _maxArcTime = 2f;
        [Tooltip("이 각도보다 평평한 면만 착지 가능 (벽 X)")]
        [SerializeField] private float _maxSlope = 30f;
        [Tooltip("지금 발 높이에서 이만큼(m)보다 높거나 낮은 곳에는 착지 못 함 (책상 위 방지)")]
        [SerializeField] private float _maxStepHeight = 0.25f;
        [SerializeField] private LayerMask _layers = ~0;

        [Header("표시")]
        [SerializeField] private Color _validColor = new Color(0.2f, 0.75f, 1f, 0.9f);
        [SerializeField] private Color _invalidColor = new Color(1f, 0.3f, 0.3f, 0.6f);

        private IHand _hand;
        private HandGrabInteractor _grabber;
        private LineRenderer _arc;
        private LineRenderer _ring;
        private bool _aiming;
        private bool _wasPinching;
        private bool _valid;
        private Vector3 _target;
        private float _nextFind;
        private readonly Vector3[] _points = new Vector3[40];

        private void Awake()
        {
            var mat = new Material(Shader.Find("Sprites/Default"));
            _arc = GetComponent<LineRenderer>();
            Setup(_arc, mat, 0.012f, 0.004f);
            var ringGo = new GameObject("TeleportRing");
            ringGo.transform.SetParent(transform, false);
            _ring = ringGo.AddComponent<LineRenderer>();
            Setup(_ring, mat, 0.015f, 0.015f);
            _ring.loop = true;
            _ring.positionCount = 24;
        }

        private static void Setup(LineRenderer l, Material m, float w0, float w1)
        {
            l.sharedMaterial = m;
            l.useWorldSpace = true;
            l.startWidth = w0;
            l.endWidth = w1;
            l.enabled = false;
        }

        private void Update()
        {
            if (_hand == null || _locomotor == null)
            {
                if (Time.unscaledTime >= _nextFind) { Find(); _nextFind = Time.unscaledTime + 1f; }
                return;
            }

            bool tracked = _hand.IsConnected && _hand.IsTrackedDataValid;
            bool pinching = tracked && _hand.GetIndexFingerIsPinching();
            bool seated = PlayerRig.Instance != null && (PlayerRig.Instance.Seated || !PlayerRig.Instance.LocomotionEnabled);
            bool grabbing = _grabber != null && (_grabber.State == InteractorState.Select || _grabber.HasCandidate);

            if (!tracked || seated || !_hand.GetPointerPose(out Pose pointer))
            {
                Cancel();
                _wasPinching = pinching;
                return;
            }

            float downAngle = Vector3.Angle(Vector3.ProjectOnPlane(pointer.forward, Vector3.up), pointer.forward)
                              * (pointer.forward.y < 0 ? 1f : -1f);

            // 핀치를 '시작'할 때 아래를 가리키고 있어야 조준 시작 (UI·의자 누르는 핀치와 구분)
            if (pinching && !_wasPinching && !grabbing && downAngle >= _minDownAngle && !PointingAtClickTarget(pointer))
                _aiming = true;

            if (_aiming)
            {
                if (grabbing) { Cancel(); }
                else if (pinching) { UpdateArc(pointer); }
                else
                {
                    if (_valid) Teleport(_target);
                    Cancel();
                }
            }
            _wasPinching = pinching;
        }

        private void UpdateArc(Pose pointer)
        {
            Vector3 p = pointer.position;
            Vector3 v = pointer.forward * _launchSpeed;
            Vector3 g = Physics.gravity;
            float dt = _maxArcTime / (_points.Length - 1);
            int count = 1;
            _points[0] = p;
            _valid = false;
            for (int i = 1; i < _points.Length; i++)
            {
                Vector3 next = p + v * dt + 0.5f * g * dt * dt;
                if (SegmentCast(p, next, out var hit))
                {
                    _points[count++] = hit.point;
                    // 평평하고, 지금 발 높이 근처(바닥)일 때만 착지 가능 → 책상·의자 위로 올라가지 않음
                    float feetY = FeetHeight();
                    _valid = Vector3.Angle(hit.normal, Vector3.up) <= _maxSlope && Mathf.Abs(hit.point.y - feetY) <= _maxStepHeight;
                    _target = hit.point;
                    break;
                }
                v += g * dt;
                p = next;
                _points[count++] = p;
            }

            _arc.positionCount = count;
            _arc.SetPositions(_points);
            var c = _valid ? _validColor : _invalidColor;
            _arc.startColor = _arc.endColor = c;
            _arc.enabled = true;

            _ring.enabled = _valid;
            if (_valid)
            {
                _ring.startColor = _ring.endColor = c;
                for (int i = 0; i < _ring.positionCount; i++)
                {
                    float a = i * Mathf.PI * 2f / _ring.positionCount;
                    _ring.SetPosition(i, _target + new Vector3(Mathf.Cos(a), 0.01f, Mathf.Sin(a)) * 0.25f);
                }
            }
        }

        /// <summary>a→b 구간에서 가장 가까운 충돌. 플레이어 리그 자신의 콜라이더(몸 캡슐 등)는 무시.</summary>
        private bool SegmentCast(Vector3 a, Vector3 b, out RaycastHit best)
        {
            best = default;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return false;
            Transform rig = PlayerRig.Instance != null ? PlayerRig.Instance.transform : null;
            float bestDist = float.MaxValue;
            foreach (var h in Physics.RaycastAll(a, d / len, len, _layers, QueryTriggerInteraction.Ignore))
            {
                if (rig != null && h.collider.transform.IsChildOf(rig)) continue;
                if (h.distance < bestDist) { bestDist = h.distance; best = h; }
            }
            return bestDist < float.MaxValue;
        }

        /// <summary>머리 바로 아래 바닥 높이 (플레이어 자신의 콜라이더는 무시).</summary>
        private float FeetHeight()
        {
            var head = PlayerRig.Instance != null ? PlayerRig.Instance.Head : null;
            if (head == null) return 0f;
            Transform rig = PlayerRig.Instance.transform;
            float best = float.MaxValue, y = head.position.y - 1.6f;
            foreach (var h in Physics.RaycastAll(head.position, Vector3.down, 3f, _layers, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(rig) && h.distance < best) { best = h.distance; y = h.point.y; }
            return y;
        }

        private void Teleport(Vector3 feet)
        {
            _locomotor.HandleLocomotionEvent(new LocomotionEvent(0, new Pose(feet, Quaternion.identity),
                LocomotionEvent.TranslationType.Absolute, LocomotionEvent.RotationType.None));
        }

        private void Cancel()
        {
            _aiming = false;
            _valid = false;
            _arc.enabled = false;
            _ring.enabled = false;
        }

        private bool PointingAtClickTarget(Pose pointer)
        {
            if (!Physics.Raycast(pointer.position, pointer.forward, out var hit, 6f, _layers, QueryTriggerInteraction.Collide)) return false;
            var t = hit.collider.GetComponentInParent<ClickTarget>();
            return t != null && t.interactable;
        }

        private void Find()
        {
            var hands = FindObjectsByType<Hand>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(h => h.Handedness == _handedness).ToList();
            _hand = hands.FirstOrDefault(h => !h.name.Contains("Synthetic")) ?? hands.FirstOrDefault();
            if (_locomotor == null) _locomotor = FindFirstObjectByType<FirstPersonLocomotor>();
            _grabber = FindObjectsByType<HandGrabInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(g => g.Hand != null && g.Hand.Handedness == _handedness);
        }
    }
}
