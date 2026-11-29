using System;
using System.IO;
using InterviewSim;
using PresentationSimulator.Gesture;
using PresentationSimulator.HandRecording;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 면접실(InterviewSessionController)의 행동 기록기. 손 녹화(HandMotionRecorder) + 제스처 분석(GestureAnalyzer)을 감쌈.
    /// 답변 중 20초마다 손 데이터를 LLM에 보내 제스처를 뽑고, 답변 종료 후 합친 행동 스크립트(텍스트)를 돌려줌.
    /// </summary>
    public class GestureRecorderAdapter : AnswerRecorderBehaviour
    {
        [SerializeField] private HandMotionRecorder handRecorder;
        [SerializeField] private GestureAnalyzer gestureAnalyzer;

        [Tooltip("넣으면 음성 세션과 같은 폴더에 저장 (recorders 목록에서 말 기록기를 먼저 둘 것)")]
        [SerializeField] private SessionManager sessionManager;

        [Tooltip("답변 종료 후 행동 스크립트를 기다리는 최대 시간(초). 컨트롤러의 Collect Timeout 보다 짧게")]
        [SerializeField] private float waitSeconds = 150f;

        [Tooltip("켜면 제스처 분석이 실패해도 실패로 보내지 않고 빈 기록으로 보냄 (말만으로 평가 진행)")]
        [SerializeField] private bool continueWithoutGesture = true;

        public override RecordKind Kind => RecordKind.Behavior;

        public override void BeginRecording(AnswerSession session)
        {
            string folder = sessionManager != null && sessionManager.State == "Recording"
                ? sessionManager.SessionFolder
                : Path.Combine(Application.persistentDataPath, "Sessions",
                    $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss_fff}_{session.sessionId.Substring(0, 8)}");

            handRecorder.StartRecording(folder);
            gestureAnalyzer.BeginSession(folder, session.sessionId);
        }

        public override async void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
        {
            handRecorder.StopRecording();
            gestureAnalyzer.EndSession();

            string script = null;
            try { script = await gestureAnalyzer.WaitForScriptAsync(waitSeconds); }
            catch (Exception e) { Debug.LogError("[GestureAdapter] " + e.Message); }

            if (!string.IsNullOrWhiteSpace(script))
                onComplete(RecorderOutput.Ok(RecorderId, Kind, script));
            else if (continueWithoutGesture)
                onComplete(RecorderOutput.Ok(RecorderId, Kind, "")); // 빈 기록 → 평가는 말만으로 진행
            else
                onComplete(RecorderOutput.Fail(RecorderId, Kind, "제스처 분석 실패 또는 시간 초과"));
        }

        public override void CancelRecording(AnswerSession session)
        {
            handRecorder.StopRecording();
            gestureAnalyzer.CancelSession();
        }
    }
}
