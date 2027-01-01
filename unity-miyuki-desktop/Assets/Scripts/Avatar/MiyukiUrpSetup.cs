using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Avatar
{
    /// <summary>
    /// Concrete Desktop URP Post-Processing &amp; 3-Point Lighting Rig component.
    /// Preserves the Desktop scene script GUID and Desktop calibrated MToon10 defaults.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class MiyukiUrpSetup : MiyukiUrpSetupBase
    {
        public MiyukiUrpSetup()
        {
            bloomThreshold = 1.25f;
            bloomIntensity = 0.08f;
            bloomScatter = 0.36f;
            colorContrast = 14.0f;
            colorSaturation = 9.0f;
        }
    }
}
