using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Meta.XR.BuildingBlocks.AIBlocks;

public class TranscriptManager : MonoBehaviour
{
    [SerializeField] private SpeechToTextAgent sttAgent;
    [SerializeField] private SessionManager sessionManager;
    [SerializeField] private ElevenLabsTimestampProvider elevenLabsProvider; // 원본 ElevenLabsProvider 대신 타임스탬프 JSON을 남기는 제공자

    private StringBuilder transcript = new StringBuilder();

    public string Transcript => transcript.ToString();
    public event Action<string> OnTranscriptReady;

    public TranscriptTimestampData TimestampData { get; private set; }
    public SpeechTimeline TimelineData { get; private set; }
    public SpeechMetrics MetricsData { get; private set; }

    public string SpeechTimelineJson { get; private set; }
    public string SpeechMetricsJson { get; private set; }

    [Serializable]
    public class RawWord
    {
        public string text;
        public float start;
        public float end;
        public string type;
        public float logprob;
    }

    [Serializable]
    public class RawTranscript
    {
        public string text;
        public float audio_duration_secs;
        public RawWord[] words;
    }

    [Serializable]
    public class WordTimestamp
    {
        public string text;
        public float start;
        public float end;
        public float logprob;   // 음성 인식 확신(0에 가까울수록 확실). 없으면 0
        public bool measured;   // 녹음에서 크기를 잰 단어인지
        public float db;        // 단어 소리 크기(dBFS, 마이크 기준 상대값)
        public float f0;        // 단어 음높이(Hz), 0이면 못 잼
    }

    [Serializable]
    public class RateWindow
    {
        public float start;
        public float end;
        public float syllablesPerMinute;
    }

    [Serializable]
    public class UnclearWord
    {
        public string text;
        public float time;
    }

    /// <summary>음성적 요소 지표 (말 속도·멈추기·추임새·크기·억양·말끝·발음). VoiceAnalyzer 가 계산.</summary>
    [Serializable]
    public class VocalMetrics
    {
        public bool audioAnalyzed;               // 녹음에서 크기·음높이를 쟀는지 (false면 크기·억양·말끝 지표 없음)
        public int syllableCount;
        public float speakingSeconds;            // 말한 시간 (1초 이상 멈춤·방해·답변 사이 제외)
        public float syllablesPerMinute;         // 말 속도 (분당 음절)
        public float articulationRate;           // 단어를 소리 내는 동안만의 속도 (분당 음절)
        public RateWindow[] rateByWindow;        // 30초 단위 말 속도
        public float fillersPerMinute;           // 분당 추임새(소리 내는 휴지)
        public float meanVolumeDb;
        public float volumeVariationDb;          // 단어별 크기 표준편차
        public int quietWordCount;               // 평균보다 10dB 이상 작은 단어 수
        public int sentenceCount;
        public float sentenceEndDropDb;          // 문장 마지막 단어가 문장 평균보다 작은 정도(평균 dB)
        public int fadingEndingCount;            // 말끝이 6dB 이상 작아진 문장 수
        public float[] fadingEndingTimes;
        public float medianPitchHz;
        public float pitchVariationSemitones;    // 단어별 음높이 표준편차(반음)
        public float sentencePitchRangeSemitones;// 문장 안 음높이 폭 평균(반음)
        public int pitchSentenceCount;
        public int monotoneSentenceCount;        // 음높이 폭 2반음 미만 문장 수
        public int unclearWordCount;             // 음성 인식이 확신하지 못한 단어 수 (발음의 약한 근거)
        public UnclearWord[] unclearWords;
    }

    [Serializable]
    public class TranscriptTimestampData
    {
        public float duration;
        public WordTimestamp[] words;
    }

    [Serializable]
    public class SpeechSegment
    {
        public float start;
        public float end;
        public string text;
    }

    [Serializable]
    public class SpeechTimeline
    {
        public float duration;
        public SpeechSegment[] segments;
    }

    [Serializable]
    public class RepeatedWord
    {
        public string text;
        public int count;
        public float[] timestamps;
    }

