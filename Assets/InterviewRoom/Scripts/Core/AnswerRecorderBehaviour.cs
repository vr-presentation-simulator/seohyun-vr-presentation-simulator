using System;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 답변 세션 동안 무언가를 기록하는 기능의 공통 형태.
    /// STT 녹음, 행동 기록, 시선 기록이 이 클래스를 상속하거나, 기존 코드를 감싸는 어댑터를 만든다.
    /// InterviewSessionController의 recorders 목록에 넣으면 답변 시작, 종료에 맞춰 호출된다.
    /// </summary>
    public abstract class AnswerRecorderBehaviour : MonoBehaviour
    {
        [Tooltip("평가 요청에 들어갈 기록 이름. 비우면 클래스 이름을 쓴다.")]
        [SerializeField] string recorderId;

        public string RecorderId => string.IsNullOrEmpty(recorderId) ? GetType().Name : recorderId;

        public abstract RecordKind Kind { get; }

        /// <summary>답변 시작. 같은 session.sessionId로 기록을 시작한다.</summary>
        public abstract void BeginRecording(AnswerSession session);

        /// <summary>
        /// 답변 종료. 기록을 마무리한 뒤 onComplete를 정확히 한 번 호출한다.
        /// STT 변환처럼 오래 걸리는 작업은 끝난 뒤에 호출하면 된다.
        /// 백그라운드 스레드에서 호출해도 컨트롤러가 메인 스레드로 옮겨 처리한다.
        /// </summary>
        public abstract void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete);

        /// <summary>답변 중 초기화했을 때 호출된다. 결과를 돌려줄 필요 없다.</summary>
        public virtual void CancelRecording(AnswerSession session) { }
    }
}
