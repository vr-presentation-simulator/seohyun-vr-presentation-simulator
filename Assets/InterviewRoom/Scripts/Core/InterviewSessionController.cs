using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 질문 표시 → 답변 시작 → 답변 종료 → 기록 수집 → 평가 → 결과 흐름을 관리하는 공통 진입점.
    /// PC 테스트 버튼, 키보드, VR 입력 모두 ShowQuestion / StartAnswer / EndAnswer / ResetInterview를 호출한다.
    /// </summary>
    public class InterviewSessionController : MonoBehaviour
    {
        [Header("질문")]
        [SerializeField, TextArea(2, 4)]
        List<string> questions = new List<string> { "간단히 자기소개해 주세요." };
        [SerializeField, Min(0)] int currentQuestionIndex;

        [Header("시간 (초)")]
        [Tooltip("0 이하면 자동 종료하지 않는다. 데모 제한시간은 팀과 합의 후 설정 (STT 시험 상한은 300초).")]
        [SerializeField] float answerTimeLimitSeconds = 0f;
        [Tooltip("답변 종료 후 모든 기록이 돌아오기를 기다리는 최대 시간. STT 변환 시간을 고려한다.")]
        [SerializeField] float collectTimeoutSeconds = 30f;
        [Tooltip("평가 결과를 기다리는 최대 시간.")]
        [SerializeField] float evaluateTimeoutSeconds = 60f;

        [Header("연결")]
        [Tooltip("답변 시작, 종료에 맞춰 호출할 기록 기능 (STT, 행동 기록, 시선 기록 등).")]
        [SerializeField] List<AnswerRecorderBehaviour> recorders = new List<AnswerRecorderBehaviour>();
        [SerializeField] InterviewEvaluatorBehaviour evaluator;
        [Tooltip("켜면 기록 중 하나라도 실패했을 때 평가하지 않고 실패 상태로 간다.")]
        [SerializeField] bool requireAllRecords = true;

        public InterviewState State { get; private set; } = InterviewState.Idle;
        public AnswerSession CurrentSession { get; private set; }
        public EvaluationResult LastResult { get; private set; }
        public string LastError { get; private set; }
        public float AnswerTimeLimitSeconds => answerTimeLimitSeconds;
        public string CurrentQuestion =>
            questions.Count == 0 ? string.Empty
                                 : questions[Mathf.Clamp(currentQuestionIndex, 0, questions.Count - 1)];

        /// <summary>답변 중이면 경과 시간, 답변이 끝났으면 답변 길이.</summary>
        public float AnswerElapsedSeconds =>
            State == InterviewState.Answering ? Time.time - answerStartTime
                                              : CurrentSession?.durationSeconds ?? 0f;

        public event Action<InterviewState> StateChanged;
        public event Action<AnswerSession> AnswerStarted;
        public event Action<AnswerSession> AnswerEnded;
        public event Action<EvaluationResult> EvaluationCompleted;
        public event Action<string> EvaluationFailed;

        SynchronizationContext mainContext;
        int mainThreadId;
        float answerStartTime;
        Coroutine timeoutRoutine;
        readonly List<AnswerRecorderBehaviour> activeRecorders = new List<AnswerRecorderBehaviour>();

        void Awake()
        {
            mainContext = SynchronizationContext.Current;
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        void Update()
        {
            if (State == InterviewState.Answering && answerTimeLimitSeconds > 0f &&
                Time.time - answerStartTime >= answerTimeLimitSeconds)
            {
                EndAnswerInternal(AnswerEndReason.TimeLimit);
            }
        }

        // ───────── 공개 진입점 ─────────

        public void ShowQuestion() => ShowQuestionAt(currentQuestionIndex);

        public void ShowQuestionAt(int index)
        {
            if (IsBusy())
            {
                Debug.LogWarning($"[Interview] {State} 상태에서는 질문을 바꿀 수 없습니다.");
                return;
            }
            if (questions.Count == 0)
            {
                Debug.LogWarning("[Interview] 질문 목록이 비어 있습니다.");
                return;
            }
            currentQuestionIndex = Mathf.Clamp(index, 0, questions.Count - 1);
            CurrentSession = null;
            LastResult = null;
            LastError = null;
            SetState(InterviewState.QuestionShown);
        }

        public void StartAnswer()
        {
            if (State != InterviewState.QuestionShown)
            {
                Debug.LogWarning($"[Interview] {State} 상태에서는 답변을 시작할 수 없습니다. 먼저 질문을 표시하세요.");
                return;
            }

            CurrentSession = new AnswerSession
            {
                sessionId = Guid.NewGuid().ToString("N"),
                questionIndex = currentQuestionIndex,
                questionText = CurrentQuestion,
                startedAtUtc = DateTime.UtcNow.ToString("o")
            };
            answerStartTime = Time.time;

            activeRecorders.Clear();
            foreach (var recorder in recorders)
            {
                if (recorder == null || !recorder.isActiveAndEnabled) continue;
                try
                {
                    recorder.BeginRecording(CurrentSession);
                    activeRecorders.Add(recorder);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Interview] {recorder.RecorderId} 시작 실패: {e}");
                }
            }

            SetState(InterviewState.Answering);
            AnswerStarted?.Invoke(CurrentSession);
        }

        public void EndAnswer() => EndAnswerInternal(AnswerEndReason.Button);

        /// <summary>버튼 하나로 시작과 종료를 번갈아 할 때 사용 (VR 트리거 등).</summary>
        public void ToggleAnswer()
        {
            if (State == InterviewState.Answering) EndAnswer();
            else if (State == InterviewState.QuestionShown) StartAnswer();
        }

        /// <summary>처음 상태로 되돌린다. 답변 중이면 기록을 취소하고, 늦게 도착하는 결과는 무시한다.</summary>
        public void ResetInterview()
        {
            if (State == InterviewState.Answering && CurrentSession != null)
            {
                CurrentSession.endReason = AnswerEndReason.Cancelled;
                foreach (var recorder in activeRecorders)
                {
                    try { recorder.CancelRecording(CurrentSession); }
                    catch (Exception e) { Debug.LogError($"[Interview] {recorder.RecorderId} 취소 실패: {e}"); }
                }
            }
            StopTimeout();
            activeRecorders.Clear();
            CurrentSession = null;
            LastResult = null;
            LastError = null;
            SetState(InterviewState.Idle);
        }

        // ───────── 내부 흐름 ─────────

        void EndAnswerInternal(AnswerEndReason reason)
        {
            if (State != InterviewState.Answering) return;

            var session = CurrentSession;
            session.durationSeconds = Time.time - answerStartTime;
            session.endReason = reason;

            SetState(InterviewState.Collecting);
            AnswerEnded?.Invoke(session);

            var request = new EvaluationRequest { session = session };
            var recordersToWait = new List<AnswerRecorderBehaviour>(activeRecorders);
            int pending = recordersToWait.Count;

            if (pending == 0)
            {
                SubmitForEvaluation(request);
                return;
            }

            StartTimeout(collectTimeoutSeconds, session.sessionId, "기록 수집 시간이 초과되었습니다.");

            foreach (var recorder in recordersToWait)
            {
                var r = recorder;
                bool received = false;

                void Receive(RecorderOutput output)
                {
                    // 이미 받은 기록, 지난 세션의 기록, 실패 이후 도착한 기록은 무시한다.
                    if (received || !IsCurrent(session.sessionId) || State != InterviewState.Collecting) return;
                    received = true;
                    request.records.Add(output ?? RecorderOutput.Fail(r.RecorderId, r.Kind, "결과가 비어 있습니다."));
                    pending--;
                    if (pending == 0)
                    {
                        StopTimeout();
                        SubmitForEvaluation(request);
                    }
                }

                try
                {
                    r.EndRecording(session, output => RunOnMainThread(() => Receive(output)));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Interview] {r.RecorderId} 종료 실패: {e}");
                    Receive(RecorderOutput.Fail(r.RecorderId, r.Kind, e.Message));
                }
            }
        }

        void SubmitForEvaluation(EvaluationRequest request)
        {
            var failed = request.records.FindAll(r => !r.success);
            if (failed.Count > 0 && requireAllRecords)
            {
                var names = string.Join(", ", failed.ConvertAll(r => $"{r.recorderId}({r.error})"));
                Fail($"기록을 받지 못했습니다: {names}");
                return;
            }
            if (evaluator == null)
            {
                Fail("평가 기능이 연결되지 않았습니다.");
                return;
            }

            string id = request.session.sessionId;
            SetState(InterviewState.Evaluating);
            StartTimeout(evaluateTimeoutSeconds, id, "평가 응답 시간이 초과되었습니다.");

            try
            {
                evaluator.Evaluate(request,
                    result => RunOnMainThread(() =>
                    {
                        if (!IsCurrent(id) || State != InterviewState.Evaluating) return;
                        StopTimeout();
                        LastResult = result ?? new EvaluationResult { feedback = "(빈 결과)" };
                        SetState(InterviewState.ResultShown);
                        EvaluationCompleted?.Invoke(LastResult);
                    }),
                    error => RunOnMainThread(() =>
                    {
                        if (!IsCurrent(id) || State != InterviewState.Evaluating) return;
                        Fail(string.IsNullOrEmpty(error) ? "평가에 실패했습니다." : error);
                    }));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Interview] 평가 요청 실패: {e}");
                Fail(e.Message);
            }
        }

        void Fail(string message)
        {
            StopTimeout();
            LastError = message;
            Debug.LogWarning($"[Interview] 실패: {message}");
            SetState(InterviewState.Failed);
            EvaluationFailed?.Invoke(message);
        }

        void SetState(InterviewState next)
        {
            State = next;
            StateChanged?.Invoke(next);
        }

        bool IsBusy() =>
            State == InterviewState.Answering ||
            State == InterviewState.Collecting ||
            State == InterviewState.Evaluating;

        bool IsCurrent(string sessionId) => CurrentSession != null && CurrentSession.sessionId == sessionId;

        void StartTimeout(float seconds, string sessionId, string message)
        {
            StopTimeout();
            if (seconds > 0f) timeoutRoutine = StartCoroutine(TimeoutRoutine(seconds, sessionId, message));
        }

        void StopTimeout()
        {
            if (timeoutRoutine != null) StopCoroutine(timeoutRoutine);
            timeoutRoutine = null;
        }

        IEnumerator TimeoutRoutine(float seconds, string sessionId, string message)
        {
            yield return new WaitForSecondsRealtime(seconds);
            timeoutRoutine = null;
            if (IsCurrent(sessionId) &&
                (State == InterviewState.Collecting || State == InterviewState.Evaluating))
            {
                Fail(message);
            }
        }

        /// <summary>STT, Azure SDK 콜백이 백그라운드 스레드에서 와도 Unity API를 안전하게 쓰도록 메인 스레드로 옮긴다.</summary>
        void RunOnMainThread(Action action)
        {
            if (Thread.CurrentThread.ManagedThreadId == mainThreadId || mainContext == null) action();
            else mainContext.Post(_ => action(), null);
        }
    }
}
