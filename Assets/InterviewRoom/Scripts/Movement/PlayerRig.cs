using UnityEngine;
using UnityEngine.XR;

namespace InterviewSim
{
    /// <summary>
    /// 플레이어 리그 묶음. 헤드셋이 연결되면 Meta XR 리그를, 아니면 PC용 DesktopPlayer를 켠다.
    /// 앉기(이동 잠금), 일어나기, 특정 자리로 옮기기를 두 모드 공통으로 제공한다.
    /// </summary>
    public class PlayerRig : MonoBehaviour
    {
        [Header("VR (Meta XR)")]
        [SerializeField] GameObject xrRig;
        [Tooltip("XR 리그 루트 (OVRCameraRig가 붙은 오브젝트 또는 그 부모)")]
        [SerializeField] Transform xrRoot;
        [Tooltip("CenterEyeAnchor")]
        [SerializeField] Transform xrHead;
        [Tooltip("앉아 있는 동안 끌 이동 관련 오브젝트 (텔레포트, 스틱 이동, 회전 인터랙터)")]
        [SerializeField] GameObject[] xrLocomotion;
        [Tooltip("Meta Interaction SDK의 1인칭 로코모터. 있으면 리그를 직접 옮기지 않고 이동 이벤트로 순간이동한다.")]
        [SerializeField] Oculus.Interaction.Locomotion.FirstPersonLocomotor locomotor;
        [SerializeField] bool floorTrackingOrigin = true;

        [Header("PC 데스크톱 모드")]
        [SerializeField] DesktopPlayer desktop;
        [Tooltip("헤드셋이 없어도 VR 리그를 쓴다 (Meta XR Simulator로 시험할 때)")]
        [SerializeField] bool forceXR;

        public static PlayerRig Instance { get; private set; }
        public bool XRActive { get; private set; }
        public bool Seated { get; private set; }
        public Transform Head => XRActive ? xrHead : (desktop != null ? desktop.Head : null);

        void Awake()
        {
            Instance = this;
            XRActive = forceXR || XRSettings.isDeviceActive;
            if (xrRig) xrRig.SetActive(XRActive);
            if (desktop) desktop.gameObject.SetActive(!XRActive);
        }

        /// <summary>서 있는 자리로 옮긴다 (이동 가능).</summary>
        public void StandAt(CandidateSeat spot)
        {
            Seated = false;
            if (XRActive) MoveXR(spot.FloorPosition, spot.Forward, false);
            else { desktop.Place(spot.FloorPosition, spot.Forward, spot.SeatedEyeHeight); }
            SetLocomotion(true);
        }

        /// <summary>의자에 앉힌다 (이동 잠금).</summary>
        public void SitAt(CandidateSeat seat)
        {
            Seated = true;
            if (XRActive) MoveXR(seat.EyePosition, seat.Forward, true);
            else desktop.Place(seat.FloorPosition, seat.Forward, seat.SeatedEyeHeight);
            SetLocomotion(false);
        }

        void MoveXR(Vector3 position, Vector3 forward, bool eyeLevel)
        {
            var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(forward, Vector3.up).normalized, Vector3.up);
            if (locomotor != null)
            {
                var type = eyeLevel ? Oculus.Interaction.Locomotion.LocomotionEvent.TranslationType.AbsoluteEyeLevel
                                    : Oculus.Interaction.Locomotion.LocomotionEvent.TranslationType.Absolute;
                locomotor.HandleLocomotionEvent(new Oculus.Interaction.Locomotion.LocomotionEvent(0, new Pose(position, rot),
                    type, Oculus.Interaction.Locomotion.LocomotionEvent.RotationType.Absolute));
            }
            else if (xrRoot != null && xrHead != null)
            {
                // 로코모터가 없으면 리그 루트를 직접 맞춘다
                Vector3 headF = Vector3.ProjectOnPlane(xrHead.forward, Vector3.up);
                if (headF.sqrMagnitude > 1e-4f) xrRoot.RotateAround(xrHead.position, Vector3.up, Vector3.SignedAngle(headF, forward, Vector3.up));
                var delta = position - (eyeLevel ? xrHead.position : new Vector3(xrHead.position.x, xrRoot.position.y, xrHead.position.z));
                if (floorTrackingOrigin && eyeLevel) delta.y = 0;
                xrRoot.position += delta;
            }
        }

        /// <summary>제자리에서 일어나 이동을 다시 켠다.</summary>
        public void StandUp()
        {
            Seated = false;
            if (!XRActive && desktop) desktop.ResetEyeHeight();
            SetLocomotion(true);
        }

        public void SetLocomotion(bool on)
        {
            if (desktop) desktop.SetLocomotion(on);
            if (locomotor != null) { if (on) locomotor.EnableMovement(); else locomotor.DisableMovement(); }
            if (xrLocomotion != null) foreach (var g in xrLocomotion) if (g) g.SetActive(on);
        }
    }
}
