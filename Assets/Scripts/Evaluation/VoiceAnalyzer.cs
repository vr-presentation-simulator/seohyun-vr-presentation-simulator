using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PresentationSimulator.Evaluation
{
    /// <summary>
    /// 음성 인식에 보낸 녹음(WAV)과 단어별 시간으로 음성적 요소를 잼.
    /// 단어마다 소리 크기(dB)와 음높이(Hz)를 붙이고(Annotate), 전체를 말 속도·크기·억양·말끝 지표로 요약(Summarize).
    /// 크기는 헤드셋 마이크 기준 상대값이라 절대 음량이 아니라 '고르기'와 '작아지는 순간'을 보는 데 씀.
    /// </summary>
    public static class VoiceAnalyzer
    {
        private const int TargetRate = 8000;     // 음높이 계산용으로 낮춘 샘플레이트
        private const float MinF0 = 75f, MaxF0 = 400f;

        /// <summary>WAV(16bit PCM)를 읽어 단어마다 db·f0 를 채움. 단어 시간은 이 녹음 기준이어야 함.</summary>
        public static void Annotate(byte[] wav, IList<TranscriptManager.WordTimestamp> words)
        {
            if (wav == null || words == null || words.Count == 0) return;
            if (!TryReadWav(wav, out float[] samples, out int rate)) return;

            // 8kHz 로 낮춤 (구간 평균) → 계산량 줄임
            int factor = Mathf.Max(1, Mathf.RoundToInt(rate / (float)TargetRate));
            int n = samples.Length / factor;
            var x = new float[n];
            for (int i = 0; i < n; i++)
            {
                float s = 0f;
                for (int k = 0; k < factor; k++) s += samples[i * factor + k];
                x[i] = s / factor;
            }
            int sr = rate / factor;
            int frame = Mathf.RoundToInt(sr * 0.04f), hop = Mathf.RoundToInt(sr * 0.02f);
            int minLag = Mathf.FloorToInt(sr / MaxF0), maxLag = Mathf.CeilToInt(sr / MinF0);
            var f0s = new List<float>();

            foreach (var w in words)
            {
                int a = Mathf.Clamp(Mathf.FloorToInt(w.start * sr), 0, n), b = Mathf.Clamp(Mathf.CeilToInt(w.end * sr), 0, n);
                if (b - a < frame) { w.measured = false; continue; }
                double sum = 0;
                for (int i = a; i < b; i++) sum += x[i] * x[i];
                float rms = (float)Math.Sqrt(sum / (b - a));
                w.db = Round1(20f * Mathf.Log10(Mathf.Max(rms, 1e-6f)));
                w.measured = true;

                // 단어 안의 프레임마다 자기상관으로 음높이 추정, 중앙값을 그 단어의 음높이로
                f0s.Clear();
                for (int s = a; s + frame + maxLag < n && s + frame <= b; s += hop)
                {
                    float f = FramePitch(x, s, frame, minLag, maxLag, sr, rms);
                    if (f > 0f) f0s.Add(f);
                }
                if (f0s.Count >= 2)
                {
                    f0s.Sort();
                    w.f0 = Round1(f0s[f0s.Count / 2]);
                }
            }
        }

        private static float FramePitch(float[] x, int s, int frame, int minLag, int maxLag, int sr, float wordRms)
        {
            double e0 = 0;
            for (int i = 0; i < frame; i++) e0 += x[s + i] * x[s + i];
            float frameRms = (float)Math.Sqrt(e0 / frame);
            if (frameRms < wordRms * 0.5f) return 0f; // 단어 안에서도 조용한 부분(자음·숨)은 건너뜀

            var nacf = new double[maxLag + 1];
            double best = 0;
            for (int lag = minLag; lag <= maxLag; lag++)
            {
                double c = 0, e1 = 0;
                for (int i = 0; i < frame; i++) { c += x[s + i] * x[s + i + lag]; e1 += x[s + i + lag] * x[s + i + lag]; }
                nacf[lag] = c / Math.Sqrt(e0 * e1 + 1e-12);
                if (nacf[lag] > best) best = nacf[lag];
            }
            if (best < 0.6) return 0f;
            // 한 옥타브 아래(주기 두 배)로 잘못 잡지 않도록, 최고값의 90% 이상인 첫 봉우리를 고름
            for (int lag = minLag + 1; lag < maxLag; lag++)
            {
                if (nacf[lag] >= best * 0.9 && nacf[lag] >= nacf[lag - 1] && nacf[lag] >= nacf[lag + 1])
                    return sr / (float)lag;
            }
            return 0f;
        }

        // ───────── 요약 ─────────

        /// <param name="spans">말한 구간들(답변 구간). 구간 사이(질문 듣는 시간)는 멈춤으로 치지 않음. null 이면 전체가 한 구간.</param>
        /// <param name="excused">기침 같은 방해 구간. 여기에 걸친 멈춤은 말한 시간에서도 뺌.</param>
        public static TranscriptManager.VocalMetrics Summarize(List<TranscriptManager.WordTimestamp> words, int fillerCount,
            TranscriptManager.SpeechPause[] spans, TranscriptManager.SpeechPause[] excused)
        {
            var m = new TranscriptManager.VocalMetrics();
            if (words == null || words.Count == 0) return m;
            excused ??= Array.Empty<TranscriptManager.SpeechPause>();
            int SpanOf(float t)
            {
                if (spans == null || spans.Length == 0) return 0;
                for (int i = 0; i < spans.Length; i++) if (t >= spans[i].start - 0.5f && t <= spans[i].end + 0.5f) return i;
                return -1;
            }

            // 말 속도: 음절 ÷ 말한 시간(단어 소리 + 1초 미만 짧은 쉼). 긴 멈춤·방해·답변 사이는 뺌
            float speaking = 0f, voicedTime = 0f;
            int syll = 0;
            var perWordSpeak = new float[words.Count];
            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i];
                int s = Syllables(w.text);
                syll += s;
                float d = Mathf.Max(0f, w.end - w.start);
                voicedTime += d;
                float add = d;
                if (i > 0 && SpanOf(words[i - 1].end) == SpanOf(w.start))
                {
                    float gap = w.start - words[i - 1].end;
                    bool hit = Array.Exists(excused, e => words[i - 1].end < e.end && w.start > e.start);
                    if (gap > 0f && gap < 1f && !hit) add += gap;
                }
                perWordSpeak[i] = add;
                speaking += add;
            }
            m.syllableCount = syll;
            m.speakingSeconds = Round1(speaking);
            m.syllablesPerMinute = speaking > 0 ? Mathf.Round(syll / speaking * 60f) : 0f;
            m.articulationRate = voicedTime > 0 ? Mathf.Round(syll / voicedTime * 60f) : 0f;
            m.fillersPerMinute = speaking > 0 ? Round1(fillerCount / (speaking / 60f)) : 0f;

            // 30초 단위 말 속도 (빨라지거나 느려지는 구간 찾기)
            var windows = new List<TranscriptManager.RateWindow>();
            float t0 = words[0].start, tEnd = words[^1].end;
            for (float ws = t0; ws < tEnd; ws += 30f)
            {
                int ws_s = 0; float ws_t = 0f;
                for (int i = 0; i < words.Count; i++)
                    if (words[i].start >= ws && words[i].start < ws + 30f) { ws_s += Syllables(words[i].text); ws_t += perWordSpeak[i]; }
                if (ws_t >= 5f)
                    windows.Add(new TranscriptManager.RateWindow { start = Round1(ws), end = Round1(Mathf.Min(ws + 30f, tEnd)), syllablesPerMinute = Mathf.Round(ws_s / ws_t * 60f) });
            }
            m.rateByWindow = windows.ToArray();

            // 발음 명확성의 약한 근거: 음성 인식이 확신하지 못한 단어
            var unclear = words.Where(w => w.logprob < -1.0f).ToList();
            m.unclearWordCount = unclear.Count;
            m.unclearWords = unclear.Take(15).Select(w => new TranscriptManager.UnclearWord { text = w.text, time = Round1(w.start) }).ToArray();

            var measured = words.Where(w => w.measured).ToList();
            m.audioAnalyzed = measured.Count >= 5;
            if (!m.audioAnalyzed) return m;

            // 크기
            float meanDb = measured.Average(w => w.db);
            m.meanVolumeDb = Round1(meanDb);
            m.volumeVariationDb = Round1(Std(measured.Select(w => w.db)));
            var quiet = measured.Where(w => w.db < meanDb - 10f).ToList();
            m.quietWordCount = quiet.Count;

            // 문장 나누기: 문장부호로 끝나거나 다음 단어까지 0.8초 이상 쉬면 문장 끝
            var sentences = new List<List<TranscriptManager.WordTimestamp>>();
            var cur = new List<TranscriptManager.WordTimestamp>();
            for (int i = 0; i < words.Count; i++)
            {
                cur.Add(words[i]);
                bool end = i == words.Count - 1
                           || words[i].text.TrimEnd().EndsWith(".") || words[i].text.TrimEnd().EndsWith("?") || words[i].text.TrimEnd().EndsWith("!")
                           || words[i + 1].start - words[i].end >= 0.8f;
                if (end) { sentences.Add(cur); cur = new List<TranscriptManager.WordTimestamp>(); }
            }

            // 말끝 처리: 문장 마지막 단어가 그 문장 평균보다 얼마나 작은지
            var drops = new List<float>();
            var fading = new List<float>();
            int monotone = 0, pitchSentences = 0;
            var ranges = new List<float>();
            foreach (var s in sentences)
            {
                var ms = s.Where(w => w.measured).ToList();
                if (ms.Count >= 3 && s[^1].measured)
                {
                    float avgDb = ms.Take(ms.Count - 1).Average(w => w.db);
                    float drop = avgDb - s[^1].db;
                    drops.Add(drop);
                    if (drop >= 6f) fading.Add(Round1(s[^1].start));
                }
                var ps = s.Where(w => w.f0 > 0f).Select(w => Semitones(w.f0)).ToList();
                if (ps.Count >= 4)
                {
                    pitchSentences++;
                    float range = ps.Max() - ps.Min();
                    ranges.Add(range);
                    if (range < 2f) monotone++;
                }
            }
            m.sentenceCount = sentences.Count;
            m.sentenceEndDropDb = drops.Count > 0 ? Round1(drops.Average()) : 0f;
            m.fadingEndingCount = fading.Count;
            m.fadingEndingTimes = fading.Take(20).ToArray();

            // 억양·높낮이
            var pitched = measured.Where(w => w.f0 > 0f).ToList();
            if (pitched.Count >= 5)
            {
                var hz = pitched.Select(w => w.f0).OrderBy(v => v).ToList();
                m.medianPitchHz = Mathf.Round(hz[hz.Count / 2]);
                m.pitchVariationSemitones = Round1(Std(pitched.Select(w => Semitones(w.f0))));
                m.sentencePitchRangeSemitones = ranges.Count > 0 ? Round1(ranges.Average()) : 0f;
                m.monotoneSentenceCount = monotone;
                m.pitchSentenceCount = pitchSentences;
            }
            return m;
        }

        /// <summary>한국어 음절 수 (한글 글자 수 + 숫자 + 영어 모음 덩어리 대략)</summary>
        public static int Syllables(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int n = 0; bool inVowel = false;
            foreach (char c in text)
            {
                if (c >= 0xAC00 && c <= 0xD7A3) { n++; inVowel = false; }
                else if (char.IsDigit(c)) { n++; inVowel = false; }
                else if ("aeiouyAEIOUY".IndexOf(c) >= 0) { if (!inVowel) n++; inVowel = true; }
                else inVowel = false;
            }
            return n;
        }

        private static float Semitones(float hz) => 12f * Mathf.Log(hz / 100f, 2f);

        private static float Std(IEnumerable<float> values)
        {
            var v = values.ToList();
            if (v.Count < 2) return 0f;
            float mean = v.Average();
            return Mathf.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Count - 1));
        }

        private static float Round1(float v) => Mathf.Round(v * 10f) / 10f;

        /// <summary>16bit PCM WAV → 모노 float</summary>
        public static bool TryReadWav(byte[] wav, out float[] samples, out int rate)
        {
            samples = null; rate = 0;
            if (wav.Length < 44 || wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F') return false;
            int channels = 1, bits = 16, pos = 12;
            while (pos + 8 <= wav.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
                int size = BitConverter.ToInt32(wav, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    channels = BitConverter.ToInt16(wav, body + 2);
                    rate = BitConverter.ToInt32(wav, body + 4);
                    bits = BitConverter.ToInt16(wav, body + 14);
                }
                else if (id == "data")
                {
                    if (bits != 16 || rate <= 0 || channels <= 0) return false;
                    int len = Mathf.Min(size, wav.Length - body);
                    int frames = len / (2 * channels);
                    samples = new float[frames];
                    for (int i = 0; i < frames; i++)
                    {
                        float s = 0f;
                        for (int c = 0; c < channels; c++) s += BitConverter.ToInt16(wav, body + (i * channels + c) * 2) / 32768f;
                        samples[i] = s / channels;
                    }
                    return true;
                }
                pos = body + size + (size & 1);
            }
            return false;
        }
    }
}
