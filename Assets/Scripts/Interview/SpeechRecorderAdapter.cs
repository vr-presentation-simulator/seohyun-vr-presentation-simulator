using System;
using InterviewSim;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>음성 기록 payload (JSON). LlmInterviewEvaluator 가 읽음.</summary>
    [Serializable]
    public class SpeechPayload
    {
        public string transcript;
        public string timelineJson;
        public string metricsJson;
        public string sessionFolder;
    }

    /// <summary>
    /// 면접실(InterviewSessionController)의 말 기록기. 기존 SessionManager + TranscriptManager(STT)를 그대로 감쌈.
    /// 답변 시작 = 세션 시작(녹음), 답변 종료 = 세션 종료 → 음성 인식이 끝나면 발언 타임라인과 정량 지표를 돌려줌.
    /// recorders 목록에서 행동 기록기(GestureRecorderAdapter)보다 앞에 둘 것 (같은 세션 폴더를 쓰도록).
    /// </summary>
    public class SpeechRecorderAdapter : AnswerRecorderBehaviour
    {
        [SerializeField] private SessionManager sessionManager;
        [SerializeField] private TranscriptManager transcriptManager;

        public override RecordKind Kind => RecordKind.Speech;

        private Action<RecorderOutput> _pending;
        private bool _started;

        private void OnEnable() => transcriptManager.OnTranscriptReady += OnTranscript;
        private void OnDisable() => transcriptManager.OnTranscriptReady -= OnTranscript;

        public override void BeginRecording(AnswerSession session)
        {
            _pending = null;
            _started = false;
            if (sessionManager.IsBusy)
            {
                Debug.LogWarning($"[SpeechAdapter] 이전 음성 세션이 아직 {sessionManager.State} 상태라 녹음을 시작하지 못함");
                return;
            }
            sessionManager.StartSession();
            _started = sessionManager.State == "Recording";
        }

        public override void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
        {
            if (!_started)
            {
                onComplete(RecorderOutput.Fail(RecorderId, Kind, "녹음이 시작되지 않았습니다."));
                return;
            }
            _pending = onComplete;
            sessionManager.EndSession(); // → STT 변환 → OnTranscriptReady 또는 실패 시 State "Error"
        }

        public override void CancelRecording(AnswerSession session)
        {
            _pending = null;
            if (_started && sessionManager.State == "Recording") sessionManager.EndSession(); // 결과는 버림
            _started = false;
        }

        private void Update()
        {
            // TranscriptManager 는 인식 실패나 빈 결과일 때 이벤트 없이 세션을 Error 로 끝냄
            if (_pending != null && sessionManager.State == "Error")
                Complete(RecorderOutput.Fail(RecorderId, Kind, "음성 인식 실패 또는 인식된 음성 없음"));
        }

        private void OnTranscript(string transcript)
        {
            // 면접실에는 EvaluationManager 가 없으므로 여기서 세션을 끝내야 다음 녹음을 시작할 수 있음
            if (sessionManager.State == "Transcribing") sessionManager.FinishSession(true);
            if (_pending == null) return; // 취소된 답변

            var payload = new SpeechPayload
            {
                transcript = transcript,
                timelineJson = transcriptManager.SpeechTimelineJson,
                metricsJson = transcriptManager.SpeechMetricsJson,
                sessionFolder = sessionManager.SessionFolder,
            };
            Complete(RecorderOutput.Ok(RecorderId, Kind, JsonUtility.ToJson(payload)));
        }

        private void Complete(RecorderOutput output)
        {
            var cb = _pending;
            _pending = null;
            _started = false;
            cb?.Invoke(output);
        }
    }
}
