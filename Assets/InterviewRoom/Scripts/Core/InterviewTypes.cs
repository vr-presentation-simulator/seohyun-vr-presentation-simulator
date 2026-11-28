using System;
using System.Collections.Generic;
using System.Text;

namespace InterviewSim
{
    /// <summary>면접 한 문항의 진행 상태.</summary>
    public enum InterviewState
    {
        Idle,           // 질문 표시 전
        QuestionShown,  // 질문 표시됨, 답변 시작 대기
        Answering,      // 녹음, 행동 기록 진행 중
        Collecting,     // 답변 종료 후 각 기록이 정리되기를 기다리는 중
        Evaluating,     // 평가 기능에 전달하고 결과를 기다리는 중
        ResultShown,    // 평가 완료
        Failed          // 기록 수집 또는 평가 실패
    }

    public enum AnswerEndReason
    {
        Button,     // 종료 버튼 또는 VR 입력
        TimeLimit,  // 제한시간 도달
        Cancelled   // 초기화로 취소
    }

    public enum RecordKind
    {
        Speech,     // STT 발언 기록
        Behavior,   // 손, 관절 등 행동 기록
        Gaze,       // 바라보는 대상 기록
        Other
    }

    /// <summary>답변 한 번에 해당하는 세션. 모든 기록은 같은 sessionId로 묶는다.</summary>
    [Serializable]
    public class AnswerSession
    {
        public string sessionId;
        public int questionIndex;
        public string questionText;
        public string startedAtUtc;     // ISO 8601
        public float durationSeconds;   // 답변 종료 시 채워짐
        public AnswerEndReason endReason;
    }

    /// <summary>기록 기능 하나가 답변 종료 후 돌려주는 결과.</summary>
    [Serializable]
    public class RecorderOutput
    {
        public string recorderId;
        public RecordKind kind;
        public bool success = true;
        public string payload;  // 발언 텍스트 또는 JSON
        public string error;

        public static RecorderOutput Ok(string recorderId, RecordKind kind, string payload) =>
            new RecorderOutput { recorderId = recorderId, kind = kind, success = true, payload = payload };

        public static RecorderOutput Fail(string recorderId, RecordKind kind, string error) =>
            new RecorderOutput { recorderId = recorderId, kind = kind, success = false, error = error };
    }

    /// <summary>평가 기능에 한 번 전달하는 묶음.</summary>
    [Serializable]
    public class EvaluationRequest
    {
        public AnswerSession session;
        public List<RecorderOutput> records = new List<RecorderOutput>();

        /// <summary>같은 종류의 기록 payload를 줄바꿈으로 이어 붙여 돌려준다. 없으면 빈 문자열.</summary>
        public string GetPayload(RecordKind kind)
        {
            var sb = new StringBuilder();
            foreach (var r in records)
            {
                if (r.kind != kind || !r.success || string.IsNullOrEmpty(r.payload)) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(r.payload);
            }
            return sb.ToString();
        }

        public int Count(RecordKind kind) => records.FindAll(r => r.kind == kind && r.success).Count;
    }

    /// <summary>평가 결과. 표시할 항목은 팀과 합의 후 필드를 추가한다.</summary>
    [Serializable]
    public class EvaluationResult
    {
        public int score = -1;      // 0~100, 점수를 주지 않으면 -1
        public string feedback;
        public string rawJson;      // 원본 응답(디버깅용)
    }
}
