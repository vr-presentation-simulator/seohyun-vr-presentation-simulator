using System;
using System.Collections;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// STT가 연결되기 전 PC 테스트용 발언 기록. 답변 종료 후 지연 시간을 두고 예시 문장을 돌려준다.
    /// 실제 STT 어댑터가 준비되면 컨트롤러의 recorders에서 이 컴포넌트를 교체한다.
    /// </summary>
    public class MockSpeechRecorder : AnswerRecorderBehaviour
    {
        [SerializeField, TextArea(3, 6)]
        string sampleTranscript = "안녕하세요. 저는 컴퓨터공학을 전공하고 있는 지원자입니다. 팀 프로젝트에서 VR 면접 시뮬레이션을 만들고 있습니다.";
        [Tooltip("STT 변환 시간을 흉내 내는 지연(초).")]
        [SerializeField] float fakeDelaySeconds = 1f;
        [SerializeField] bool simulateFailure;

        public override RecordKind Kind => RecordKind.Speech;

        public override void BeginRecording(AnswerSession session)
        {
            Debug.Log($"[MockSpeech] 녹음 시작 {session.sessionId}");
        }

        public override void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
        {
            StartCoroutine(Finish(onComplete));
        }

        IEnumerator Finish(Action<RecorderOutput> onComplete)
        {
            yield return new WaitForSeconds(fakeDelaySeconds);
            onComplete(simulateFailure
                ? RecorderOutput.Fail(RecorderId, Kind, "모의 STT 실패")
                : RecorderOutput.Ok(RecorderId, Kind, sampleTranscript));
        }
    }
}
