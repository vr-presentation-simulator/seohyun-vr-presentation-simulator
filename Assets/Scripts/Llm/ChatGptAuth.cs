using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PresentationSimulator.Llm
{
    /// <summary>
    /// Sign in with ChatGPT (오픈소스·로컬 개인 프로젝트용 공식 흐름) 로그인/토큰 관리.
    /// 문서: https://developers.openai.com/siwc/token-sharing-open-source/sign-in
    ///
    /// - 시스템 브라우저 + 127.0.0.1 루프백 + PKCE. 클라이언트 시크릿/API 키 없음.
    /// - 첫 로그인은 client_id=dynamic_agent_client 로 보내고, 콜백으로 받은 발급 client_id를 저장해 계속 씀.
    /// - 토큰은 %APPDATA%/PresentationSimulator/chatgpt-auth.json 에 저장 (프로젝트 폴더 밖, git에 안 올라감).
    /// </summary>
    public sealed class ChatGptAuth
    {
        public const string Issuer = "https://auth.openai.com";
        public const string Resource = "https://api.openai.com/v1";
        public const string UsageUrl = "https://chatgpt.com/settings/usage";

        private const string AuthorizeUrl = Issuer + "/api/accounts/authorize";
        private const string TokenUrl = Issuer + "/api/accounts/oauth/token";
        private const string DiscoveryUrl = Issuer + "/.well-known/openid-configuration";
        private const string Scopes = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
        private const string PlanScope = "chatgpt.tokens.use.direct";
        private const string FirstClientId = "dynamic_agent_client";
        private const string CallbackPath = "/auth/callback";
        private const int PreferredPort = 1455;
        private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

        // 리프레시 토큰이 더 못 쓰게 된 경우 (문서 errors-and-recovery). 이때만 토큰을 지우고 다시 로그인.
        private static readonly HashSet<string> TerminalRefreshErrors = new HashSet<string>
        {
            "invalid_grant", "invalid_refresh_token", "token_expired", "refresh_token_expired",
            "refresh_token_invalidated", "refresh_token_reused"
        };

        internal static readonly HttpClient Http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        private readonly string _appName;
        private readonly string _storePath;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private Record _rec;

        /// <summary>저장된 계정 이메일 (로그인 안 했으면 null).</summary>
        public string Email => Load().email;
        public bool HasCredentials => !string.IsNullOrEmpty(Load().refresh_token) || !string.IsNullOrEmpty(Load().access_token);

        public ChatGptAuth(string appName)
        {
            _appName = appName;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PresentationSimulator");
            _storePath = Path.Combine(dir, "chatgpt-auth.json");
        }

        /// <summary>유효한 액세스 토큰. 필요하면 갱신하거나 브라우저 로그인을 띄움.</summary>
        public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            try
            {
                Record r = Load();
                if (!forceRefresh && !string.IsNullOrEmpty(r.access_token) && r.ExpiresAtUtc - RefreshMargin > DateTime.UtcNow)
                    return r.access_token;

                if (!string.IsNullOrEmpty(r.refresh_token) && !string.IsNullOrEmpty(r.client_id))
                {
                    if (await TryRefreshAsync(r, ct)) return _rec.access_token;
                }

                await SignInCoreAsync(ct);
                return _rec.access_token;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>브라우저로 로그인 (이미 로그인돼 있어도 다시).</summary>
        public async Task SignInAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            try { await SignInCoreAsync(ct); }
            finally { _gate.Release(); }
        }

        /// <summary>리프레시 토큰 폐기 후 로컬 토큰 삭제. 발급 client_id와 host id는 남겨서 다음 로그인 때 재사용.</summary>
        public async Task SignOutAsync(CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            try
            {
                Record r = Load();
                if (!string.IsNullOrEmpty(r.refresh_token) && !string.IsNullOrEmpty(r.client_id))
                {
                    bool revoked = false;
                    try
                    {
                        string endpoint = (await GetJsonAsync(DiscoveryUrl, ct))["revocation_endpoint"]?.ToString();
                        for (int attempt = 0; attempt < 2 && !revoked && endpoint != null; attempt++)
                        {
                            if (attempt > 0) await Task.Delay(300, ct);
                            var form = new FormUrlEncodedContent(new Dictionary<string, string>
                            {
                                ["token"] = r.refresh_token,
                                ["token_type_hint"] = "refresh_token",
                                ["client_id"] = r.client_id,
                            });
                            using var resp = await Http.PostAsync(endpoint, form, ct);
                            revoked = resp.IsSuccessStatusCode;
                        }
                    }
                    catch (Exception e) when (!(e is OperationCanceledException))
                    {
                        Debug.LogWarning("[ChatGPT] 토큰 폐기 요청 실패: " + e.Message);
                    }
                    if (!revoked)
                        Debug.LogWarning("[ChatGPT] 서버 쪽 연결 해제를 확인 못 함. ChatGPT 설정에서 이 앱 연결을 직접 끊어 주세요.");
                }
                r.ClearTokens();
                Save(r);
                Debug.Log("[ChatGPT] 로그아웃");
            }
            finally
            {
                _gate.Release();
            }
        }

        // ---------- 로그인 ----------

        private async Task SignInCoreAsync(CancellationToken ct)
        {
            Record r = Load();
            if (string.IsNullOrEmpty(r.ext_agent_host_id))
            {
                r.ext_agent_host_id = "urn:uuid:" + Guid.NewGuid().ToString("D");
                Save(r);
            }

            string state = RandomUrlSafe(32);
            string nonce = RandomUrlSafe(32);
            string verifier = RandomUrlSafe(32);
            string challenge;
            using (var sha = SHA256.Create())
                challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

            TcpListener listener = StartListener(out int port);
            string redirectUri = $"http://127.0.0.1:{port}{CallbackPath}";
            try
            {
                bool firstRegistration = string.IsNullOrEmpty(r.client_id);
                var q = new List<KeyValuePair<string, string>>
                {
                    new("client_id", firstRegistration ? FirstClientId : r.client_id),
                    new("response_type", "code"),
                    new("redirect_uri", redirectUri),
                    new("scope", Scopes),
                    new("resource", Resource),
                    new("state", state),
                    new("nonce", nonce),
                    new("code_challenge_method", "S256"),
                    new("code_challenge", challenge),
                    new("ext_agent_host_id", r.ext_agent_host_id),
                };
                if (firstRegistration) q.Add(new("agent_name_hint", _appName));
                if (!string.IsNullOrEmpty(r.email)) q.Add(new("login_hint", r.email));

                string url = AuthorizeUrl + "?" + string.Join("&", q.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
                Debug.Log("[ChatGPT] 브라우저에서 ChatGPT 로그인을 진행하세요 (Sign in with ChatGPT).");
                Application.OpenURL(url);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(SignInTimeout);
                Dictionary<string, string> cb = await WaitForCallbackAsync(listener, port, state, timeout.Token);

                if (cb.TryGetValue("error", out string err))
                    throw new LlmException($"ChatGPT 로그인 거부/실패: {err}", err);
                if (!cb.TryGetValue("code", out string code) || string.IsNullOrEmpty(code))
                    throw new LlmException("ChatGPT 로그인 콜백에 code가 없음", "invalid_request");

                // 발급 client_id는 코드 교환 전에 먼저 저장 (재시도 때 클라이언트가 중복 등록되지 않게)
                if (cb.TryGetValue("client_id", out string issued) && !string.IsNullOrEmpty(issued) && issued != r.client_id)
                {
                    r.client_id = issued;
                    Save(r);
                }
                if (string.IsNullOrEmpty(r.client_id))
                    throw new LlmException("발급된 client_id를 받지 못함", "registration_incomplete");

                JObject tok = await PostTokenAsync(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = r.client_id,
                    ["code"] = code,
                    ["code_verifier"] = verifier,
                    ["redirect_uri"] = redirectUri,
                    ["resource"] = Resource,
                }, ct);

                ApplyTokenResponse(r, tok, nonce, null);
                Save(r);
                Debug.Log($"[ChatGPT] 로그인 완료: {r.email}");
            }
            finally
            {
                listener.Stop();
            }
        }

        private static TcpListener StartListener(out int port)
        {
            // 문서 예시 포트(1455)를 먼저 쓰고, 막혀 있으면 OS가 주는 빈 포트 (경로·호스트는 그대로, 포트만 바뀌는 건 허용됨)
            foreach (int p in new[] { PreferredPort, 0 })
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    port = ((IPEndPoint)l.LocalEndpoint).Port;
                    return l;
                }
                catch (SocketException) { }
            }
            throw new LlmException("로그인 콜백용 로컬 포트를 열 수 없음", "callback_port_unavailable");
        }

        /// <summary>127.0.0.1 루프백으로 오는 GET /auth/callback 을 기다림. state가 맞는 요청만 받음.</summary>
        private static async Task<Dictionary<string, string>> WaitForCallbackAsync(TcpListener listener, int port, string state, CancellationToken ct)
        {
            using (ct.Register(listener.Stop))
            {
                while (true)
                {
                    TcpClient client;
                    try { client = await listener.AcceptTcpClientAsync(); }
                    catch (Exception) when (ct.IsCancellationRequested)
                    {
                        throw new LlmException("ChatGPT 로그인 시간 초과 또는 취소", "cancelled");
                    }

                    using (client)
                    {
                        var stream = client.GetStream();
                        var reader = new StreamReader(stream, Encoding.ASCII);
                        string requestLine = await reader.ReadLineAsync();
                        string host = null;
                        string line;
                        while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                        {
                            if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) host = line.Substring(5).Trim();
                        }

                        string[] parts = requestLine?.Split(' ');
                        bool ok = parts != null && parts.Length >= 2 && parts[0] == "GET" && host == $"127.0.0.1:{port}";
                        Dictionary<string, string> query = null;
                        if (ok)
                        {
                            string target = parts[1];
                            int qi = target.IndexOf('?');
                            string path = qi >= 0 ? target.Substring(0, qi) : target;
                            query = ParseQuery(qi >= 0 ? target.Substring(qi + 1) : "");
                            ok = path == CallbackPath && query.TryGetValue("state", out string s) && s == state;
                        }

                        string body = ok
                            ? "<html><meta charset='utf-8'><body style='font-family:sans-serif'><h2>ChatGPT 로그인 완료</h2>이 창을 닫고 앱으로 돌아가세요.</body></html>"
                            : "<html><meta charset='utf-8'><body>잘못된 요청</body></html>";
                        byte[] bytes = Encoding.UTF8.GetBytes(body);
                        string head = $"HTTP/1.1 {(ok ? "200 OK" : "400 Bad Request")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                        byte[] headBytes = Encoding.ASCII.GetBytes(head);
                        await stream.WriteAsync(headBytes, 0, headBytes.Length);
                        await stream.WriteAsync(bytes, 0, bytes.Length);

                        if (ok) return query;
                    }
                }
            }
        }

        // ---------- 갱신 ----------

        private async Task<bool> TryRefreshAsync(Record r, CancellationToken ct)
        {
            try
            {
                JObject tok = await PostTokenAsync(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = r.client_id,
                    ["refresh_token"] = r.refresh_token,
                    ["resource"] = Resource,
                }, ct);
                ApplyTokenResponse(r, tok, null, r.subject);
                Save(r); // 새 리프레시 토큰으로 바뀌므로 바로 저장
                return true;
            }
            catch (LlmException e) when (e.Code != null && TerminalRefreshErrors.Contains(e.Code))
            {
                Debug.LogWarning($"[ChatGPT] 저장된 로그인이 만료됨 ({e.Code}). 다시 로그인합니다.");
                r.ClearTokens();
                Save(r);
                return false;
            }
        }

        // ---------- 공통 ----------

        private static async Task<JObject> PostTokenAsync(Dictionary<string, string> form, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(form) };
            req.Headers.Accept.ParseAdd("application/json");
            using var resp = await Http.SendAsync(req, ct);
            string text = await resp.Content.ReadAsStringAsync();
            JObject json = TryParse(text);
            if (!resp.IsSuccessStatusCode)
            {
                string code = json?["error"]?.Type == JTokenType.String ? json["error"].ToString() : json?["error"]?["code"]?.ToString();
                string desc = json?["error_description"]?.ToString() ?? json?["detail"]?.ToString() ?? text;
                throw new LlmException($"토큰 요청 실패 ({(int)resp.StatusCode}): {code} {desc}", code,
                    retryable: (int)resp.StatusCode >= 500);
            }
            if (json == null) throw new LlmException("토큰 응답을 읽을 수 없음", "invalid_token_response");
            return json;
        }

        private static void ApplyTokenResponse(Record r, JObject tok, string expectedNonce, string expectedSubject)
        {
            string tokenType = tok["token_type"]?.ToString();
            string access = tok["access_token"]?.ToString();
            if (string.IsNullOrEmpty(access) || !string.Equals(tokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
                throw new LlmException("토큰 응답 형식이 이상함", "invalid_token_response");

            string scope = tok["scope"]?.ToString();
            if (!string.IsNullOrEmpty(scope)) r.scopes = scope.Split(' ');

            string idToken = tok["id_token"]?.ToString();
            if (!string.IsNullOrEmpty(idToken))
            {
                // 서명 검증은 생략: 토큰 엔드포인트에서 TLS로 직접 받은 ID 토큰이므로
                // OIDC Core 3.1.3.7(6)에 따라 TLS 서버 검증으로 대신함. 나머지 클레임은 확인.
                JObject claims = DecodeJwtPayload(idToken);
                if (claims["iss"]?.ToString() != Issuer)
                    throw new LlmException("ID 토큰 발급자가 다름", "invalid_id_token");
                var aud = claims["aud"];
                bool audOk = aud is JArray arr ? arr.Any(a => a.ToString() == r.client_id) : aud?.ToString() == r.client_id;
                if (!audOk) throw new LlmException("ID 토큰 대상(aud)이 다름", "invalid_id_token");
                if (expectedNonce != null && claims["nonce"]?.ToString() != expectedNonce)
                    throw new LlmException("ID 토큰 nonce가 다름", "invalid_id_token");
                string sub = claims["sub"]?.ToString();
                if (expectedSubject != null && sub != expectedSubject)
                    throw new LlmException("갱신된 토큰의 계정이 저장된 계정과 다름", "account_mismatch");
                r.subject = sub;
                r.email = claims["email"]?.ToString() ?? r.email;
                r.id_token = idToken;
            }

            r.access_token = access;
            string refresh = tok["refresh_token"]?.ToString();
            if (!string.IsNullOrEmpty(refresh)) r.refresh_token = refresh;
            int expiresIn = tok["expires_in"]?.Value<int>() ?? 3600;
            r.expires_at = DateTime.UtcNow.AddSeconds(expiresIn).ToString("o");
            r.token_type = "Bearer";
            r.saved_at = DateTime.UtcNow.ToString("o");

            if (r.scopes == null || !r.scopes.Contains(PlanScope))
                throw new LlmException("로그인은 됐지만 ChatGPT 플랜 사용 권한(chatgpt.tokens.use.direct)이 승인되지 않음. 다시 로그인해서 승인해 주세요.",
                    "plan_usage_not_granted");
        }

        internal static async Task<JObject> GetJsonAsync(string url, CancellationToken ct, string bearer = null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (bearer != null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
            using var resp = await Http.SendAsync(req, ct);
            string text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new LlmException($"GET {url} 실패 ({(int)resp.StatusCode}): {text}");
            return TryParse(text) ?? throw new LlmException($"GET {url} 응답이 JSON이 아님");
        }

        internal static JObject TryParse(string text)
        {
            try { return JObject.Parse(text); }
            catch (Exception) { return null; }
        }

        private static JObject DecodeJwtPayload(string jwt)
        {
            string[] parts = jwt.Split('.');
            if (parts.Length < 2) throw new LlmException("ID 토큰 형식 오류", "invalid_id_token");
            string p = parts[1].Replace('-', '+').Replace('_', '/');
            p = p.PadRight(p.Length + (4 - p.Length % 4) % 4, '=');
            return JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(p)));
        }

        private static Dictionary<string, string> ParseQuery(string q)
        {
            var d = new Dictionary<string, string>();
            foreach (string pair in q.Split('&'))
            {
                if (pair.Length == 0) continue;
                int i = pair.IndexOf('=');
                string k = Uri.UnescapeDataString((i >= 0 ? pair.Substring(0, i) : pair).Replace('+', ' '));
                string v = i >= 0 ? Uri.UnescapeDataString(pair.Substring(i + 1).Replace('+', ' ')) : "";
                d[k] = v;
            }
            return d;
        }

        private static string RandomUrlSafe(int bytes)
        {
            var b = new byte[bytes];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Base64Url(b);
        }

        private static string Base64Url(byte[] b) =>
            Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private Record Load()
        {
            if (_rec != null) return _rec;
            try
            {
                if (File.Exists(_storePath))
                    _rec = JsonConvert.DeserializeObject<Record>(File.ReadAllText(_storePath));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatGPT] 저장된 로그인 정보를 읽지 못함: " + e.Message);
            }
            return _rec ??= new Record();
        }

        private void Save(Record r)
        {
            _rec = r;
            Directory.CreateDirectory(Path.GetDirectoryName(_storePath));
            string tmp = _storePath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(r, Formatting.Indented), new UTF8Encoding(false));
            if (File.Exists(_storePath)) File.Replace(tmp, _storePath, null);
            else File.Move(tmp, _storePath);
        }

        /// <summary>문서 예시(sign-in 5절) 형식을 따른 저장 레코드.</summary>
        [Serializable]
        private sealed class Record
        {
            public string email;
            public string issuer = Issuer;
            public string subject;
            public string client_id;
            public string ext_agent_host_id;
            public string id_token;
            public string access_token;
            public string refresh_token;
            public string token_type;
            public string expires_at;
            public string[] scopes;
            public string saved_at;

            [JsonIgnore]
            public DateTime ExpiresAtUtc =>
                DateTime.TryParse(expires_at, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : DateTime.MinValue;

            public void ClearTokens()
            {
                id_token = access_token = refresh_token = expires_at = null;
                scopes = null;
            }
        }
    }
}
