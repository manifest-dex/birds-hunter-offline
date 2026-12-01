using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BirdHunt.Models;
using HarmonyLib;
using PlayFab;
using PlayFab.ClientModels;

namespace BirdsHunterOffline
{
    static class Patches
    {
        static Harmony _h;

        // ------------------------------------------------------------------ registration
        // Everything is looked up by NAME at runtime. If a game update renames/removes one of them
        // only that patch is skipped (with a warning) instead of the whole mod failing.
        internal static void Apply(Harmony h)
        {
            _h = h;
            Hook(typeof(Steamworks.SteamAPI), "RestartAppIfNecessary", nameof(RestartApp));
            Hook(typeof(SteamAchievementManager), "OnUserStatsReceived", nameof(Swallow));
            Hook(typeof(PlayfabHunt), "CheckRegistration", nameof(LoginWithSteam));
            Hook(typeof(PlayfabHunt), "LoginWithSteam", nameof(LoginWithSteam));
            Hook(typeof(PlayfabHunt), "LoginWithSteamPlayfab", nameof(LoginWithSteamPlayfab));
            Hook(typeof(PlayfabHunt), "OnSteamSignInFailed", nameof(Swallow));
            Hook(typeof(SteamAuthHandler), "SignInWithSteam", nameof(LoginWithSteam));
            Hook(typeof(CheckSteamLogin), "StartCountdown", nameof(Swallow));
            Hook(typeof(PlayFabClientAPI), "GetTitleData", nameof(GetTitleData));

            Hook(typeof(PlayfabHunt), "GetProfile", nameof(GetProfile));
            Hook(typeof(PlayfabHunt), "ChangeUsername", nameof(ChangeUsername));
            Hook(typeof(PlayfabHunt), "GetPlayerData", nameof(GetPlayerData));
            Hook(typeof(PlayfabHunt), "GetShotgunStore", nameof(GetShotgunStore));
            Hook(typeof(PlayfabHunt), "GetShellsStore", nameof(GetShellsStore));
            Hook(typeof(PlayfabHunt), "GetLevelsPrices", nameof(GetLevelsPrices));
            Hook(typeof(PlayfabHunt), "GetBirds", nameof(GetBirds));
            Hook(typeof(PlayfabHunt), "GetProgressionData", nameof(GetProgressionData));
            Hook(typeof(PlayfabHunt), "GetIncrementalStats", nameof(GetIncrementalStats));
            Hook(typeof(PlayfabHunt), "GetGrantDailyShells", nameof(GetGrantDailyShells));
            Hook(typeof(PlayfabHunt), "GetDeveloperNote", nameof(GetDeveloperNote));
            Hook(typeof(PlayfabHunt), "GetSteamCoinPacks", nameof(GetSteamCoinPacks));
            Hook(typeof(PlayfabHunt), "EquipShotgun", nameof(EquipShotgun));
            Hook(typeof(PlayfabHunt), "PurchaseShotgun", nameof(PurchaseShotgun));
            Hook(typeof(PlayfabHunt), "PurchaseShells", nameof(PurchaseShells));
            Hook(typeof(PlayfabHunt), "PurchaseLevel", nameof(PurchaseLevel));
            Hook(typeof(PlayfabHunt), "EndGame", nameof(EndGame));
            Hook(typeof(PlayfabHunt), "ClaimDailyQuest", nameof(ClaimQuest));
            Hook(typeof(PlayfabHunt), "ClaimWeeklyQuest", nameof(ClaimQuest));
            Hook(typeof(PlayfabHunt), "GetLeaderboard", nameof(GetLeaderboard));
            Hook(typeof(PlayfabHunt), "GetDogsOwned", nameof(GetDogsOwned));
            Hook(typeof(PlayfabHunt), "GetDogStore", nameof(GetDogStore));
            Hook(typeof(PlayfabHunt), "PurchaseDog", nameof(PurchaseDog));
            Hook(typeof(PlayfabHunt), "EquipDog", nameof(EquipDog));
            Hook(typeof(PlayfabHunt), "SetShownFeature", nameof(SetShownFeature));
        }

