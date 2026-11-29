using System.Collections.Generic;
using InterviewSim;
using Oculus.Interaction.Locomotion;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 헤드셋이 처음 잡힐 때 실제 눈높이를 재서, 게임 속 서 있는 눈높이를 평균 성인 기준(158cm)으로 맞춤.
    /// 키가 크거나 작아도, 앉아서 플레이해도 같은 높이로 보이게 함. (Link 바닥 높이가 틀어진 경우도 보정)
    /// FirstPersonLocomotor.HeightOffset 으로 적용하므로 숙이기·앉기 같은 실제 움직임은 그대로 반영됨.
    /// 의자에 앉은 상태(면접실)는 PlayerRig 가 눈높이를 따로 맞추므로 영향 없음.
    /// </summary>
    public class EyeHeightCalibrator : MonoBehaviour
    {
        [SerializeField] private FirstPersonLocomotor _locomotor;
        [Tooltip("비우면 씬의 OVRCameraRig 에서 찾음")]
        [SerializeField] private OVRCameraRig _cameraRig;

        [Tooltip("게임 속 서 있는 눈높이(m). 평균 성인 키 약 168cm의 94%")]
        [SerializeField] private float _targetEyeHeight = 1.58f;
        [Tooltip("이 시간(초) 동안의 눈높이 중앙값으로 보정")]
        [SerializeField] private float _sampleSeconds = 1f;
        [Tooltip("보정값 최대 크기(m)")]
        [SerializeField] private float _maxOffset = 0.8f;

        public float AppliedOffset { get; private set; }

        /// <summary>이번 실행에서 한 번이라도 보정했는지. 씬이 바뀌어도 같은 값을 이어 씀 (면접실에 앉은 채로 들어가도 기준 유지).</summary>
        public static bool IsCalibrated { get; private set; }
        private static float s_sessionOffset;

        private readonly List<float> _samples = new List<float>();
        private float _sampleUntil = -1f;
        private bool _done;

        private void Awake()
        {
            if (_cameraRig == null) _cameraRig = GetComponentInChildren<OVRCameraRig>(true);
            if (_cameraRig == null) _cameraRig = FindFirstObjectByType<OVRCameraRig>();
        }

        private void Start()
        {
            if (IsCalibrated && _locomotor != null)
            {
                AppliedOffset = s_sessionOffset;
                _locomotor.HeightOffset = s_sessionOffset;
                _done = true;
            }
        }

        // 헤드셋을 쓸 때마다 다시 잼 (벗어 둔 상태의 높이로 보정되지 않게)
        private void OnEnable() => OVRManager.HMDMounted += Recalibrate;
        private void OnDisable() => OVRManager.HMDMounted -= Recalibrate;

        /// <summary>다시 재기 (예: 다른 사람이 헤드셋을 썼을 때).</summary>
        [ContextMenu("눈높이 다시 보정")]
        public void Recalibrate()
        {
            _done = false;
            _samples.Clear();
            _sampleUntil = -1f;
        }

        private void Update()
        {
            if (_done || _locomotor == null || _cameraRig == null) return;
            if (PlayerRig.Instance != null && PlayerRig.Instance.Seated) return;
            if (!OVRManager.isHmdPresent || !OVRPlugin.userPresent) return;

            // 트래킹 공간(바닥 기준) 안에서의 실제 눈높이
            float eye = _cameraRig.centerEyeAnchor.localPosition.y;
            if (eye < 0.3f) return; // 아직 추적값이 안 들어옴

            if (_sampleUntil < 0f) _sampleUntil = Time.time + _sampleSeconds;
            _samples.Add(eye);
            if (Time.time < _sampleUntil) return;

            _samples.Sort();
            // 값이 전혀 안 흔들리면 헤드셋을 내려놓은 상태 → 버리고 다시 잼 (사람이 쓰면 미세하게 계속 움직임)
            if (_samples[_samples.Count - 1] - _samples[0] < 0.001f)
            {
                _samples.Clear();
                _sampleUntil = -1f;
                return;
            }
            float median = _samples[_samples.Count / 2];
            AppliedOffset = Mathf.Clamp(_targetEyeHeight - median, -_maxOffset, _maxOffset);
            _locomotor.HeightOffset = AppliedOffset;
            _done = true;
            IsCalibrated = true;
            s_sessionOffset = AppliedOffset;
            Debug.Log($"[EyeHeight] 실제 눈높이 {median * 100:0}cm → 게임 속 {_targetEyeHeight * 100:0}cm (보정 {AppliedOffset * 100:+0;-0}cm)");
        }
    }
}
