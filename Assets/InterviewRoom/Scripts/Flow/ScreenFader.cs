using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace InterviewSim
{
    /// <summary>
    /// 화면을 어둡게 했다가 씬을 바꾸고 다시 밝힌다. 씬이 바뀌어도 유지된다.
    /// Screen Space - Camera 캔버스를 카메라 바로 앞에 붙이므로 PC와 헤드셋 모두에서 보인다.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public class ScreenFader : MonoBehaviour
    {
        [SerializeField] Image overlay;
        [SerializeField] float fadeSeconds = 0.6f;
        [Tooltip("카메라 Near Clip보다 커야 한다.")]
        [SerializeField] float planeDistance = 0.08f;

        static ScreenFader instance;
        Canvas canvas;
        bool busy;

        public bool IsBusy => busy;

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            if (transform.parent != null) transform.SetParent(null, true);  // DontDestroyOnLoad는 루트 오브젝트만 가능
            DontDestroyOnLoad(gameObject);
            canvas = GetComponent<Canvas>();
            SetAlpha(0f);
            BindCamera();
        }

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void OnSceneLoaded(Scene scene, LoadSceneMode mode) => BindCamera();

        void BindCamera()
        {
            var cam = Camera.main;
            canvas.renderMode = cam != null ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
            canvas.worldCamera = cam;
            canvas.planeDistance = planeDistance;
            canvas.sortingOrder = 1000;
        }

        public void FadeOutAndLoad(string sceneName)
        {
            if (!busy) StartCoroutine(FadeAndLoad(sceneName));
        }

        /// <summary>어두워진 사이에 midpoint를 실행하고 다시 밝힌다 (같은 씬 안에서 자리 이동할 때).</summary>
        public bool FadeThrough(System.Action midpoint)
        {
            if (busy) return false;
            StartCoroutine(FadeThroughRoutine(midpoint));
            return true;
        }

        IEnumerator FadeThroughRoutine(System.Action midpoint)
        {
            busy = true;
            yield return Fade(0f, 1f);
            midpoint?.Invoke();
            yield return null;
            yield return Fade(1f, 0f);
            busy = false;
        }

        IEnumerator FadeAndLoad(string sceneName)
        {
            busy = true;
            yield return Fade(0f, 1f);
            var op = SceneManager.LoadSceneAsync(sceneName);
            if (op == null)
            {
                Debug.LogError($"[ScreenFader] '{sceneName}' 씬을 불러올 수 없습니다. Build Settings에 추가했는지 확인하세요.");
                yield return Fade(1f, 0f);
                busy = false;
                yield break;
            }
            while (!op.isDone) yield return null;
            yield return null;  // 새 씬의 Start(카메라 배치)가 끝난 뒤 밝힌다
            BindCamera();
            yield return Fade(1f, 0f);
            busy = false;
        }

        IEnumerator Fade(float from, float to)
        {
            for (float t = 0f; t < fadeSeconds; t += Time.unscaledDeltaTime)
            {
                SetAlpha(Mathf.Lerp(from, to, t / fadeSeconds));
                yield return null;
            }
            SetAlpha(to);
        }

        void SetAlpha(float a)
        {
            if (overlay == null) return;
            var c = overlay.color;
            c.a = a;
            overlay.color = c;
            overlay.raycastTarget = a > 0.01f;
        }
    }
}
