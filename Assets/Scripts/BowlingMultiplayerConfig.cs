using System;
using UnityEngine;

namespace PlayzoBowling
{
    [Serializable]
    public sealed class MultiplayerConfigData
    {
        public string environment = "lan"; // "lan" or "production"
        public string lanServerUrl = "";
        public string productionServerUrl = "";
        public int connectTimeoutMs = 8000;
        public int reconnectWindowMs = 20000;
        public int maxReconnectAttempts = 5;
    }

    /// <summary>
    /// Environment-based WebSocket configuration for Playzo Bowling multiplayer.
    /// - Loads Assets/Resources/multiplayer_config.json (never defaults to 127.0.0.1 in production).
    /// - Development / Editor builds support LAN endpoints (ws://192.168.x.x:PORT/ws) and WSS.
    /// - Production release builds enforce WSS and reject localhost / loopback addresses.
    /// </summary>
    public static class BowlingMultiplayerConfig
    {
        private static MultiplayerConfigData cached;

        public static bool IsProductionRelease => !Application.isEditor && !Debug.isDebugBuild;

        public static MultiplayerConfigData Load()
        {
            if (cached != null) return cached;

            MultiplayerConfigData cfg = null;
            TextAsset asset = Resources.Load<TextAsset>("multiplayer_config");
            if (asset != null && !string.IsNullOrWhiteSpace(asset.text))
            {
                try { cfg = JsonUtility.FromJson<MultiplayerConfigData>(asset.text); }
                catch (Exception e) { Debug.LogWarning("[NetConfig] Failed parsing multiplayer_config.json: " + e.Message); }
            }

            if (cfg == null)
                cfg = new MultiplayerConfigData();

            cfg.connectTimeoutMs = Mathf.Clamp(cfg.connectTimeoutMs > 0 ? cfg.connectTimeoutMs : 8000, 2000, 30000);
            cfg.reconnectWindowMs = Mathf.Clamp(cfg.reconnectWindowMs > 0 ? cfg.reconnectWindowMs : 20000, 5000, 60000);
            cfg.maxReconnectAttempts = Mathf.Clamp(cfg.maxReconnectAttempts > 0 ? cfg.maxReconnectAttempts : 5, 1, 10);
            cached = cfg;
            return cached;
        }

        public static void Reload()
        {
            cached = null;
            Load();
        }

        public static string GetLanUrl()
        {
            MultiplayerConfigData cfg = Load();
            return string.IsNullOrWhiteSpace(cfg.lanServerUrl) ? "" : cfg.lanServerUrl.Trim();
        }

        public static string GetProductionUrl()
        {
            MultiplayerConfigData cfg = Load();
            return string.IsNullOrWhiteSpace(cfg.productionServerUrl) ? "" : cfg.productionServerUrl.Trim();
        }

        public static string GetDefaultUrl()
        {
            MultiplayerConfigData cfg = Load();
            if (IsProductionRelease || string.Equals(cfg.environment, "production", StringComparison.OrdinalIgnoreCase))
                return GetProductionUrl();

            string lan = GetLanUrl();
            if (!string.IsNullOrEmpty(lan))
                return lan;

            return GetProductionUrl();
        }

        public static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            string h = host.Trim().ToLowerInvariant();
            return h == "localhost" || h == "127.0.0.1" || h == "::1" || h == "[::1]" || h == "0.0.0.0";
        }

        public static bool IsPlaceholderProductionHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return true;
            string h = host.Trim().ToLowerInvariant();
            return h.Contains("example.com") || h.Contains("your-domain") || h.Contains("your.host");
        }

        /// <summary>
        /// Normalizes and validates a multiplayer WebSocket URL for the active build environment.
        /// </summary>
        public static bool TryResolveServerUrl(string rawUrl, out string resolvedUrl, out string error)
        {
            resolvedUrl = "";
            error = "";

            string candidate = string.IsNullOrWhiteSpace(rawUrl) ? GetDefaultUrl() : rawUrl.Trim();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                error = "Server URL is empty. Enter your LAN (ws://192.168.x.x:8080/ws) or production (wss://...) address.";
                return false;
            }

            if (candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                candidate = "ws://" + candidate.Substring(7);
            else if (candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                candidate = "wss://" + candidate.Substring(8);
            else if (!candidate.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) &&
                     !candidate.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                candidate = (IsProductionRelease ? "wss://" : "ws://") + candidate;
            }

            if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss") ||
                string.IsNullOrWhiteSpace(uri.Host))
            {
                error = "Invalid server URL. Use ws://192.168.x.x:8080/ws (LAN) or wss://your-server.com/ws.";
                return false;
            }

            // Reject bare numbers (e.g. "2333333") that Uri.TryCreate silently converts into 0.x.x.x IPv4 addresses,
            // as well as single-word typos with no dot (except localhost in desktop Editor).
            string rawHostPort = candidate.Substring(candidate.IndexOf("://", StringComparison.Ordinal) + 3);
            int slashIdx = rawHostPort.IndexOf('/');
            if (slashIdx >= 0) rawHostPort = rawHostPort.Substring(0, slashIdx);
            int colonIdx = rawHostPort.IndexOf(':');
            string rawHost = (colonIdx >= 0 ? rawHostPort.Substring(0, colonIdx) : rawHostPort).Trim();

            bool isValidHost =
                (rawHost.IndexOf('.') > 0 && !uri.Host.StartsWith("0.", StringComparison.Ordinal)) ||
                (!IsProductionRelease && !Application.isMobilePlatform &&
                 string.Equals(rawHost, "localhost", StringComparison.OrdinalIgnoreCase));

            if (!isValidHost)
            {
                string lan = GetLanUrl();
                error = !string.IsNullOrEmpty(lan)
                    ? $"\"{rawHost}\" is not a valid server address. Tap LAN Server ({lan}) or enter a wss:// domain."
                    : $"\"{rawHost}\" is not a valid server address. Enter ws://192.168.x.x:8080/ws or wss://your-domain.com/ws.";
                return false;
            }

            if (IsProductionRelease)
            {
                if (IsLoopbackHost(uri.Host))
                {
                    error = "Localhost cannot be used in production builds. Configure a public wss:// multiplayer server.";
                    return false;
                }
                if (!string.Equals(uri.Scheme, "wss", StringComparison.OrdinalIgnoreCase))
                {
                    error = "Production multiplayer requires a secure wss:// server address.";
                    return false;
                }
                if (IsPlaceholderProductionHost(uri.Host))
                {
                    error = "Production server URL is still a placeholder. Set your deployed wss:// endpoint in multiplayer_config.json.";
                    return false;
                }
            }
            else if (Application.isMobilePlatform && IsLoopbackHost(uri.Host))
            {
                error = "127.0.0.1 points to this phone, not your server. Enter your PC's LAN IP (e.g. ws://192.168.x.x:8080/ws) or wss:// URL.";
                return false;
            }

            if (IsPlaceholderProductionHost(uri.Host))
            {
                error = "Replace the placeholder example.com URL with your deployed wss:// server, or switch to LAN.";
                return false;
            }

            resolvedUrl = uri.AbsoluteUri;
            return true;
        }
    }
}
