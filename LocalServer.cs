using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace BirdsHunterOffline
{
    /// <summary>
    /// Local replacement for the PlayFab backend. Keeps one save file next to the plugin
    /// and builds JSON in the exact shapes the game deserializes (see Plugin notes).
    /// </summary>
    internal static class LocalServer
    {
        // ---- game catalog (read from the game's own ScriptableObjects at runtime) ----
        internal class ShotgunInfo { public string Name, Desc; public float Price; public int Level; }
        internal class ShellInfo { public string Name, Desc; public int ShotNumber, Weight, Speed, PackPrice, BoxPrice; }
        internal class LevelInfo { public string Name, LoadName; }

        internal static Func<List<ShotgunInfo>> ShotgunProvider = () => new List<ShotgunInfo>();
        internal static Func<List<ShellInfo>> ShellProvider = () => new List<ShellInfo>();
        internal static Func<List<LevelInfo>> LevelProvider = () => new List<LevelInfo>();
        internal static Func<List<string>> BirdProvider = () => new List<string>();
        internal class DogInfo { public string Name, Currency; public int Price; }
        internal static Func<List<DogInfo>> DogProvider = () => new List<DogInfo>();

        // ---- persistent state ----
        static string _path;
        static JsonObject _s;

        internal static void Init(string dir)
        {
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, "offline_save.json");
            try
            {
                if (File.Exists(_path)) _s = JsonNode.Parse(File.ReadAllText(_path)) as JsonObject;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Save unreadable, starting fresh: " + e.Message); }
            if (_s == null) _s = new JsonObject();
        }

        static void Save()
        {
            try { File.WriteAllText(_path, _s.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception e) { Plugin.Log.LogWarning("Save failed: " + e.Message); }
        }

        static int GetInt(string k, int def) { try { return _s[k] != null ? (int)_s[k] : def; } catch { return def; } }
        static string GetStr(string k, string def) { try { return _s[k] != null ? (string)_s[k] : def; } catch { return def; } }

        static HashSet<string> GetSet(string k)
        {
            var set = new HashSet<string>();
            if (_s[k] is JsonArray a) foreach (var n in a) if (n != null) set.Add((string)n);
            return set;
        }
        static void PutSet(string k, IEnumerable<string> v)
        {
            var a = new JsonArray();
            foreach (var x in v) a.Add(x);
            _s[k] = a;
        }

        static Dictionary<string, int> GetShells()
        {
            var d = new Dictionary<string, int>();
            if (_s["shells"] is JsonObject o) foreach (var kv in o) d[kv.Key] = (int)kv.Value;
            return d;
        }
        static void PutShells(Dictionary<string, int> d)
        {
            var o = new JsonObject();
            foreach (var kv in d) o[kv.Key] = kv.Value;
            _s["shells"] = o;
        }

        /// <summary>
        /// (Re)synchronises the save with whatever the game currently ships: new guns/levels/shells
        /// added by a game update are picked up automatically.
        /// </summary>
        internal static void Sync()
        {
            bool fresh = _s["money"] == null;
            if (fresh)
            {
                _s["money"] = Plugin.StartMoney.Value;
                _s["level"] = 1; _s["xp"] = 0;
            }
            var guns = ShotgunProvider();
            var owned = GetSet("ownedShotguns");
            if (Plugin.UnlockEverything.Value) foreach (var g in guns) owned.Add(g.Name);
            else if ((fresh || owned.Count == 0) && guns.Count > 0) owned.Add(guns[0].Name);
            PutSet("ownedShotguns", owned);

            var levels = GetSet("unlockedLevels");
            var lv = LevelProvider();
            if (Plugin.UnlockEverything.Value)
                foreach (var l in lv) { levels.Add(l.Name); if (!string.IsNullOrEmpty(l.LoadName)) levels.Add(l.LoadName); }
            else if ((fresh || !levels.Any(x => x != "Menu" && x != "UI Scene")) && lv.Count > 0)
            {
                levels.Add(lv[0].Name);
                if (!string.IsNullOrEmpty(lv[0].LoadName)) levels.Add(lv[0].LoadName);
            }
            PutSet("unlockedLevels", levels);

            var shells = GetShells();
            var allShells = ShellProvider();
            if (Plugin.UnlockEverything.Value)
            {
                foreach (var sh in allShells)
                    if (!shells.ContainsKey(sh.Name)) shells[sh.Name] = Plugin.StartShells.Value;
            }
            else if (fresh && allShells.Count > 0)
            {
                var starterShell = allShells[0];
                shells[starterShell.Name] = Plugin.StartShells.Value;
                foreach (var sh in allShells)
                    if (!shells.ContainsKey(sh.Name)) shells[sh.Name] = 0;
            }
            else
            {
                foreach (var sh in allShells)
                    if (!shells.ContainsKey(sh.Name)) shells[sh.Name] = 0;
            }
            PutShells(shells);

            var dogs = DogProvider();
            var ownedDogs = GetSet("ownedDogs");
            if (Plugin.UnlockEverything.Value) foreach (var d in dogs) ownedDogs.Add(d.Name);
            PutSet("ownedDogs", ownedDogs);
            var eqDog = GetStr("equippedDog", "");
            if (!string.IsNullOrEmpty(eqDog) && !ownedDogs.Contains(eqDog)) _s["equippedDog"] = "";

            var eq = GetStr("equipped", null);
            if (string.IsNullOrEmpty(eq) || !owned.Contains(eq)) _s["equipped"] = owned.FirstOrDefault() ?? "";
            Save();
        }

        static int Level => GetInt("level", 1);
        static int TargetXp(int level) => 100 + level * 50;

        // ---- JSON builders ----
        static JsonObject PlayerData()
        {
            Sync();
            var shells = new JsonArray();
            foreach (var kv in GetShells()) shells.Add(new JsonObject { ["shellName"] = kv.Key, ["count"] = kv.Value });
            var owned = new JsonArray(); foreach (var g in GetSet("ownedShotguns")) owned.Add(g);
            var lev = new JsonArray(); foreach (var g in GetSet("unlockedLevels")) lev.Add(g);
            return new JsonObject
            {
                ["shells"] = shells,
                ["ownedShotguns"] = owned,
                ["unlockedLevels"] = lev,
                ["equippedShotgun"] = GetStr("equipped", ""),
                ["seenFeatures"] = SeenArray(),
                ["money"] = GetInt("money", 0),
                ["levelStats"] = new JsonObject { ["level"] = Level, ["currentXP"] = GetInt("xp", 0), ["targetXP"] = TargetXp(Level) }
            };
        }

        static JsonArray SeenArray() { var a = new JsonArray(); foreach (var f in GetSet("seenFeatures")) a.Add(f); return a; }

        // ---- dogs ----
        static JsonObject DogJson(DogInfo d, int index)
            => new JsonObject
            {
                ["dogName"] = d.Name, ["dogLevel"] = 1, ["dogType"] = d.Name, ["dogDescription"] = "",
                ["dogCurrency"] = string.IsNullOrEmpty(d.Currency) ? "money" : d.Currency, ["dogPrice"] = d.Price,
                ["stats"] = new JsonObject { ["detection"] = 1f, ["retrieval"] = 1f, ["patience"] = 1f, ["positioning"] = 1f },
                ["hunting"] = ""
            };

        internal static string DogsOwned()
        {
            Sync();
            var all = DogProvider(); var owned = GetSet("ownedDogs"); var a = new JsonArray();
            for (int i = 0; i < all.Count; i++) if (owned.Contains(all[i].Name)) a.Add(DogJson(all[i], i));
            return new JsonObject { ["dogEquiped"] = GetStr("equippedDog", ""), ["dogsOwned"] = a }.ToJsonString();
        }

        internal static string DogStore()
        {
            var all = DogProvider(); var a = new JsonArray();
            for (int i = 0; i < all.Count; i++) a.Add(DogJson(all[i], i));
            return new JsonObject { ["dogs"] = a }.ToJsonString();
        }

        internal static string PurchaseDog(string name)
        {
            var d = DogProvider().FirstOrDefault(x => x.Name == name);
            var owned = GetSet("ownedDogs");
            if (d != null && !owned.Contains(name))
            {
                if (string.IsNullOrEmpty(d.Currency) || d.Currency.ToLowerInvariant().Contains("money") || d.Currency.ToLowerInvariant().Contains("coin"))
                    _s["money"] = Math.Max(0, GetInt("money", 0) - d.Price);
                owned.Add(name); PutSet("ownedDogs", owned); Save();
            }
            return Union();
        }

        internal static string EquipDog(string name)
        {
            if (GetSet("ownedDogs").Contains(name)) { _s["equippedDog"] = name; Save(); }
            return DogsOwned();
        }

        internal static string ShownFeature(string feature)
        {
            var set = GetSet("seenFeatures");
            bool had = !set.Add(feature);
            PutSet("seenFeatures", set); Save();
            return new JsonObject { ["seen"] = true, ["seenFeatures"] = SeenArray() }.ToJsonString();
        }

        static JsonObject Quests() => new JsonObject { ["asOf"] = "", ["weekOf"] = "", ["entries"] = new JsonArray() };

        internal static string GetPlayerData()
            => new JsonObject { ["player"] = PlayerData(), ["Daily"] = Quests(), ["Weekly"] = Quests() }.ToJsonString();

        /// <summary>Purchase/equip answer: same data under every key the game's different consumers read.</summary>
        static string Union()
        {
            var pd = PlayerData();
            var u = JsonNode.Parse(pd.ToJsonString()) as JsonObject;
            u["playerData"] = JsonNode.Parse(pd.ToJsonString());
            return u.ToJsonString();
        }

        internal static string ShotgunStore()
        {
            var a = new JsonArray();
            foreach (var g in ShotgunProvider())
                a.Add(new JsonObject { ["name"] = g.Name, ["price"] = g.Price, ["levelToUnlock"] = g.Level, ["description"] = g.Desc ?? "" });
            return new JsonObject { ["shotgunsStore"] = a }.ToJsonString();
        }

        internal static string ShellsStore()
        {
            var a = new JsonArray();
            foreach (var s in ShellProvider())
                a.Add(new JsonObject
                {
                    ["name"] = s.Name, ["description"] = s.Desc ?? "", ["shotNumber"] = s.ShotNumber, ["gauge"] = 12,
                    ["velocity"] = s.Speed, ["weight"] = s.Weight, ["packPrice"] = s.PackPrice, ["boxPrice"] = s.BoxPrice
                });
            return new JsonObject { ["packs"] = a }.ToJsonString();
        }

        internal static string LevelsPrices()
        {
            var a = new JsonArray();
            var lv = LevelProvider();
            for (int i = 0; i < lv.Count; i++)
            {
                int cost = i == 0 ? 0 : i * 500;
                int unlockLvl = i == 0 ? 1 : i * 2;
                a.Add(new JsonObject { ["levelName"] = lv[i].Name, ["cost"] = cost, ["levelToUnlock"] = unlockLvl });
            }
            return new JsonObject { ["levels"] = a }.ToJsonString();
        }

        static int BirdCost(string name) => 10;

        internal static string Birds()
        {
            var a = new JsonArray();
            foreach (var b in BirdProvider()) a.Add(new JsonObject { ["name"] = b, ["cost"] = BirdCost(b) });
            return new JsonObject { ["birds"] = a }.ToJsonString();
        }

        static JsonObject Stat(float initial, float perLevel, float max, float min)
            => new JsonObject { ["initial"] = initial, ["perLevel"] = perLevel, ["max"] = max, ["min"] = min, ["unlockLevel"] = 0 };

        // Default upgrade curves (server-side data in the original game; wrapped in both Progression and upgrades so both GetTitleData and GetProgressionData consumers work).
        internal static string Progression()
        {
            var up = new JsonObject
            {
                ["aimStabilityCooldown"] = Stat(6, -0.2f, 6, 2),
                ["aimStabilityDuration"] = Stat(3, 0.1f, 8, 3),
                ["aimDriftAmount"] = Stat(1, -0.02f, 1, 0.2f),
                ["aimStabilityFillRate"] = Stat(1, 0.05f, 3, 1),
                ["sprintDuration"] = Stat(4, 0.2f, 10, 4),
                ["sprintCooldown"] = Stat(8, -0.2f, 8, 3),
                ["sprintFillRate"] = Stat(1, 0.05f, 3, 1),
                ["outlineDistance"] = Stat(30, 1, 80, 30),
                ["scareDistance"] = Stat(20, -0.2f, 20, 8),
                ["ammoPacks"] = Stat(5, 0.2f, 20, 5),
            };
            var prog = new JsonObject { ["upgrades"] = JsonNode.Parse(up.ToJsonString()) };
            return new JsonObject { ["Progression"] = prog, ["upgrades"] = up }.ToJsonString();
        }

        static JsonArray Ramp(float a, float b, int n = 11)
        {
            var r = new JsonArray();
            for (int i = 0; i < n; i++) r.Add(a + (b - a) * i / (n - 1));
            return r;
        }

        /// <summary>Per-stat-level value tables the dog UI/AI read (stat 0..10 mapped onto each range).</summary>
        internal static string DogStatRanges()
            => new JsonObject
            {
                ["detection"] = new JsonObject { ["stalkDetectRange"] = Ramp(5f, 20f) },
                ["retrieval"] = new JsonObject { ["runSpeed"] = Ramp(3f, 8f), ["sniffPoints"] = Ramp(1f, 6f) },
                ["patience"] = new JsonObject { ["stalkCrouchDuration"] = Ramp(1f, 6f), ["stalkHoldFleeDistance"] = Ramp(3f, 12f), ["stalkCooldown"] = Ramp(10f, 2f) },
                ["positioning"] = new JsonObject { ["flushTowardPlayerChance"] = Ramp(0.1f, 0.9f) }
            }.ToJsonString();

        internal static string IncrementalStats()
        {
            var birds = new JsonArray();
            if (_s["birdStats"] is JsonObject bs)
                foreach (var kv in bs)
                    birds.Add(new JsonObject { ["name"] = kv.Key, ["hit"] = (int)kv.Value["hit"], ["picked"] = (int)kv.Value["picked"] });
            return new JsonObject
            {
                ["mostBirdHit"] = GetInt("mostBirdHit", 0), ["mostBirdsPicked"] = GetInt("mostBirdsPicked", 0),
                ["gamePlayed"] = GetInt("gamePlayed", 0), ["bestGameAccuracy"] = 0f, ["longestBirdHit"] = 0f,
                ["totalBirdsHit"] = GetInt("totalBirdsHit", 0), ["totalBirdsPicked"] = GetInt("totalBirdsPicked", 0),
                ["shellShots"] = GetInt("shellShots", 0), ["totalx2Combo"] = GetInt("c2", 0), ["totalx3Combo"] = GetInt("c3", 0),
                ["totalx4Combo"] = GetInt("c4", 0), ["totalx5Combo"] = GetInt("c5", 0), ["birds"] = birds
            }.ToJsonString();
        }

        internal static string DailyShells()
        {
            var allShells = ShellProvider();
            var starter = allShells.Count > 0 ? allShells.OrderBy(s => s.PackPrice).First().Name : "";
            var shells = GetShells();
            int total = shells.Values.Sum();
            if (!string.IsNullOrEmpty(starter) && total < 5)
            {
                shells[starter] = (shells.TryGetValue(starter, out var c) ? c : 0) + 25;
                PutShells(shells);
                Save();
                return new JsonObject
                {
                    ["granted"] = true, ["amount"] = 25, ["newBalance"] = shells[starter], ["reason"] = "Daily grant",
                    ["secondsUntilNext"] = 86400f, ["shellName"] = starter
                }.ToJsonString();
            }
            return new JsonObject
            {
                ["granted"] = false, ["amount"] = 0, ["newBalance"] = total, ["reason"] = "Cooldown active",
                ["secondsUntilNext"] = 86400f, ["shellName"] = starter
            }.ToJsonString();
        }

        internal static string DeveloperNote() => new JsonObject { ["message"] = "", ["Message"] = "" }.ToJsonString();
        internal static string CoinPacks() => new JsonObject { ["packs"] = new JsonArray() }.ToJsonString();

        // ---- mutations ----
        internal static string Equip(string gun)
        {
            if (GetSet("ownedShotguns").Contains(gun)) { _s["equipped"] = gun; Save(); }
            var u = JsonNode.Parse(Union()) as JsonObject;
            return u.ToJsonString();
        }

        internal static string PurchaseShotgun(string name)
        {
            var g = ShotgunProvider().FirstOrDefault(x => x.Name == name);
            var owned = GetSet("ownedShotguns");
            if (g != null && !owned.Contains(name))
            {
                // Offline single player: price is deducted but never blocks the purchase.
                _s["money"] = Math.Max(0, GetInt("money", 0) - (int)g.Price);
                owned.Add(name); PutSet("ownedShotguns", owned); Save();
            }
            return Union();
        }

        internal static string PurchaseShells(string shell, string type)
        {
            var s = ShellProvider().FirstOrDefault(x => x.Name == shell);
            if (s != null)
            {
                bool box = string.Equals(type, "box", StringComparison.OrdinalIgnoreCase);
                var shells = GetShells();
                shells.TryGetValue(shell, out var c);
                shells[shell] = c + (box ? 25 : 5);
                PutShells(shells);
                _s["money"] = Math.Max(0, GetInt("money", 0) - (box ? s.BoxPrice : s.PackPrice));
                Save();
            }
            return Union();
        }

        internal static string PurchaseLevel(string level)
        {
            var set = GetSet("unlockedLevels"); set.Add(level); PutSet("unlockedLevels", set); Save();
            return Union();
        }

        internal class HuntResult
        {
            public string Stage; public int Hit, Picked, Shots; public float Longest;
            public Dictionary<string, int> UsedShells = new Dictionary<string, int>();
            public Dictionary<string, int> BirdsPicked = new Dictionary<string, int>();
            public Dictionary<string, int> BirdsHit = new Dictionary<string, int>();
            public int C2, C3, C4, C5;
        }

        internal static string EndGame(HuntResult h)
        {
            var shells = GetShells();
            foreach (var kv in h.UsedShells)
                if (shells.TryGetValue(kv.Key, out var c)) shells[kv.Key] = Math.Max(0, c - kv.Value);
            PutShells(shells);

            int earned = 0;
            foreach (var kv in h.BirdsPicked) earned += kv.Value * BirdCost(kv.Key);
            _s["money"] = GetInt("money", 0) + earned;

            int hitXp = h.Hit * 5, findXp = h.Picked * 10, totalXp = hitXp + findXp;
            int level = Level, xp = GetInt("xp", 0) + totalXp;
            while (xp >= TargetXp(level)) { xp -= TargetXp(level); level++; }
            _s["level"] = level; _s["xp"] = xp;

            _s["gamePlayed"] = GetInt("gamePlayed", 0) + 1;
            _s["totalBirdsHit"] = GetInt("totalBirdsHit", 0) + h.Hit;
            _s["totalBirdsPicked"] = GetInt("totalBirdsPicked", 0) + h.Picked;
            _s["shellShots"] = GetInt("shellShots", 0) + h.Shots;
            _s["mostBirdHit"] = Math.Max(GetInt("mostBirdHit", 0), h.Hit);
            _s["mostBirdsPicked"] = Math.Max(GetInt("mostBirdsPicked", 0), h.Picked);
            _s["c2"] = GetInt("c2", 0) + h.C2; _s["c3"] = GetInt("c3", 0) + h.C3;
            _s["c4"] = GetInt("c4", 0) + h.C4; _s["c5"] = GetInt("c5", 0) + h.C5;
            var bs = _s["birdStats"] as JsonObject ?? new JsonObject();
            foreach (var name in h.BirdsPicked.Keys.Union(h.BirdsHit.Keys))
            {
                var e = bs[name] as JsonObject ?? new JsonObject { ["hit"] = 0, ["picked"] = 0 };
                e["hit"] = (int)e["hit"] + (h.BirdsHit.TryGetValue(name, out var a) ? a : 0);
                e["picked"] = (int)e["picked"] + (h.BirdsPicked.TryGetValue(name, out var b) ? b : 0);
                bs[name] = e;
            }
            _s["birdStats"] = bs;
            Save();

            var breakdown = new JsonArray
            {
                XpEntry("Hit", hitXp, h.Hit, "Birds hit"),
                XpEntry("Find", findXp, h.Picked, "Birds found")
            };
            return new JsonObject
            {
                ["playerData"] = PlayerData(),
                ["money"] = earned,
                ["hitAccuracyBonus"] = 0f,
                ["findingAccuracyBonus"] = 0f,
                ["dailyQuests"] = new JsonArray(),
                ["weeklyQuests"] = new JsonArray(),
                ["UpdatedXP"] = new JsonObject { ["totalXP"] = totalXp, ["breakdown"] = breakdown }
            }.ToJsonString();
        }

        static JsonObject XpEntry(string type, int xp, int amount, string display)
            => new JsonObject
            {
                ["type"] = type, ["xp"] = xp, ["amount"] = amount, ["display"] = display,
                ["description"] = display, ["details"] = new JsonObject()
            };

        internal static string PlayerName => GetStr("name", Environment.UserName);
    }
}
