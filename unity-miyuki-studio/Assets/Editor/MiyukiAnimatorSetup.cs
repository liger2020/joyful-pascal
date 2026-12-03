#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace JoyfulPascal.Companion.Editor
{
    /// <summary>
    /// Programmatic authoring and validation for Shiba Miyuki's 54-bone Humanoid
    /// multi-layer AnimatorController and AvatarMask.
    /// </summary>
    public static class MiyukiAnimatorSetup
    {
        private const string ModelsDir = "Assets/Models";
        private const string ControllerPath = "Assets/Models/MiyukiAnimatorController.controller";
        private const string MaskPath = "Assets/Models/UpperBodyMask.mask";

        [MenuItem("Miyuki Studio/Setup Humanoid Animator & Mask")]
        public static void BatchSetupAnimator()
        {
            Debug.Log("[MiyukiAnimatorSetup] Starting Humanoid Animator & AvatarMask authoring...");

            if (!Directory.Exists(ModelsDir))
            {
                Directory.CreateDirectory(ModelsDir);
            }

            // 1. Author UpperBody AvatarMask
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            if (mask == null)
            {
                mask = new AvatarMask();
                AssetDatabase.CreateAsset(mask, MaskPath);
            }

            // Configure humanoid body parts:
            // Upper body: Head, Left Arm, Right Arm, Upper Body enabled.
            // Lower body: Root, Body (lower), Left Leg, Right Leg disabled.
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);
            EditorUtility.SetDirty(mask);
            Debug.Log($"[MiyukiAnimatorSetup] UpperBodyMask configured at {MaskPath}");

            // 2. Author 4-Layer AnimatorController
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            }

            // Parameters
            EnsureParameter(controller, "GestureIndex", AnimatorControllerParameterType.Int);
            EnsureParameter(controller, "IsSpeaking", AnimatorControllerParameterType.Bool);
            EnsureParameter(controller, "HeadpatTrigger", AnimatorControllerParameterType.Trigger);

            string[] gestureNames = new[] { "Idle", "Wave", "Peace", "Nod", "Think", "Bow", "Headpat_React" };

            // Layer 0: Base Full-Body Layer
            AnimatorControllerLayer baseLayer = controller.layers[0];
            baseLayer.name = "Base Full-Body Layer";
            baseLayer.defaultWeight = 1.0f;
            baseLayer.blendingMode = AnimatorLayerBlendingMode.Override;

            AnimatorStateMachine baseSm = baseLayer.stateMachine;
            ClearStateMachine(baseSm);

            AnimatorState idleState = baseSm.AddState("Idle");
            baseSm.defaultState = idleState;

            foreach (var gName in gestureNames)
            {
                if (gName == "Idle") continue;
                AnimatorState state = baseSm.AddState(gName);
                var toGesture = baseSm.AddAnyStateTransition(state);
                toGesture.hasExitTime = false;
                toGesture.duration = 0.25f;

                var backToIdle = state.AddTransition(idleState);
                backToIdle.hasExitTime = true;
                backToIdle.exitTime = 0.90f;
                backToIdle.duration = 0.25f;
            }

            controller.layers[0] = baseLayer;

            // Layer 1: Upper-Body Gesture Layer
            EnsureLayer(controller, "Upper-Body Gesture Layer", 1.0f, AnimatorLayerBlendingMode.Override, mask);

            // Layer 2: Additive Breathing/Head Layer
            EnsureLayer(controller, "Additive Breathing/Head Layer", 0.65f, AnimatorLayerBlendingMode.Additive, null);

            // Layer 3: Facial/Viseme Layer
            EnsureLayer(controller, "Facial/Viseme Layer", 1.0f, AnimatorLayerBlendingMode.Override, null);

            AssetDatabase.SaveAssets();
            Debug.Log($"[MiyukiAnimatorSetup] Multi-layer AnimatorController successfully configured with {controller.layers.Length} layers at {ControllerPath}");

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
        {
            foreach (var param in controller.parameters)
            {
                if (param.name == name) return;
            }
            controller.AddParameter(name, type);
        }

        private static void ClearStateMachine(AnimatorStateMachine sm)
        {
            var states = sm.states;
            foreach (var s in states)
            {
                sm.RemoveState(s.state);
            }
        }

        private static void EnsureLayer(AnimatorController controller, string layerName, float weight, AnimatorLayerBlendingMode blendingMode, AvatarMask mask)
        {
            for (int i = 0; i < controller.layers.Length; i++)
            {
                if (controller.layers[i].name == layerName)
                {
                    var layer = controller.layers[i];
                    layer.defaultWeight = weight;
                    layer.blendingMode = blendingMode;
                    layer.avatarMask = mask;
                    controller.layers[i] = layer;
                    return;
                }
            }

            controller.AddLayer(layerName);
            int newIdx = controller.layers.Length - 1;
            var newLayer = controller.layers[newIdx];
            newLayer.defaultWeight = weight;
            newLayer.blendingMode = blendingMode;
            newLayer.avatarMask = mask;
            controller.layers[newIdx] = newLayer;
        }
    }
}
#endif
