using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace VRoidFallGuys.Game
{
    [BepInPlugin(Id, "VRoid Fall Guys", "1.0.0")]
    public sealed class Plugin : BasePlugin
    {
        public const string Id = "vroidfallguys";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<string> AvatarPath;
        internal static ConfigEntry<bool> ShowAvatar, Physics, Blinking, Asked;
        internal static ConfigEntry<float> Height;
        internal static ConfigEntry<KeyCode> PickKey, ToggleKey;

        public override void Load()
        {
            Logger = Log;
            AvatarPath = Config.Bind("Avatar", "File", "", "The .vrm file to play as. Usually set from inside the game. When empty, the first .vrm in the mod's Avatars folder is used.");
            ShowAvatar = Config.Bind("Avatar", "Show", true, "Whether the avatar replaces the bean.");
            Height = Config.Bind("Avatar", "HeightMultiplier", 1f, new ConfigDescription("1 = exactly as tall as the bean.", new AcceptableValueRange<float>(0.25f, 3f)));
            Physics = Config.Bind("Avatar", "HairAndClothPhysics", true, "Let hair and skirts swing.");
            Blinking = Config.Bind("Avatar", "Blinking", true, "Let the avatar blink.");
            PickKey = Config.Bind("Keys", "ChooseAvatar", KeyCode.F8, "Opens the window for choosing an avatar.");
            ToggleKey = Config.Bind("Keys", "ToggleAvatar", KeyCode.F9, "Switches between the avatar and the bean.");
            Asked = Config.Bind("Internal", "AskedForAvatar", false, "Set once the mod has asked for an avatar by itself.");

            AddComponent<Runner>();
            BeanFinder.Patch(Id);
            Log.LogInfo($"Ready. {PickKey.Value} chooses an avatar, {ToggleKey.Value} switches it on and off.");
        }
    }

    /// <summary>Unity's side of the mod: just forwards the frame events.</summary>
    public sealed class Runner : MonoBehaviour
    {
        public Runner(IntPtr pointer) : base(pointer) { }
        void Update() => Mod.Update();
        void LateUpdate() => Mod.LateUpdate();
    }
}
