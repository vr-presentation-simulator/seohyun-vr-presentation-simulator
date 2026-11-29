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

        [Header("상태 문구 (발표장 등에서 바꿈)")]
        [SerializeField] string readyText = "준비되면 답변을 시작하세요";
        [SerializeField] string answeringText = "답변 중";

        [Header("PC 테스트 버튼 (선택)")]
        [SerializeField] Button showQuestionButton;
        [SerializeField] Button startButton;
        [SerializeField] Button endButton;
        [SerializeField] Button resetButton;

        public enum TimerLayout { InStatus, TopRight, CenterLarge }

        [Header("레이아웃")]
        [Tooltip("InStatus: 원래 자리(상태 줄 오른쪽), TopRight: 화면 오른쪽 위, CenterLarge: 화면 가운데 크게(발표용)")]
        [SerializeField] TimerLayout timerLayout = TimerLayout.TopRight;
        [Tooltip("질문을 보여 주지 않음 (발표처럼 질문이 없는 모드)")]
        [SerializeField] bool hideQuestion;
        [Tooltip("화면에는 점수만 보여 주고 자세한 피드백은 눈앞 결과 창(ResultPanel)에 맡김")]
        [SerializeField] bool compactResult;

        [Header("나가기")]
        [SerializeField] Button exitButton;
        [Tooltip("나가기 버튼을 누르면 이동할 씬 (Build Settings 에 등록된 이름)")]
        [SerializeField] string exitSceneName = "Company";

        void Awake() => ApplyLayout();

        void ApplyLayout()
        {
            if (timerText == null || timerLayout == TimerLayout.InStatus) return;
            var canvas = timerText.canvas != null ? timerText.canvas.rootCanvas.transform : null;
            var rt = timerText.rectTransform;
            if (canvas != null) rt.SetParent(canvas, false);
            rt.SetAsLastSibling();
            if (timerLayout == TimerLayout.TopRight)
            {
                rt.anchorMin = new Vector2(0.72f, 0.86f); rt.anchorMax = new Vector2(1f, 1f);
                timerText.fontSize = 56; timerText.alignment = TextAlignmentOptions.TopRight;
            }
            else
            {
                rt.anchorMin = new Vector2(0f, 0.36f); rt.anchorMax = new Vector2(1f, 1f);
                timerText.fontSize = 220; timerText.alignment = TextAlignmentOptions.Center;
            }
            rt.offsetMin = new Vector2(30f, 20f); rt.offsetMax = new Vector2(-30f, -20f);
        }

        /// <summary>방에서 나가기 (회사 씬으로).</summary>
        public void ExitRoom()
        {
            if (string.IsNullOrEmpty(exitSceneName)) return;
            var fader = FindFirstObjectByType<ScreenFader>();
            if (fader != null) fader.FadeOutAndLoad(exitSceneName);
            else UnityEngine.SceneManagement.SceneManager.LoadScene(exitSceneName);
        }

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
            if (exitButton) exitButton.onClick.AddListener(ExitRoom);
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
            if (exitButton) exitButton.onClick.RemoveListener(ExitRoom);
        }

        void Update()
        {
            if (controller == null || timerText == null) return;
            // 항상 보이게: 답변 중에는 경과 시간, 끝난 뒤에는 답변 길이, 시작 전에는 00:00
            timerText.text = timerLayout == TimerLayout.InStatus && controller.State != InterviewState.Answering
                ? string.Empty : FormatTimer();
        }

        void Refresh(InterviewState state)
        {
            bool hasQuestion = state != InterviewState.Idle;
            if (questionText) questionText.text = hasQuestion && !hideQuestion ? controller.CurrentQuestion : string.Empty;

            if (statusText)
            {
                statusText.text = state switch
                {
                    InterviewState.Idle => "질문 대기",
                    InterviewState.QuestionShown => readyText,
                    InterviewState.Answering => answeringText,
                    InterviewState.Collecting => "기록 정리 중",
                    InterviewState.Evaluating => "평가 중",
                    InterviewState.ResultShown => "평가 완료",
                    InterviewState.Failed => "평가 실패",
                    _ => state.ToString()
                };
            }

            bool showResult = state == InterviewState.ResultShown || state == InterviewState.Failed;
            if (resultPanel) resultPanel.SetActive(showResult);
            if (questionPanel) questionPanel.SetActive(!showResult && !hideQuestion);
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
            if (compactResult) return score + "자세한 피드백은 눈앞의 결과 창에서 스크롤해서 볼 수 있어요";
            return score + r.feedback;
        }

        static string FormatSeconds(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{s / 60:00}:{s % 60:00}";
        }
    }
}
