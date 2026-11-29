using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using InterviewSim;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 시선 기록기. 머리(헤드셋) 정면으로 레이를 쏴서 사람 얼굴(GazeTarget)에 닿으면 그 사람을 보고 있는 것으로 기록.
    /// 누구를 언제부터 언제까지 봤는지 타임라인, 사람별 시간·횟수, 사람 사이 시선 전환 횟수를 남김.
    /// (Quest 3 은 눈동자 추적이 없어 머리 방향 기준)
    /// 면접 컨트롤러의 recorders 에 넣으면 답변 시작/종료에 맞춰 기록하고, 평가에 [시선 기록]으로 들어감.
    /// </summary>
    public class FaceGazeRecorder : AnswerRecorderBehaviour
    {
        [Tooltip("비우면 Camera.main (헤드셋 카메라)")]
        [SerializeField] private Transform _head;
        [Tooltip("머리 정면에서 좌우로 이 각도(도) 안에 있는 얼굴을 바라본 것으로 봄 (사람은 눈동자로 10~15도 보정함)")]
        [SerializeField] private float _maxYaw = 12f;
        [Tooltip("위아래 허용 각도(도). 사람은 고개보다 눈을 내려 보는 경우가 많아 좌우보다 넓게")]
        [SerializeField] private float _maxPitch = 20f;
        [SerializeField] private float _maxDistance = 8f;
        [Tooltip("이보다 짧게 스친 시선은 무시(초)")]
        [SerializeField] private float _minGlanceSeconds = 0.15f;
        [Tooltip("넣으면 음성 세션 폴더에 gaze.txt 저장")]
        [SerializeField] private SessionManager _sessionManager;

        public override RecordKind Kind => RecordKind.Gaze;

        /// <summary>지금 보고 있는 대상 (디버그용).</summary>
        public string CurrentTargetId { get; private set; }

        private struct Segment { public float start, end; public string target; }

        private readonly List<Segment> _segments = new List<Segment>();
        private bool _recording;
        private float _startTime;
        private string _rawTarget;      // 이번 프레임 레이에 맞은 대상
        private float _rawSince;        // _rawTarget 이 유지된 시작 시각
        private string _stableTarget;   // 짧은 스침을 걸러낸 대상
        private float _stableSince;

        public override void BeginRecording(AnswerSession session)
        {
            _segments.Clear();
            _startTime = Time.time;
            _rawTarget = _stableTarget = null;
            _rawSince = _stableSince = 0f;
            _recording = true;
        }

        public override void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
        {
            float now = Time.time - _startTime;
            CloseStable(now);
            _recording = false;
            string text = BuildText(now);
            SaveIfPossible(text);
            onComplete(RecorderOutput.Ok(RecorderId, Kind, text));
        }

        public override void CancelRecording(AnswerSession session) => _recording = false;

        private void Update()
        {
            Transform h = _head != null ? _head : (Camera.main != null ? Camera.main.transform : null);
            if (h == null) return;
            string hit = CastForFace(h);
            CurrentTargetId = hit;
            if (!_recording) return;

            float now = Time.time - _startTime;
            if (hit != _rawTarget) { _rawTarget = hit; _rawSince = now; }
            // 같은 대상이 최소 시간 이상 유지돼야 시선이 '옮겨간' 것으로 인정
            if (_rawTarget != _stableTarget && now - _rawSince >= _minGlanceSeconds)
            {
                CloseStable(_rawSince);
                _stableTarget = _rawTarget;
                _stableSince = _rawSince;
            }
        }

        private void CloseStable(float end)
        {
            if (_stableTarget != null && end > _stableSince)
                _segments.Add(new Segment { start = _stableSince, end = end, target = _stableTarget });
            _stableTarget = null;
            _stableSince = end;
        }

        /// <summary>
        /// 머리 정면 기준 허용 각도 안의 얼굴 중 가장 정면에 가까운 사람. 레이를 쏴서 벽·가구에 가려진 얼굴은 제외.
        /// </summary>
        private string CastForFace(Transform h)
        {
            Transform rig = PlayerRig.Instance != null ? PlayerRig.Instance.transform : null;
            Vector3 fwd = h.forward;
            Vector3 flatFwd = Vector3.ProjectOnPlane(fwd, Vector3.up).normalized;
            float fwdPitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            string best = null;
            float bestScore = 1f;
            foreach (var t in GazeTarget.Active)
            {
                Vector3 to = t.transform.position - h.position;
                float dist = to.magnitude;
                if (dist < 0.2f || dist > _maxDistance) continue;
                Vector3 dir = to / dist;
                float yaw = Vector3.SignedAngle(flatFwd, Vector3.ProjectOnPlane(dir, Vector3.up), Vector3.up);
                float pitch = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg - fwdPitch;
                float score = (yaw / _maxYaw) * (yaw / _maxYaw) + (pitch / _maxPitch) * (pitch / _maxPitch); // 타원 안이면 1 이하
                if (score > bestScore) continue;
                if (Occluded(h.position, dir, dist, rig, t.transform)) continue;
                bestScore = score;
                best = t.TargetId;
            }
            return best;
        }

        private static bool Occluded(Vector3 from, Vector3 dir, float dist, Transform rig, Transform face)
        {
            foreach (var hit in Physics.RaycastAll(from, dir, dist - 0.15f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (rig != null && hit.collider.transform.IsChildOf(rig)) continue;
                if (hit.collider.transform.IsChildOf(face.root) && hit.distance > dist - 0.6f) continue; // 그 사람 몸 자체는 무시
                return true;
            }
            return false;
        }

        private string BuildText(float total)
        {
            var sb = new StringBuilder();
            sb.Append($"# 시선 기록 (헤드셋 정면에서 좌우 {_maxYaw:0}°, 위아래 {_maxPitch:0}° 안에 있고 가려지지 않은 사람 얼굴. ")
              .Append($"눈동자가 아닌 머리 방향 기준, {_minGlanceSeconds:0.##}초 미만 스침은 무시)\n");
            float looked = _segments.Sum(s => s.end - s.start);
            total = Mathf.Max(total, 0.01f);
            sb.Append("## 요약\n");
            sb.Append($"- 전체 {total:0.0}초 중 사람 얼굴을 본 시간 {looked:0.0}초 ({looked / total * 100:0}%)\n");
            foreach (var g in _segments.GroupBy(s => s.target).OrderByDescending(g => g.Sum(s => s.end - s.start)))
            {
                float sec = g.Sum(s => s.end - s.start);
                sb.Append($"- {g.Key}: {sec:0.0}초 ({sec / total * 100:0}%), {g.Count()}번, 가장 길게 {g.Max(s => s.end - s.start):0.0}초\n");
            }
            int switches = 0;
            for (int i = 1; i < _segments.Count; i++) if (_segments[i].target != _segments[i - 1].target) switches++;
            int people = _segments.Select(s => s.target).Distinct().Count();
            sb.Append($"- 바라본 사람 수 {people}명, 사람 사이 시선 전환 {switches}회");
            if (_segments.Count > 0) sb.Append($", 한 번 볼 때 평균 {looked / _segments.Count:0.0}초");
            sb.Append('\n');

            // 아무도 안 본 가장 긴 구간
            float prevEnd = 0f, longestGap = 0f, gapStart = 0f;
            foreach (var s in _segments.Concat(new[] { new Segment { start = total, end = total } }))
            {
                if (s.start - prevEnd > longestGap) { longestGap = s.start - prevEnd; gapStart = prevEnd; }
                prevEnd = Mathf.Max(prevEnd, s.end);
            }
            if (longestGap > 0.5f) sb.Append($"- 아무도 보지 않은 가장 긴 시간 {longestGap:0.0}초 ({T(gapStart)}~{T(gapStart + longestGap)})\n");

            sb.Append("## 타임라인 (시작~끝 | 바라본 사람)\n");
            foreach (var s in _segments) sb.Append($"{T(s.start)}~{T(s.end)} | {s.target}\n");
            return sb.ToString();
        }

        private static string T(float sec)
        {
            int m = (int)(sec / 60);
            return $"{m:00}:{sec - m * 60:00.0}";
        }

        private void SaveIfPossible(string text)
        {
            string folder = _sessionManager != null ? _sessionManager.SessionFolder : null;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            File.WriteAllText(Path.Combine(folder, "gaze.txt"), text, new UTF8Encoding(false));
        }
    }
}
