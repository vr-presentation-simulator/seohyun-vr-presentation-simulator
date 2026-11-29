using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace PresentationSimulator.Gesture
{
    /// <summary>제스처 구간 하나 (gesture_prompt 의 한 줄).</summary>
    [Serializable]
    public class GestureSegment
    {
        public double start;
        public double end;
        public string actor;
        public string label;
        public string function;
        public string detail;
        public string confidence;
    }

    [Serializable]
    public class GestureChunkResult
    {
        public int chunk;
        public double[] main_range;
        public List<GestureSegment> segments;
    }

    [Serializable]
    public class BehaviorScript
    {
        public string recording;
        public double duration_sec;
        public List<GestureSegment> segments;
    }

    /// <summary>
    /// chunk별 제스처 결과를 하나의 행동 스크립트로 합침.
    /// </summary>
    public static class GestureScriptMerger
    {
        private const double MergeGapSec = 0.4;
        private static readonly Dictionary<string, int> ConfRank = new() { ["낮음"] = 0, ["중간"] = 1, ["높음"] = 2 };
        private static readonly string[] ActorOrder = { "몸", "머리", "양손", "왼손", "오른손" };
        private static readonly HashSet<string> SkipInCounts = new() { "팔 내림", "서기", "앉기", "추적 끊김" };

        /// <summary>
        /// 모델 응답(한 줄에 구간 하나: 시작|끝|주체|동작|역할|확신|설명)을 읽음.
        /// 형식에 안 맞는 줄(제목, 코드블록 표시 등)은 건너뜀. 읽힌 구간이 하나도 없으면 예외.
        /// </summary>
        public static GestureChunkResult ParseChunk(string text, int chunk, double mainStart, double mainEnd)
        {
            var segs = new List<GestureSegment>();
            foreach (string raw in text.Split('\n'))
            {
                string[] f = Array.ConvertAll(raw.Trim().Split('|'), x => x.Trim());
                if (f.Length < 5) continue;
                if (!double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double start) ||
                    !double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double end))
                    continue;

                // 모델이 칸 하나를 빼먹는 경우가 있음: 확신 값(높음/중간/낮음)의 위치로 맞춤
                string function, confidence;
                int detailFrom;
                if (f.Length > 5 && ConfRank.ContainsKey(f[5])) { function = f[4]; confidence = f[5]; detailFrom = 6; }
                else if (ConfRank.ContainsKey(f[4])) { function = "기타"; confidence = f[4]; detailFrom = 5; } // 역할 빠짐
                else { function = f[4]; confidence = "중간"; detailFrom = 5; }                            // 확신 빠짐
                string detail = string.Join(" ", f.Skip(detailFrom).Where(x => x.Length > 0));

                segs.Add(new GestureSegment
                {
                    start = start,
                    end = end,
                    actor = f[2],
                    label = f[3],
                    function = function,
                    confidence = confidence,
                    detail = detail,
                });
            }
            if (segs.Count == 0) throw new FormatException("응답에서 구간 줄을 하나도 못 읽음");
            return new GestureChunkResult { chunk = chunk, main_range = new[] { mainStart, mainEnd }, segments = segs };
        }

        public static BehaviorScript Merge(string recording, IEnumerable<GestureChunkResult> chunks)
        {
            var segs = new List<GestureSegment>();
            double total = 0;
            foreach (var c in chunks)
            {
                double a = c.main_range[0], b = c.main_range[1];
                total = Math.Max(total, b);
                foreach (var s in c.segments)
                {
                    if (s == null || !(a - 0.05 <= s.start && s.start < b + 0.05)) continue; // 본 구간에서 시작한 것만
                    s.function = Regex.Replace(s.function ?? "기타", @"\(.*?\)", "").Trim(); // "신호(녹화 시작·종료)" → "신호"
                    if (s.label == "추적 끊김") s.function = "추적 끊김"; // 비율 계산에서 '기타'와 섞이지 않게
                    segs.Add(s);
                }
            }

            var merged = new List<GestureSegment>();
            foreach (var group in segs.GroupBy(s => s.actor))
            {
                GestureSegment cur = null;
                foreach (var s in group.OrderBy(s => s.start))
                {
                    if (cur != null && s.label == cur.label && s.start <= cur.end + MergeGapSec)
                    {
                        cur.end = Math.Max(cur.end, s.end);
                        if (Rank(s.confidence) < Rank(cur.confidence)) cur.confidence = s.confidence;
                        if (!string.IsNullOrEmpty(s.detail) && !(cur.detail ?? "").Contains(s.detail))
                            cur.detail = ((cur.detail ?? "") + " / " + s.detail).Trim(' ', '/');
                    }
                    else
                    {
                        if (cur != null) merged.Add(cur);
                        cur = s;
                    }
                }
                if (cur != null) merged.Add(cur);
            }
            merged = merged.OrderBy(s => s.start).ThenBy(s => ActorIndex(s.actor)).ToList();
            return new BehaviorScript { recording = recording, duration_sec = total, segments = merged };
        }

        public static string ToJson(BehaviorScript script) => JsonConvert.SerializeObject(script, Formatting.Indented);

        /// <summary>평가 프롬프트에 그대로 붙일 타임라인 + 요약.</summary>
        public static string ToText(BehaviorScript script)
        {
            double total = Math.Max(script.duration_sec, 1e-6);
            var sb = new StringBuilder();
            sb.Append($"# 행동 스크립트: {script.recording} (길이 {script.duration_sec:0.0}초)\n");
            sb.Append("# 형식: 시작~끝 (길이) | 주체 | 동작 | 역할 | 확신 | 설명\n\n## 타임라인\n");
            foreach (var s in script.segments)
                sb.Append($"{T(s.start)}~{T(s.end)} ({s.end - s.start:0.0}s) | {s.actor} | {s.label} | {s.function} | {s.confidence} | {s.detail}\n");

            sb.Append("\n## 요약\n");
            foreach (string hand in new[] { "왼손", "오른손" })
            {
                var acc = Sum(script.segments.Where(s => s.actor == hand || s.actor == "양손"), s => s.function);
                sb.Append($"- {hand} 역할 비율: {Ratio(acc, total)}\n");
            }
            var body = Sum(script.segments.Where(s => s.actor == "몸"), s => s.label);
            if (body.Count > 0) sb.Append($"- 몸 자세 비율: {Ratio(body, total)}\n");

            sb.Append("- 동작별 횟수/총 시간:\n");
            var counted = script.segments.Where(s => !SkipInCounts.Contains(s.label))
                .GroupBy(s => $"{s.label}({s.actor})")
                .Select(g => (key: g.Key, n: g.Count(), dur: g.Sum(s => s.end - s.start)))
                .OrderByDescending(x => x.dur);
            foreach (var x in counted) sb.Append($"    {x.key}: {x.n}회, {x.dur:0.0}초\n");
            return sb.ToString();
        }

        private static Dictionary<string, double> Sum(IEnumerable<GestureSegment> segs, Func<GestureSegment, string> key)
        {
            var d = new Dictionary<string, double>();
            foreach (var s in segs)
            {
                string k = key(s) ?? "기타";
                d[k] = (d.TryGetValue(k, out double v) ? v : 0) + (s.end - s.start);
            }
            return d;
        }

        private static string Ratio(Dictionary<string, double> acc, double total) =>
            string.Join(", ", acc.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value / total * 100:0}%"));

        private static int Rank(string c) => c != null && ConfRank.TryGetValue(c, out int r) ? r : 0;

        private static int ActorIndex(string a)
        {
            int i = Array.IndexOf(ActorOrder, a);
            return i < 0 ? 99 : i;
        }

        private static string T(double sec)
        {
            int m = (int)(sec / 60);
            return $"{m:00}:{sec - m * 60:00.0}";
        }
    }
}
