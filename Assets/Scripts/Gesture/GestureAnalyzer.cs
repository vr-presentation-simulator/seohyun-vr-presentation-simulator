using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using InterviewSim;
using Oculus.Interaction;
using PresentationSimulator.HandRecording;
using PresentationSimulator.Llm;
using UnityEngine;

namespace PresentationSimulator.Gesture
{
    /// <summary>
    /// 녹화 중인 손 데이터를 20초 chunk로 잘라 LLM에 보내 구간별 제스처를 뽑고, 끝나면 하나의 행동 스크립트로 합침.
    /// 녹화하는 동안 chunk가 찰 때마다 미리 보내서, 발표가 끝난 뒤에는 마지막 chunk만 기다리면 됨.
    ///
    /// 세션 폴더에 남는 파일:
    ///   gesture/chunk_NN.txt   (LLM에 보낸 숫자 기록)
    ///   gesture/result_NN.txt  (LLM 응답, 한 줄에 구간 하나)
    ///   behavior_script.json / behavior_script.txt (합친 행동 스크립트, 평가에 쓰임)
    /// </summary>
    public class GestureAnalyzer : MonoBehaviour
    {
        [SerializeField] private HandMotionRecorder _recorder;

        [Tooltip("제스처 추출에 쓸 LLM (ChatGptClient 또는 LlmAgentClient). 평가와 같은 걸 써도 됨")]
        [SerializeField, Interface(typeof(ILlmClient))] private UnityEngine.Object _llm;

        [Tooltip("Assets/Prompts/gesture_prompt.md")]
        [SerializeField] private TextAsset _prompt;

        [Tooltip("장면 정보(발표 자료 화면·버튼 위치, 조작 시각)를 알려주는 쪽 (발표장의 SlideDeck 등). 비워도 됨")]
        [SerializeField, Interface(typeof(PresentationSimulator.Presentation.ISceneContext))] private UnityEngine.Object _sceneContext;

        [Tooltip("chunk 하나당 최대 시도 횟수 (응답 오류·형식 오류 시 재시도)")]
        [SerializeField, Range(1, 4)] private int _maxAttempts = 2;

        public bool IsRunning { get; private set; }
        /// <summary>마지막 세션의 행동 스크립트 (평가용 텍스트). 아직 없거나 실패하면 null.</summary>
        public string BehaviorScriptText { get; private set; }
        public BehaviorScript BehaviorScript { get; private set; }

        private ILlmClient Llm => _llm as ILlmClient;
        private PresentationSimulator.Presentation.ISceneContext Scene => _sceneContext as PresentationSimulator.Presentation.ISceneContext;
        private float _recordStart;
        private string _sceneLine = "";

        private string _folder;
        private string _chunkDir;
        private string _name;
        private int _nextChunk;
        private bool _ended;
        private double? _heightOffset;
        private Task _chain = Task.CompletedTask;
        private readonly Dictionary<int, GestureChunkResult> _results = new Dictionary<int, GestureChunkResult>();
        private readonly List<int> _failed = new List<int>();
        private TaskCompletionSource<string> _done;
        private CancellationTokenSource _cts;

        /// <summary>세션 시작 (녹화기를 켠 직후에 부름).</summary>
        public void BeginSession(string sessionFolder, string sessionName)
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            _folder = sessionFolder;
            _chunkDir = Path.Combine(sessionFolder, "gesture");
            Directory.CreateDirectory(_chunkDir);
            _name = sessionName;
            _nextChunk = 1;
            _ended = false;
            _heightOffset = null;
            _chain = Task.CompletedTask;
            _results.Clear();
            _failed.Clear();
            BehaviorScriptText = null;
            BehaviorScript = null;
            _done = new TaskCompletionSource<string>();
            IsRunning = true;
            _recordStart = Time.unscaledTime;
            _sceneLine = Scene != null && PlayerRig.Instance != null ? Scene.DescribeScene(PlayerRig.Instance.Head) : "";

            if (Llm == null) Debug.LogError("[Gesture] LLM이 연결 안 됨 (ChatGptClient 등)");
            if (_prompt == null) Debug.LogError("[Gesture] gesture_prompt 가 연결 안 됨");
        }

        /// <summary>세션 종료 (녹화기를 끈 직후에 부름). 남은 chunk를 보내고 다 끝나면 합침.</summary>
        public void EndSession()
        {
            if (!IsRunning || _ended) return;
            _ended = true;

            double total = _recorder.LatestTime;
            EnsureHeightOffset(force: true);
            int count = HandTextBuilder.ChunkCount(total);
            for (; _nextChunk <= count; _nextChunk++)
                Enqueue(_nextChunk, total, _nextChunk == count);

            _ = FinishAsync();
        }

        /// <summary>세션 취소 (답변 초기화). 진행 중인 분석을 멈추고 결과는 버림.</summary>
        public void CancelSession()
        {
            _cts?.Cancel();
            _ended = true;
            IsRunning = false;
            _done?.TrySetResult(null);
        }

