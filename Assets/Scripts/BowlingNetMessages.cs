using System;
using System.IO;
using UnityEngine;

namespace PlayzoBowling
{
    public enum NetMsgType : byte
    {
        Hello = 1,
        Throw = 2,
        Snapshot = 3,
        Result = 4,
        Emoji = 5,
        Chat = 6
    }

    public struct NetThrow
    {
        public int seat;
        public float x0;
        public float x1;
        public float speed;
        public float hook;
        public bool bumpers;
    }

    public struct NetResult
    {
        public int knocked;
        public int fallenMask;
    }

    [Serializable]
    public sealed class NetMatchState
    {
        public int matchFrames = 10;
        public string hostName = "Player 1";
        public string guestName = "Player 2";
        public string phase = "WAITING_THROW";
        public int currentFrame = 1;
        public int currentShot = 1;
        public int activeSeat = 0; // 0 = host, 1 = guest
        public bool isFreshRack = true;
        public int standingMask = 0x3FF;
        public int[] rolls0;
        public int[] rolls1;
        public int score0;
        public int score1;
        public int streak0;
        public int streak1;
        public bool matchOver;
        public int winnerSeat = -1;
        public int seq;
    }

    [Serializable]
    public sealed class NetShotSummary
    {
        public int actorSeat;
        public int frame;
        public int shot;
        public int knocked;
        public int fallenMask;
        public int standingAfter;
        public int left;
        public bool isStrike;
        public bool isSpare;
        public bool wasGutter;
        public int strikeStreak;
        public bool frameDone;
        public bool cleared;
    }

    public sealed class NetShotResolution
    {
        public NetShotSummary Shot;
        public NetMatchState State;
    }

    [Serializable]
    public sealed class NetCtl
    {
        public string t;
        public string room;
        public string err;
        public string code;
        public string token;
        public string oppName;
        public string reason;
        public string text;
        public int seat;
        public int matchFrames;
        public int graceMs;
        public int idx;
        public float x0;
        public float x1;
        public float speed;
        public float hook;
        public bool bumpers;
        public NetShotSummary shot;
        public NetMatchState state;
    }

    /// <summary>
    /// Wire encoder/decoder for Playzo Bowling multiplayer.
    /// - Control & authoritative match-state events use compact JSON (parsed cleanly by JsonUtility).
    /// - High-frequency 20 Hz ball+pin poses use compact 310-byte binary Snapshot frames.
    /// </summary>
    public static class BowlingNetMessages
    {
        private static void WriteV3(BinaryWriter w, Vector3 v)
        {
            w.Write(v.x);
            w.Write(v.y);
            w.Write(v.z);
        }

        private static void WriteQ(BinaryWriter w, Quaternion q)
        {
            w.Write(q.x);
            w.Write(q.y);
            w.Write(q.z);
            w.Write(q.w);
        }

        private static Vector3 ReadV3(BinaryReader r) =>
            new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        private static Quaternion ReadQ(BinaryReader r) =>
            new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        public static byte[] Snapshot(Transform ball, bool ballVisible, Transform[] pins)
        {
            using var ms = new MemoryStream(312);
            using var w = new BinaryWriter(ms);
            w.Write((byte)NetMsgType.Snapshot);
            w.Write(ballVisible);
            WriteV3(w, ball.position);
            WriteQ(w, ball.rotation);
            for (int i = 0; i < 10; i++)
            {
                WriteV3(w, pins[i].position);
                WriteQ(w, pins[i].rotation);
            }
            return ms.ToArray();
        }

        public static void ReadSnapshot(BinaryReader r, out bool ballVisible, out Vector3 bp, out Quaternion bq, Vector3[] pp, Quaternion[] pq)
        {
            ballVisible = r.ReadBoolean();
            bp = ReadV3(r);
            bq = ReadQ(r);
            for (int i = 0; i < 10; i++)
            {
                pp[i] = ReadV3(r);
                pq[i] = ReadQ(r);
            }
        }

        public static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        }

        public static string CreateRoomJson(string playerName, int matchFrames)
        {
            int nf = matchFrames == 5 ? 5 : 10;
            return $"{{\"t\":\"create\",\"name\":\"{EscapeJson(playerName)}\",\"matchFrames\":{nf}}}";
        }

        public static string JoinRoomJson(string roomCode, string playerName) =>
            $"{{\"t\":\"join\",\"room\":\"{EscapeJson(roomCode)}\",\"name\":\"{EscapeJson(playerName)}\"}}";

        public static string RejoinRoomJson(string roomCode, string token) =>
            $"{{\"t\":\"rejoin\",\"room\":\"{EscapeJson(roomCode)}\",\"token\":\"{EscapeJson(token)}\"}}";

        public static string ThrowJson(NetThrow t)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return $"{{\"t\":\"throw\",\"x0\":{t.x0.ToString("F4", inv)},\"x1\":{t.x1.ToString("F4", inv)},\"speed\":{t.speed.ToString("F4", inv)},\"hook\":{t.hook.ToString("F4", inv)},\"bumpers\":{(t.bumpers ? "true" : "false")}}}";
        }

        public static string ShotResultJson(int knocked, int fallenMask, bool wasGutter) =>
            $"{{\"t\":\"shot_result\",\"knocked\":{Mathf.Clamp(knocked, 0, 10)},\"fallenMask\":{fallenMask & 0x3FF},\"wasGutter\":{(wasGutter ? "true" : "false")}}}";

        public static string EmojiJson(int idx) =>
            $"{{\"t\":\"emoji\",\"idx\":{Mathf.Clamp(idx, 0, 15)}}}";

        public static string ChatJson(string text)
        {
            string s = (text ?? "").Trim();
            if (s.Length > 120) s = s.Substring(0, 120);
            return $"{{\"t\":\"chat\",\"text\":\"{EscapeJson(s)}\"}}";
        }
    }
}