    [Serializable]
    public class SpeechPause
    {
        public float start;
        public float end;
        public float duration;
    }

    [Serializable]
    public class SpeechMetrics
    {
        public float duration;
        public int wordCount;
        public float wordsPerMinute;
        public int fillerCount;
        public RepeatedWord[] fillers;
        public RepeatedWord[] repeatedWords;
        public int pauseCount;
        public float totalPauseDuration;
        public float longestPause;
        public SpeechPause[] pauses;
        // 기침 같은 외부 방해 구간(앞뒤 여유 포함). 이 구간에 걸친 멈춤은 pauses 에서 빠지고 excusedPauseCount 로만 셈
        public SpeechPause[] distractions;
        public int excusedPauseCount;
        public int longPauseCount;               // 3초 이상 멈춤
        public VocalMetrics vocal;
    }

    private float recordStartTime; // 녹음 시작 시각(unscaledTime) — 방해 구간을 단어 시간과 맞추는 기준

    private void OnEnable()
    {
        if (sttAgent != null)
            sttAgent.onTranscript.AddListener(ReceiveTranscript);
    }

    private void OnDisable()
    {
        if (sttAgent != null)
            sttAgent.onTranscript.RemoveListener(ReceiveTranscript);
    }

    public void StartRecording()
    {
        if (sttAgent == null || elevenLabsProvider == null || sessionManager == null)
        {
            Debug.LogError("[STT] Inspector 연결 확인");

            if (sessionManager != null)
                sessionManager.FinishSession(false);

            return;
        }

        transcript.Clear();
        TimestampData = null;
        TimelineData = null;
        MetricsData = null;
        SpeechTimelineJson = null;
        SpeechMetricsJson = null;

        elevenLabsProvider.ClearTranscriptJson();
        sttAgent.ClearLastTranscript();
        sttAgent.StartListening();
        recordStartTime = Time.unscaledTime;

        Debug.Log("[Recording] 녹음 시작");
    }

    public void StopRecording()
    {
        sttAgent.StopNow();
        Debug.Log("[Recording] 녹음 종료");
    }

    private void ReceiveTranscript(string text)
    {
        if (sessionManager.State != "Transcribing")
            return;

        if (string.IsNullOrWhiteSpace(text))
        {
            Debug.LogWarning("[STT] 인식된 음성 없음");
            sessionManager.FinishSession(false);
            return;
        }

        try
        {
            transcript.AppendLine(text);

            SaveTranscript();
            SaveTimestamps();

            Debug.Log("[Transcript]\n" + Transcript);
            OnTranscriptReady?.Invoke(Transcript);
        }
        catch (Exception e)
        {
            Debug.LogError("[Transcript Error] " + e.Message);
            sessionManager.FinishSession(false);
        }
    }

    public void SaveTranscript()
    {
        SaveFile("transcript.txt", Transcript);
    }

    public void SaveTimestamps()
    {
        string rawJson = elevenLabsProvider.LastTranscriptJson;

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            Debug.LogWarning("[STT] 타임스탬프 데이터 없음");
            return;
        }

        SaveFile("transcript_raw.json", rawJson);

        RawTranscript raw = JsonUtility.FromJson<RawTranscript>(rawJson);

        if (raw == null || raw.words == null)
        {
            Debug.LogWarning("[STT] 단어 데이터 없음");
            return;
        }

        List<WordTimestamp> words = new List<WordTimestamp>();

        foreach (RawWord word in raw.words)
        {
            if (word == null || word.type != "word" || string.IsNullOrWhiteSpace(word.text))
                continue;

            if (word.start < 0 || word.end < word.start || float.IsNaN(word.start) || float.IsNaN(word.end))
                continue;

            if (float.IsInfinity(word.start) || float.IsInfinity(word.end))
                continue;

            words.Add(new WordTimestamp
            {
                text = word.text,
                start = word.start,
                end = word.end,
                logprob = word.logprob
            });
        }

        words.Sort((a, b) => a.start.CompareTo(b.start));

