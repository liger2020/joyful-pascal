#if UNITY_EDITOR
using JoyfulPascal.Desktop.Avatar;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Editor
{
    [CustomEditor(typeof(MiyukiBackdropController))]
    public sealed class MiyukiBackdropControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var ctrl = (MiyukiBackdropController)target;

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Quick Background Preset Switcher (Edit & Play Mode)", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = ctrl.ActivePreset == StudioBackdropPreset.CozyStudyDesk
                ? new Color(0.43f, 0.91f, 0.72f)
                : Color.white;
            if (GUILayout.Button("Default: Cozy Study Desk", GUILayout.Height(30f)))
            {
                Undo.RecordObject(ctrl, "Switch to Cozy Study Desk");
                ctrl.SetPreset(StudioBackdropPreset.CozyStudyDesk);
                SyncBridgeAndMarkDirty("Cozy Study Desk", ctrl);
            }

            GUI.backgroundColor = ctrl.ActivePreset == StudioBackdropPreset.AnimeRoom
                ? new Color(0.43f, 0.91f, 0.72f)
                : Color.white;
            if (GUILayout.Button("Option A: 2.5D Anime Room", GUILayout.Height(30f)))
            {
                Undo.RecordObject(ctrl, "Switch to 2.5D Anime Room");
                ctrl.SetPreset(StudioBackdropPreset.AnimeRoom);
                SyncBridgeAndMarkDirty("Anime Room", ctrl);
            }

            GUI.backgroundColor = ctrl.ActivePreset == StudioBackdropPreset.StudioStage
                ? new Color(0.43f, 0.91f, 0.72f)
                : Color.white;
            if (GUILayout.Button("Option B: Studio Stage (WebGL)", GUILayout.Height(30f)))
            {
                Undo.RecordObject(ctrl, "Switch to Studio Stage");
                ctrl.SetPreset(StudioBackdropPreset.StudioStage);
                SyncBridgeAndMarkDirty("Studio Stage", ctrl);
            }
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8f);
            DrawDefaultInspector();
        }

        private static void SyncBridgeAndMarkDirty(string presetName, MiyukiBackdropController ctrl)
        {
            var bridge = Object.FindAnyObjectByType<MiyukiUnityBridge>();
            if (bridge != null)
            {
                bridge.SetBackdropPreset(presetName);
                EditorUtility.SetDirty(bridge);
            }
            EditorUtility.SetDirty(ctrl);
            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
                SceneView.RepaintAll();
            }
        }
    }
}
#endif
