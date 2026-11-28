using UnityEngine;
using UnityEngine.InputSystem;

namespace InterviewSim
{
    /// <summary>
    /// 헤드셋 없이 PC에서 흐름을 확인하는 키보드 단축키.
    /// 기본값: Q 질문 표시, Space 답변 시작/종료, R 초기화.
    /// </summary>
    public class PcDebugInput : MonoBehaviour
    {
        [SerializeField] InterviewSessionController controller;
        [SerializeField] Key showQuestionKey = Key.Q;
        [SerializeField] Key toggleAnswerKey = Key.Space;
        [SerializeField] Key resetKey = Key.R;

        void Update()
        {
            var keyboard = Keyboard.current;
            if (controller == null || keyboard == null) return;

            if (keyboard[showQuestionKey].wasPressedThisFrame) controller.ShowQuestion();
            if (keyboard[toggleAnswerKey].wasPressedThisFrame) controller.ToggleAnswer();
            if (keyboard[resetKey].wasPressedThisFrame) controller.ResetInterview();
        }
    }
}
