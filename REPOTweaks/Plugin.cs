using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace REPOTweaks
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "Gamepro5.REPOTweaks";
        public const string Name = "REPOTweaks";
        public const string Version = "1.3.0";

        internal static ManualLogSource Log;

        /// <summary>
        /// Compare with "is null", never "== null": Unity reports a destroyed object
        /// as null, and the settings must keep working after the game destroys
        /// BepInEx's manager object.
        /// </summary>
        private static Plugin instance;
        private FileSystemWatcher watcher;
        private volatile bool configChangedOnDisk;
        private float reloadAt;
        private float saveAt;
        private DateTime ownSaveTime;

        private void Awake()
        {
            instance = this;
            Log = Logger;
            Cfg.Bind(Config);

            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            WatchConfigFile();

            // R.E.P.O. can destroy BepInEx's manager object, so the per-frame host
            // logic lives on its own hidden, scene-independent object.
            var runner = new GameObject("REPOTweaks.Runner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(runner);
            runner.AddComponent<Runner>();

            Log.LogInfo($"{Name} {Version} loaded.");
        }

        /// <summary>
        /// Reload the .cfg when it is edited on disk, so a mod manager's config
        /// editor can change options in the middle of a match.
        /// </summary>
        private void WatchConfigFile()
        {
            try
            {
                string path = Config.ConfigFilePath;
                watcher = new FileSystemWatcher(Path.GetDirectoryName(path), Path.GetFileName(path))
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                };
                FileSystemEventHandler onChange = (_, _) => configChangedOnDisk = true;
                watcher.Changed += onChange;
                watcher.Created += onChange;
                watcher.Renamed += (_, _) => configChangedOnDisk = true;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception e)
            {
                Log.LogWarning($"Live config reload is unavailable: {e.Message}");
            }
        }

        /// <summary>
        /// Change an option from the in-game settings page. It applies at once; the
        /// file is written when the changes pause, not at every step of a slider.
        /// </summary>
        internal static void SetOption(ConfigEntryBase option, object value)
        {
            ConfigFile file = option.ConfigFile;
            bool saveOnSet = file.SaveOnConfigSet;
            file.SaveOnConfigSet = false;
            try
            {
                option.BoxedValue = value;
            }
            finally
            {
                file.SaveOnConfigSet = saveOnSet;
            }
            if (!(instance is null))
            {
                instance.saveAt = Time.realtimeSinceStartup + 0.5f;
            }
        }

        /// <summary>Write changes made with <see cref="SetOption"/> that are not on disk yet.</summary>
        internal static void SavePendingOptions()
        {
            if (instance is null || instance.saveAt <= 0f) return;
            instance.saveAt = 0f;
            try
            {
                instance.Config.Save();
                instance.ownSaveTime = File.GetLastWriteTimeUtc(instance.Config.ConfigFilePath);
            }
            catch (Exception e)
            {
                Log.LogWarning($"Could not save the settings: {e.Message}");
            }
        }

        /// <summary>Called from <see cref="Runner"/> on the main thread.</summary>
        internal static void PollConfigFile()
        {
            if (instance is null) return;
            if (instance.saveAt > 0f)
            {
                // Reloading now would undo the changes that are still to be saved.
                if (Time.realtimeSinceStartup < instance.saveAt) return;
                SavePendingOptions();
            }
            if (instance.configChangedOnDisk)
            {
                // Editors often write a file in several steps; wait for it to settle.
                instance.configChangedOnDisk = false;
                instance.reloadAt = Time.realtimeSinceStartup + 0.5f;
            }
            if (instance.reloadAt > 0f && Time.realtimeSinceStartup >= instance.reloadAt)
            {
                instance.reloadAt = 0f;
                try
                {
                    if (File.GetLastWriteTimeUtc(instance.Config.ConfigFilePath) == instance.ownSaveTime)
                    {
                        return; // The settings page wrote it; nothing new to read.
                    }
                    instance.Config.Reload();
                    Log.LogInfo("Config reloaded from disk.");
                }
                catch (Exception e)
                {
                    Log.LogWarning($"Config reload failed: {e.Message}");
                }
            }
        }
    }
}