        static void Hook(Type t, string method, string prefix)
        {
            try
            {
                var target = AccessTools.Method(t, method);
                if (target == null) { Plugin.Log.LogWarning($"[patch] {t.Name}.{method} not found (game updated?) - skipped"); return; }
                var pre = typeof(Patches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                _h.Patch(target, prefix: new HarmonyMethod(pre));
                Plugin.Log.LogDebug($"[patch] {t.Name}.{method}");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[patch] {t.Name}.{method} failed: {e.Message}"); }
        }

        // ------------------------------------------------------------------ helpers
        static void Reply(Il2CppSystem.Action<JSONObject> cb, string what, Func<string> json)
        {
            Dispatcher.Post(() =>
            {
                string j;
                try { j = json(); } catch (Exception e) { Plugin.Log.LogError($"[server] {what} failed: {e}"); return; }
                Plugin.Log.LogInfo($"[server] {what}");
                if (cb == null) return;
                cb.Invoke(JSONObject.Create(j, -2, false, false));
            });
        }

        // ------------------------------------------------------------------ Steam / login
        static bool RestartApp(ref bool __result) { __result = false; return false; }

        static bool Swallow() => false;

        static bool _loginQueued;
        static bool _loginDone;

        /// <summary>Replaces "ask Steam for a ticket, log in to PlayFab" with an instant local login.</summary>
        static bool LoginWithSteam()
        {
            if (_loginQueued) return false;
            _loginQueued = true;
            Plugin.Log.LogInfo("[login] Steam/PlayFab login skipped - offline mode");
            Dispatcher.Post(() =>
            {
                try { GameEvents.AuthenticationEvents.OnSteamSignedIn.Invoke("offline"); }
                catch (Exception e) { Plugin.Log.LogError("[login] sign-in event failed: " + e); }
                FinishLogin();
            });
            return false;
        }

        // Invoked through the OnSteamSignedIn event above in place of the real PlayFab call.
        static bool LoginWithSteamPlayfab(string __0)
        {
            FinishLogin();
            return false;
        }

        static void FinishLogin()
        {
            if (_loginDone) return;
            _loginDone = true;
            // Run the game's own "login succeeded" handler so every listener fires exactly as online.
            try
            {
                var c = typeof(PlayfabHunt).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(n => n.Name == "__c");
                var m = c?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .FirstOrDefault(x => x.Name.Contains("LoginWithSteamPlayfab") && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType == typeof(LoginResult));
                var inst = c?.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).FirstOrDefault(f => f.FieldType == c)?.GetValue(null)
                           ?? c?.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).FirstOrDefault(p => p.PropertyType == c)?.GetValue(null);
                if (m != null && inst != null) { m.Invoke(inst, new object[] { null }); Plugin.Log.LogInfo("[login] success handler executed"); return; }
            }
            catch (Exception e) { Plugin.Log.LogWarning("[login] success handler unavailable: " + e.Message); }
            GameEvents.AuthenticationEvents.OnLoggedIn.Invoke();
            Plugin.Log.LogInfo("[login] OnLoggedIn raised directly");
        }

        static bool GetTitleData(Il2CppSystem.Action<GetTitleDataResult> __1)
        {
            Dispatcher.Post(() =>
            {
                var r = new GetTitleDataResult();
                var d = new Il2CppSystem.Collections.Generic.Dictionary<string, string>();
                d["progression"] = LocalServer.Progression();
                d["dogStatRanges"] = LocalServer.DogStatRanges();
                r.Data = d;
                Plugin.Log.LogInfo("[server] GetTitleData");
                __1?.Invoke(r);
            });
            return false;
        }

        // ------------------------------------------------------------------ data API
        static bool GetProfile(Il2CppSystem.Action<string> __0)
        {
            Dispatcher.Post(() =>
            {
                var name = !string.IsNullOrEmpty(SteamManager.SteamName) ? SteamManager.SteamName : LocalServer.PlayerName;
                Plugin.Log.LogInfo("[server] GetProfile -> " + name);
                __0?.Invoke(name);
            });
            return false;
        }

