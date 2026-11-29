using System;
using System.IO;
using System.Linq;
using System.Text;
using InterviewSim;
using Oculus.Interaction;
using PresentationSimulator.Llm;
using UnityEngine;
using InterviewResult = InterviewSim.EvaluationResult;
using DetailResult = global::EvaluationResult;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 면접실(InterviewSessionController)의 평가기. 말(발언 타임라인·정량 지표) + 행동 스크립트 + 시선 기록을
    /// EvaluationManager 와 같은 기준으로 LLM에 평가받아, 결과 화면용 점수·피드백으로 바꿔 돌려줌.
    /// 전체 결과(항목별 점수 등)는 세션 폴더의 evaluation.json 에 저장.
    /// </summary>
    public class LlmInterviewEvaluator : InterviewEvaluatorBehaviour
    {
        [Tooltip("평가에 쓸 LLM (ChatGptClient 또는 LlmAgentClient)")]
        [SerializeField, Interface(typeof(ILlmClient))] private UnityEngine.Object llmClient;

        [Tooltip("결과 화면에 항목별로 보여 줄 최대 개수 (전체는 evaluation.json)")]
        [SerializeField, Range(1, 5)] private int maxItemsPerSection = 2;

        [Tooltip("평가 지시문 맨 앞에 붙는 상황 설명. 면접실은 면접 답변용, 발표장은 발표용으로 씬에서 바꿈")]
        [SerializeField, TextArea(3, 6)] private string context =
            "이번 데이터는 발표가 아니라 면접 질문에 대한 지원자의 답변입니다. 아래 기준의 '발표'는 '답변'으로 읽고, " +
            "질문에 맞는 답을 했는지도 논리성과 구체성에 반영하세요. 첫인사나 마무리 인사가 없어도 감점하지 마세요.";

        private ILlmClient Llm => llmClient as ILlmClient;

        public override void Evaluate(EvaluationRequest request, Action<InterviewResult> onSuccess, Action<string> onError)
        {
            Run(request, onSuccess, onError);
        }

        private async void Run(EvaluationRequest request, Action<InterviewResult> onSuccess, Action<string> onError)
        {
            try
            {
                if (Llm == null) { onError("평가용 LLM이 연결되지 않았습니다."); return; }

                // 말 기록: SpeechRecorderAdapter 의 JSON, 아니면(모의 STT 등) 일반 텍스트
                string speech = request.GetPayload(RecordKind.Speech);
                SpeechPayload sp = null;
                if (speech.TrimStart().StartsWith("{"))
                {
                    try { sp = JsonUtility.FromJson<SpeechPayload>(speech); } catch { }
                }
                string timeline = !string.IsNullOrWhiteSpace(sp?.timelineJson) ? sp.timelineJson : (sp?.transcript ?? speech);
                string metrics = sp?.metricsJson;
                if (string.IsNullOrWhiteSpace(timeline)) { onError("발언 기록이 없습니다."); return; }

                string behavior = request.GetPayload(RecordKind.Behavior);
                string gaze = request.GetPayload(RecordKind.Gaze);
                string slides = request.GetPayload(RecordKind.Other);
                bool withSlides = !string.IsNullOrWhiteSpace(slides);
                var deck = withSlides ? FindFirstObjectByType<PresentationSimulator.Presentation.SlideDeck>() : null;
                string pdf = deck != null && File.Exists(deck.PdfPath) && new FileInfo(deck.PdfPath).Length < 20 * 1024 * 1024 ? deck.PdfPath : null;
                bool withGesture = !string.IsNullOrWhiteSpace(behavior);
                bool withGaze = !string.IsNullOrWhiteSpace(gaze);
                bool movement = PlayerRig.Instance != null && PlayerRig.Instance.LocomotionAllowed;
                string posture = string.IsNullOrEmpty(sp?.sessionFolder) ? null
                    : await System.Threading.Tasks.Task.Run(() => PresentationSimulator.Evaluation.PostureAnalyzer.Analyze(Path.Combine(sp.sessionFolder, "hands.csv"), movement));
                if (posture != null) SaveIfPossible(sp?.sessionFolder, "posture.txt", posture);
                var sources = new EvalSources
                {
                    gesture = withGesture, gaze = withGaze, posture = posture != null, slides = withSlides,
                    audio = EvaluationRubric.HasAudio(metrics), movement = movement,
                };

                Debug.Log($"[InterviewEval] 평가 시작 (말{(withGesture ? " + 손 동작" : "")}{(withGaze ? " + 시선" : "")})");
                string input = EvaluationManager.BuildInput(timeline, metrics, behavior, gaze, request.session?.questionText, slides, posture);
                string reply = null;
                if (pdf != null && Llm is ILlmAttachmentClient withFiles)
                {
                    // PDF 첨부를 먼저 시도하고, 안 되면 PDF 없이 다시 보냄
                    try
                    {
                        var withPdf = sources; withPdf.pdf = true;
                        reply = await withFiles.CompleteAsync(EvaluationRubric.BuildInstructions(withPdf, context),
                            input, new[] { pdf });
                        Debug.Log("[InterviewEval] 발표 자료 PDF 첨부해서 평가함");
                    }
                    catch (LlmException e)
                    {
                        Debug.LogWarning("[InterviewEval] PDF 첨부 실패, PDF 없이 다시 평가: " + e.Message);
                    }
                }
                if (reply == null)
                    reply = await Llm.CompleteAsync(EvaluationRubric.BuildInstructions(sources, context), input);

                string json = EvaluationManager.ExtractFirstJson(reply);
                DetailResult r = string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<DetailResult>(json);
                EvaluationRubric.Normalize(r, sources);
                if (!EvaluationManager.IsValid(r))
                {
                    SaveIfPossible(sp?.sessionFolder, "evaluation_raw.txt", reply);
                    onError("평가 결과 형식이 올바르지 않습니다.");
                    return;
                }

                string detailJson = JsonUtility.ToJson(r, true);
                SaveIfPossible(sp?.sessionFolder, "evaluation.json", detailJson);
                Debug.Log("[InterviewEval] 평가 완료, 총점 " + r.TotalScore.ToString("0.0"));

                onSuccess(new InterviewResult
                {
                    score = Mathf.RoundToInt(r.TotalScore),
                    feedback = Format(r),
                    rawJson = detailJson,
                });
            }
            catch (Exception e)
            {
                Debug.LogError("[InterviewEval] " + e.Message);
                onError(e.Message);
            }
        }

        private string Format(DetailResult r)
        {
            var sb = new StringBuilder();
            sb.Append(r.ScoreLine);
            sb.Append("\n\n").Append(r.summary).Append('\n');
            Section(sb, "잘한 점", r.strengths);
            Section(sb, "개선할 점", r.improvements);
            Section(sb, "항목별", r.items.Where(i => i.score >= 1).Select(i => $"{i.name} {i.score}/5 — {i.feedback}").ToArray());
            return sb.ToString().TrimEnd();
        }

        private void Section(StringBuilder sb, string title, string[] items)
        {
            if (items == null || items.Length == 0) return;
            sb.Append("\n[").Append(title).Append("]\n");
            foreach (string item in items.Take(maxItemsPerSection)) sb.Append("· ").Append(item).Append('\n');
        }

        private static void SaveIfPossible(string folder, string file, string content)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            File.WriteAllText(Path.Combine(folder, file), content, Encoding.UTF8);
        }
    }
}
