using System.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace InterviewSim
{
    /// <summary>
    /// 경첩(hinge) 기준으로 도는 문. 문짝은 hinge 아래에 두고 hinge의 로컬 Y 회전으로 열린다.
    /// VR에서는 Meta Interaction SDK의 Grabbable + OneGrabRotateTransformer가 hinge를 돌리고,
    /// PC 데스크톱 모드에서는 Toggle()이 애니메이션으로 연다. 어느 쪽이든 각도를 읽어 열림을 판단한다.
    /// </summary>
    public class HingedDoor : MonoBehaviour
    {
        [SerializeField] Transform hinge;
        [Tooltip("완전히 열렸을 때의 각도(도). 부호가 여는 방향이다.")]
        [SerializeField] float openAngle = -95f;
        [Tooltip("이 각도 이상 열리면 Opened 이벤트를 한 번 보낸다.")]
        [SerializeField] float openedThreshold = 35f;
        [SerializeField] float animationSeconds = 0.8f;
        [SerializeField] bool locked;
        [Tooltip("잠그면 꺼지는 잡기 컴포넌트 (Grabbable, GrabInteractable, HandGrabInteractable 등)")]
        [SerializeField] Behaviour[] grabComponents;
        [Tooltip("잠긴 문을 잡거나 열려고 하면 재생할 소리 (선택)")]
        [SerializeField] AudioSource lockedSound;

        public UnityEvent Opened = new UnityEvent();
        public UnityEvent Closed = new UnityEvent();

        Quaternion closedRotation;
        bool isOpen;
        Coroutine anim;

        public bool IsLocked => locked;
        public bool IsOpen => isOpen;
        public float CurrentAngle => hinge == null ? 0f : Mathf.DeltaAngle(0f, (Quaternion.Inverse(closedRotation) * hinge.localRotation).eulerAngles.y);
        public Transform Hinge => hinge;

        void Awake()
        {
            if (hinge == null) hinge = transform;
            closedRotation = hinge.localRotation;
            ApplyLock();
        }

        void Update()
        {
            float a = Mathf.Abs(CurrentAngle);
            if (!isOpen && a >= openedThreshold) { isOpen = true; Opened.Invoke(); }
            else if (isOpen && a < openedThreshold * 0.5f) { isOpen = false; Closed.Invoke(); }
        }

        public void SetLocked(bool value)
        {
            locked = value;
            ApplyLock();
        }

        void ApplyLock()
        {
            if (grabComponents == null) return;
            foreach (var c in grabComponents) if (c != null) c.enabled = !locked;
        }

        /// <summary>데스크톱 모드 E 키, 버튼 등에서 호출. 열려 있으면 닫고 닫혀 있으면 연다.</summary>
        public void Toggle()
        {
            if (locked) { if (lockedSound) lockedSound.Play(); return; }
            AnimateTo(isOpen ? 0f : openAngle);
        }

        public void OpenAnimated() { if (!locked) AnimateTo(openAngle); }
        public void CloseAnimated() => AnimateTo(0f);

        void AnimateTo(float target)
        {
            if (anim != null) StopCoroutine(anim);
            anim = StartCoroutine(Animate(target));
        }

        IEnumerator Animate(float target)
        {
            float start = CurrentAngle;
            for (float t = 0f; t < animationSeconds; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / animationSeconds);
                hinge.localRotation = closedRotation * Quaternion.Euler(0f, Mathf.Lerp(start, target, k), 0f);
                yield return null;
            }
            hinge.localRotation = closedRotation * Quaternion.Euler(0f, target, 0f);
            anim = null;
        }
    }
}
