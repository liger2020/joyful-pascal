using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Manages Cozy Study Desk prop visibility during open-floor dance mode and Cozy Desk
    /// lamp/skyline mood updates.
    /// </summary>
    internal sealed class CozyStudyDeskStageBuilder
    {
        private static readonly string[] OpenFloorHiddenDeskObjects =
        {
            "Desk_Chair",
            "Desk_Body",
            "HoloMonitor_Main",
            "HoloMonitor_Sub",
            "HoloKeyboard",
            "Prop_Saucer",
            "Prop_Teacup",
            "Prop_DeskLamp",
            "Prop_DeskPlant",
            "Prop_Plushie",
            "Prop_Notebook",
            "Prop_FountainPen",
            "Prop_Coaster",
            "Prop_InteractiveRadio",
            "DeskLampLightAnchor",
            "DeskLampLight",
            "Keepsake_SnowflakePaperweight",
            "Keepsake_SakuraPrism",
            "Keepsake_StarlightOrrery",
            "Keepsake_AcademyCrest",
            "Keepsake_MilestoneLantern",
            "Keepsake_MemoryHourglass",
            "Prop_FramedWallArt",
            "ForearmShadow_L",
            "ForearmShadow_R",
            "SaucerContactShadow",
            "CoasterContactShadow",
            "NotebookContactShadow"
        };

        private readonly Dictionary<GameObject, bool> _savedDeskPropStates = new Dictionary<GameObject, bool>();

        public Dictionary<GameObject, bool> SavedDeskPropStates => _savedDeskPropStates;

        public void ApplyCozyOpenFloorDeskVisibility(GameObject cozyStudyDeskRoot, bool hideForegroundDeskForDance)
        {
            if (cozyStudyDeskRoot == null)
            {
                return;
            }

            if (hideForegroundDeskForDance)
            {
                for (int i = 0; i < OpenFloorHiddenDeskObjects.Length; i++)
                {
                    Transform child = StageBuilderUtilities.FindDescendantRecursive(
                        cozyStudyDeskRoot.transform,
                        OpenFloorHiddenDeskObjects[i]);
                    if (child == null)
                    {
                        continue;
                    }

                    GameObject go = child.gameObject;
                    if (!_savedDeskPropStates.ContainsKey(go))
                    {
                        _savedDeskPropStates[go] = go.activeSelf;
                    }
                    if (go.activeSelf)
                    {
                        go.SetActive(false);
                    }
                }
            }
            else if (_savedDeskPropStates.Count > 0)
            {
                foreach (var kv in _savedDeskPropStates)
                {
                    if (kv.Key != null)
                    {
                        kv.Key.SetActive(kv.Value);
                    }
                }
                _savedDeskPropStates.Clear();
            }
        }

        public void ApplyMood(
            Light deskLampLight,
            Material windowSkylineMaterial,
            Color lampCol,
            float lampInt,
            Color skylineEm)
        {
            if (deskLampLight != null)
            {
                deskLampLight.color = lampCol;
                deskLampLight.intensity = lampInt;
                deskLampLight.range = 2.4f;
            }
            if (windowSkylineMaterial != null && windowSkylineMaterial.HasProperty("_EmissionColor"))
            {
                windowSkylineMaterial.SetColor("_EmissionColor", skylineEm);
            }
        }
    }
}
