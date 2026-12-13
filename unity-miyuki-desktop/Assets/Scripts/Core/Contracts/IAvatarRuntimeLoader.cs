using System.Threading;
using System.Threading.Tasks;

namespace JoyfulPascal.Desktop.Desktop
{
    /// <summary>
    /// Outcome of a runtime custom VRM load operation.
    /// </summary>
    public readonly struct AvatarLoadResult
    {
        public readonly bool Success;
        public readonly string ActivePath;
        public readonly string ErrorMessage;

        public AvatarLoadResult(bool success, string activePath, string errorMessage = null)
        {
            Success = success;
            ActivePath = activePath ?? string.Empty;
            ErrorMessage = errorMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// Loads validated custom .vrm avatars at runtime and restores the bundled default avatar.
    /// </summary>
    public interface IAvatarRuntimeLoader
    {
        bool IsCustomAvatarActive { get; }
        string ActiveModelPath { get; }

        Task<AvatarLoadResult> LoadCustomVrmAsync(string sourceFilePath, CancellationToken cancellationToken = default);
        void ResetToDefaultAvatar();
    }
}
