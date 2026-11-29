using InterviewSim;
using PresentationSimulator.HandRecording;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 양손바닥을 맞대면 답변(발표)을 시작하고, 다시 맞대면 끝냄. 버튼을 누르지 않아도 진행할 수 있게 함.
    /// 대기 상태나 결과를 본 뒤에 맞대면 질문을 띄우고 바로 시작. 분석 중에는 무시.
    /// </summary>
    public class PalmTouchAnswerToggle : MonoBehaviour
    {
        [SerializeField] private HandMotionRecorder _recorder;
        [SerializeField] private InterviewSessionController _controller;

        private void OnEnable() { if (_recorder) _recorder.PalmTouched += OnPalmTouched; }
        private void OnDisable() { if (_recorder) _recorder.PalmTouched -= OnPalmTouched; }

        private void OnPalmTouched()
        {
            switch (_controller.State)
            {
                case InterviewState.Idle:
                case InterviewState.ResultShown:
                case InterviewState.Failed:
                    _controller.ShowQuestion();
                    _controller.StartAnswer();
                    break;
                case InterviewState.QuestionShown:
                    _controller.StartAnswer();
                    break;
                case InterviewState.Answering:
                    _controller.EndAnswer();
                    break;
                default:
                    _recorder.ShowMessage("분석 중입니다…", new Color(0.8f, 0.8f, 0.8f));
                    break;
            }
        }
    }
}
