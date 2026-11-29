using System.Threading;
using System.Threading.Tasks;
using Meta.XR.BuildingBlocks.AIBlocks;
using UnityEngine;

namespace PresentationSimulator.Llm
{
    /// <summary>
    /// 기존 Meta LlmAgent(Building Block)를 ILlmClient로 쓰게 해 주는 어댑터.
    /// LlmAgent는 응답을 이벤트로만 주고 요청 구분이 없어서, 여기서 한 번에 하나씩만 보냄.
    /// </summary>
    public class LlmAgentClient : MonoBehaviour, ILlmClient
    {
        [SerializeField] private LlmAgent _agent;

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private TaskCompletionSource<string> _pending;

        private void OnEnable() => _agent.onResponseReceived.AddListener(OnResponse);
        private void OnDisable() => _agent.onResponseReceived.RemoveListener(OnResponse);

        public async Task<string> CompleteAsync(string instructions, string input, CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            try
            {
                _pending = new TaskCompletionSource<string>();
                string prompt = string.IsNullOrEmpty(instructions) ? input : instructions + "\n\n" + input;
                await _agent.SendPromptAsync(prompt, null); // 이미지 없이 텍스트만
                using (ct.Register(() => _pending.TrySetCanceled()))
                {
                    string result = await _pending.Task;
                    if (string.IsNullOrWhiteSpace(result))
                        throw new LlmException("LlmAgent 응답이 비었거나 오류", retryable: true);
                    return result;
                }
            }
            finally
            {
                _pending = null;
                _gate.Release();
            }
        }

        private void OnResponse(string text) => _pending?.TrySetResult(text);
    }
}
