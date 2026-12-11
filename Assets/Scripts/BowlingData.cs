using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlayzoBowling
{
    public enum GameMode
    {
        Bot,
        Level
    }

    public struct BallDefinition
    {
        public string Name;
        public string HexColor;
        public int Price;
        public string TrailHex;
        public string Personality;

        public BallDefinition(string name, string hexColor, int price, string trailHex = null, string personality = "Classic Glow")
        {
            Name = name;
            HexColor = hexColor;
            Price = price;
            TrailHex = string.IsNullOrEmpty(trailHex) ? hexColor : trailHex;
            Personality = personality;
        }

        public Color Color
        {
            get
            {
                ColorUtility.TryParseHtmlString(HexColor, out Color c);
                return c;
            }
        }

        public Color TrailColor
        {
            get
            {
                ColorUtility.TryParseHtmlString(TrailHex, out Color c);
                return c;
            }
        }
    }

    public struct ObstacleDef
    {
        public float X;
        public float Z; // Unity +Z down the lane
        public float Width;

        public ObstacleDef(float x, float z, float width)
        {
            X = x;
            Z = z;
            Width = width;
        }
    }

    public class LevelDefinition
    {
        public int[] Pins;
        public int Shots;
        public string Objective;
        public ObstacleDef[] Obstacles;

        public LevelDefinition(int[] pins, int shots, string objective, ObstacleDef[] obstacles = null)
        {
            Pins = pins;
            Shots = shots;
            Objective = objective;
            Obstacles = obstacles ?? Array.Empty<ObstacleDef>();
        }
    }

    public struct BotProfile
    {
        public float GutterChance;
        public float AimError;
        public float HookRange;

        public BotProfile(float gutterChance, float aimError, float hookRange)
        {
            GutterChance = gutterChance;
            AimError = aimError;
            HookRange = hookRange;
        }
    }

    [Serializable]
    public class SaveData
    {
        public int coins;
        public int[] stars = new int[24];
        public List<string> ownedBalls = new List<string> { "#d4172a" };
        public string equippedBall = "#d4172a";
        public string dailyGiftDate = "";
        public bool guide;
        public bool bumper;
        public bool sound = true;
        public bool musicMuted = false;    // Default false so older saves keep lounge music enabled
        public bool ambienceMuted = false; // Default false so older saves keep alley ambience & crowd enabled
        public bool hapticsMuted = false;  // Default false so mobile haptics are enabled
        public bool trailsDisabled = false;  // Cosmetic ball trail + impact sparks
        public bool replaysDisabled = false; // Highlight slow-mo replays on special shots
        public int matchFrames = 10;
        public int botDifficulty = 1; // 0=Easy, 1=Medium, 2=Hard
        public int graphics = 2;      // 0=Low, 1=Medium, 2=High
        public string playerName = "Sam";
        public string serverUrl = "";

        // Progression, personal bests, lifetime records & daily missions (all zero-safe for legacy saves)
        public int xp;
        public int personalBest5;
        public int personalBest10;
        public int totalPins;
        public int totalStrikes;
        public int totalSpares;
        public int totalSplitSpares;
        public int bestStreak;
        public int gamesPlayed;
        public int gamesWon;
        public int cleanGames;
        public int achievementsMask;

        public string dailyMissionDate = "";
        public int dailyPins;
        public int dailyStrikes;
        public int dailySpares;
        public int dailyClaimedMask;

        private const string PrefKey = "pz_bowling_save_v1";

        public static SaveData Load()
        {
            SaveData data = null;
            if (PlayerPrefs.HasKey(PrefKey))
            {
                try
                {
                    data = JsonUtility.FromJson<SaveData>(PlayerPrefs.GetString(PrefKey));
                }
                catch
                {
                    data = null;
                }
            }

            if (data == null)
                data = new SaveData();

            data.EnsureValid();
            return data;
        }

        public void EnsureValid()
        {
            if (stars == null || stars.Length < 24)
            {
                int[] resized = new int[24];
                if (stars != null)
                    Array.Copy(stars, resized, Math.Min(stars.Length, 24));
                stars = resized;
            }
            if (ownedBalls == null || ownedBalls.Count == 0)
                ownedBalls = new List<string> { "#d4172a" };
            if (!ownedBalls.Contains("#d4172a"))
                ownedBalls.Insert(0, "#d4172a");
            if (string.IsNullOrEmpty(equippedBall))
                equippedBall = "#d4172a";
            if (matchFrames != 5 && matchFrames != 10)
                matchFrames = 10;
            botDifficulty = Mathf.Clamp(botDifficulty, 0, 2);
            graphics = Mathf.Clamp(graphics, 0, 2);
            if (string.IsNullOrWhiteSpace(playerName))
                playerName = "Sam";

            // Migrate legacy localhost URLs or corrupted/invalid saved URLs (e.g. accidental numbers) to environment config
            string defaultUrl = BowlingMultiplayerConfig.GetDefaultUrl();
            bool savedInvalid = !BowlingMultiplayerConfig.TryResolveServerUrl(serverUrl, out _, out _);
            if (string.IsNullOrWhiteSpace(serverUrl) ||
                savedInvalid ||
                serverUrl.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                serverUrl.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!string.IsNullOrEmpty(defaultUrl))
                    serverUrl = defaultUrl;
            }

            xp = Mathf.Max(0, xp);
            personalBest5 = Mathf.Clamp(personalBest5, 0, 150);
            personalBest10 = Mathf.Clamp(personalBest10, 0, 300);
            totalPins = Mathf.Max(0, totalPins);
            totalStrikes = Mathf.Max(0, totalStrikes);
            totalSpares = Mathf.Max(0, totalSpares);
            totalSplitSpares = Mathf.Max(0, totalSplitSpares);
            bestStreak = Mathf.Max(0, bestStreak);
            gamesPlayed = Mathf.Max(0, gamesPlayed);
            gamesWon = Mathf.Max(0, gamesWon);
            cleanGames = Mathf.Max(0, cleanGames);

            RefreshDailyMissionsIfNeeded(DateTime.Now.ToString("yyyy-MM-dd"));
        }

        public void RefreshDailyMissionsIfNeeded(string today)
        {
            if (dailyMissionDate != today)
            {
                dailyMissionDate = today;
                dailyPins = 0;
                dailyStrikes = 0;
                dailySpares = 0;
                dailyClaimedMask = 0;
            }
        }

        public void Save()
        {
            EnsureValid();
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public void ResetProgress()
        {
            coins = 0;
            stars = new int[24];
            ownedBalls = new List<string> { "#d4172a" };
            equippedBall = "#d4172a";
            dailyGiftDate = "";
            xp = 0;
            personalBest5 = 0;
            personalBest10 = 0;
            totalPins = 0;
            totalStrikes = 0;
            totalSpares = 0;
            totalSplitSpares = 0;
            bestStreak = 0;
            gamesPlayed = 0;
            gamesWon = 0;
            cleanGames = 0;
            achievementsMask = 0;
            dailyPins = 0;
            dailyStrikes = 0;
            dailySpares = 0;
            dailyClaimedMask = 0;
            Save();
        }
    }

    public static class BowlingCatalog
    {
        public static readonly BallDefinition[] Balls =
        {
            new BallDefinition("Classic",   "#d4172a", 0,    "#ff6b6b", "Crimson Streak"),
            new BallDefinition("Ocean",     "#1f73d6", 100,  "#38e8ff", "Aqua Wave"),
            new BallDefinition("Lime",      "#43b02a", 150,  "#8bff4d", "Volt Ribbon"),
            new BallDefinition("Violet",    "#7b3bd0", 200,  "#c87dff", "Plasma Pulse"),
            new BallDefinition("Gold",      "#e8b53a", 300,  "#ffe46b", "Gilded Comet"),
            new BallDefinition("Midnight",  "#2a2a3a", 400,  "#7be4ff", "Stealth Mist"),
            new BallDefinition("Galaxy",    "#3a1c8f", 500,  "#a48bff", "Cosmic Dust"),
            new BallDefinition("Firestorm", "#ff5a1f", 600,  "#ff9d2e", "Blaze Flame"),
            new BallDefinition("Diamond",   "#8fe3ff", 800,  "#d6f7ff", "Crystal Ice"),
            new BallDefinition("Champion",  "#b8860b", 1000, "#ffdd59", "Royal Aura")
        };

        public static BallDefinition GetBallByHex(string hex)
        {
            for (int i = 0; i < Balls.Length; i++)
                if (string.Equals(Balls[i].HexColor, hex, StringComparison.OrdinalIgnoreCase))
                    return Balls[i];
            return Balls[0];
        }

        public static readonly BotProfile[] BotProfiles =
        {
            new BotProfile(0.18f, 0.40f, 0.45f), // Easy
            new BotProfile(0.10f, 0.22f, 0.30f), // Medium
            new BotProfile(0.03f, 0.10f, 0.20f)  // Hard
        };

        public static readonly string[] DifficultyNames = { "Casual", "Club", "Pro" };
        public static readonly int[] OpponentTierLevels = { 2, 5, 9 };
        public static readonly string[] GraphicsNames = { "Low", "Medium", "High" };

        public static readonly LevelDefinition[] Levels = BuildLevels();

        private static LevelDefinition[] BuildLevels()
        {
            int[] all = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            var list = new List<LevelDefinition>(24);

            // Levels 1-5: Full 10-pin rack
            int[] starterShots = { 3, 3, 3, 2, 2 };
            foreach (int s in starterShots)
                list.Add(new LevelDefinition(all, s, $"Clear all 10 pins in {s} shots"));

            // Levels 6-10: Pin clusters
            int[][] clusters =
            {
                new[] { 6, 7, 8 },
                new[] { 7, 8, 9 },
                new[] { 0, 1, 2, 3, 4, 5 },
                new[] { 0, 1, 3, 6 },
                new[] { 0, 2, 5, 9 }
            };
            foreach (int[] p in clusters)
                list.Add(new LevelDefinition(p, 2, $"Clear {p.Length} pins in 2 shots"));

            // Levels 11-20: Pin splits
            int[][] splits =
            {
                new[] { 6, 9 },
                new[] { 3, 5 },
                new[] { 7, 9 },
                new[] { 6, 8 },
                new[] { 3, 9 },
                new[] { 5, 6 },
                new[] { 6, 9, 2 },
                new[] { 1, 9, 6 },
                new[] { 3, 5, 7 },
                new[] { 6, 9, 0 }
            };
            for (int i = 0; i < splits.Length; i++)
            {
                int[] p = splits[i];
                int s = (p.Length > 2 || i < 5) ? 3 : 2;
                list.Add(new LevelDefinition(p, s, $"Pin split: clear {p.Length} in {s} shots"));
            }

            // Levels 21-24: Barrier dodge challenges (Unity +Z coordinates down the lane)
            ObstacleDef[][] barrierSets =
            {
                new[] { new ObstacleDef(0f, 3f, 0.6f) },
                new[] { new ObstacleDef(-0.5f, 3f, 0.5f), new ObstacleDef(0.5f, 6f, 0.5f) },
                new[] { new ObstacleDef(0f, 4f, 0.9f) },
                new[] { new ObstacleDef(-0.45f, 2.5f, 0.5f), new ObstacleDef(0.45f, 5f, 0.5f), new ObstacleDef(0f, 8f, 0.5f) }
            };
            foreach (ObstacleDef[] obs in barrierSets)
                list.Add(new LevelDefinition(all, 3, "Dodge the barriers, clear all pins", obs));

            return list.ToArray();
        }
    }

    public static class BowlingScorer
    {
        public static int?[] ComputeFrameTotals(List<int> rolls, int numFrames)
        {
            var result = new int?[numFrames];
            int idx = 0;
            int runningTotal = 0;

            for (int f = 0; f < numFrames; f++)
            {
                if (idx >= rolls.Count)
                {
                    result[f] = null;
                    continue;
                }

                int frameScore;
                int advance;
                if (rolls[idx] == 10)
                {
                    advance = 1;
                    if (idx + 1 >= rolls.Count || idx + 2 >= rolls.Count)
                    {
                        result[f] = null;
                        idx++;
                        continue;
                    }
                    frameScore = 10 + rolls[idx + 1] + rolls[idx + 2];
                }
                else
                {
                    if (idx + 1 >= rolls.Count)
                    {
                        result[f] = null;
                        continue;
                    }
                    advance = 2;
                    if (rolls[idx] + rolls[idx + 1] == 10)
                    {
                        if (idx + 2 >= rolls.Count)
                        {
                            result[f] = null;
                            idx += 2;
                            continue;
                        }
                        frameScore = 10 + rolls[idx + 2];
                    }
                    else
                    {
                        frameScore = rolls[idx] + rolls[idx + 1];
                    }
                }

                runningTotal += frameScore;
                result[f] = runningTotal;
                idx += advance;
            }

            return result;
        }

        public static int GetTotal(List<int> rolls, int numFrames)
        {
            int?[] totals = ComputeFrameTotals(rolls, numFrames);
            int last = 0;
            for (int i = 0; i < totals.Length; i++)
            {
                if (totals[i].HasValue)
                    last = totals[i].Value;
            }
            return last;
        }

        public static void GetFrameSymbols(List<int> frameRolls, int? frameTotal, out string s1, out string s2, out string tot, out string s3)
        {
            s1 = "";
            s2 = "";
            s3 = "";
            tot = frameTotal.HasValue ? frameTotal.Value.ToString() : "";

            if (frameRolls == null || frameRolls.Count == 0)
                return;

            var syms = new List<string>(3);
            int standing = 10;
            bool fresh = true;

            for (int i = 0; i < frameRolls.Count; i++)
            {
                int n = frameRolls[i];
                if (n == standing)
                {
                    syms.Add(fresh ? "X" : "/");
                    standing = 10;
                    fresh = true;
                }
                else
                {
                    syms.Add(n == 0 ? "-" : n.ToString());
                    standing -= n;
                    fresh = false;
                }
            }

            if (syms.Count > 0) s1 = syms[0];
            if (syms.Count > 1) s2 = syms[1];
            if (syms.Count > 2) s3 = syms[2];
        }
    }
}
