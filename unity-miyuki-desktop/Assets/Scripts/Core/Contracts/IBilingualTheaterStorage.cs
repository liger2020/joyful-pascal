using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// DPAPI-encrypted storage contract for Feature #20 (C9) Bilingual EN-JA Roleplay &amp; Lyric-Shadowing Theater.
    /// STRICT PRIVACY INVARIANT: Persists lightweight preferences, best phrase scores, and completed scenario IDs ONLY.
    /// Raw microphone PCM / voice recordings are NEVER persisted to disk.
    /// </summary>
    public interface IBilingualTheaterStorage
    {
        BilingualTheaterStateDto LoadBilingualTheaterState();
        void SaveBilingualTheaterState(BilingualTheaterStateDto state);
    }
}
