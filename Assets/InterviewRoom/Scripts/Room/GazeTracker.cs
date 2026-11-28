using System;
using System.Collections.Generic;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 답변 중 머리(HMD 또는 PC 카메라) 정면 방향이 어느 GazeTarget을 향했는지 누적한다.
    /// Quest 2/3에는 시선 추적이 없으므로 결과는 "면접관 방향을 바라본 시간"으로 기록한다.
    /// 서기범 님 행동 기록에 합칠 경우 이 컴포넌트를 recorders에서 빼고 Summary만 가져다 쓰면 된다.
    /// </summary>
    public class GazeTracker : AnswerRecorderBehaviour
    {
        [Tooltip("비우면 Camera.main을 쓴다. XR에서는 리그의 Main Camera(머리).")]
        [SerializeField] Transform head;
        [Tooltip("이 거리보다 먼 대상은 판정하지 않는다(m).")]
        [SerializeField] float maxDistance = 6f;

        [Serializable]
        public class TargetSummary
        {
            public string targetId;
            public float lookSeconds;
            public float lookRatio;          // 답변 시간 대비 비율 0~1
            public int lookCount;            // 다른 곳을 보다가 이 대상으로 돌아온 횟수
            public float longestLookSeconds;
        }

        [Serializable]
        public class GazeSummary
        {
            public string label = "면접관 방향을 바라본 시간";
            public string method = "head-direction";
            public string sessionId;
            public float answerSeconds;
            public float awaySeconds;          // 어떤 대상도 보지 않은 시간
            public float longestAwaySeconds;
            public List<TargetSummary> targets = new List<TargetSummary>();
        }

        public override RecordKind Kind => RecordKind.Gaze;

        /// <summary>현재 프레임에 바라보는 대상 ID (없으면 null). 디버그 표시용.</summary>
        public string CurrentTargetId { get; private set; }
        public GazeSummary LastSummary { get; private set; }

        readonly Dictionary<string, TargetSummary> stats = new Dictionary<string, TargetSummary>();
        bool recording;
        string sessionId;
        float totalSeconds, awaySeconds, longestAway, runSeconds;

        public override void BeginRecording(AnswerSession session)
        {
            stats.Clear();
            sessionId = session.sessionId;
            totalSeconds = awaySeconds = longestAway = runSeconds = 0f;
            CurrentTargetId = null;
            recording = true;
        }

        public override void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
        {
            recording = false;
            LastSummary = BuildSummary();
            onComplete(RecorderOutput.Ok(RecorderId, Kind, JsonUtility.ToJson(LastSummary)));
        }

        public override void CancelRecording(AnswerSession session) => recording = false;

        void Update()
        {
            Transform h = head != null ? head : (Camera.main != null ? Camera.main.transform : null);
            if (h == null) return;

            string target = FindTarget(h);

            if (!recording)
            {
                CurrentTargetId = target;
                return;
            }

            float dt = Time.deltaTime;
            totalSeconds += dt;

            if (target != CurrentTargetId)
            {
                runSeconds = 0f;
                if (target != null) GetStats(target).lookCount++;
                CurrentTargetId = target;
            }
            runSeconds += dt;

            if (target != null)
            {
                var s = GetStats(target);
                s.lookSeconds += dt;
                s.longestLookSeconds = Mathf.Max(s.longestLookSeconds, runSeconds);
            }
            else
            {
                awaySeconds += dt;
                longestAway = Mathf.Max(longestAway, runSeconds);
            }
        }

        string FindTarget(Transform h)
        {
            string best = null;
            float bestAngle = float.MaxValue;
            foreach (var t in GazeTarget.Active)
            {
                Vector3 dir = t.transform.position - h.position;
                if (dir.magnitude > maxDistance) continue;
                float angle = Vector3.Angle(h.forward, dir);
                if (angle <= t.AngleThreshold && angle < bestAngle)
                {
                    bestAngle = angle;
                    best = t.TargetId;
                }
            }
            return best;
        }

        TargetSummary GetStats(string id)
        {
            if (!stats.TryGetValue(id, out var s))
            {
                s = new TargetSummary { targetId = id };
                stats[id] = s;
            }
            return s;
        }

        GazeSummary BuildSummary()
        {
            var summary = new GazeSummary
            {
                sessionId = sessionId,
                answerSeconds = totalSeconds,
                awaySeconds = awaySeconds,
                longestAwaySeconds = longestAway
            };
            foreach (var s in stats.Values)
            {
                s.lookRatio = totalSeconds > 0f ? s.lookSeconds / totalSeconds : 0f;
                summary.targets.Add(s);
            }
            return summary;
        }
    }
}
