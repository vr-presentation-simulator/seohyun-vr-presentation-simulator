using UnityEngine;
using UnityEngine.Events;

namespace InterviewSim
{
    /// <summary>
    /// 가리키고 누르는 대상 (버튼, 의자, 문 손잡이). 콜라이더가 있어야 한다.
    /// VR은 ControllerRayClicker(트리거), PC 데스크톱 모드는 DesktopPlayer(E 키 또는 마우스 왼쪽)가 Click()을 부른다.
    /// </summary>
    public class ClickTarget : MonoBehaviour
    {
        [Tooltip("가리킬 때 보여 줄 짧은 설명 (예: 앉기, 접수하기)")]
        public string hint = "선택";
        public bool interactable = true;
        [Tooltip("UI 버튼에 붙였다면 그 버튼의 onClick을 대신 누른다")]
        public UnityEngine.UI.Button button;
        public UnityEvent onClick = new UnityEvent();

        public void Click()
        {
            if (!interactable) return;
            if (button != null) { if (button.interactable && button.gameObject.activeInHierarchy) button.onClick.Invoke(); return; }
            onClick.Invoke();
        }
    }
}