        /// <summary>행동 스크립트가 나올 때까지 기다림. 시간 초과나 실패면 null.</summary>
        public async Task<string> WaitForScriptAsync(float timeoutSec)
        {
            if (_done == null) return null;
            Task finished = await Task.WhenAny(_done.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSec)));
            if (finished != _done.Task)
            {
                Debug.LogWarning($"[Gesture] 행동 스크립트 대기 시간 초과 ({timeoutSec}초). 말만으로 평가합니다.");
                return null;
            }
            return _done.Task.Result;
        }

        private void Update()
        {
            if (!IsRunning || _ended || _recorder == null || !_recorder.IsRecording) return;

            double latest = _recorder.LatestTime;
            if (!EnsureHeightOffset(force: false)) return;
            while (HandTextBuilder.ChunkDataComplete(_nextChunk, latest))
            {
                Enqueue(_nextChunk, latest, false);
                _nextChunk++;
            }
        }

        /// <summary>높이 보정값은 녹화 시작 0.5초 데이터가 모이면 한 번 계산.</summary>
        private bool EnsureHeightOffset(bool force)
        {
            if (_heightOffset.HasValue) return true;
            if (!force && _recorder.LatestTime <= HandTextBuilder.ReferenceWindowSec) return false;
            // 리그가 이미 서 있는 눈높이 158cm로 보정돼 있으면(EyeHeightCalibrator) 실제 높이를 그대로 씀
            // → 답변을 앉아서 시작해도 앉기·서기가 제대로 구분됨. 보정 전이면 녹화 시작 순간을 158cm로 가정.
            _heightOffset = PresentationSimulator.Interview.EyeHeightCalibrator.IsCalibrated
                ? 0
                : HandTextBuilder.HeightOffsetCm(_recorder.LeftSamples, _recorder.RightSamples);
            return true;
        }

        private void Enqueue(int n, double total, bool isLast)
        {
            string text = HandTextBuilder.BuildChunk(_recorder.LeftSamples, _recorder.RightSamples, n, total, isLast, _heightOffset ?? 0);
            text = InsertSceneInfo(text, n);
            File.WriteAllText(Path.Combine(_chunkDir, $"chunk_{n:00}.txt"), text, new UTF8Encoding(false));
            double mainStart = HandTextBuilder.ChunkStart(n);
            double mainEnd = Math.Min(mainStart + HandTextBuilder.ChunkSec, total);
            _chain = RunAfter(_chain, n, text, mainStart, mainEnd, _cts.Token);
        }

        /// <summary>구간 머리말 바로 뒤에 장면 정보와 이 구간의 조작(슬라이드 넘김 등)을 끼워 넣음.</summary>
        private string InsertSceneInfo(string chunk, int n)
        {
            if (Scene == null) return chunk;
            float a = (float)System.Math.Max(0, HandTextBuilder.ChunkStart(n) - HandTextBuilder.OverlapSec);
            float b = (float)(HandTextBuilder.ChunkStart(n) + HandTextBuilder.ChunkSec + HandTextBuilder.OverlapSec);
            string extra = _sceneLine + Scene.DescribeEvents(_recordStart + a, _recordStart + b, _recordStart);
            if (string.IsNullOrEmpty(extra)) return chunk;
            int i = chunk.IndexOf("# 구간 ", System.StringComparison.Ordinal);
            int lineEnd = i >= 0 ? chunk.IndexOf((char)10, i) : -1;
            return lineEnd < 0 ? extra + chunk : chunk.Substring(0, lineEnd + 1) + extra + chunk.Substring(lineEnd + 1);
        }

        // 한 번에 하나씩 순서대로 보냄 (플랜 사용량이 한꺼번에 몰리지 않게)
        private async Task RunAfter(Task previous, int n, string text, double mainStart, double mainEnd, CancellationToken ct)
        {
            try { await previous; } catch { /* 앞 chunk 실패는 따로 기록됨 */ }
            if (ct.IsCancellationRequested) return;

            for (int attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                try
                {
                    Debug.Log($"[Gesture] 구간 {n} 분석 요청 ({attempt}/{_maxAttempts})");
                    string reply = await Llm.CompleteAsync(_prompt.text, text, ct);
                    File.WriteAllText(Path.Combine(_chunkDir, $"result_{n:00}.txt"), reply, new UTF8Encoding(false));
                    _results[n] = GestureScriptMerger.ParseChunk(reply, n, mainStart, mainEnd);
                    Debug.Log($"[Gesture] 구간 {n} 완료 ({_results[n].segments.Count}개 구간)");
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (LlmException e) when (!e.Retryable && e.Code != null && e.Code.StartsWith("subscription_sharing"))
                {
                    Debug.LogError($"[Gesture] 구간 {n} 실패: {e.Message}");
                    break; // 한도 초과 등은 재시도해도 소용없음
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Gesture] 구간 {n} 시도 {attempt} 실패: {e.Message}");
                }
            }
            _failed.Add(n);
        }

        private async Task FinishAsync()
        {
            try { await _chain; } catch { }
            IsRunning = false;

            if (_results.Count == 0)
            {
                Debug.LogError("[Gesture] 분석된 구간이 없어 행동 스크립트를 못 만듦");
                _done.TrySetResult(null);
                return;
            }

            BehaviorScript = GestureScriptMerger.Merge(_name, _results.OrderBy(kv => kv.Key).Select(kv => kv.Value));
            string text = GestureScriptMerger.ToText(BehaviorScript);
            if (_failed.Count > 0)
            {
                string missing = string.Join(", ", _failed.OrderBy(x => x).Select(x =>
                    $"{HandTextBuilder.ChunkStart(x):0}~{HandTextBuilder.ChunkStart(x) + HandTextBuilder.ChunkSec:0}초"));
                text = $"# 주의: 다음 구간은 분석에 실패해 빠져 있음: {missing}\n" + text;
            }

            File.WriteAllText(Path.Combine(_folder, "behavior_script.json"), GestureScriptMerger.ToJson(BehaviorScript), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(_folder, "behavior_script.txt"), text, new UTF8Encoding(false));
            BehaviorScriptText = text;
            Debug.Log("[Gesture] 행동 스크립트 저장: " + Path.Combine(_folder, "behavior_script.txt"));
            _done.TrySetResult(text);
        }

        private void OnDestroy() => _cts?.Cancel();
    }
}
