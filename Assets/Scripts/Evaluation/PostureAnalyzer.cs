using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace PresentationSimulator.Evaluation
{
    /// <summary>
    /// 손 기록(hands.csv)의 헤드셋 위치·방향으로 자세를 잼: 고개를 숙인 시간, 몸 흔들림, 이동.
    /// 논문(이유나·허경호 2008)의 '머리를 들고 바른 자세 → 신뢰, 시선을 아래로·움츠림 → 자신감 없음'을 판단할 근거.
    /// </summary>
    public static class PostureAnalyzer
    {
        /// <param name="spans">이 구간(초, 기록 시작 기준)만 봄. null 이면 전체.</param>
        /// <returns>평가 입력에 넣을 글. 파일이 없거나 읽을 수 없으면 null.</returns>
        public static string Analyze(string csvPath, bool movementAllowed, IList<Vector2> spans = null)
        {
            if (string.IsNullOrEmpty(csvPath) || !File.Exists(csvPath)) return null;
            var t = new List<float>(); var pos = new List<Vector3>(); var fwd = new List<Vector3>();
            using (var fs = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs))
            {
                string header = reader.ReadLine();
                if (header == null) return null;
                var cols = header.Trim('﻿').Split(',');
                int iT = Array.IndexOf(cols, "time"), iPx = Array.IndexOf(cols, "head_px"), iQx = Array.IndexOf(cols, "head_qx");
                if (iT < 0 || iPx < 0 || iQx < 0) return null;
                float last = -1f;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    // 한 줄이 길어서 앞쪽 필요한 칸까지만 자름
                    int need = iQx + 4, comma = -1, count = 0;
                    for (int i = 0; i < line.Length && count < need + 1; i++) if (line[i] == ',') { count++; comma = i; }
                    var f = (count >= need + 1 ? line.Substring(0, comma) : line).Split(',');
                    if (f.Length < need) continue;
                    if (!float.TryParse(f[iT], NumberStyles.Float, CultureInfo.InvariantCulture, out float time) || time - last < 0.1f) continue;
                    if (spans != null && !spans.Any(s => time >= s.x && time <= s.y)) continue;
                    last = time;
                    var p = new Vector3(P(f[iPx]), P(f[iPx + 1]), P(f[iPx + 2]));
                    var q = new Quaternion(P(f[iQx]), P(f[iQx + 1]), P(f[iQx + 2]), P(f[iQx + 3]));
                    if (q.x == 0 && q.y == 0 && q.z == 0 && q.w == 0) continue;
                    t.Add(time); pos.Add(p); fwd.Add(q.normalized * Vector3.forward);
                }
            }
            if (t.Count < 20) return null;

            // 고개 숙임: 정면에서 아래로 25도 넘게 숙인 시간
            var pitch = fwd.Select(v => Mathf.Asin(Mathf.Clamp(-v.y, -1f, 1f)) * Mathf.Rad2Deg).ToList();
            float down = pitch.Count(p => p > 25f) / (float)pitch.Count;
            float medianPitch = pitch.OrderBy(p => p).ElementAt(pitch.Count / 2);
            var downRuns = Runs(t, pitch.Select(p => p > 25f).ToList(), 3f);

            // 이동: 한 번에 0.5m 넘게 바뀌면 순간이동(텔레포트)으로 보고 따로 셈
            float walked = 0f; int teleports = 0;
            for (int i = 1; i < pos.Count; i++)
            {
                var d = pos[i] - pos[i - 1]; d.y = 0f;
                if (d.magnitude > 0.5f) teleports++;
                else walked += d.magnitude;
            }

            // 흔들림: 2초씩 끊어, 거의 제자리(0.3m 이내)인 구간의 좌우·앞뒤 위치 흩어짐 평균
            var sway = new List<float>();
            for (int a = 0; a < t.Count;)
            {
                int b = a;
                while (b < t.Count && t[b] - t[a] < 2f) b++;
                if (b - a >= 5)
                {
                    var seg = pos.GetRange(a, b - a).Select(p => new Vector2(p.x, p.z)).ToList();
                    var c = new Vector2(seg.Average(p => p.x), seg.Average(p => p.y));
                    float maxD = seg.Max(p => (p - c).magnitude);
                    if (maxD < 0.3f) sway.Add(Mathf.Sqrt(seg.Average(p => (p - c).sqrMagnitude)));
                }
                a = b;
            }
            float swayCm = sway.Count > 0 ? sway.Average() * 100f : 0f;

            var heights = pos.Select(p => p.y).OrderBy(h => h).ToList();
            float h10 = heights[heights.Count / 10], h90 = heights[heights.Count * 9 / 10];

            var sb = new StringBuilder();
            sb.AppendLine("# 자세 기록 (헤드셋 위치·방향 기준. 0.1초 간격, 기록 시작 0초)");
            sb.AppendLine($"- 분석 시간 {t[^1] - t[0]:0}초, 표본 {t.Count}개");
            sb.AppendLine($"- 고개를 25도 넘게 숙인 시간 비율 {down * 100f:0}% (평소 고개 각도 중앙값 {medianPitch:0}도, +는 아래)");
            if (downRuns.Count > 0)
                sb.AppendLine("- 3초 넘게 고개를 숙이고 있던 구간: " + string.Join(", ", downRuns.Take(10).Select(r => $"{Clock(r.x)}~{Clock(r.y)}")));
            sb.AppendLine($"- 제자리에 서 있을 때 몸 흔들림(2초 구간 위치 흩어짐 평균) {swayCm:0.0}cm");
            sb.AppendLine($"- 눈높이 범위(하위 10%~상위 10%) {h10 * 100f:0}~{h90 * 100f:0}cm");
            if (movementAllowed)
                sb.AppendLine($"- 걸어서 이동한 거리 {walked:0.0}m, 순간이동 {teleports}번 (이동할 수 있는 방)");
            else
                sb.AppendLine("- 이동할 수 없는 방(자리에 앉거나 서서 진행)이라 이동은 평가하지 않음");
            return sb.ToString().TrimEnd();
        }

        private static List<Vector2> Runs(List<float> t, List<bool> on, float minSeconds)
        {
            var runs = new List<Vector2>();
            int start = -1;
            for (int i = 0; i <= on.Count; i++)
            {
                bool v = i < on.Count && on[i];
                if (v && start < 0) start = i;
                if (!v && start >= 0)
                {
                    float a = t[start], b = t[i - 1];
                    if (b - a >= minSeconds) runs.Add(new Vector2(a, b));
                    start = -1;
                }
            }
            return runs;
        }

        private static float P(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
        private static string Clock(float s) => $"{(int)(s / 60):00}:{s % 60:00.0}";
    }
}
