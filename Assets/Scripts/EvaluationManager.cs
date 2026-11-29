using System;
using System.IO;
using System.Linq;
using System.Text;
using Oculus.Interaction;
using PresentationSimulator.Gesture;
using PresentationSimulator.Llm;
using UnityEngine;

/// <summary>
/// 평가 결과. 항목별 5점 척도(EvaluationRubric) → 요소별 100점 환산 → 요소 평균이 총점.
/// </summary>
[Serializable]
public class EvaluationResult
{
    public EvaluationItem[] items;
    public string summary;
    public string[] strengths;
    public string[] improvements;
    public string[] repeatedExpressions;

    /// <summary>요소(시각/음성/내용) 점수 0~100. 잰 항목이 없으면 -1.</summary>
    public int GroupScore(string group)
    {
        var scored = (items ?? Array.Empty<EvaluationItem>()).Where(i => i != null && i.group == group && i.score >= 1).ToList();
        return scored.Count == 0 ? -1 : Mathf.RoundToInt((float)scored.Average(i => i.score) * 20f);
    }

    public float TotalScore
    {
        get
        {
            var g = EvaluationRubric.Groups.Select(GroupScore).Where(x => x >= 0).ToList();
            return g.Count == 0 ? 0f : (float)g.Average();
        }
    }

    /// <summary>"시각(호감도) 72 · 음성(신뢰도·전달력) 65 · 내용 70"</summary>
    public string ScoreLine => string.Join("  ·  ", EvaluationRubric.Groups.Where(g => GroupScore(g) >= 0)
        .Select(g => $"{EvaluationRubric.GroupLabel(g)} {GroupScore(g)}"));
}

public class EvaluationManager : MonoBehaviour
{
    [SerializeField] private SessionManager sessionManager;
    [SerializeField] private TranscriptManager transcriptManager;

    [Tooltip("평가에 쓸 LLM (ChatGptClient, 또는 기존 LlmAgent를 감싼 LlmAgentClient)")]
    [SerializeField, Interface(typeof(ILlmClient))] private UnityEngine.Object llmClient;

    [Header("손 동작 (비워두면 말만 평가)")]
    [SerializeField] private GestureAnalyzer gestureAnalyzer;
    [Tooltip("행동 스크립트를 최대 몇 초 기다릴지. 넘으면 말만 평가")]
    [SerializeField] private float gestureWaitSec = 120f;

    private bool isEvaluating;

    public EvaluationResult LastResult { get; private set; }

    public event Action<EvaluationResult> OnEvaluationReady;

    private ILlmClient Llm => llmClient as ILlmClient;

    private void OnEnable()
    {
        transcriptManager.OnTranscriptReady += Evaluate;
    }

    private void OnDisable()
    {
        transcriptManager.OnTranscriptReady -= Evaluate;
    }

    private async void Evaluate(string transcript)
    {
        if (isEvaluating || string.IsNullOrWhiteSpace(transcript))
            return;

        isEvaluating = true;
        LastResult = null;

        try
        {
            sessionManager.MarkEvaluating();

            string speechTimeline = transcriptManager.SpeechTimelineJson;
            string speechMetrics = transcriptManager.SpeechMetricsJson;

            if (string.IsNullOrWhiteSpace(speechTimeline))
                speechTimeline = transcript;

            string behaviorScript = null;
            if (gestureAnalyzer != null)
            {
                Debug.Log("[Evaluation] 행동 스크립트 기다리는 중");
                behaviorScript = await gestureAnalyzer.WaitForScriptAsync(gestureWaitSec);
            }

            Debug.Log("[Evaluation] 평가 시작" + (behaviorScript != null ? " (말 + 손 동작)" : " (말만)"));

            bool withGesture = !string.IsNullOrWhiteSpace(behaviorScript);
            var sources = new EvalSources { gesture = withGesture, audio = EvaluationRubric.HasAudio(speechMetrics) };
            string instructions = EvaluationRubric.BuildInstructions(sources);
            string input = BuildInput(speechTimeline, speechMetrics, behaviorScript);

            if (Llm == null)
                throw new InvalidOperationException("평가용 LLM(llmClient)이 연결 안 됨");

            string result = await Llm.CompleteAsync(instructions, input);
            ReceiveResult(result, sources);
        }
        catch (Exception e)
        {
            Debug.LogError("[Evaluation Error] " + e.Message);
        }
        finally
        {
            isEvaluating = false;
            sessionManager.FinishSession(LastResult != null);
        }
    }

