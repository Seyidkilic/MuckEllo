using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MuckEllo
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.mucktd.towerdefense", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.kyzanaa.muckello";
        public const string Name = "MuckEllo";
        public const string Version = "1.1.1";

        internal static ManualLogSource Log;
        internal static readonly List<string> FailedPatches = new List<string>();

        internal static ConfigEntry<KeyCode> KeyMenu;
        internal static ConfigEntry<int> LoadoutSeconds;
        internal static ConfigEntry<float> UiScale, EffectDensity, Volume;
        internal static ConfigEntry<string>[] SavedBuilds;

        private void Awake()
        {
            Log = Logger;
            ItemManagerRepair.Init();
            KeyMenu = Config.Bind("Keys", "ArenaMenu", KeyCode.F8, "Open/close the arena menu.");
            LoadoutSeconds = Config.Bind("Match", "LoadoutSeconds", 45, new ConfigDescription("HOST: seconds to choose a loadout before each round. The round starts earlier when everybody is ready.", new AcceptableValueRange<int>(10, 180)));
            UiScale = Config.Bind("Interface", "Scale", 1f, new ConfigDescription("Size of the menus and the score display.", new AcceptableValueRange<float>(0.6f, 1.5f)));
            EffectDensity = Config.Bind("Looks", "EffectDensity", 1f, new ConfigDescription("Amount of particles. They are also reduced by themselves below 50 FPS.", new AcceptableValueRange<float>(0f, 2f)));
            Volume = Config.Bind("Looks", "SoundVolume", 0.8f, new ConfigDescription("Loudness of the arena sounds.", new AcceptableValueRange<float>(0f, 1f)));
            SavedBuilds = new ConfigEntry<string>[3];
            for (int i = 0; i < 3; i++) SavedBuilds[i] = Config.Bind("Builds", "Slot" + (i + 1), "", "A saved point build (written by the game).");

            Harmony harmony = new Harmony(Guid);
            foreach (Type t in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    harmony.CreateClassProcessor(t).Patch();
                }
                catch (Exception e)
                {
                    FailedPatches.Add(t.Name);
                    Log.LogError("Patch failed: " + t.Name + " -> " + e.Message);
                }
            }

            GameObject root = new GameObject("MuckEllo_Root");
            DontDestroyOnLoad(root);
            root.hideFlags = HideFlags.HideAndDontSave;
            root.AddComponent<Match>();
            root.AddComponent<LocalFighter>();
            root.AddComponent<Bots>();
            root.AddComponent<Ui>();
            SceneManager.activeSceneChanged += (a, b) => Match.Instance.ResetAll();
            Log.LogInfo(Name + " " + Version + " loaded");
        }
    }

    /// <summary>Shortcuts into the game's state.</summary>
    internal static class Game
    {
        public static bool Playing { get { return GameManager.instance != null && GameManager.state == GameManager.GameState.Playing && PlayerMovement.Instance != null && PlayerStatus.Instance != null; } }
        public static bool IsHost { get { return LocalClient.serverOwner; } }
        public static int MyId { get { return LocalClient.instance != null ? LocalClient.instance.myId : -1; } }

        public static PlayerManager Player(int id)
        {
            PlayerManager p;
            return GameManager.players != null && GameManager.players.TryGetValue(id, out p) && p != null ? p : null;
        }

        /// <summary>Where a fighter is (body centre), also for the local player.</summary>
        public static Vector3 Position(int id)
        {
            if (id == MyId && PlayerMovement.Instance != null) return PlayerMovement.Instance.transform.position;
            PlayerManager p = Player(id);
            return p != null ? p.transform.position : Vector3.zero;
        }

        public static string NameOf(int id)
        {
            PlayerManager p = Player(id);
            if (p != null && !string.IsNullOrEmpty(p.username)) return p.username;
            return id >= Bots.FirstId ? Bots.NameOf(id) : "Player " + id;
        }

        public static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        /// <summary>True while a wave of the MuckTD mod is running; a duel would leave the Core undefended.</summary>
        public static bool TowerDefenseBusy
        {
            get
            {
                try
                {
                    Type t = AccessTools.TypeByName("MuckTD.WaveManager");
                    if (t == null) return false;
                    object wave = AccessTools.Field(t, "Instance").GetValue(null);
                    return wave != null && (bool)AccessTools.Property(t, "WaveActive").GetValue(wave, null);
                }
                catch { return false; }
            }
        }
    }
}
