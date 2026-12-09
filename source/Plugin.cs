using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Bootstrap;
using HarmonyLib;
using Reptile;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace BRCOnFootAnimsTweaks
{
    [BepInPlugin("com.desdezerotapes.brconfootanimstweaks", "BRCOnFootAnimsTweaks", "1.7.5")]
    [BepInDependency("com.Dragsun.BunchOfEmotes", BepInDependency.DependencyFlags.SoftDependency)]
    public class OnFootPlugin : BaseUnityPlugin
    {
        public static OnFootPlugin Instance;
        public static ManualLogSource Log;

        public static ConfigEntry<bool> ModEnabled;

        // SoftBounce Animation Swap Configurations
        public static ConfigEntry<bool> SoftBounceAnimSwapEnabled;
        public static ConfigEntry<string> SoftBounceTargetAnim;

        private static readonly HashSet<int> SoftBounceHashes = new HashSet<int>();

        public static class ReflectionUtility
        {
            public static Type GetTypeByName(string name)
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type type = assembly.GetType(name);
                    if (type != null) return type;
                }
                return null;
            }
        }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            ModEnabled = Config.Bind("1. General", "Enabled", true, "Enable or disable the mod.");

            // SoftBounce Config Setup
            SoftBounceAnimSwapEnabled = Config.Bind("2. SoftBounce Settings", "SoftBounceAnimSwap", false, "Enable to swap softBounce1..softBounce18 animations with a custom animation.");
            SoftBounceTargetAnim = Config.Bind("2. SoftBounce Settings", "softBounceX", "softBounceX", "Target animation name to swap in for softBounce1..softBounce18. Leave as \"softBounceX\" (or empty) to use the default character animation.");

            InitializeSoftBounceHashes();

            if (Chainloader.PluginInfos.ContainsKey("com.Dragsun.BunchOfEmotes"))
            {
                BunchOfEmotesSupport.Initialize();
            }

            var harmony = new Harmony("com.desdezerotapes.brconfootanimstweaks");
            harmony.PatchAll();

            Log.LogInfo("BRCOnFootAnimsTweaks: Loaded with SoftBounce animation swap.");
        }

        private static void InitializeSoftBounceHashes()
        {
            SoftBounceHashes.Clear();
            for (int i = 1; i <= 18; i++)
            {
                SoftBounceHashes.Add(Animator.StringToHash("softBounce" + i));
            }
        }

        public static bool IsSoftBounceAnim(int animHash)
        {
            return SoftBounceHashes.Contains(animHash);
        }

        public static bool TryResolveSoftBounceReplacement(out int replacementHash)
        {
            replacementHash = 0;

            if (!ModEnabled.Value || !SoftBounceAnimSwapEnabled.Value)
                return false;

            string targetName = SoftBounceTargetAnim.Value;
            if (string.IsNullOrWhiteSpace(targetName) || string.Equals(targetName.Trim(), "softBounceX", StringComparison.OrdinalIgnoreCase))
                return false;

            targetName = targetName.Trim();

            if (!BunchOfEmotesSupport.TryGetGameAnimationForCustomAnimation(targetName, out replacementHash))
            {
                replacementHash = Animator.StringToHash(targetName);
            }

            return true;
        }

        public static object GetMemberValue(object obj, string memberName)
        {
            if (obj == null) return null;
            var type = obj.GetType();
            FieldInfo field = type.GetField(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null) return field.GetValue(obj);
            PropertyInfo prop = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return prop?.GetValue(obj);
        }

        public static void SetMemberValue(object obj, string memberName, object value)
        {
            if (obj == null) return;
            var type = obj.GetType();
            FieldInfo field = type.GetField(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null) { field.SetValue(obj, value); return; }
            PropertyInfo prop = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop != null && prop.CanWrite) prop.SetValue(obj, value);
        }
    }

    [HarmonyPatch(typeof(Player))]
    public static class SoftBounceAnimSwapPatch
    {
        [HarmonyPatch("PlayAnim", new[] { typeof(int), typeof(bool), typeof(bool), typeof(float) })]
        [HarmonyPrefix]
        private static void PlayAnim_Prefix(Player __instance, ref int newAnim)
        {
            if (!OnFootPlugin.IsSoftBounceAnim(newAnim))
                return;

            object styleObj = OnFootPlugin.GetMemberValue(__instance, "moveStyle");
            if (styleObj is MoveStyle style && style != MoveStyle.ON_FOOT)
                return;

            if (OnFootPlugin.TryResolveSoftBounceReplacement(out int replacementHash))
            {
                newAnim = replacementHash;
            }
        }
    }

    public static class BunchOfEmotesSupport
    {
        public static bool Installed { get; private set; } = false;
        private static object BoEPluginInstance = null;
        private static Type BoEPluginType = null;
        private static FieldInfo CustomAnimsField = null;
        private static bool Cached = false;
        private static Dictionary<string, int> GameAnimationByCustomAnimation = new Dictionary<string, int>();

        public static void Initialize()
        {
            Installed = true;
            if (Chainloader.PluginInfos.TryGetValue("com.Dragsun.BunchOfEmotes", out var info))
            {
                BoEPluginInstance = info.Instance;
            }
            BoEPluginType = OnFootPlugin.ReflectionUtility.GetTypeByName("BunchOfEmotes.BunchOfEmotesPlugin");

            if (BoEPluginType != null)
            {
                CustomAnimsField = BoEPluginType.GetField("myCustomAnims2", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                    ?? BoEPluginType.GetField("myCustomAnims", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            }
        }

        public static void CacheAnimationsIfNecessary()
        {
            if (Cached || CustomAnimsField == null || BoEPluginInstance == null) return;

            var boeDictionary = CustomAnimsField.GetValue(BoEPluginInstance) as Dictionary<int, string>;
            if (boeDictionary != null && boeDictionary.Count > 0)
            {
                Cached = true;
                foreach (var customAnim in boeDictionary)
                {
                    GameAnimationByCustomAnimation[customAnim.Value] = customAnim.Key;
                }
            }
        }

        public static bool TryGetGameAnimationForCustomAnimation(string customAnim, out int gameAnim)
        {
            if (!Installed) { gameAnim = 0; return false; }
            CacheAnimationsIfNecessary();
            return GameAnimationByCustomAnimation.TryGetValue(customAnim, out gameAnim);
        }

        public static bool GameAnimationIsCustomAnimation(int gameAnim)
        {
            return GameAnimationByCustomAnimation.ContainsValue(gameAnim);
        }
    }
}