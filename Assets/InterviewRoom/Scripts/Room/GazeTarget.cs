using System.Collections.Generic;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 바라보는 대상 기준점. 면접관 얼굴 위치의 InterviewerFace 오브젝트에 붙인다.
    /// 판정은 GazeTracker가 머리 정면 방향과 이 점 사이 각도로 한다 (콜라이더, 레이어 불필요).
    /// 레이캐스트 방식이 필요하면 같은 오브젝트에 SphereCollider를 추가하고 팀이 정한 레이어를 지정한다.
    /// </summary>
    public class GazeTarget : MonoBehaviour
    {
        [Tooltip("기록에 남길 대상 ID. 팀 행동 기록과 같은 이름을 쓴다.")]
        [SerializeField] string targetId = "Interviewer";

        [Tooltip("머리 정면과 이 점 방향의 각도가 이 값 이하이면 바라본 것으로 본다(도).")]
        [SerializeField, Range(1f, 45f)] float angleThreshold = 15f;

        static readonly List<GazeTarget> active = new List<GazeTarget>();
        public static IReadOnlyList<GazeTarget> Active => active;

        public string TargetId => targetId;
        public float AngleThreshold => angleThreshold;

        void OnEnable() => active.Add(this);
        void OnDisable() => active.Remove(this);

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 0.12f);
        }
    }
}
