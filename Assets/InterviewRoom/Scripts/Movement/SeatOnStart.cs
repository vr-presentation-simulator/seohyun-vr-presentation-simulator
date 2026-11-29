using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 씬이 시작되면 플레이어를 지원자 자리로 옮긴다 (면접실 씬).
    /// 기본은 의자 앞에 서서 시작 (면접은 서서 인사부터 하므로). 이후 자유롭게 움직이고, 실제로 앉으면 그대로 반영된다.
    /// </summary>
    public class SeatOnStart : MonoBehaviour
    {
        [SerializeField] CandidateSeat seat;
        [Tooltip("켜면 의자에 앉히지 않고 의자 앞에 서서 시작 (이동 가능)")]
        [SerializeField] bool standOnStart = true;
        [Tooltip("서서 시작한 뒤 스틱 이동·텔레포트를 허용할지. 끄면 제자리에서만 (몸을 숙이거나 앉는 실제 움직임은 그대로)")]
        [SerializeField] bool allowLocomotion = false;
        [Tooltip("서서 시작할 때 의자 기준점에서 면접관 쪽으로 떨어진 거리(m)")]
        [SerializeField] float standDistance = 0.6f;

        System.Collections.IEnumerator Start()
        {
            if (PlayerRig.Instance == null || seat == null) yield break;

            // 씬 첫 프레임에는 헤드셋 위치값이 아직 없어서, 그 상태로 옮기면 값이 들어오는 순간 머리 위치만큼 밀린다.
            // 머리 추적값이 들어올 때까지(최대 3초) 기다린 뒤 옮긴다.
            var head = PlayerRig.Instance.Head;
            for (float t = 0f; t < 3f && head != null && head.localPosition.y < 0.3f; t += Time.unscaledDeltaTime) yield return null;
            yield return null;

            if (standOnStart)
            {
                PlayerRig.Instance.StandAt(seat.FloorPosition + seat.Forward * standDistance, seat.Forward);
                if (!allowLocomotion) PlayerRig.Instance.SetLocomotion(false); // 면접 중 책상 위로 올라가는 등 방지
            }
            else PlayerRig.Instance.SitAt(seat);
        }
    }
}
