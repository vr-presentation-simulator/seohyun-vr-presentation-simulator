using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using InterviewSim;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DetailResult = global::EvaluationResult;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 평가가 끝나면 눈앞에 결과 창을 띄움. 항목별 점수와 모든 피드백을 페이지로 나눠 보여 줌
    /// (창 옆의 손으로 누르는 [이전]/[다음] 버튼). 창은 어디든 주먹으로 쥐어 옮길 수 있음.
    /// 실시간 면접은 질문마다 한 페이지: 질문 → 내 답변 → 그 질문에 대한 피드백(타임라인 순서).
    /// 다시 하기 / 닫기 / 나가기 버튼. 이 컴포넌트는 항상 켜져 있는 오브젝트에 두고, 실제 창(_window)만 켜고 끔.
    /// </summary>
    public class ResultPanel : MonoBehaviour
    {
        /// <summary>질문 하나와 그 답변 (평가서에서 피드백과 함께 보여 줌)</summary>
        public struct QaEntry
        {
            public string speaker, question, answer;
            public float askedAt; // 면접 시작 기준 초
        }

        [SerializeField] private InterviewSessionController _controller;
        [SerializeField] private InterviewUI _ui;
        [SerializeField] private GameObject _window;
        [SerializeField] private TMP_Text _title;
        [SerializeField] private TMP_Text _body;
        [SerializeField] private TMP_Text _pageLabel;
        [SerializeField] private Button _retryButton;
        [SerializeField] private Button _closeButton;
        [SerializeField] private Button _exitButton;

        [Tooltip("눈앞 거리(m)")]
        [SerializeField] private float _distance = 0.65f;
        [Tooltip("눈높이보다 얼마나 아래에 띄울지(m)")]
        [SerializeField] private float _below = 0.08f;

        private int _page, _pageCount = 1;

        private void Awake()
        {
            if (_window) _window.SetActive(false);
            if (_retryButton) _retryButton.onClick.AddListener(Retry);
            if (_closeButton) _closeButton.onClick.AddListener(Close);
            if (_exitButton) _exitButton.onClick.AddListener(() =>
            {
                Close();
                var ui = _ui != null ? _ui : FindFirstObjectByType<InterviewUI>();
                if (ui) ui.ExitRoom();
            });
        }

        private void OnEnable()
        {
            if (_controller == null) return;
            _controller.EvaluationCompleted += OnCompleted;
            _controller.EvaluationFailed += OnFailed;
            _controller.AnswerStarted += OnAnswerStarted;
        }

        private void OnDisable()
        {
            if (_controller == null) return;
            _controller.EvaluationCompleted -= OnCompleted;
            _controller.EvaluationFailed -= OnFailed;
            _controller.AnswerStarted -= OnAnswerStarted;
        }

        private void OnAnswerStarted(AnswerSession s) => Close();

        private void OnCompleted(InterviewSim.EvaluationResult r)
        {
            DetailResult d = null;
            if (!string.IsNullOrEmpty(r.rawJson))
            {
                try { d = JsonUtility.FromJson<DetailResult>(r.rawJson); } catch { }
            }
            Show($"평가 결과 · {(r.score >= 0 ? r.score + "점" : "")}", d != null ? Format(d, null, true) : r.feedback);
        }

        private void OnFailed(string error) => Show("평가 실패", error);

        /// <summary>[다시 하기]를 다른 진행기(실시간 면접 등)가 처리하고 싶을 때 구독. 구독자가 있으면 기본 동작 대신 호출.</summary>
        public event System.Action RetryOverride;

        /// <summary>평가 결과(EvaluationManager 형식 JSON)를 눈앞에 띄움. qa 를 주면 질문별 페이지로 보여 줌.</summary>
        public void ShowEvaluation(int score, string rawJson, string title = "평가 결과", IReadOnlyList<QaEntry> qa = null)
        {
            DetailResult d = null;
            try { d = JsonUtility.FromJson<DetailResult>(rawJson); } catch { }
            Show($"{title} · {score}점", d != null ? Format(d, qa, true) : rawJson);
        }

        /// <summary>제목과 본문만 띄움.</summary>
        public void ShowMessage(string title, string body) => Show(title, body);

        /// <summary>파일로 남길 평가서(서식 없는 글). qa 를 주면 질문별 타임라인.</summary>
        public static string BuildReport(string title, int score, string rawJson, IReadOnlyList<QaEntry> qa)
        {
            DetailResult d = null;
            try { d = JsonUtility.FromJson<DetailResult>(rawJson); } catch { }
            string body = d != null ? Format(d, qa, false) : rawJson;
            return $"{title} · {score}점\n\n" + body.Replace("<page>", "\n────────────────────\n") + "\n";
        }

        private void Show(string title, string body)
        {
            if (_title) _title.text = title;
            // 페이지 = 전체 요약 1장 + 질문마다 1장. 한 장에 안 들어가면 글자를 줄여서 맞춤
            _pages = (body ?? "").Split(new[] { "<page>" }, System.StringSplitOptions.None);
            if (_body)
            {
                _body.overflowMode = TextOverflowModes.Overflow;
                _body.enableAutoSizing = true;
                _body.fontSizeMax = 27f;
                _body.fontSizeMin = 16f;
            }
            PlaceInFront();
            if (_window) _window.SetActive(true);
            SetPage(0);
        }

        private string[] _pages = { "" };

        public void NextPage() => SetPage(_page + 1);
        public void PrevPage() => SetPage(_page - 1);

        private void SetPage(int page)
        {
            _pageCount = Mathf.Max(1, _pages.Length);
            _page = Mathf.Clamp(page, 0, _pageCount - 1);
            if (_body) _body.text = _pages[_page];
            if (_pageLabel) _pageLabel.text = $"{_page + 1} / {_pageCount}";
        }

        private void PlaceInFront()
        {
            var head = PlayerRig.Instance != null ? PlayerRig.Instance.Head : (Camera.main ? Camera.main.transform : null);
            if (head == null || _window == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = head.position + fwd * _distance + Vector3.down * _below;
            _window.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
        }

        public void Close() { if (_window) _window.SetActive(false); }

        private void Retry()
        {
            Close();
            if (RetryOverride != null) { RetryOverride.Invoke(); return; }
            if (_controller) { _controller.ResetInterview(); _controller.ShowQuestion(); }
        }

        // ───────── 서식 ─────────

        private static readonly (string title, System.Func<DetailResult, string[]> get)[] Sections =
        {
            ("잘한 점", r => r.strengths),
            ("개선할 점", r => r.improvements),
            ("제스처 · 시선", r => r.gestureFeedback),
            ("반복 표현", r => r.repeatedExpressions),
        };

        // "Q3 [..] 내용" / "Q1·Q4·Q8 내용" → 질문 번호들과 나머지
        private static readonly Regex QPrefix = new Regex(@"^\s*(Q\d+(?:\s*[·,/~]\s*Q?\d+)*)\s*[:：]?\s*");

        private static (int[] qs, string rest) SplitQ(string item)
        {
            var m = QPrefix.Match(item);
            if (!m.Success) return (System.Array.Empty<int>(), item.Trim());
            var qs = Regex.Matches(m.Groups[1].Value, @"\d+").Cast<Match>().Select(x => int.Parse(x.Value)).ToArray();
            return (qs, item.Substring(m.Length).Trim());
        }

        private static string Format(DetailResult r, IReadOnlyList<QaEntry> qa, bool rich)
        {
            string B(string s) => rich ? $"<b>{s}</b>" : s;
            string Head(string s) => rich ? $"<b><color=#8EC5FF>{s}</color></b>" : $"[{s}]";
            string Dim(string s) => rich ? $"<color=#B8C2CC>{s}</color>" : s;

            var sb = new StringBuilder();
            sb.Append(B($"논리 {r.logicScore}  ·  명확 {r.clarityScore}  ·  구성 {r.structureScore}  ·  구체 {r.specificityScore}  ·  유창 {r.fluencyScore}"
                + (r.HasGestureScore ? $"  ·  제스처 {r.gestureScore}" : "")));
            sb.Append("\n\n").Append(r.summary).Append('\n');

            bool byQuestion = qa != null && qa.Count > 0;
            // 질문별로 볼 때는 질문 번호가 없는 항목만 첫 페이지(전체)에 둠
            foreach (var (title, get) in Sections)
            {
                var items = (get(r) ?? System.Array.Empty<string>()).Where(i => !string.IsNullOrWhiteSpace(i))
                    .Where(i => !byQuestion || SplitQ(i).qs.Length == 0).ToList();
                if (items.Count == 0) continue;
                sb.Append(byQuestion ? "\n" : "<page>").Append(Head(title)).Append('\n'); // 질문 구분이 없으면 항목마다 한 장
                foreach (var i in items) sb.Append("· ").Append(i.Trim()).Append('\n');
            }
            if (!byQuestion) return sb.ToString().TrimEnd();

            for (int q = 1; q <= qa.Count; q++)
            {
                var e = qa[q - 1];
                sb.Append("<page>");
                sb.Append(Head($"Q{q} · {e.speaker} · {Clock(e.askedAt)}")).Append('\n');
                sb.Append(B(e.question)).Append('\n');
                string answer = string.IsNullOrWhiteSpace(e.answer) ? "(인식 안 됨)" : e.answer.Trim();
                if (rich && answer.Length > 200) answer = answer.Substring(0, 200) + "…";
                sb.Append(Dim("내 답변: " + answer)).Append('\n');
                foreach (var (title, get) in Sections)
                {
                    var items = (get(r) ?? System.Array.Empty<string>()).Select(SplitQ).Where(x => x.qs.Contains(q)).Select(x => x.rest).ToList();
                    if (items.Count == 0) continue;
                    sb.Append('\n').Append(B(title)).Append('\n');
                    foreach (var i in items) sb.Append("· ").Append(i).Append('\n');
                }
            }
            return sb.ToString().TrimEnd();
        }

        private static string Clock(float sec) => $"{(int)(sec / 60):00}:{(int)(sec % 60):00}";
    }
}
