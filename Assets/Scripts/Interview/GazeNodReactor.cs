using System.Collections.Generic;
using System.Linq;
using InterviewSim;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 면접관·청중 아바타의 머리를 제어함.
    /// 1) 아이컨택: 플레이어 머리(헤드셋)를 향해 목·머리를 나눠 돌림. 범위를 벗어나면 정면으로 돌아옴.
    /// 2) 끄덕임: 한 사람을 일정 시간 계속 바라보면 그 아바타가 고개를 두 번 끄덕임(돌린 고개 위에 겹침).
    /// 시선 판정은 FaceGazeRecorder 의 CurrentTargetId 를 씀.
    /// 아바타는 애니메이터가 꺼진 정지 자세라, 시작 시 자세를 기준으로 머리·목 뼈를 직접 회전함.
    /// 다른 지원자처럼 대상이 아닌 아바타는 건드리지 않음.
    /// </summary>
    public class GazeNodReactor : MonoBehaviour
    {
        [SerializeField] private FaceGazeRecorder _gaze;

        [Header("끄덕임")]
        [Tooltip("이 시간(초) 동안 계속 보면 끄덕임")]
        [SerializeField] private float _lookSeconds = 5f;
        [Tooltip("이보다 짧게 눈을 돌린 건 계속 본 것으로 침(초)")]
        [SerializeField] private float _graceSeconds = 0.3f;
        [Tooltip("끄덕일 때 숙이는 각도(도)")]
        [SerializeField] private float _nodAngle = 12f;
        [Tooltip("끄덕끄덕 두 번에 걸리는 시간(초)")]
        [SerializeField] private float _nodDuration = 0.9f;

        [Header("아이컨택(나를 바라보기)")]
        [SerializeField] private bool _lookAtPlayer = true;
        [Tooltip("이 이름으로 시작하는 대상만 나를 바라봄")]
        [SerializeField] private string[] _lookerPrefixes = { "면접관", "청중" };
        [Tooltip("좌우로 돌릴 수 있는 최대 각도(도)")]
        [SerializeField] private float _maxYaw = 50f;
        [Tooltip("위아래로 돌릴 수 있는 최대 각도(도)")]
        [SerializeField] private float _maxPitch = 25f;
        [Tooltip("내가 이 각도보다 옆/뒤로 가면 정면으로 돌아감(도)")]
        [SerializeField] private float _giveUpYaw = 80f;
        [Tooltip("목이 맡는 비율(나머지는 머리)")]
        [Range(0f, 1f)] [SerializeField] private float _neckShare = 0.4f;
        [Tooltip("따라오는 부드러움(클수록 빠름)")]
        [SerializeField] private float _followSpeed = 4f;

        [Header("졸기 · 기침 (DistractionDirector 가 지시)")]
        [Tooltip("졸 때 고개가 떨어지는 각도(도)")]
        [SerializeField] private float _dozeAngle = 32f;
        [Tooltip("고개가 다 떨어지기까지 걸리는 시간(초)")]
        [SerializeField] private float _dozeDropSeconds = 7f;
        [Tooltip("번쩍 깨는 간격(초, 최소~최대)")]
        [SerializeField] private Vector2 _dozeJerkEvery = new Vector2(9f, 18f);
        [Tooltip("기침할 때 고개를 숙이는 각도(도)")]
        [SerializeField] private float _coughAngle = 9f;

        private string _current;
        private float _lookStart, _lastSeen;
        private readonly HashSet<string> _dozers = new HashSet<string>();

        public bool IsDozing(string id) => _dozers.Contains(id);

        /// <summary>졸기 켜고 끄기. 조는 동안은 나를 바라보거나 끄덕이지 않음.</summary>
        public void SetDozing(string id, bool on)
        {
            if (on) _dozers.Add(id); else _dozers.Remove(id);
            if (_avatars.TryGetValue(id, out var a)) StartDoze(a, on);
        }

        /// <summary>기침하는 동안 고개를 짧게 숙였다 듦.</summary>
        public void Cough(string id, float seconds)
        {
            if (_avatars.TryGetValue(id, out var a)) { a.coughStart = Time.time; a.coughLength = Mathf.Max(0.3f, seconds); }
        }

        private void StartDoze(Avatar a, bool on)
        {
            a.dozing = on;
            a.dozeStart = Time.time - Random.Range(0f, _dozeDropSeconds); // 사람마다 다른 시점에서 시작
            a.nextJerk = Time.time + Random.Range(_dozeJerkEvery.x, _dozeJerkEvery.y);
            a.dozeSide = Random.Range(-8f, 8f);
        }

        private class Avatar
        {
            public string id;
            public Transform head, neck, body;
            public Quaternion headRest, neckRest;
            public bool looker;
            public float yaw, pitch;   // 현재(부드럽게 따라가는) 각도
            public float nodStart = -1f;
            public bool dozing;
            public float dozeStart, nextJerk, dozeSide;
            public float coughStart = -1f, coughLength;
        }
        private readonly Dictionary<string, Avatar> _avatars = new Dictionary<string, Avatar>();

        private void Update()
        {
            CollectAvatars();
            if (_gaze == null) return;
            string id = _gaze.CurrentTargetId;
            float now = Time.time;

            if (id != null)
            {
                if (id != _current) { _current = id; _lookStart = now; }
                _lastSeen = now;
                if (now - _lookStart >= _lookSeconds)
                {
                    StartNod(id);
                    _lookStart = now; // 계속 보면 다음 간격 뒤 다시
                }
            }
            else if (_current != null && now - _lastSeen > _graceSeconds)
            {
                _current = null;
            }
        }

        // 대상은 늦게 등록될 수 있어 매 프레임 새로 생긴 것만 추가 (처음 본 순간의 자세가 기준 자세)
        private void CollectAvatars()
        {
            foreach (var t in GazeTarget.Active)
            {
                if (t == null || t.transform.parent == null || _avatars.ContainsKey(t.TargetId)) continue;
                var head = t.transform.parent; // 얼굴 기준점은 머리 뼈 아래에 있음
                var animator = head.GetComponentInParent<Animator>();
                var neck = head.parent;
                _avatars[t.TargetId] = new Avatar
                {
                    id = t.TargetId,
                    head = head,
                    neck = neck,
                    body = animator != null ? animator.transform : head.root,
                    headRest = head.rotation,
                    neckRest = neck != null ? neck.rotation : Quaternion.identity,
                    looker = _lookerPrefixes.Any(p => t.TargetId.StartsWith(p)),
                };
                if (_dozers.Contains(t.TargetId)) StartDoze(_avatars[t.TargetId], true);
            }
        }

        private void StartNod(string id)
        {
            if (_avatars.TryGetValue(id, out var a) && a.nodStart < 0f && !a.dozing) a.nodStart = Time.time;
        }

        private void LateUpdate()
        {
            if (_avatars.Count == 0) return;
            var player = PlayerRig.Instance != null ? PlayerRig.Instance.Head : null;
            if (player == null && Camera.main != null) player = Camera.main.transform;
            float dt = Time.deltaTime;
            float k = 1f - Mathf.Exp(-_followSpeed * dt);

            foreach (var a in _avatars.Values.ToList())
            {
                if (a.head == null) { _avatars.Remove(a.id); continue; }

                // 1) 바라볼 각도 (몸 기준: yaw 오른쪽 +, pitch 아래 +)
                float targetYaw = 0f, targetPitch = 0f;
                float follow = k;
                if (a.dozing)
                {
                    // 고개가 천천히 떨어지다가, 가끔 번쩍 들고 다시 떨어짐
                    float now = Time.time;
                    if (now >= a.nextJerk)
                    {
                        a.dozeStart = now;
                        a.nextJerk = now + Random.Range(_dozeJerkEvery.x, _dozeJerkEvery.y);
                    }
                    float s = Mathf.Clamp01((now - a.dozeStart - 1.2f) / _dozeDropSeconds); // 깬 뒤 잠깐 버팀
                    targetPitch = _dozeAngle * s * s * (3f - 2f * s) + 1.2f * Mathf.Sin(now * 1.3f);
                    targetYaw = a.dozeSide * s;
                    if (targetPitch < a.pitch - 3f) follow = 1f - Mathf.Exp(-14f * dt); // 깰 때는 빠르게
                }
                else if (_lookAtPlayer && a.looker && player != null)
                {
                    Vector3 local = a.body.InverseTransformDirection(player.position - a.head.position);
                    float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                    float pitch = Mathf.Atan2(-local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
                    if (Mathf.Abs(yaw) <= _giveUpYaw)
                    {
                        targetYaw = Mathf.Clamp(yaw, -_maxYaw, _maxYaw);
                        targetPitch = Mathf.Clamp(pitch, -_maxPitch, _maxPitch);
                    }
                }
                a.yaw = Mathf.Lerp(a.yaw, targetYaw, follow);
                a.pitch = Mathf.Lerp(a.pitch, targetPitch, follow);

                // 2) 끄덕임 (숙이는 각도를 pitch 에 더함)
                float nod = 0f;
                if (a.nodStart >= 0f)
                {
                    float t = (Time.time - a.nodStart) / _nodDuration;
                    if (t >= 1f) a.nodStart = -1f;
                    else nod = _nodAngle * Mathf.Abs(Mathf.Sin(t * Mathf.PI * 2f)); // 두 번 숙였다 올라옴
                }

                // 기침: 터질 때마다 앞으로 살짝 숙임
                if (a.coughStart >= 0f)
                {
                    float t = (Time.time - a.coughStart) / a.coughLength;
                    if (t >= 1f) a.coughStart = -1f;
                    else nod += _coughAngle * Mathf.Abs(Mathf.Sin(t * Mathf.PI * 2.5f)) * (1f - t * 0.5f);
                }

                bool idle = Mathf.Abs(a.yaw) < 0.01f && Mathf.Abs(a.pitch) < 0.01f && nod == 0f && !a.looker && !a.dozing;
                if (idle) continue; // 대상 아님 + 끄덕임 없음 → 자세 건드리지 않음

                // 3) 적용: 목은 일부만, 머리는 전체 (머리는 목의 자식이라 월드 회전으로 직접 지정)
                float p = a.pitch + nod;
                if (a.neck) a.neck.rotation = Turn(a.body, a.yaw * _neckShare, p * _neckShare) * a.neckRest;
                a.head.rotation = Turn(a.body, a.yaw, p) * a.headRest;
            }
        }

        // 몸 기준으로 좌우(yaw) 돌린 뒤, 돌아간 오른쪽 축으로 숙임(pitch +는 아래)
        private static Quaternion Turn(Transform body, float yaw, float pitch)
        {
            return Quaternion.AngleAxis(yaw, body.up) * Quaternion.AngleAxis(pitch, body.right);
        }
    }
}
