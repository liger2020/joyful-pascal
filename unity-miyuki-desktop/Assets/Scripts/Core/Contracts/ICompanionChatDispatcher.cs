using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;

namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Decouples chat/barge-in dispatchers (such as Push-to-Talk) from the concrete UI assembly.
    /// </summary>
    public interface ICompanionChatDispatcher
    {
        void InterruptActiveSpeechAndChat();
        Task<LlmChatResponse> SendChatMessageAsync(
            string rawMessage,
            bool isClipboardAssist = false,
            string displayUserSummary = null);
    }
}