        // 녹음에서 단어별 크기·음높이 (음성적 요소 평가용)
        try { PresentationSimulator.Evaluation.VoiceAnalyzer.Annotate(elevenLabsProvider.LastAudioWav, words); }
        catch (Exception e) { Debug.LogWarning("[STT] 음성 분석 실패: " + e.Message); }

        float duration = raw.audio_duration_secs;

        if (duration <= 0 && words.Count > 0)
            duration = words[words.Count - 1].end;

        TimestampData = new TranscriptTimestampData
        {
            duration = duration,
            words = words.ToArray()
        };

        SaveFile("transcript_timestamps.json", JsonUtility.ToJson(TimestampData, true));

        TimelineData = BuildTimeline(words, duration);
        SpeechTimelineJson = JsonUtility.ToJson(TimelineData, true);

        SaveFile("speech_timeline.json", SpeechTimelineJson);

        MetricsData = BuildMetrics(words, duration,
            PresentationSimulator.Interview.DistractionLog.Since(recordStartTime, recordStartTime));
        SpeechMetricsJson = JsonUtility.ToJson(MetricsData, true);

        SaveFile("speech_metrics.json", SpeechMetricsJson);
    }

    public static SpeechTimeline BuildTimeline(List<WordTimestamp> words, float duration)
    {
        List<SpeechSegment> segments = new List<SpeechSegment>();
        List<string> sentence = new List<string>();

        float start = 0f;
        float end = 0f;

        foreach (WordTimestamp word in words)
        {
            if (sentence.Count == 0)
                start = word.start;

            sentence.Add(word.text);
            end = word.end;

            string current = word.text.Trim();

            bool isEllipsis = current.EndsWith("...") || current.EndsWith("…");
            bool sentenceEnd = !isEllipsis && (current.EndsWith(".") || current.EndsWith("?") || current.EndsWith("!"));
            bool clauseEnd = current.EndsWith(",") && sentence.Count >= 5;

            if (sentenceEnd || clauseEnd)
            {
                segments.Add(new SpeechSegment
                {
                    start = start,
                    end = end,
                    text = string.Join(" ", sentence)
                });

                sentence.Clear();
            }
        }

        if (sentence.Count > 0)
        {
            segments.Add(new SpeechSegment
            {
                start = start,
                end = end,
                text = string.Join(" ", sentence)
            });
        }

        return new SpeechTimeline
        {
            duration = duration,
            segments = segments.ToArray()
        };
    }

    /// <param name="distractions">기침 등 방해 구간(단어 시간과 같은 기준). 여기에 걸친 멈춤은 멈춤으로 세지 않음.</param>
    /// <param name="spans">말한 구간(실시간 면접의 답변 구간들). 구간 사이는 멈춤으로 세지 않음. null 이면 전체가 한 구간.</param>
    public static SpeechMetrics BuildMetrics(List<WordTimestamp> words, float duration, SpeechPause[] distractions = null, SpeechPause[] spans = null)
    {
        distractions ??= Array.Empty<SpeechPause>();
        int excused = 0;
        Dictionary<string, List<float>> wordCounts = new Dictionary<string, List<float>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, List<float>> fillerCounts = new Dictionary<string, List<float>>();
        List<SpeechPause> pauses = new List<SpeechPause>();

        int fillerCount = 0;
        float totalPause = 0f;
        float longestPause = 0f;

        for (int i = 0; i < words.Count; i++)
        {
            WordTimestamp word = words[i];
            string normalized = NormalizeWord(word.text);

            if (!string.IsNullOrWhiteSpace(normalized))
                AddWordTime(wordCounts, normalized, word.start);

            if (IsFiller(normalized))
            {
                fillerCount++;
                AddWordTime(fillerCounts, normalized, word.start);
            }

            if (i == 0)
                continue;

            WordTimestamp previous = words[i - 1];
            float gap = word.start - previous.end;

            if (spans != null && spans.Length > 0 && !SameSpan(spans, previous.end, word.start))
                continue; // 답변과 답변 사이(질문 듣는 시간)

            if (gap >= 1f && Array.Exists(distractions, d => previous.end < d.end && word.start > d.start))
            {
                excused++;
            }
            else if (gap >= 1f)
            {
                gap = RoundTime(gap);

                pauses.Add(new SpeechPause
                {
                    start = previous.end,
                    end = word.start,
                    duration = gap
                });

                totalPause += gap;
                longestPause = Mathf.Max(longestPause, gap);
            }
        }

        return new SpeechMetrics
        {
            duration = duration,
            wordCount = words.Count,
            wordsPerMinute = duration > 0 ? RoundTime(words.Count / duration * 60f) : 0f,
            fillerCount = fillerCount,
            fillers = ConvertWordCounts(fillerCounts, 1),
            repeatedWords = ConvertWordCounts(wordCounts, 2),
            pauseCount = pauses.Count,
            totalPauseDuration = RoundTime(totalPause),
            longestPause = longestPause,
            pauses = pauses.ToArray(),
            distractions = distractions,
            excusedPauseCount = excused,
            longPauseCount = pauses.Count(p => p.duration >= 3f),
            vocal = PresentationSimulator.Evaluation.VoiceAnalyzer.Summarize(words, fillerCount, spans, distractions)
        };
    }

    private static bool SameSpan(SpeechPause[] spans, float a, float b)
    {
        foreach (var s in spans)
            if (a >= s.start - 0.5f && a <= s.end + 0.5f) return b >= s.start - 0.5f && b <= s.end + 0.5f;
        return false;
    }

    private static string NormalizeWord(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        string normalized = text.Trim();

        normalized = Regex.Replace(normalized, @"^[\p{P}\p{S}]+|[\p{P}\p{S}]+$", "");

        Match match = Regex.Match(normalized, @"^([A-Za-z][A-Za-z0-9-]*)(?:은|는|이|가|을|를|의|에|에서|도|와|과|로|으로|에게|까지|부터|만)?$");

        if (match.Success)
            normalized = match.Groups[1].Value;

        return normalized;
    }

    private static bool IsFiller(string word)
    {
        return word == "어" || word == "음" || word == "으음" || word == "엄";
    }

    private static void AddWordTime(Dictionary<string, List<float>> dictionary, string word, float time)
    {
        if (!dictionary.ContainsKey(word))
            dictionary[word] = new List<float>();

        dictionary[word].Add(time);
    }

    private static RepeatedWord[] ConvertWordCounts(Dictionary<string, List<float>> dictionary, int minimumCount)
    {
        List<RepeatedWord> result = new List<RepeatedWord>();

        foreach (var item in dictionary)
        {
            if (item.Value.Count < minimumCount)
                continue;

            result.Add(new RepeatedWord
            {
                text = item.Key,
                count = item.Value.Count,
                timestamps = item.Value.ToArray()
            });
        }

        result.Sort((a, b) => b.count.CompareTo(a.count));

        return result.ToArray();
    }

    private static float RoundTime(float value)
    {
        return Mathf.Round(value * 100f) / 100f;
    }

    public List<WordTimestamp> GetWordsAtTime(float seconds)
    {
        List<WordTimestamp> result = new List<WordTimestamp>();

        if (TimestampData?.words == null)
            return result;

        foreach (WordTimestamp word in TimestampData.words)
        {
            if (seconds >= word.start && seconds < word.end)
                result.Add(word);
        }

        return result;
    }

    public List<WordTimestamp> GetWordsInRange(float startTime, float endTime)
    {
        List<WordTimestamp> result = new List<WordTimestamp>();

        if (TimestampData?.words == null || endTime <= startTime)
            return result;

        foreach (WordTimestamp word in TimestampData.words)
        {
            if (word.end > startTime && word.start < endTime)
                result.Add(word);
        }

        return result;
    }

    private void SaveFile(string fileName, string content)
    {
        string path = Path.Combine(sessionManager.SessionFolder, fileName);
        File.WriteAllText(path, content, Encoding.UTF8);
        Debug.Log("[Saved] " + path);
    }
}