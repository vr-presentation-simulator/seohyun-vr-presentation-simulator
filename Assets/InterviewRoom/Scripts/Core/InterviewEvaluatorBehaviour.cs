using System;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 평가 기능의 공통 형태. LLM 평가 코드를 이 클래스로 감싸서 컨트롤러의 evaluator에 연결한다.
    /// PC에서는 MockInterviewEvaluator를 연결해 흐름을 확인한다.
    /// </summary>
    public abstract class InterviewEvaluatorBehaviour : MonoBehaviour
    {
        /// <summary>
        /// 발언, 행동 기록 묶음을 평가한다. onSuccess 또는 onError 중 하나를 한 번만 호출한다.
        /// 백그라운드 스레드에서 호출해도 된다.
        /// </summary>
        public abstract void Evaluate(EvaluationRequest request,
                                      Action<EvaluationResult> onSuccess,
                                      Action<string> onError);
    }
}