    /// <summary>평가 지시문 (예전 호출 형태). 새 코드는 EvaluationRubric.BuildInstructions(EvalSources) 사용.</summary>
    public static string BuildInstructions(bool withGesture, bool withGaze, string context = null, bool withSlides = false, bool withPdf = false)
        => EvaluationRubric.BuildInstructions(new EvalSources { gesture = withGesture, gaze = withGaze, slides = withSlides, pdf = withPdf }, context);

    public static string BuildInput(string speechTimeline, string speechMetrics, string behaviorScript,
        string gaze = null, string question = null, string slides = null, string posture = null)
    {
        string vocal = string.IsNullOrWhiteSpace(speechMetrics) ? null : EvaluationRubric.VocalSummary(speechMetrics);
        if (string.IsNullOrWhiteSpace(speechMetrics))
            speechMetrics = "정량적 분석 데이터 없음";

        var sb = new StringBuilder();
        void Block(string title, string tag, string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return;
            sb.Append('[').Append(title).Append("]\n\n--- BEGIN ").Append(tag).Append(" ---\n").Append(body.Trim())
              .Append("\n--- END ").Append(tag).Append(" ---\n\n");
        }
        if (!string.IsNullOrWhiteSpace(question))
            sb.Append("[질문]\n\n").Append(question).Append("\n\n");
        Block("발언 타임라인", "SPEECH TIMELINE", speechTimeline);
        Block("음성 분석", "VOCAL", vocal);
        Block("정량적 분석 데이터", "SPEECH METRICS", speechMetrics);
        Block("행동 스크립트", "BEHAVIOR SCRIPT", behaviorScript);
        Block("시선 기록", "GAZE", gaze);
        Block("자세 기록", "POSTURE", posture);
        Block("발표 자료 조작", "SLIDES", slides);
        return sb.ToString();
    }

    private void ReceiveResult(string result, EvalSources sources)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(result))
            {
                Debug.LogError("[Evaluation] 빈 응답");
                return;
            }

            SaveFile("evaluation_raw.txt", result);

            string json = ExtractFirstJson(result);

            if (string.IsNullOrWhiteSpace(json))
            {
                Debug.LogError("[Evaluation] JSON을 찾을 수 없습니다.");
                return;
            }

            EvaluationResult evaluation = JsonUtility.FromJson<EvaluationResult>(json);

            EvaluationRubric.Normalize(evaluation, sources);
            if (!IsValid(evaluation))
            {
                Debug.LogError("[Evaluation] 잘못된 평가 결과");
                return;
            }


            string formattedJson = JsonUtility.ToJson(evaluation, true);

            SaveFile("evaluation.json", formattedJson);

            LastResult = evaluation;

            Debug.Log("[Evaluation Result]\n" + formattedJson);
            Debug.Log("[Total Score] " + evaluation.TotalScore);

            OnEvaluationReady?.Invoke(evaluation);
        }
        catch (Exception e)
        {
            Debug.LogError("[JSON Error] " + e.Message);
        }
    }

    public static string ExtractFirstJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        int start = text.IndexOf('{');

        if (start == -1)
            return null;

        int depth = 0;
        bool inString = false;
        bool escaped = false;

        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];

            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (c == '\\')
                    escaped = true;
                else if (c == '"')
                    inString = false;

                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;

                if (depth == 0)
                {
                    string remaining = text.Substring(i + 1).Trim();

                    if (!string.IsNullOrWhiteSpace(remaining) && remaining != "```")
                        Debug.LogWarning("[JSON] 첫 번째 JSON 이후 추가 데이터 발견");

                    return text.Substring(start, i - start + 1);
                }
            }
        }

        return null;
    }

    /// <summary>항목 중 하나 이상 점수가 있고 요약·목록이 있는지 (Normalize 뒤에 부를 것)</summary>
    public static bool IsValid(EvaluationResult result)
    {
        return result != null &&
               result.items != null && result.items.Any(i => i.score >= 1) &&
               !string.IsNullOrWhiteSpace(result.summary) &&
               result.strengths != null &&
               result.improvements != null &&
               result.repeatedExpressions != null;
    }

    private void SaveFile(string fileName, string content)
    {
        string path = Path.Combine(sessionManager.SessionFolder, fileName);
        File.WriteAllText(path, content, Encoding.UTF8);
        Debug.Log("[Saved] " + path);
    }
}
