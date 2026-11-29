using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Oculus.Interaction;
using Oculus.Interaction.Input;
using PresentationSimulator.Gesture;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace PresentationSimulator.HandRecording
{
    /// <summary>
    /// 양손 관절 좌표와 머리 위치를 일정 간격으로 CSV에 기록합니다.
    /// 한 줄 = 한 시점의 한 손.
    /// </summary>
    public class HandMotionRecorder : MonoBehaviour
    {
        [Header("손 (비워두면 씬에서 자동으로 찾음)")]
        [SerializeField, Interface(typeof(IHand))] private UnityEngine.Object _leftHand;
        [SerializeField, Interface(typeof(IHand))] private UnityEngine.Object _rightHand;

        [Header("머리 (비워두면 Main Camera)")]
        [SerializeField] private Transform _head;

        [Header("기록 설정")]
        [Tooltip("초당 기록 횟수")]
        [SerializeField, Range(1, 90)] private int _sampleRate = 30;
        [SerializeField] private bool _recordOnStart = false;
        [Tooltip("트래킹이 안 되는 손도 줄을 남길지 (좌표는 비워짐)")]
        [SerializeField] private bool _writeUntrackedRows = true;

#if ENABLE_INPUT_SYSTEM
        [Header("단축키 (에디터/PC)")]
        [Tooltip("None 이면 단축키를 쓰지 않음 (면접실처럼 다른 곳에서 녹화를 켜고 끌 때)")]
        [SerializeField] private Key _toggleKey = Key.F9;
#endif

        [Header("양손 맞대기로 시작/종료")]
        [SerializeField] private bool _palmTouchToggle = true;
        [Tooltip("두 손바닥 중심 사이가 이 거리(m) 안이면 맞댄 것으로 봄")]
        [SerializeField] private float _touchDistance = 0.07f;
        [Tooltip("이 시간(초) 동안 맞대고 있어야 실행 (박수 같은 순간 접촉 무시)")]
        [SerializeField] private float _touchHoldTime = 0.4f;
        [Tooltip("다음 맞대기를 받으려면 손을 이 거리(m) 이상 벌려야 함")]
        [SerializeField] private float _releaseDistance = 0.15f;

        [Header("세션 연동 (비워두면 단독으로 HandRecordings 폴더에 기록)")]
        [Tooltip("넣으면 손 맞대기/F9가 세션 시작·종료를 부르고, 세션이 이 녹화기를 켜고 끔")]
        [SerializeField] private SessionManager _sessionManager;

        [Header("눈앞 안내 문구")]
        [SerializeField] private float _messageDistance = 0.6f;
        [SerializeField] private float _messageDuration = 1.5f;

        public bool IsRecording => _writer != null;

        /// <summary>
        /// 손바닥 맞대기(또는 단축키)가 감지되면 호출. 구독자가 있으면 녹화를 직접 켜고 끄지 않고 이 이벤트만 보냄
        /// (면접실처럼 진행 컨트롤러가 녹화를 관리할 때).
        /// </summary>
        public event Action PalmTouched;
        public string CurrentFilePath { get; private set; }

        /// <summary>이번 녹화의 샘플 (제스처 분석용, 메모리). 녹화 시작 때 비워짐.</summary>
        public List<HandSample> LeftSamples { get; } = new List<HandSample>();
        public List<HandSample> RightSamples { get; } = new List<HandSample>();
        /// <summary>마지막으로 기록한 샘플 시각(초, 녹화 시작 기준).</summary>
        public double LatestTime { get; private set; }

        private IHand _left;
        private IHand _right;
        private float _nextFindTime;
        private float _touchStartTime = -1f;
        private bool _waitingForRelease;
        private TextMesh _message;
        private float _messageHideTime;
        private HandJointId _palmJoint;
        private HandJointId[] _tipJoints;
        private StreamWriter _writer;
        private float _startTime;
        private float _nextSampleTime;
        private float _nextFlushTime;
        private int _frame;
        private readonly StringBuilder _line = new StringBuilder(8192);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private void Awake()
        {
            _left = _leftHand as IHand;
            _right = _rightHand as IHand;
            if (_head == null && Camera.main != null) _head = Camera.main.transform;
            // OpenXR 손 데이터면 손바닥(HandPalm) 관절이 있고, 아니면 손목으로 대신함
            if (!Enum.TryParse("HandPalm", out _palmJoint)) _palmJoint = HandJointId.HandWristRoot;
            _tipJoints = Array.ConvertAll(HandTextBuilder.TipNames, n => (HandJointId)Enum.Parse(typeof(HandJointId), n));
        }

        private void Start()
        {
            if (_recordOnStart) StartRecording();
        }

        private void Update()
        {
            if ((_left == null || _right == null) && Time.unscaledTime >= _nextFindTime)
            {
                FindHands();
                _nextFindTime = Time.unscaledTime + 1f;
            }
            if (_head == null && Camera.main != null) _head = Camera.main.transform;

#if ENABLE_INPUT_SYSTEM
            if (_toggleKey != Key.None && Keyboard.current != null && Keyboard.current[_toggleKey].wasPressedThisFrame)
            {
                ToggleRecording();
            }
#endif
            if (_palmTouchToggle) CheckPalmTouch();
            UpdateMessage();

            if (!IsRecording) return;

            float now = Time.unscaledTime;
            if (now < _nextSampleTime) return;
            _nextSampleTime = now + 1f / _sampleRate;

            float t = now - _startTime;
            WriteHand(t, "Left", _left);
            WriteHand(t, "Right", _right);
            _frame++;

            if (now >= _nextFlushTime)
            {
                _writer.Flush();
                _nextFlushTime = now + 1f;
            }
        }

        // ---------- 외부에서 부르는 API ----------

        /// <summary>
        /// 녹화 중이면 끝내고, 아니면 시작. 세션이 연결돼 있으면 세션 시작/종료를 부름 (세션이 이 녹화기를 켜고 끔).
        /// </summary>
        public void ToggleRecording()
        {
            if (PalmTouched != null)
            {
                PalmTouched.Invoke();
                return;
            }
            if (_sessionManager != null)
            {
                if (_sessionManager.State == "Recording") _sessionManager.EndSession();
                else if (!_sessionManager.IsBusy) _sessionManager.StartSession();
                else ShowMessage("이전 발표 분석 중…", new Color(0.7f, 0.7f, 0.7f));
                return;
            }
            if (IsRecording) StopRecording();
            else StartRecording();
        }

        /// <summary>녹화 시작. folder를 주면 그 폴더에 hands.csv, 아니면 HandRecordings/hands_시각.csv.</summary>
        public void StartRecording(string folder = null)
        {
            if (IsRecording) return;
            FindHands();

            string dir = folder ?? GetOutputDirectory();
            Directory.CreateDirectory(dir);
            CurrentFilePath = Path.Combine(dir, folder != null ? "hands.csv" : $"hands_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            LeftSamples.Clear();
            RightSamples.Clear();
            LatestTime = 0;

            _writer = new StreamWriter(CurrentFilePath, false, new UTF8Encoding(true));
            _writer.WriteLine(BuildHeader());
            _startTime = Time.unscaledTime;
            _nextSampleTime = 0f;
            _nextFlushTime = _startTime + 1f;
            _frame = 0;
            Debug.Log($"[HandMotionRecorder] 기록 시작: {CurrentFilePath}");
            ShowMessage("● 녹화 시작", new Color(1f, 0.3f, 0.3f));
        }

        public void StopRecording() => StopInternal(true);

        private void StopInternal(bool showMessage)
        {
            if (!IsRecording) return;
            _writer.Flush();
            _writer.Dispose();
            _writer = null;
            Debug.Log($"[HandMotionRecorder] 기록 종료 ({_frame} 샘플): {CurrentFilePath}");
            if (showMessage) ShowMessage("녹화 종료", new Color(1f, 0.85f, 0.3f));
        }

        // ---------- 내부 ----------

        /// <summary>두 손바닥을 일정 시간 맞대면 녹화 토글. 손을 벌려야 다음 맞대기를 받음.</summary>
        private void CheckPalmTouch()
        {
            if (!TryGetPalm(_left, out Vector3 l) || !TryGetPalm(_right, out Vector3 r))
            {
                _touchStartTime = -1f;
                return;
            }

            float dist = Vector3.Distance(l, r);
            if (_waitingForRelease)
            {
                if (dist > _releaseDistance) _waitingForRelease = false;
                return;
            }

            if (dist > _touchDistance)
            {
                _touchStartTime = -1f;
                return;
            }

            if (_touchStartTime < 0f) _touchStartTime = Time.unscaledTime;
            if (Time.unscaledTime - _touchStartTime >= _touchHoldTime)
            {
                _touchStartTime = -1f;
                _waitingForRelease = true;
                ToggleRecording();
            }
        }

        private bool TryGetPalm(IHand hand, out Vector3 position)
        {
            position = default;
            if (hand == null || !hand.IsConnected || !hand.IsTrackedDataValid) return false;
            if (!hand.GetJointPose(_palmJoint, out Pose pose)) return false;
            position = pose.position;
            return true;
        }

        /// <summary>눈앞에 잠깐 문구를 띄움.</summary>
        public void ShowMessage(string text, Color color)
        {
            if (_message == null) _message = CreateMessage();
            _message.text = text;
            _message.color = color;
            _message.gameObject.SetActive(true);
            _messageHideTime = Time.unscaledTime + _messageDuration;
            PlaceMessage();
        }

        private void UpdateMessage()
        {
            if (_message == null || !_message.gameObject.activeSelf) return;
            if (Time.unscaledTime >= _messageHideTime)
            {
                _message.gameObject.SetActive(false);
                return;
            }
            PlaceMessage();
        }

        /// <summary>문구가 고개를 따라 항상 눈앞에 오도록 배치.</summary>
        private void PlaceMessage()
        {
            if (_head == null) return;
            Transform t = _message.transform;
            t.position = _head.position + _head.forward * _messageDistance;
            t.rotation = Quaternion.LookRotation(t.position - _head.position, _head.up);
        }

        private TextMesh CreateMessage()
        {
            var go = new GameObject("RecordingMessage");
            go.transform.SetParent(transform, false);
            var tm = go.AddComponent<TextMesh>();
            // 한글이 나오도록 OS 폰트 사용 (Windows: 맑은 고딕, Quest/Android: Noto CJK)
            Font font = Font.CreateDynamicFontFromOSFont(
                new[] { "Malgun Gothic", "Noto Sans CJK KR", "Noto Sans KR", "Arial" }, 64);
            tm.font = font;
            tm.fontSize = 64;
            tm.characterSize = 0.006f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            return tm;
        }

        private void WriteHand(float t, string side, IHand hand)
        {
            bool tracked = hand != null && hand.IsConnected && hand.IsTrackedDataValid;
            if (!tracked && !_writeUntrackedRows) return;

            _line.Clear();
            _line.Append(t.ToString("F4", Inv)).Append(',')
                 .Append(_frame).Append(',')
                 .Append(side).Append(',')
                 .Append(tracked ? 1 : 0).Append(',')
                 .Append(tracked && hand.IsHighConfidence ? 1 : 0).Append(',')
                 .Append(tracked ? hand.GetFingerPinchStrength(HandFinger.Index).ToString("F3", Inv) : "").Append(',');

            if (_head != null) AppendPose(new Pose(_head.position, _head.rotation));
            else AppendEmptyPose();

            for (int i = 0; i < Constants.NUM_HAND_JOINTS; i++)
            {
                _line.Append(',');
                if (tracked && hand.GetJointPose((HandJointId)i, out Pose pose)) AppendPose(pose);
                else AppendEmptyPose();
            }
            _writer.WriteLine(_line.ToString());
            AddSample(t, side, tracked, hand);
        }

        /// <summary>제스처 분석용으로 필요한 관절만 메모리에 보관 (CSV와 같은 자릿수로 반올림).</summary>
        private void AddSample(float t, string side, bool tracked, IHand hand)
        {
            Pose head = _head != null ? new Pose(_head.position, _head.rotation) : new Pose(Vector3.zero, Quaternion.identity);
            var s = new HandSample
            {
                time = Math.Round(t, 4),
                tracked = tracked,
                headPos = V(head.position),
                hqx = R(head.rotation.x), hqy = R(head.rotation.y), hqz = R(head.rotation.z), hqw = R(head.rotation.w),
                tips = new V3[_tipJoints.Length],
            };
            if (tracked)
            {
                if (hand.GetJointPose(_palmJoint, out Pose palm)) s.palm = V(palm.position);
                for (int i = 0; i < _tipJoints.Length; i++)
                    if (hand.GetJointPose(_tipJoints[i], out Pose p)) s.tips[i] = V(p.position);
            }
            (side == "Left" ? LeftSamples : RightSamples).Add(s);
            LatestTime = s.time;
        }

        private static double R(float f) => Math.Round(f, 5);
        private static V3 V(Vector3 v) => new V3(R(v.x), R(v.y), R(v.z));

        private void AppendPose(Pose p)
        {
            _line.Append(p.position.x.ToString("F5", Inv)).Append(',')
                 .Append(p.position.y.ToString("F5", Inv)).Append(',')
                 .Append(p.position.z.ToString("F5", Inv)).Append(',')
                 .Append(p.rotation.x.ToString("F5", Inv)).Append(',')
                 .Append(p.rotation.y.ToString("F5", Inv)).Append(',')
                 .Append(p.rotation.z.ToString("F5", Inv)).Append(',')
                 .Append(p.rotation.w.ToString("F5", Inv));
        }

        private void AppendEmptyPose() => _line.Append(",,,,,,");

        private static string BuildHeader()
        {
            var sb = new StringBuilder("time,frame,hand,tracked,highConfidence,indexPinch,");
            sb.Append(PoseColumns("head"));
            for (int i = 0; i < Constants.NUM_HAND_JOINTS; i++)
            {
                sb.Append(',').Append(PoseColumns(((HandJointId)i).ToString()));
            }
            return sb.ToString();
        }

        private static string PoseColumns(string n) =>
            $"{n}_px,{n}_py,{n}_pz,{n}_qx,{n}_qy,{n}_qz,{n}_qw";

        /// <summary>
        /// 인스펙터에 안 넣었으면 씬의 Hand 컴포넌트에서 왼손/오른손을 고릅니다.
        /// Synthetic(물체에 스냅되는 보정 손)보다 실제 트래킹 손을 우선합니다.
        /// </summary>
        private void FindHands()
        {
            if (_left != null && _right != null) return;
            var hands = FindObjectsByType<Hand>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            _left ??= Pick(hands, Handedness.Left);
            _right ??= Pick(hands, Handedness.Right);
        }

        private static IHand Pick(Hand[] hands, Handedness side)
        {
            var candidates = hands.Where(h => h.Handedness == side).ToList();
            if (candidates.Count == 0) return null;
            var picked = candidates.FirstOrDefault(h => !h.name.Contains("Synthetic")) ?? candidates[0];
            Debug.Log($"[HandMotionRecorder] {side} 손 = {GetPath(picked.transform)}");
            return picked;
        }

        private static string GetPath(Transform t) =>
            t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;

        private static string GetOutputDirectory()
        {
#if UNITY_EDITOR
            // 에디터: 프로젝트 폴더/HandRecordings (git에는 안 올라감)
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "HandRecordings"));
#else
            // 기기: 앱 저장소 (Quest에서는 /sdcard/Android/data/<패키지>/files/HandRecordings)
            return Path.Combine(Application.persistentDataPath, "HandRecordings");
#endif
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) _writer?.Flush();
        }

        private void OnDisable() => StopInternal(false);
        private void OnApplicationQuit() => StopInternal(false);
    }
}
