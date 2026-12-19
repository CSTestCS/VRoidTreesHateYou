using System;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace VRoidTreesHateYou
{
    public enum HeightMode
    {
        /// <summary>Scale the avatar to the game character's height.</summary>
        MatchCharacter,
        /// <summary>Scale the avatar to ManualHeight (meters, as the game measures them).</summary>
        Manual,
        /// <summary>Keep the avatar's own size from VRoid Studio.</summary>
        Original,
    }

    /// <summary>All user settings, stored in BepInEx/config/com.vroidtreeshateyou.avatar.cfg.</summary>
    public sealed class Settings
    {
        public readonly ConfigFile File;
        public readonly ConfigEntry<bool> Enabled;
        public readonly ConfigEntry<string> AvatarFile;

        public readonly ConfigEntry<HeightMode> HeightMode;
        public readonly ConfigEntry<float> HeightMultiplier;
        public readonly ConfigEntry<float> ManualHeight;
        public readonly ConfigEntry<float> VerticalOffset;
        public readonly ConfigEntry<string> Shader;
        public readonly ConfigEntry<float> Smoothness;
        public readonly ConfigEntry<bool> SpringBones;
        public readonly ConfigEntry<bool> AutoBlink;
        public readonly ConfigEntry<bool> CastShadows;

        public readonly ConfigEntry<string> PlayerObjectName;
        public readonly ConfigEntry<bool> ReplaceAllMatches;
        public readonly ConfigEntry<int> MinimumScore;
        public readonly ConfigEntry<string> BoneMap;
        public readonly ConfigEntry<bool> ForceNameBasedRig;
        public readonly ConfigEntry<bool> EnforceTPose;
        public readonly ConfigEntry<string> PropKeywords;
        public readonly ConfigEntry<bool> PropsFollowAvatar;
        public readonly ConfigEntry<bool> ScaleHeadProps;

        public readonly ConfigEntry<KeyCode> ToggleKey;
        public readonly ConfigEntry<KeyCode> NextAvatarKey;
        public readonly ConfigEntry<KeyCode> DumpKey;

        public string[] PropKeywordList { get; private set; } = new string[0];

        public Settings(ConfigFile cfg)
        {
            File = cfg;
            Enabled = cfg.Bind("1. General", "Enabled", true,
                "Replace the player character with your VRoid avatar.");
            AvatarFile = cfg.Bind("1. General", "AvatarFile", "",
                "The .vrm file to use. A file name inside BepInEx/plugins/VRoidTreesHateYou/Avatars, or a full path. " +
                "Leave empty to use the first .vrm in the Avatars folder. The next-avatar hotkey updates this.");

            HeightMode = cfg.Bind("2. Avatar", "HeightMode", VRoidTreesHateYou.HeightMode.MatchCharacter,
                "MatchCharacter: resize the avatar to the game character's height (keeps the avatar's own proportions). " +
                "Manual: use ManualHeight. Original: keep the size from VRoid Studio.");
            HeightMultiplier = cfg.Bind("2. Avatar", "HeightMultiplier", 1f,
                new ConfigDescription("Extra size factor applied after HeightMode (e.g. 1.1 = 10% taller).", new AcceptableValueRange<float>(0.1f, 10f)));
            ManualHeight = cfg.Bind("2. Avatar", "ManualHeight", 1.6f,
                new ConfigDescription("Avatar height in game units when HeightMode is Manual.", new AcceptableValueRange<float>(0.05f, 100f)));
            VerticalOffset = cfg.Bind("2. Avatar", "VerticalOffset", 0f,
                new ConfigDescription("Moves the avatar up (positive) or down (negative), in game units, if its feet float or sink.", new AcceptableValueRange<float>(-5f, 5f)));
            Shader = cfg.Bind("2. Avatar", "Shader", "auto",
                "Shader for the avatar's materials. 'auto' tries Universal Render Pipeline/Lit, then Simple Lit, then Unlit. " +
                "Set e.g. 'Universal Render Pipeline/Unlit' for a flat anime look, or if the avatar renders pink/invisible.");
            Smoothness = cfg.Bind("2. Avatar", "Smoothness", 0f,
                new ConfigDescription("Surface glossiness for lit shaders. 0 = matte, closest to VRoid's toon look.", new AcceptableValueRange<float>(0f, 1f)));
            SpringBones = cfg.Bind("2. Avatar", "SpringBones", true,
                "Simulate the avatar's hair, skirt and accessory physics (VRM spring bones).");
            AutoBlink = cfg.Bind("2. Avatar", "AutoBlink", true,
                "Make the avatar blink every few seconds.");
            CastShadows = cfg.Bind("2. Avatar", "CastShadows", true,
                "Whether the avatar casts shadows.");

            PlayerObjectName = cfg.Bind("3. Character detection", "PlayerObjectName", "",
                "Leave empty to find the player automatically. Otherwise the name (or hierarchy path, e.g. 'Player/Model') of the GameObject " +
                "that holds the player's model. Use the dump hotkey to see candidates.");
            ReplaceAllMatches = cfg.Bind("3. Character detection", "ReplaceAllMatches", true,
                "Also replace other copies of the player model, such as the preview in the hat/customization menu.");
            MinimumScore = cfg.Bind("3. Character detection", "MinimumScore", 5,
                "How sure the automatic detection must be that a character is the player. Lower it if your character is not found; raise it if other characters get replaced.");
            BoneMap = cfg.Bind("3. Character detection", "BoneMap", "",
                "Manual bone mapping for the game character, used when automatic mapping fails. Format: 'Hips=pelvis; LeftUpperArm=arm_L; ...' " +
                "using Unity HumanBodyBones names. Use 'Bone=-' to remove a guessed bone. See the dump file for bone names.");
            ForceNameBasedRig = cfg.Bind("3. Character detection", "ForceNameBasedRig", false,
                "Ignore the game's own humanoid setup and map the character's bones by name instead.");
            EnforceTPose = cfg.Bind("3. Character detection", "EnforceTPose", true,
                "When mapping bones by name, straighten the game character's rest pose to a T-pose. Turn off if the avatar's arms are too low or too high.");
            PropKeywords = cfg.Bind("3. Character detection", "PropKeywords",
                "hat,cap,helmet,crown,mask,glasses,accessory,acc,item,weapon,tool,axe,held,prop,socket,attach,equip",
                "Parts of the player whose name contains one of these words stay visible (hats, held items) instead of being hidden with the body.");
            PropsFollowAvatar = cfg.Bind("3. Character detection", "PropsFollowAvatar", true,
                "Move hats and held items to the avatar's head and hands.");
            ScaleHeadProps = cfg.Bind("3. Character detection", "ScaleHeadProps", true,
                "Resize hats to fit the avatar's head.");

            ToggleKey = cfg.Bind("4. Hotkeys", "ToggleAvatar", KeyCode.F7, "Switch between the avatar and the original character.");
            NextAvatarKey = cfg.Bind("4. Hotkeys", "NextAvatar", KeyCode.F8, "Load the next .vrm in the Avatars folder (also reloads after you edit a file).");
            DumpKey = cfg.Bind("4. Hotkeys", "DumpDiagnostics", KeyCode.F9, "Write BepInEx/VRoidTreesHateYou_dump.txt describing the scene, for troubleshooting.");

            PropKeywords.SettingChanged += (_, __) => ParseKeywords();
            ParseKeywords();
        }

        private void ParseKeywords()
        {
            PropKeywordList = (PropKeywords.Value ?? "")
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0).ToArray();
        }
    }
}
