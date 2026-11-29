using System.Collections.Generic;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 방해 요소(기침 등)가 일어난 시각 기록. 시각은 Time.unscaledTime 기준.
    /// 평가할 때 이 구간 근처의 말 멈춤은 감점하지 않도록 빼는 데 씀.
    /// </summary>
    public static class DistractionLog
    {
        public struct Entry
        {
            public float start, end; // unscaledTime
            public string who, kind;
        }

        private static readonly List<Entry> _entries = new List<Entry>();
        public static IReadOnlyList<Entry> Entries => _entries;

        public static void Add(float start, float end, string who, string kind)
        {
            _entries.Add(new Entry { start = start, end = end, who = who, kind = kind });
            if (_entries.Count > 500) _entries.RemoveRange(0, 100);
        }

        /// <summary>
        /// from 이후 방해 구간을 origin 기준 초로 바꿔 돌려줌.
        /// 방해 직후 다시 말을 이어 가는 시간까지 봐주려고 앞뒤 여유(before/after)를 붙임.
        /// </summary>
        public static TranscriptManager.SpeechPause[] Since(float origin, float from, float before = 0.5f, float after = 2.5f)
        {
            var list = new List<TranscriptManager.SpeechPause>();
            foreach (var e in _entries)
            {
                if (e.end < from) continue;
                float s = Mathf.Max(0f, e.start - origin - before), t = e.end - origin + after;
                list.Add(new TranscriptManager.SpeechPause { start = Round(s), end = Round(t), duration = Round(t - s) });
            }
            return list.ToArray();
        }

        private static float Round(float v) => Mathf.Round(v * 100f) / 100f;
    }
}
