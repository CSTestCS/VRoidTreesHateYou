using System.IO;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using VRoidTreesHateYou.Game;

namespace VRoidTreesHateYou
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.vroidtreeshateyou.avatar";
        public const string Name = "VRoid Avatar for Trees Hate You";
        public const string Version = "1.0.0";

        internal static ManualLogSource Log;
        private static GameObject _host;

        private void Awake()
        {
            Log = Logger;
            var settings = new Settings(Config);

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            AvatarManager.AvatarsFolder = Path.Combine(pluginDir, "Avatars");
            Directory.CreateDirectory(AvatarManager.AvatarsFolder);

            // Run on our own hidden object: some games destroy BepInEx's manager object on load.
            if (_host == null)
            {
                _host = new GameObject("VRoidAvatarManager") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(_host);
                _host.AddComponent<AvatarManager>().Init(settings);
            }

            Log.LogInfo($"{Name} {Version} loaded. Avatars folder: {AvatarManager.AvatarsFolder}. " +
                        $"Hotkeys: {settings.ToggleKey.Value} toggle, {settings.NextAvatarKey.Value} next avatar, {settings.DumpKey.Value} diagnostics.");
        }
    }
}
