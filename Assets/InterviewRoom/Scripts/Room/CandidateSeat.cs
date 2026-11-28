using UnityEngine;
using UnityEngine.XR;

namespace InterviewSim
{
    /// <summary>
    /// 지원자 착석 기준점. 이 오브젝트의 위치는 "의자 앞쪽 바닥" (엉덩이 아래를 바닥에 투영한 점),
    /// 파란 축(forward)은 면접관을 향한다. 눈높이는 seatedEyeHeight로 따로 둔다.
    /// PC에서는 임시 카메라를 눈 위치에 놓고, XR 통합 시에는 AlignRig로 팀의 XR 리그를 맞춘다.
    /// </summary>
    [DisallowMultipleComponent]
    public class CandidateSeat : MonoBehaviour
    {
        [Tooltip("바닥 기준 눈높이(m). 앉으면 약 1.15~1.25m, 서 있으면 약 1.6m. 팀과 합의한 값으로 설정한다.")]
        [SerializeField, Range(0.9f, 1.8f)] float seatedEyeHeight = 1.2f;

        [Tooltip("PC 카메라를 맞출 때 바라볼 대상 (보통 InterviewerFace). 비우면 정면을 본다.")]
        [SerializeField] Transform lookTarget;

        [Header("PC 미리보기")]
        [SerializeField] Camera pcPreviewCamera;
        [Tooltip("XR 기기가 연결되지 않은 상태로 Play하면 PC 카메라를 눈 위치로 옮긴다.")]
        [SerializeField] bool placePcCameraOnStart = true;

        public float SeatedEyeHeight => seatedEyeHeight;
        public Vector3 FloorPosition => transform.position;
        public Vector3 EyePosition => transform.position + Vector3.up * seatedEyeHeight;

        /// <summary>수평면에 투영한 정면 방향.</summary>
        public Vector3 Forward
        {
            get
            {
                var f = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
            }
        }

        void Start()
        {
            if (placePcCameraOnStart && pcPreviewCamera != null && !XRSettings.isDeviceActive)
            {
                PlaceCamera(pcPreviewCamera.transform);
            }
        }

        /// <summary>카메라를 눈 위치에 두고 lookTarget(없으면 정면)을 보게 한다.</summary>
        public void PlaceCamera(Transform cam)
        {
            Vector3 eye = EyePosition;
            Vector3 dir = lookTarget != null ? lookTarget.position - eye : Forward;
            cam.SetPositionAndRotation(eye, Quaternion.LookRotation(dir.normalized, Vector3.up));
        }

        /// <summary>
        /// XR 리그를 착석 기준점에 맞춘다. 머리(HMD 카메라)의 수평 위치가 기준점 위에, 머리 정면이 기준점 정면에 오도록
        /// 리그 루트를 회전, 이동한다.
        /// </summary>
        /// <param name="rigRoot">XR Origin 루트</param>
        /// <param name="head">HMD를 따라가는 카메라 Transform</param>
        /// <param name="floorTrackingOrigin">
        /// true: Tracking Origin이 Floor (실제 머리 높이를 그대로 쓰고 리그 바닥만 기준점 높이에 맞춤).
        /// false: Device 모드 (머리 높이를 seatedEyeHeight에 맞춤).
        /// </param>
        public void AlignRig(Transform rigRoot, Transform head, bool floorTrackingOrigin)
        {
            Vector3 headForward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (headForward.sqrMagnitude > 1e-4f)
            {
                float yaw = Vector3.SignedAngle(headForward, Forward, Vector3.up);
                rigRoot.RotateAround(head.position, Vector3.up, yaw);
            }

            Vector3 delta = EyePosition - head.position;
            if (floorTrackingOrigin) delta.y = transform.position.y - rigRoot.position.y;
            rigRoot.position += delta;
        }

        [ContextMenu("PC 카메라를 착석 시점으로 옮기기")]
        void PlacePreviewCameraNow()
        {
            if (pcPreviewCamera == null)
            {
                Debug.LogWarning("[CandidateSeat] pcPreviewCamera가 비어 있습니다.");
                return;
            }
#if UNITY_EDITOR
            UnityEditor.Undo.RecordObject(pcPreviewCamera.transform, "Place Preview Camera");
#endif
            PlaceCamera(pcPreviewCamera.transform);
        }

        void OnDrawGizmos()
        {
            Vector3 floor = transform.position;
            Vector3 eye = EyePosition;

            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.9f);
            Gizmos.DrawWireCube(floor + Vector3.up * 0.225f, new Vector3(0.45f, 0.45f, 0.45f)); // 의자 크기 참고용
            Gizmos.DrawLine(floor, eye);
            Gizmos.DrawWireSphere(eye, 0.08f);

            Gizmos.color = Color.blue;
            Gizmos.DrawLine(eye, eye + Forward * 0.6f);

            if (lookTarget != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(eye, lookTarget.position);
            }
        }
    }
}
