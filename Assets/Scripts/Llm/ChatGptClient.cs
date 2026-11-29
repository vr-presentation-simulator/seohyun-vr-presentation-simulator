using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PresentationSimulator.Llm
{
    /// <summary>
    /// ChatGPT 플랜(Plus/Pro)으로 모델을 부르는 ILlmClient. Sign in with ChatGPT 공식 흐름, PC 전용.
    /// 처음 호출할 때 로그인이 안 돼 있으면 브라우저 로그인을 띄움. 인스펙터 우클릭 메뉴로 미리 로그인 가능.
    /// 사용량은 ChatGPT 플랜 한도(Codex와 공유)에서 빠짐.
    /// </summary>
    public class ChatGptClient : MonoBehaviour, ILlmAttachmentClient
    {
        private const string ResponsesUrl = ChatGptAuth.Resource + "/responses";
        private const string ModelsUrl = ChatGptAuth.Resource + "/models";

        [Tooltip("로그인 화면에 표시될 앱 이름 (첫 로그인 때만 쓰임)")]
        [SerializeField] private string _appName = "Presentation Simulator";

        [Tooltip("모델 slug. 비우면 계정에서 쓸 수 있는 첫 번째 모델. 우클릭 > 모델 목록 출력으로 확인")]
        [SerializeField] private string _model = "";

        [Tooltip("요청 하나의 최대 대기 시간(초)")]
        [SerializeField] private float _timeoutSec = 180f;

        private ChatGptAuth _auth;
        [NonSerialized] private string _resolvedModel; // 에디터 재로드 때 "" 로 저장되지 않게
        [NonSerialized] private string _resolvedFor;

        private ChatGptAuth Auth => _auth ??= new ChatGptAuth(_appName);

        public Task<string> CompleteAsync(string instructions, string input, CancellationToken ct = default)
            => CompleteAsync(instructions, input, null, ct);

        /// <summary>파일(PDF 등)을 첨부해 보냄. 파일은 base64로 요청에 포함 (input_file).</summary>
        public async Task<string> CompleteAsync(string instructions, string input, System.Collections.Generic.IReadOnlyList<string> filePaths, CancellationToken ct = default)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(_timeoutSec));

            string token = await Auth.GetAccessTokenAsync(false, ct);
            string model = await ResolveModelAsync(token, ct);
            Debug.Log($"[ChatGPT] ChatGPT 플랜 사용 중 · 모델 {model}");

            try
            {
                return await SendAsync(token, model, instructions, input, filePaths, timeout.Token);
            }
            catch (LlmException e) when (e.Code == "http_401")
            {
                // 액세스 토큰이 서버에서 거절됨 → 한 번 강제 갱신 후 재시도
                token = await Auth.GetAccessTokenAsync(true, ct);
                return await SendAsync(token, model, instructions, input, filePaths, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new LlmException($"ChatGPT 응답 시간 초과 ({_timeoutSec}초)", "timeout", retryable: true);
            }
        }

        private async Task<string> SendAsync(string token, string model, string instructions, string input,
            System.Collections.Generic.IReadOnlyList<string> filePaths, CancellationToken ct)
        {
            JToken content = input ?? "";
            if (filePaths != null && filePaths.Count > 0)
            {
                var parts = new JArray(new JObject { ["type"] = "input_text", ["text"] = input ?? "" });
                foreach (var path in filePaths)
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    string mime = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "application/octet-stream";
                    parts.Add(new JObject
                    {
                        ["type"] = "input_file",
                        ["filename"] = Path.GetFileName(path),
                        ["file_data"] = "data:" + mime + ";base64," + Convert.ToBase64String(bytes),
                    });
                }
                content = parts;
            }
            var body = new JObject
            {
                ["model"] = model,
                ["input"] = new JArray(new JObject { ["role"] = "user", ["content"] = content }),
                ["store"] = false,
                ["stream"] = true,
            };
            if (!string.IsNullOrEmpty(instructions)) body["instructions"] = instructions;

            using var req = new HttpRequestMessage(HttpMethod.Post, ResponsesUrl)
            {
                Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Accept.ParseAdd("text/event-stream");

            using var resp = await ChatGptAuth.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                string text = await resp.Content.ReadAsStringAsync();
                JObject err = ChatGptAuth.TryParse(text);
                int status = (int)resp.StatusCode;
                string code = err?["error"]?["code"]?.ToString();
                string msg = err?["error"]?["message"]?.ToString() ?? err?["detail"]?.ToString() ?? text;
                if (status == 401 && code == null) code = "http_401";
                throw MakeError(code, $"ChatGPT 요청 실패 ({status}): {msg}", status >= 500 || status == 429);
            }

            var sb = new StringBuilder();
            using var stream = await resp.Content.ReadAsStreamAsync();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var data = new StringBuilder();
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
            {
                ct.ThrowIfCancellationRequested();
                if (line.StartsWith("data:"))
                {
                    data.Append(line.Substring(5).TrimStart());
                    continue;
                }
                if (line.Length != 0 || data.Length == 0) continue;

                // 빈 줄 = SSE 이벤트 하나 끝
                JObject ev = ChatGptAuth.TryParse(data.ToString());
                data.Clear();
                if (ev == null) continue;

                switch (ev["type"]?.ToString())
                {
                    case "response.output_text.delta":
                        sb.Append(ev["delta"]?.ToString());
                        break;
                    case "response.completed":
                        return sb.ToString();
                    case "response.incomplete":
                        throw new LlmException("ChatGPT 응답이 중간에 끊김 (incomplete)", "response_incomplete", retryable: true);
                    case "response.failed":
                    case "error":
                    {
                        JToken e = ev["response"]?["error"] ?? ev["error"] ?? ev;
                        throw MakeError(e["code"]?.ToString(), "ChatGPT 응답 실패: " + (e["message"]?.ToString() ?? ev.ToString(Formatting.None)), false);
                    }
                }
            }
            throw new LlmException("ChatGPT 스트림이 완료 신호 없이 끝남", "stream_interrupted", retryable: true);
        }

        private static LlmException MakeError(string code, string message, bool retryable)
        {
            switch (code)
            {
                case "subscription_sharing_usage_limit_exceeded":
                    Debug.LogWarning($"[ChatGPT] ChatGPT 플랜 사용 한도 도달. 사용량 관리: {ChatGptAuth.UsageUrl}");
                    return new LlmException("ChatGPT 플랜 사용 한도에 도달함. " + ChatGptAuth.UsageUrl, code);
                case "subscription_sharing_usage_unavailable":
                case "subscription_sharing_user_unavailable":
                    return new LlmException(message, code, retryable: true);
                case "subscription_sharing_user_not_eligible":
                    return new LlmException("이 계정/워크스페이스는 ChatGPT 플랜 사용이 불가함 (Plus/Pro 필요). " + message, code);
                default:
                    return new LlmException(message, code, retryable);
            }
        }

        private async Task<string> ResolveModelAsync(string token, CancellationToken ct)
        {
            string wanted = (_model ?? "").Trim();
            if (!string.IsNullOrEmpty(_resolvedModel) && _resolvedFor == wanted) return _resolvedModel;

            var list = await ListModelsAsync(token, ct);
            if (list.Length == 0) throw new LlmException("쓸 수 있는 모델이 없음");
            if (wanted.Length == 0)
            {
                _resolvedModel = list[0].slug;
            }
            else
            {
                // ID(gpt-6.2-sol)든 표시 이름(GPT-6.2 Sol)이든 받아서 ID로 바꿈
                string Norm(string s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                var hit = list.FirstOrDefault(m => Norm(m.slug) == Norm(wanted) || Norm(m.name) == Norm(wanted));
                _resolvedModel = hit.slug ?? throw new LlmException(
                    $"모델 '{wanted}'을(를) 이 계정에서 쓸 수 없음. 우클릭 > 모델 목록 출력으로 확인하세요.");
            }
            _resolvedFor = wanted;
            return _resolvedModel;
        }

        private static async Task<(string slug, string name)[]> ListModelsAsync(string token, CancellationToken ct)
        {
            JObject json = await ChatGptAuth.GetJsonAsync(ModelsUrl, ct, token);
            return (json["models"] as JArray ?? new JArray())
                .Where(m => m["visibility"]?.ToString() == "list")
                .Select(m => (m["slug"]?.ToString(), m["display_name"]?.ToString()))
                .Where(m => !string.IsNullOrEmpty(m.Item1))
                .ToArray();
        }

        // ---------- 인스펙터 우클릭 메뉴 ----------

        [ContextMenu("ChatGPT 로그인")]
        private async void MenuSignIn()
        {
            try { await Auth.SignInAsync(); }
            catch (Exception e) { Debug.LogError("[ChatGPT] " + e.Message); }
        }

        [ContextMenu("ChatGPT 로그아웃")]
        private async void MenuSignOut()
        {
            try { await Auth.SignOutAsync(); }
            catch (Exception e) { Debug.LogError("[ChatGPT] " + e.Message); }
        }

        [ContextMenu("모델 목록 출력")]
        private async void MenuListModels()
        {
            try
            {
                string token = await Auth.GetAccessTokenAsync();
                var list = await ListModelsAsync(token, default);
                Debug.Log("[ChatGPT] 쓸 수 있는 모델 (slug = 표시 이름):\n" + string.Join("\n", list.Select(m => $"{m.slug} = {m.name}")));
            }
            catch (Exception e) { Debug.LogError("[ChatGPT] " + e.Message); }
        }

        [ContextMenu("테스트 호출")]
        private async void MenuTest()
        {
            try
            {
                string r = await CompleteAsync("한 문장으로 짧게 답하세요.", "연결 테스트입니다. '연결 성공'이라고 답해 주세요.");
                Debug.Log("[ChatGPT] 테스트 응답: " + r);
            }
            catch (Exception e) { Debug.LogError("[ChatGPT] " + e.Message); }
        }

        [ContextMenu("사용량 관리 열기")]
        private void MenuOpenUsage() => Application.OpenURL(ChatGptAuth.UsageUrl);
    }
}
