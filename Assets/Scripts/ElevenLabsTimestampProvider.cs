using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Meta.XR.BuildingBlocks.AIBlocks;
using UnityEngine;

/// <summary>
/// ElevenLabs 음성 인식 제공자. Meta 원본 ElevenLabsProvider 와 같지만, 단어별 타임스탬프가 담긴
/// 원본 응답 JSON(LastTranscriptJson)을 남겨 TranscriptManager 가 발언 타임라인을 만들 수 있게 함.
/// SpeechToTextAgent 의 Provider Asset 에 이 에셋을 넣어서 사용.
/// API 키는 환경 변수 ELEVENLABS_API_KEY 를 먼저 쓰고, 없으면 에셋의 apiKey (에셋을 git에 올릴 땐 비워둘 것).
/// </summary>
[CreateAssetMenu(menuName = "Presentation Simulator/ElevenLabs Timestamp STT Provider")]
public sealed class ElevenLabsTimestampProvider : AIProviderBase, ISpeechToTextTask
{
    [SerializeField, Tooltip("비워두면 환경 변수 ELEVENLABS_API_KEY 사용")]
    private string apiKey = "";

    [SerializeField] private string endpoint = "https://api.elevenlabs.io";

    [SerializeField, Tooltip("음성 인식 모델 (예: scribe_v1)")]
    private string model = "scribe_v1";

    [SerializeField, Tooltip("언어 코드 (예: ko). 비우면 자동 감지")]
    private string sttLanguage = "ko";

    private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>마지막 인식의 원본 응답 JSON (text, words[{text,start,end,type}], audio_duration_secs 등).</summary>
    public string LastTranscriptJson { get; private set; }

    /// <summary>마지막으로 인식한 녹음(WAV). 단어 시간과 같은 기준이라 목소리 크기·억양 분석에 씀.</summary>
    public byte[] LastAudioWav { get; private set; }

    public void ClearTranscriptJson() { LastTranscriptJson = null; LastAudioWav = null; }

    protected override InferenceType DefaultSupportedTypes => InferenceType.Cloud;

    [Serializable] private class TranscriptResponse { public string text; }

    public async Task<string> TranscribeAsync(byte[] audioBytes, string language = null, CancellationToken ct = default)
    {
        // SpeechToTextAgent 는 예외를 조용히 버리므로, 여기서 던지면 세션이 영원히 'Transcribing'에 멈춤.
        // 모든 실패는 오류 로그 + 빈 문자열로 돌려줌 → TranscriptManager 가 '인식된 음성 없음'으로 세션을 끝냄.
        if (audioBytes == null || audioBytes.Length == 0)
        {
            Debug.LogError("[STT] 음성 인식 실패: 오디오가 비어 있음");
            return string.Empty;
        }

        string key = Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) key = apiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            Debug.LogError("[STT] 음성 인식 실패: API 키가 없음 (환경 변수 ELEVENLABS_API_KEY 또는 에셋의 Api Key)");
            return string.Empty;
        }

        // 업로드 데이터는 요청(req)이 정리함. 따로 using 하면 Unity(Mono)에서 두 번 정리하다 NullReferenceException 남.
        var form = new MultipartFormDataContent
        {
            { new StringContent(model), "model_id" },
            { new StringContent("word"), "timestamps_granularity" },
        };
        string lang = string.IsNullOrEmpty(language) ? sttLanguage : language;
        if (!string.IsNullOrEmpty(lang)) form.Add(new StringContent(lang), "language_code");
        var file = new ByteArrayContent(audioBytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "clip.wav");

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint.TrimEnd('/') + "/v1/speech-to-text") { Content = form };
            req.Headers.Add("xi-api-key", key);
            using var resp = await Http.SendAsync(req, ct);
            string json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                throw new Exception($"ElevenLabs STT 실패 ({(int)resp.StatusCode}): {json}");

            LastTranscriptJson = json;
            LastAudioWav = audioBytes;
            Debug.Log($"[STT] 음성 인식 완료 ({audioBytes.Length / 32000f:0.0}초 분량)");
            return JsonUtility.FromJson<TranscriptResponse>(json)?.text ?? string.Empty;
        }
        catch (Exception e)
        {
            // SpeechToTextAgent 는 예외를 조용히 버려서 세션이 'Transcribing'에서 멈춤.
            // 오류를 남기고 빈 문자열을 돌려주면 TranscriptManager 가 '인식된 음성 없음'으로 세션을 끝냄.
            Debug.LogError("[STT] 음성 인식 실패: " + e.Message);
            LastTranscriptJson = null;
            return string.Empty;
        }
    }

    // ───────── 음성 합성 (면접관 목소리) ─────────

    [Header("음성 합성 (TTS)")]
    [SerializeField, Tooltip("음성 합성 모델. eleven_flash_v2_5 는 빠르고 한국어 지원")]
    private string ttsModel = "eleven_flash_v2_5";
    [SerializeField, Tooltip("목소리 ID를 따로 주지 않을 때 쓰는 기본 목소리")]
    private string defaultVoiceId = "pNInz6obpgDQGcFmaJgB";

    private const int TtsSampleRate = 22050;

    /// <summary>
    /// 문장을 음성으로 합성해 AudioClip 으로 돌려줌 (메인 스레드에서 호출). 실패하면 null.
    /// ElevenLabs PCM(16bit, 22.05kHz, 모노)으로 받아서 바로 AudioClip 으로 만듦.
    /// </summary>
    public async Task<AudioClip> SynthesizeAsync(string text, string voiceId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string key = Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) key = apiKey;
        if (string.IsNullOrWhiteSpace(key)) { Debug.LogError("[TTS] API 키가 없음"); return null; }

        string voice = string.IsNullOrWhiteSpace(voiceId) ? defaultVoiceId : voiceId;
        string url = $"{endpoint.TrimEnd('/')}/v1/text-to-speech/{voice}?output_format=pcm_{TtsSampleRate}";
        string body = JsonUtility.ToJson(new TtsRequest { text = text, model_id = ttsModel, language_code = "ko" });
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            };
            req.Headers.Add("xi-api-key", key);
            using var resp = await Http.SendAsync(req, ct);
            byte[] pcm = await resp.Content.ReadAsByteArrayAsync();
            if (!resp.IsSuccessStatusCode)
            {
                Debug.LogError($"[TTS] 음성 합성 실패 ({(int)resp.StatusCode}): {System.Text.Encoding.UTF8.GetString(pcm)}");
                return null;
            }
            int n = pcm.Length / 2;
            var samples = new float[n];
            for (int i = 0; i < n; i++) samples[i] = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8)) / 32768f;
            var clip = AudioClip.Create("tts", n, 1, TtsSampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
        catch (Exception e)
        {
            Debug.LogError("[TTS] 음성 합성 실패: " + e.Message);
            return null;
        }
    }

    [Serializable] private class TtsRequest { public string text; public string model_id; public string language_code; }
}
