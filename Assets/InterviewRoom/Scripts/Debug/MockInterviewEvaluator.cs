using System;
using System.Collections;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// LLM 평가가 연결되기 전 PC 테스트용 평가. 받은 기록을 요약해 결과 화면에 보여 준다.
    /// 발언 기록과 행동 기록이 한 요청에 함께 들어왔는지 확인하는 용도다.
    /// </summary>
    public class MockInterviewEvaluator : InterviewEvaluatorBehaviour
    {
        [SerializeField] float fakeDelaySeconds = 2f;
        [SerializeField] bool simulateFailure;

        public override void Evaluate(EvaluationRequest request,
                                      Action<EvaluationResult> onSuccess,
                                      Action<string> onError)
        {
            Debug.Log($"[MockEvaluator] 요청 수신\n{JsonUtility.ToJson(request, true)}");
            StartCoroutine(Respond(request, onSuccess, onError));
        }

        IEnumerator Respond(EvaluationRequest request, Action<EvaluationResult> onSuccess, Action<string> onError)
        {
            yield return new WaitForSeconds(fakeDelaySeconds);

            if (simulateFailure)
            {
                onError("모의 평가 실패");
                yield break;
            }

            string transcript = request.GetPayload(RecordKind.Speech);
            onSuccess(new EvaluationResult
            {
                score = 75,
                feedback =
                    "[모의 평가]\n" +
                    $"답변 시간 {request.session.durationSeconds:0.0}초\n" +
                    $"발언 기록 {request.Count(RecordKind.Speech)}건 ({transcript.Length}자)\n" +
                    $"행동 기록 {request.Count(RecordKind.Behavior)}건, 시선 기록 {request.Count(RecordKind.Gaze)}건\n" +
                    "실제 평가 기능을 연결하면 이 자리에 피드백이 표시됩니다.",
                rawJson = JsonUtility.ToJson(request)
            });
        }
    }
}
