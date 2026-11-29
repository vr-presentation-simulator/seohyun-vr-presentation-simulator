using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PresentationSimulator.Gesture
{
    /// <summary>HandMotionRecorder 가 남긴 CSV를 HandSample 목록으로 읽음 (다시 분석할 때용).</summary>
    public static class HandCsv
    {
        public static void Load(string path, out List<HandSample> left, out List<HandSample> right)
        {
            left = new List<HandSample>();
            right = new List<HandSample>();
            using var reader = new StreamReader(path, Encoding.UTF8);
            string[] header = reader.ReadLine()?.Split(',') ?? throw new InvalidDataException("빈 CSV");
            var col = new Dictionary<string, int>();
            for (int i = 0; i < header.Length; i++) col[header[i].Trim()] = i;

            // 손바닥 관절은 HandJointId 0 이라 ToString()이 HandStart 로 나오기도 함
            string palm = col.ContainsKey("HandPalm_px") ? "HandPalm" : "HandStart";
            int[] tipCols = Array.ConvertAll(HandTextBuilder.TipNames, n => col[n + "_px"]);
            int palmCol = col[palm + "_px"], headCol = col["head_px"], headQ = col["head_qx"];
            int tCol = col["time"], handCol = col["hand"], trackedCol = col["tracked"];

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                string[] f = line.Split(',');
                var s = new HandSample
                {
                    time = D(f[tCol]),
                    tracked = f[trackedCol] == "1",
                    headPos = V(f, headCol),
                    hqx = D(f[headQ]), hqy = D(f[headQ + 1]), hqz = D(f[headQ + 2]), hqw = D(f[headQ + 3]),
                    palm = V(f, palmCol),
                    tips = Array.ConvertAll(tipCols, c => V(f, c)),
                };
                (f[handCol] == "Left" ? left : right).Add(s);
            }
        }

        private static double D(string s) =>
            string.IsNullOrEmpty(s) ? double.NaN : double.Parse(s, CultureInfo.InvariantCulture);

        private static V3 V(string[] f, int i) => new V3(D(f[i]), D(f[i + 1]), D(f[i + 2]));
    }
}
