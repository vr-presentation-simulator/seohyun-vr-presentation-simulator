using System.Collections.Generic;
using System.Linq;
using InterviewSim;
using PresentationSimulator.LiveInterview;
using UnityEngine;

namespace PresentationSimulator.Interview
{
    /// <summary>
    /// 방해 요소.
    /// 1) 기침: 내가 말하는(답변·발표 중) 동안에만, 면접관·청중 중 한 명이 아주 가끔 기침함.
    ///    면접관이 질문하는 동안엔 기침하지 않음. 기침 구간은 DistractionLog 에 남겨 평가에서 그 근처 말 멈춤을 빼 줌.
    /// 2) 졸기: 청중 중 몇 명은 계속 졸고 있음(고개가 천천히 떨어졌다 번쩍 듦). 면접관은 졸지 않음.
    /// 머리 움직임은 GazeNodReactor 가 맡음.
    /// </summary>
    public class DistractionDirector : MonoBehaviour
    {
        [SerializeField] private GazeNodReactor _reactor;

        [Header("기침")]
        [SerializeField] private bool _cough = true;
        [Tooltip("기침 소리 파일. 여러 개면 무작위로 씀. 비우면 기침하지 않음")]
        [SerializeField] private AudioClip[] _coughClips;
        [Tooltip("내가 말하는 30초 동안 기침이 한 번이라도 날 확률")]
        [Range(0f, 1f)] [SerializeField] private float _coughChancePer30s = 0.5f;
        [Tooltip("기침과 기침 사이 최소 간격(초)")]
        [SerializeField] private float _minGap = 12f;
        [Tooltip("말하기 시작하고 이 시간(초) 동안은 기침하지 않음")]
        [SerializeField] private float _quietAfterStart = 4f;
        [SerializeField] [Range(0f, 1f)] private float _volume = 0.9f;
        [Tooltip("이 이름으로 시작하는 대상이 기침함")]
        [SerializeField] private string[] _coughPrefixes = { "면접관", "청중" };

        [Header("졸기")]
        [SerializeField] private bool _doze = true;
        [Tooltip("조는 사람 수(청중 중에서 무작위)")]
        [SerializeField] private int _dozerCount = 1;
        [Tooltip("이 이름으로 시작하는 대상만 졸 수 있음 (면접관은 넣지 않음)")]
        [SerializeField] private string[] _dozePrefixes = { "청중" };

        private InterviewSessionController _session;
        private LiveInterviewController _live;
        private float _nextFind, _lastCough = -999f, _speakSince = -1f;
        private bool _dozersPicked;

        private void Awake()
        {
            if (_reactor == null) _reactor = GetComponent<GazeNodReactor>();
            if (_reactor == null) _reactor = FindFirstObjectByType<GazeNodReactor>();
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 2f;
                if (_session == null) _session = FindFirstObjectByType<InterviewSessionController>();
                if (_live == null) _live = FindFirstObjectByType<LiveInterviewController>();
            }

            if (_doze && !_dozersPicked) PickDozers();
            if (_cough) TickCough();
        }

        // ───────── 기침 ─────────

        private bool PlayerSpeaking =>
            (_session != null && _session.State == InterviewState.Answering) ||
            (_live != null && _live.isActiveAndEnabled && _live.Current == LiveInterviewController.State.Answering);

        private void TickCough()
        {
            float now = Time.unscaledTime;
            if (!PlayerSpeaking) { _speakSince = -1f; return; }
            if (_speakSince < 0f) _speakSince = now;
            if (now - _speakSince < _quietAfterStart || now - _lastCough < _minGap) return;

            // 30초 동안 한 번 이상 날 확률이 _coughChancePer30s 가 되도록 초당 확률로 바꿈
            float rate = -Mathf.Log(1f - Mathf.Min(_coughChancePer30s, 0.999f)) / 30f;
            if (Random.value >= rate * Time.unscaledDeltaTime) return;

            var who = GazeTarget.Active
                .Where(t => t != null && _coughPrefixes.Any(p => t.TargetId.StartsWith(p)) && !(_reactor && _reactor.IsDozing(t.TargetId)))
                .ToList();
            if (who.Count == 0) return;
            var target = who[Random.Range(0, who.Count)];
            Cough(target);
        }

        private void Cough(GazeTarget target)
        {
            var clips = _coughClips?.Where(c => c).ToArray();
            if (clips == null || clips.Length == 0) return; // 기침 소리를 안 넣었으면 기침 안 함
            var clip = clips[Random.Range(0, clips.Length)];

            var go = new GameObject("Cough");
            go.transform.SetParent(target.transform, false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip; src.spatialBlend = 1f; src.minDistance = 1.2f; src.maxDistance = 25f;
            src.volume = _volume; src.pitch = Random.Range(0.92f, 1.08f);
            src.Play();
            float length = clip.length / src.pitch;
            Destroy(go, length + 0.3f);

            float now = Time.unscaledTime;
            _lastCough = now;
            DistractionLog.Add(now, now + length, target.TargetId, "기침");
            if (_reactor) _reactor.Cough(target.TargetId, length);
        }

        // ───────── 졸기 ─────────

        private void PickDozers()
        {
            if (_reactor == null) return;
            var candidates = GazeTarget.Active.Where(t => t != null && _dozePrefixes.Any(p => t.TargetId.StartsWith(p))).Select(t => t.TargetId).ToList();
            if (candidates.Count == 0) return; // 청중이 없는 방(면접실)은 아무도 안 졺. 늦게 등록될 수 있어 다음 프레임에 다시 봄
            _dozersPicked = true;
            foreach (var id in candidates.OrderBy(_ => Random.value).Take(Mathf.Clamp(_dozerCount, 0, candidates.Count)))
                _reactor.SetDozing(id, true);
        }
    }
}
