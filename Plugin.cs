using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace AtmoStationSoundMod
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.electrictrains.atmostationsound";
        public const string Name = "Atmo Station Sound";
        public const string Version = "1.0.0";

        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> SoundFolder;
        internal static ConfigEntry<float> Volume;
        internal static ConfigEntry<float> FullVolumeDistance;
        internal static ConfigEntry<float> MaxDistance;
        internal static ConfigEntry<float> MinPauseSeconds;
        internal static ConfigEntry<float> MaxPauseSeconds;
        internal static ConfigEntry<float> FadeSpeed;
        internal static ConfigEntry<bool> IncludeRegularPassengerStations;
        internal static ConfigEntry<bool> Verbose;

        private GameObject modObject;

        private void Awake()
        {
            Log = Logger;

            Enabled = Config.Bind("General", "Enabled", true,
                "Enable ambient background sounds at major passenger stations.");
            SoundFolder = Config.Bind("General", "SoundFolder", "AtmoStationSound",
                "Folder with station ambient audio files (relative to game root or absolute path).");
            Volume = Config.Bind("Audio", "Volume", 0.75f,
                new ConfigDescription("Maximum ambient sound volume at a major passenger station.",
                    new AcceptableValueRange<float>(0f, 1f)));
            FullVolumeDistance = Config.Bind("Audio", "FullVolumeDistance", 60f,
                new ConfigDescription("Distance in meters from station tracks where volume is 100%.",
                    new AcceptableValueRange<float>(5f, 300f)));
            MaxDistance = Config.Bind("Audio", "MaxDistance", 180f,
                new ConfigDescription("Distance in meters from station tracks where ambient sound fades out completely.",
                    new AcceptableValueRange<float>(20f, 500f)));
            MinPauseSeconds = Config.Bind("Playback", "MinPauseSeconds", 1.5f,
                new ConfigDescription("Minimum pause in seconds between ambient clips.",
                    new AcceptableValueRange<float>(0f, 60f)));
            MaxPauseSeconds = Config.Bind("Playback", "MaxPauseSeconds", 5.0f,
                new ConfigDescription("Maximum pause in seconds between ambient clips.",
                    new AcceptableValueRange<float>(0f, 120f)));
            FadeSpeed = Config.Bind("Audio", "FadeSpeed", 1.5f,
                new ConfigDescription("Volume fade speed per second when approaching or leaving a station.",
                    new AcceptableValueRange<float>(0.1f, 10f)));
            IncludeRegularPassengerStations = Config.Bind("Stations", "IncludeRegularPassengerStations", false,
                "Also play at small/regular passenger stops (station_type == 1) in addition to major passenger stations (station_type == 2).");
            Verbose = Config.Bind("Diagnostics", "Verbose", false,
                "Log detailed station detection and playback events.");

            modObject = new GameObject("AtmoStationSoundMod");
            DontDestroyOnLoad(modObject);
            modObject.AddComponent<StationAmbientController>();

            Log.LogInfo($"{Name} {Version} loaded.");
        }

        private void OnDestroy()
        {
            if (modObject != null)
            {
                Destroy(modObject);
                modObject = null;
            }
        }
    }
}
