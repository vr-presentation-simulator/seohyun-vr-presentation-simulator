using UnityEngine;

namespace InterviewSim
{
    /// <summary>씬이 시작되면 플레이어를 이 의자에 앉힌다 (면접실 씬).</summary>
    public class SeatOnStart : MonoBehaviour
    {
        [SerializeField] CandidateSeat seat;

        void Start()
        {
            if (PlayerRig.Instance != null && seat != null) PlayerRig.Instance.SitAt(seat);
        }
    }
}
