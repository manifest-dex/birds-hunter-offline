using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace BirdsHunterOffline
{
    [BepInPlugin(GUID, "Birds Hunter Offline", "1.0.0")]
    public class Plugin : BasePlugin
    {
        public const string GUID = "com.birdshunter.offline";
        internal new static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> UnlockEverything;
        internal static ConfigEntry<int> StartMoney;
        internal static ConfigEntry<int> StartShells;

        public override void Load()
        {
            Log = base.Log;
            Enabled = Config.Bind("General", "OfflineMode", true,
                "Skip Steam/PlayFab login and serve all game data from a local save file.");
            UnlockEverything = Config.Bind("Offline", "UnlockEverything", false,
                "Own every shotgun and unlock every level (set true to unlock all items immediately).");
            StartMoney = Config.Bind("Offline", "StartMoney", 0, "Money on a fresh offline save.");
            StartShells = Config.Bind("Offline", "StartShells", 25, "Starter shells on a fresh offline save.");

            if (!Enabled.Value) { Log.LogInfo("OfflineMode disabled in config."); return; }

            LocalServer.Init(Path.Combine(Paths.ConfigPath, "BirdsHunterOffline"));
            Catalog.Install();

            ClassInjector.RegisterTypeInIl2Cpp<Dispatcher>();
            var go = new GameObject("BirdsHunterOffline");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Dispatcher>();

            Patches.Apply(new Harmony(GUID));
            Log.LogInfo("Birds Hunter Offline loaded.");
        }
    }

    /// <summary>Runs queued actions on Unity's main thread, one frame later (mimics an async server reply).</summary>
    public class Dispatcher : MonoBehaviour
    {
        static readonly Queue<Action> _q = new Queue<Action>();
        static readonly Queue<Action> _next = new Queue<Action>();

        public Dispatcher(IntPtr ptr) : base(ptr) { }

        internal static void Post(Action a) { lock (_next) _next.Enqueue(a); }

        void Update()
        {
            lock (_next) while (_next.Count > 0) _q.Enqueue(_next.Dequeue());
            int n = _q.Count;
            // Only run what was queued before this frame; anything queued while running waits a frame.
            while (n-- > 0)
            {
                var a = _q.Dequeue();
                try { a(); } catch (Exception e) { Plugin.Log.LogError("Deferred call failed: " + e); }
            }
        }
    }

    /// <summary>Builds the shop catalog from the game's own ScriptableObjects, so game updates are picked up.</summary>
    static class Catalog
    {
        internal static void Install()
        {
            LocalServer.ShotgunProvider = () =>
            {
                var arr = GameManager.instance?.shotgunsObjects;
                var list = arr != null && arr.Count > 0 ? arr.Where(g => g != null).ToList() : Find<ShotgunObject>();
                return list.Where(g => !string.IsNullOrEmpty(g.shotgunName)).GroupBy(g => g.shotgunName).Select(g => g.First())
                    .Select(g => new LocalServer.ShotgunInfo { Name = g.shotgunName, Desc = g.shotgunDesc, Price = g.price, Level = g.levelToUnlock }).ToList();
            };

            LocalServer.ShellProvider = () =>
            {
                var arr = GameManager.instance?.shellShots;
                var list = arr != null && arr.Count > 0 ? arr.Where(s => s != null).ToList() : Find<ShellShot>();
                return list.Where(s => !string.IsNullOrEmpty(s.shotName)).GroupBy(s => s.shotName).Select(g => g.First())
                    .Select(s => new LocalServer.ShellInfo
                    {
                        Name = s.shotName, Desc = s.desc, ShotNumber = s.shotNumber, Weight = s.shotWeight, Speed = s.startSpeed,
                        PackPrice = s.pricePerPack, BoxPrice = s.pricePerBox
                    }).ToList();
            };

            LocalServer.LevelProvider = () =>
            {
                var arr = GameManager.instance?.data?.sceneObjects;
                var list = (arr != null && arr.Count > 0 ? arr.Where(s => s != null).ToList() : Find<SceneObject>())
                    .Where(s => s.sceneName != "Menu" && s.sceneName != "UI Scene").ToList();
                return list.Where(s => !string.IsNullOrEmpty(s.sceneName)).GroupBy(s => s.sceneName).Select(g => g.First())
                    .Select(s => new LocalServer.LevelInfo { Name = s.sceneName, LoadName = s.sceneLoadName }).ToList();
            };

            LocalServer.DogProvider = () =>
            {
                var arr = GameManager.instance?.data?.dogsSO;
                var list = arr != null && arr.Count > 0 ? arr.Where(d => d != null).ToList() : Find<Dogs_SO>();
                return list.Where(d => !string.IsNullOrEmpty(d.dogName)).GroupBy(d => d.dogName).Select(g => g.First())
                    .Select(d => new LocalServer.DogInfo { Name = d.dogName, Currency = d.dogCurrency, Price = d.dogPrice }).ToList();
            };

            LocalServer.BirdProvider = () => Enum.GetNames(typeof(BirdType)).ToList();
        }

        static List<T> Find<T>() where T : UnityEngine.Object
        {
            var res = new List<T>();
            try { foreach (var o in Resources.FindObjectsOfTypeAll<T>()) if (o != null) res.Add(o); }
            catch (Exception e) { Plugin.Log.LogWarning("Catalog scan failed for " + typeof(T).Name + ": " + e.Message); }
            return res;
        }
    }
}
