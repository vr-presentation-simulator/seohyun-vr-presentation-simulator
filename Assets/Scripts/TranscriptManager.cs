using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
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
    }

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
                end = word.end
            });
        }

        words.Sort((a, b) => a.start.CompareTo(b.start));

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

        MetricsData = BuildMetrics(words, duration);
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

    public static SpeechMetrics BuildMetrics(List<WordTimestamp> words, float duration)
    {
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

            if (gap >= 1f)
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
            pauses = pauses.ToArray()
        };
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