using System;
using System.Linq;
using System.Text;
using InterviewSim;
using UnityEngine;

namespace PresentationSimulator.Presentation
{
    /// <summary>
    /// 발표 중 자료 조작(불러오기, 이전·다음 슬라이드)을 시간과 함께 기록해 평가에 넘김.
    /// 평가자(LLM)가 '허공을 누르는 동작'이 슬라이드 넘김이었는지, 발언과 넘김 시점이 맞는지 알 수 있게 함.
    /// </summary>
    public class SlideActionRecorder : AnswerRecorderBehaviour
    {
        [SerializeField] private SlideDeck _deck;

        public override RecordKind Kind => RecordKind.Other;

        private float _start;
        private int _startPage;

        public override void BeginRecording(AnswerSession session)
        {
            _start = Time.unscaledTime;
            _startPage = _deck != null ? _deck.CurrentPage : 0;
        }

        public override void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
        {
            if (_deck == null || _deck.PageCount == 0)
            {
                onComplete(RecorderOutput.Ok(RecorderId, Kind, ""));
                return;
            }
            var sb = new StringBuilder();
            sb.Append($"# 발표 자료 조작 기록 (자료: {System.IO.Path.GetFileName(_deck.PdfPath)}, 전체 {_deck.PageCount}쪽, 시작 시 {_startPage}쪽)\n");
            if (PlayerRig.Instance != null) sb.Append(_deck.DescribeScene(PlayerRig.Instance.Head));
            var events = _deck.Events.Where(e => e.time >= _start).ToList();
            if (events.Count == 0) sb.Append("- 발표 중 슬라이드를 넘기지 않음\n");
            foreach (var e in events)
            {
                float t = e.time - _start;
                int m = (int)(t / 60);
                sb.Append($"{m:00}:{t - m * 60:00.0} | {e.action} → {e.page}/{e.pageCount}쪽\n");
            }
            sb.Append($"- 마지막으로 본 쪽: {_deck.CurrentPage}/{_deck.PageCount}\n");
            onComplete(RecorderOutput.Ok(RecorderId, Kind, sb.ToString()));
        }
    }
}
