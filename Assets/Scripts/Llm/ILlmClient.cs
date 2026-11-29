using System;
using System.Threading;
using System.Threading.Tasks;

namespace PresentationSimulator.Llm
{
    /// <summary>
    /// LLM 호출 공통 인터페이스. 평가·제스처 추출은 이것만 보고, 실제 제공자(ChatGPT 로그인, Meta LlmAgent 등)는 갈아 끼움.
    /// 요청마다 응답을 직접 돌려주므로 여러 곳에서 동시에 써도 응답이 섞이지 않음.
    /// </summary>
    public interface ILlmClient
    {
        /// <param name="instructions">지시문 (시스템 프롬프트 역할)</param>
        /// <param name="input">데이터 (사용자 메시지)</param>
        /// <returns>모델 응답 텍스트. 실패하면 LlmException.</returns>
        Task<string> CompleteAsync(string instructions, string input, CancellationToken ct = default);
    }

    /// <summary>파일(PDF 등)을 같이 보낼 수 있는 LLM.</summary>
    public interface ILlmAttachmentClient : ILlmClient
    {
        Task<string> CompleteAsync(string instructions, string input, System.Collections.Generic.IReadOnlyList<string> filePaths, CancellationToken ct = default);
    }

    public class LlmException : Exception
    {
        /// <summary>제공자가 준 오류 코드 (예: subscription_sharing_usage_limit_exceeded). 없으면 null.</summary>
        public string Code { get; }
        /// <summary>잠시 뒤 다시 시도하면 될 수도 있는 오류인지.</summary>
        public bool Retryable { get; }

        public LlmException(string message, string code = null, bool retryable = false, Exception inner = null)
            : base(message, inner)
        {
            Code = code;
            Retryable = retryable;
        }
    }
}