        static bool ChangeUsername(string __0, Il2CppSystem.Action __1)
        {
            Dispatcher.Post(() =>
            {
                Plugin.Log.LogInfo("[server] ChangeUsername -> " + __0);
                __1?.Invoke();
            });
            return false;
        }

        static bool GetPlayerData(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetPlayerData", LocalServer.GetPlayerData); return false; }
        static bool GetShotgunStore(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetShotgunStore", LocalServer.ShotgunStore); return false; }
        static bool GetShellsStore(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetShellsStore", LocalServer.ShellsStore); return false; }
        static bool GetLevelsPrices(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetLevelsPrices", LocalServer.LevelsPrices); return false; }
        static bool GetBirds(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetBirds", LocalServer.Birds); return false; }
        static bool GetProgressionData(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetProgressionData", LocalServer.Progression); return false; }
        static bool GetIncrementalStats(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetIncrementalStats", LocalServer.IncrementalStats); return false; }
        static bool GetGrantDailyShells(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetGrantDailyShells", LocalServer.DailyShells); return false; }
        static bool GetDeveloperNote(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetDeveloperNote", LocalServer.DeveloperNote); return false; }
        static bool GetSteamCoinPacks(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetSteamCoinPacks", LocalServer.CoinPacks); return false; }

        static bool GetDogsOwned(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetDogsOwned", LocalServer.DogsOwned); return false; }
        static bool GetDogStore(Il2CppSystem.Action<JSONObject> __0) { Reply(__0, "GetDogStore", LocalServer.DogStore); return false; }
        static bool PurchaseDog(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "PurchaseDog " + __0, () => LocalServer.PurchaseDog(__0)); return false; }
        static bool EquipDog(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "EquipDog " + __0, () => LocalServer.EquipDog(__0)); return false; }
        static bool SetShownFeature(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "SetShownFeature " + __0, () => LocalServer.ShownFeature(__0)); return false; }

        static bool EquipShotgun(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "EquipShotgun " + __0, () => LocalServer.Equip(__0)); return false; }
        static bool PurchaseShotgun(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "PurchaseShotgun " + __0, () => LocalServer.PurchaseShotgun(__0)); return false; }
        static bool PurchaseShells(string __0, string __1, Il2CppSystem.Action<JSONObject> __2) { Reply(__2, $"PurchaseShells {__0} {__1}", () => LocalServer.PurchaseShells(__0, __1)); return false; }
        static bool PurchaseLevel(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "PurchaseLevel " + __0, () => LocalServer.PurchaseLevel(__0)); return false; }
        static bool ClaimQuest(string __0, Il2CppSystem.Action<JSONObject> __1) { Reply(__1, "ClaimQuest " + __0, () => "{\"message\":\"Quests are not available offline.\"}"); return false; }

        // The offline build has no leaderboard backend; leave the callback unanswered.
        static bool GetLeaderboard() { Plugin.Log.LogInfo("[server] GetLeaderboard ignored (offline)"); return false; }

        static bool EndGame(EndGameRequest __0, Il2CppSystem.Action<JSONObject> __1)
        {
            var h = new LocalServer.HuntResult();
            try
            {
                var r = __0;
                h.Stage = r.stageName; h.Hit = r.birdsHit; h.Picked = r.birdsPicked; h.Shots = r.shotsFired; h.Longest = r.longestShot;
                h.C2 = r.comboX2; h.C3 = r.comboX3; h.C4 = r.comboX4; h.C5 = r.comboX5;
                if (r.usedShells != null) foreach (var s in r.usedShells) if (s != null) Add(h.UsedShells, s.shellName, s.count);
                if (r.birds != null) foreach (var b in r.birds) Add(h.BirdsPicked, b.name, b.count);
                if (r.birdsHitTypes != null) foreach (var b in r.birdsHitTypes) Add(h.BirdsHit, b.name, b.count);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[server] EndGame request unreadable: " + e.Message); }
            Reply(__1, $"EndGame hit={h.Hit} picked={h.Picked}", () => LocalServer.EndGame(h));
            return false;
        }

        static void Add(Dictionary<string, int> d, string k, int v)
        {
            if (string.IsNullOrEmpty(k)) return;
            d.TryGetValue(k, out var c); d[k] = c + v;
        }
    }
}
