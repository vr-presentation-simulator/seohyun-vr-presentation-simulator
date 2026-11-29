using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PresentationSimulator.Presentation
{
    /// <summary>제스처 분석·평가에 장면 정보(물체 위치)와 시각별 조작을 알려주는 쪽.</summary>
    public interface ISceneContext
    {
        /// <summary>발표자(head) 기준으로 주요 물체 위치 설명. 숫자 기록과 같은 축(x 오른쪽, y 위, z 앞, cm).</summary>
        string DescribeScene(Transform head);
        /// <summary>Time.unscaledTime 기준 [from, to) 사이 조작을 "초 | 내용" 줄로. recordStart 는 녹화 시작 시각.</summary>
        string DescribeEvents(float from, float to, float recordStart);
    }

    /// <summary>
    /// 발표 자료(PDF) 화면. 불러오기 버튼 → PC 파일 탐색기에서 PDF 선택 → 페이지를 그림으로 바꿔 화면(Plane/Quad)에 표시.
    /// 이전/다음으로 넘기고, 언제 무엇을 눌렀는지 기록해 제스처 분석과 평가에 넘김.
    /// PDF → 그림 변환은 Windows 기본 PDF 엔진(StreamingAssets/PdfToPng.ps1)을 사용 (PC 전용).
    /// </summary>
    public class SlideDeck : MonoBehaviour, ISceneContext
    {
        [Tooltip("슬라이드를 띄울 화면 (Plane 또는 Quad 의 Renderer)")]
        [SerializeField] private Renderer _screen;
        [Tooltip("페이지 비율에 맞춰 화면 가로 크기를 조정 (세로 크기 유지)")]
        [SerializeField] private bool _fitAspect = true;
        [SerializeField] private bool _flipX;
        [SerializeField] private bool _flipY;
        [SerializeField] private int _renderWidth = 1600;

        [Tooltip("쪽수·상태 표시 (선택)")]
        [SerializeField] private TMPro.TMP_Text _pageLabel;

        [Header("장면 설명용 (제스처 분석에 위치를 알려줌)")]
        [SerializeField] private Transform _prevButton;
        [SerializeField] private Transform _nextButton;
        [SerializeField] private Transform _loadButton;
        [Tooltip("발표자가 청중을 바라보는 방향의 기준 (무대 자리 PresenterSpot). 위치 설명의 앞/뒤/좌/우 기준")]
        [SerializeField] private Transform _audienceFacing;

        public string PdfPath { get; private set; }
        public int PageCount => _pages.Count;
        /// <summary>1부터. 불러오기 전이면 0.</summary>
        public int CurrentPage { get; private set; }
        public bool IsLoading { get; private set; }

        public struct SlideEvent { public float time; public string action; public int page; public int pageCount; }
        public IReadOnlyList<SlideEvent> Events => _events;
        public event Action<SlideEvent> Changed;

        private readonly List<Texture2D> _pages = new List<Texture2D>();
        private readonly List<SlideEvent> _events = new List<SlideEvent>();
        private Material _material;
        private Vector3 _baseScale;

        private void Awake()
        {
            if (_screen == null) return;
            _baseScale = _screen.transform.localScale;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            _material = new Material(shader) { name = "SlideScreen" };
            _material.color = new Color(0.12f, 0.12f, 0.14f);
            _screen.material = _material;
            SetLabel("불러오기를 눌러 PDF를 여세요");
        }

        private void SetLabel(string text) { if (_pageLabel) _pageLabel.text = text; }

        // ───────── 버튼에서 부르는 진입점 ─────────

        public void Next()
        {
            if (_pages.Count == 0 || CurrentPage >= _pages.Count) return;
            Show(CurrentPage + 1);
            Log("다음 슬라이드");
        }

        public void Prev()
        {
            if (_pages.Count == 0 || CurrentPage <= 1) return;
            Show(CurrentPage - 1);
            Log("이전 슬라이드");
        }

        /// <summary>PC 파일 탐색기를 열어 PDF를 고름.</summary>
        public void Load()
        {
            if (IsLoading) return;
            string path = OpenPdfDialog();
            if (string.IsNullOrEmpty(path)) { Log("불러오기 취소"); return; }
            _ = LoadPdfAsync(path);
        }

        public async Task LoadPdfAsync(string pdfPath)
        {
            IsLoading = true;
            SetLabel("불러오는 중…");
            try
            {
                string outDir = Path.Combine(Application.temporaryCachePath, "Slides", DateTime.Now.ToString("HHmmss_fff"));
                string script = Path.Combine(Application.streamingAssetsPath, "PdfToPng.ps1");
                int width = _renderWidth;
                string result = await Task.Run(() => RunPowerShell(script, pdfPath, outDir, width));
                var files = Directory.Exists(outDir) ? Directory.GetFiles(outDir, "page_*.png").OrderBy(f => f).ToArray() : new string[0];
                if (files.Length == 0) { Debug.LogError("[Slides] PDF 변환 실패: " + result); SetLabel("PDF를 열지 못했어요"); return; }

                foreach (var t in _pages) Destroy(t);
                _pages.Clear();
                foreach (var f in files)
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = Path.GetFileName(f) };
                    tex.LoadImage(File.ReadAllBytes(f));
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.anisoLevel = 4;
                    _pages.Add(tex);
                }
                PdfPath = pdfPath;
                Show(1);
                Log($"자료 불러오기: {Path.GetFileName(pdfPath)}");
                Debug.Log($"[Slides] {Path.GetFileName(pdfPath)} {_pages.Count}쪽 불러옴");
            }
            catch (Exception e)
            {
                Debug.LogError("[Slides] PDF 불러오기 실패: " + e.Message);
            }
            finally { IsLoading = false; }
        }

        // ───────── 내부 ─────────

        private void Show(int page)
        {
            CurrentPage = Mathf.Clamp(page, 1, _pages.Count);
            SetLabel($"{CurrentPage} / {_pages.Count}");
            if (_material == null) return;
            var tex = _pages[CurrentPage - 1];
            _material.mainTexture = tex;
            if (_material.HasProperty("_BaseMap")) _material.SetTexture("_BaseMap", tex);
            _material.color = Color.white;
            var scale = new Vector2(_flipX ? -1 : 1, _flipY ? -1 : 1);
            var offset = new Vector2(_flipX ? 1 : 0, _flipY ? 1 : 0);
            _material.mainTextureScale = scale; _material.mainTextureOffset = offset;
            if (_material.HasProperty("_BaseMap")) { _material.SetTextureScale("_BaseMap", scale); _material.SetTextureOffset("_BaseMap", offset); }

            if (_fitAspect && tex.height > 0)
            {
                // Plane 은 로컬 x·z, Quad 는 x·y 가 화면 면. 세로(높이)를 유지하고 가로만 비율에 맞춤
                bool isPlane = _screen.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null && mf.sharedMesh.name == "Plane";
                float aspect = (float)tex.width / tex.height;
                var s = _baseScale;
                if (isPlane) s.x = s.z * aspect; else s.x = s.y * aspect;
                _screen.transform.localScale = s;
            }
        }

        private void Log(string action)
        {
            var e = new SlideEvent { time = Time.unscaledTime, action = action, page = CurrentPage, pageCount = _pages.Count };
            _events.Add(e);
            Changed?.Invoke(e);
        }

        public string DescribeScene(Transform head)
        {
            if (head == null || _screen == null) return "";
            // 머리가 어디를 보든 '청중을 바라볼 때' 기준으로 설명 (화면은 보통 발표자 뒤쪽)
            Vector3 fwd = Vector3.ProjectOnPlane(_audienceFacing != null ? _audienceFacing.forward : head.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            string Pos(Transform t)
            {
                Vector3 d = t.position - head.position;
                int x = Mathf.RoundToInt(Vector3.Dot(d, right) * 100), y = Mathf.RoundToInt(d.y * 100), z = Mathf.RoundToInt(Vector3.Dot(d, fwd) * 100);
                string where = (z < -30 ? "뒤쪽 " : z > 30 ? "앞쪽 " : "") + (x < -30 ? "왼쪽" : x > 30 ? "오른쪽" : "가운데");
                return $"({x:+0;-0;0},{y:+0;-0;0},{z:+0;-0;0})cm, 발표자 {where}";
            }
            var sb = new StringBuilder();
            sb.Append($"# 장면 (청중을 바라볼 때 기준): 발표 자료(슬라이드) 화면 중심 {Pos(_screen.transform)}");
            if (_nextButton) sb.Append($" / 자료 넘김 버튼(이전·다음·불러오기, 손가락으로 누르는 버튼) {Pos(_nextButton)}");
            sb.Append('\n');
            sb.Append("#   발표자가 화면 쪽으로 몸을 돌려 손을 뻗으면 슬라이드를 가리키는 것이고, 버튼 쪽으로 손을 뻗어 누르는 동작은 자료 넘김 조작임.\n");
            return sb.ToString();
        }

        public string DescribeEvents(float from, float to, float recordStart)
        {
            var sb = new StringBuilder();
            foreach (var e in _events.Where(e => e.time >= from && e.time < to))
                sb.Append($"#   {e.time - recordStart:0.0}초 | {e.action} ({e.page}/{e.pageCount}쪽)\n");
            return sb.Length == 0 ? "" : "# 이 구간의 자료 조작:\n" + sb;
        }

        private static string RunPowerShell(string script, string pdf, string outDir, int width)
        {
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Pdf \"{pdf}\" -OutDir \"{outDir}\" -Width {width}")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(120000);
            return stdout + stderr;
        }

        private static string OpenPdfDialog() =>
            PresentationSimulator.Common.FileDialog.Open("PDF 파일\0*.pdf\0모든 파일\0*.*\0\0", "발표 자료(PDF) 불러오기");
    }
}
