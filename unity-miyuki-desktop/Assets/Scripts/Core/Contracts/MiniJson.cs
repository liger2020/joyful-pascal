using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Compatibility shim delegating to the shared <see cref="MiyukiMiniJson"/> implementation
    /// in <c>com.joyfulpascal.miyuki.core</c>.
    /// </summary>
    public static class MiniJson
    {
        public const int MaxNestingDepth = MiyukiMiniJson.MaxNestingDepth;

        public static bool TryDeserialize(
            string json,
            out object value,
            out string error,
            bool allowNonFiniteLiterals = false,
            int maxDepth = MaxNestingDepth)
        {
            return MiyukiMiniJson.TryDeserialize(json, out value, out error, allowNonFiniteLiterals, maxDepth);
        }

        public static string Serialize(object value, bool prettyPrint = false)
        {
            return MiyukiMiniJson.Serialize(value, prettyPrint);
        }
    }
}
