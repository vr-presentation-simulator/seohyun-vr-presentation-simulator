using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace InterviewSim
{
    /// <summary>
    /// 질문, 진행 상태, 타이머, 평가 결과를 표시한다. World Space Canvas에 붙이는 것을 전제로 한다
    /// (Screen Space Overlay는 헤드셋에 보이지 않는다).
    /// 버튼은 PC 테스트용이며 비워 둬도 된다. 헤드셋에서는 같은 컨트롤러 메서드를 VR 입력에 연결한다.
    /// </summary>
    public class InterviewUI : MonoBehaviour
    {
        [SerializeField] InterviewSessionController controller;

        [Header("텍스트 (TextMeshPro, 한글 폰트 에셋 필요)")]
        [SerializeField] TMP_Text questionText;
        [SerializeField] TMP_Text statusText;
        [SerializeField] TMP_Text timerText;
        [SerializeField] TMP_Text resultText;

        [Header("패널 (선택)")]
        [Tooltip("결과를 보여 줄 때 숨길 질문 패널")]
        [SerializeField] GameObject questionPanel;
        [SerializeField] GameObject resultPanel;

        [Header("PC 테스트 버튼 (선택)")]
        [SerializeField] Button showQuestionButton;
        [SerializeField] Button startButton;
        [SerializeField] Button endButton;
        [SerializeField] Button resetButton;

        void OnEnable()
        {
            if (controller == null)
            {
                Debug.LogWarning("[InterviewUI] controller가 연결되지 않았습니다.", this);
                return;
            }
            controller.StateChanged += Refresh;
            if (showQuestionButton) showQuestionButton.onClick.AddListener(controller.ShowQuestion);
            if (startButton) startButton.onClick.AddListener(controller.StartAnswer);
            if (endButton) endButton.onClick.AddListener(controller.EndAnswer);
            if (resetButton) resetButton.onClick.AddListener(controller.ResetInterview);
            Refresh(controller.State);
        }

        void OnDisable()
        {
            if (controller == null) return;
            controller.StateChanged -= Refresh;
            if (showQuestionButton) showQuestionButton.onClick.RemoveListener(controller.ShowQuestion);
            if (startButton) startButton.onClick.RemoveListener(controller.StartAnswer);
            if (endButton) endButton.onClick.RemoveListener(controller.EndAnswer);
            if (resetButton) resetButton.onClick.RemoveListener(controller.ResetInterview);
        }

        void Update()
        {
            if (controller == null || timerText == null) return;
            timerText.text = controller.State == InterviewState.Answering ? FormatTimer() : string.Empty;
        }

        void Refresh(InterviewState state)
        {
            bool hasQuestion = state != InterviewState.Idle;
            if (questionText) questionText.text = hasQuestion ? controller.CurrentQuestion : string.Empty;

            if (statusText)
            {
                statusText.text = state switch
                {
                    InterviewState.Idle => "질문 대기",
                    InterviewState.QuestionShown => "준비되면 답변을 시작하세요",
                    InterviewState.Answering => "답변 중",
                    InterviewState.Collecting => "기록 정리 중",
                    InterviewState.Evaluating => "평가 중",
                    InterviewState.ResultShown => "평가 완료",
                    InterviewState.Failed => "평가 실패",
                    _ => state.ToString()
                };
            }

            bool showResult = state == InterviewState.ResultShown || state == InterviewState.Failed;
            if (resultPanel) resultPanel.SetActive(showResult);
            if (questionPanel) questionPanel.SetActive(!showResult);
            if (resultText) resultText.text = showResult ? FormatResult(state) : string.Empty;

            bool busy = state == InterviewState.Answering ||
                        state == InterviewState.Collecting ||
                        state == InterviewState.Evaluating;
            if (showQuestionButton) showQuestionButton.interactable = !busy;
            if (startButton) startButton.interactable = state == InterviewState.QuestionShown;
            if (endButton) endButton.interactable = state == InterviewState.Answering;
        }

        string FormatTimer()
        {
            string elapsed = FormatSeconds(controller.AnswerElapsedSeconds);
            float limit = controller.AnswerTimeLimitSeconds;
            return limit > 0f ? $"{elapsed} / {FormatSeconds(limit)}" : elapsed;
        }

        string FormatResult(InterviewState state)
        {
            if (state == InterviewState.Failed) return controller.LastError;

            var r = controller.LastResult;
            if (r == null) return string.Empty;
            string score = r.score >= 0 ? $"점수 {r.score}점\n\n" : string.Empty;
            return score + r.feedback;
        }

        static string FormatSeconds(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{s / 60:00}:{s % 60:00}";
        }
    }
}
