using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlayzoBowling
{
    public struct NetConnectResult
    {
        public bool Ok;
        public string ErrorCode;
        public string ErrorMessage;

        public static NetConnectResult Success() => new NetConnectResult { Ok = true, ErrorCode = "", ErrorMessage = "" };
        public static NetConnectResult Fail(string code, string message) => new NetConnectResult { Ok = false, ErrorCode = code, ErrorMessage = message };
    }

    /// <summary>
    /// Package-free WebSocket transport built on System.Net.WebSockets with explicit connect timeouts,
    /// handshake state validation, and structured error diagnostics.
    /// Works on Windows, macOS, Linux, Android, and iOS (IL2CPP).
    /// For WebGL, swap this transport layer for a JS WebSocket plugin (e.g., NativeWebSocket).
    /// </summary>
    public sealed class BowlingNetClient
    {
        private ClientWebSocket ws;
        private CancellationTokenSource lifecycleCts;
        private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        private readonly bool isAndroidPlatform;

        public readonly ConcurrentQueue<byte[]> Binary = new ConcurrentQueue<byte[]>();
        public readonly ConcurrentQueue<string> Text = new ConcurrentQueue<string>();

        public bool IsOpen => ws != null && ws.State == WebSocketState.Open;

        public BowlingNetClient()
        {
            try { isAndroidPlatform = UnityEngine.Application.platform == UnityEngine.RuntimePlatform.Android; }
            catch { isAndroidPlatform = false; }
        }

        public async Task<NetConnectResult> ConnectAsync(string url, int timeoutMs = 8000)
        {
            Close();

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss"))
            {
                return NetConnectResult.Fail("INVALID_URL", "Invalid WebSocket URL");
            }

            lifecycleCts = new CancellationTokenSource();
            using var timeoutCts = new CancellationTokenSource(Math.Max(1500, timeoutMs));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(lifecycleCts.Token, timeoutCts.Token);

            try
            {
                ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
                await ws.ConnectAsync(uri, linkedCts.Token).ConfigureAwait(false);

                // Never report connected unless the WebSocket handshake truly reached Open state
                if (ws == null || ws.State != WebSocketState.Open)
                {
                    Close();
                    return NetConnectResult.Fail("HANDSHAKE_FAILED", "WebSocket handshake did not complete");
                }

                _ = ReceiveLoop(lifecycleCts.Token);
                return NetConnectResult.Success();
            }
            catch (OperationCanceledException)
            {
                bool timedOut = timeoutCts.IsCancellationRequested && (lifecycleCts == null || !lifecycleCts.IsCancellationRequested);
                Close();
                if (timedOut)
                {
                    UnityEngine.Debug.LogWarning($"[Net] Connection timed out after {timeoutMs}ms: {url}");
                    return NetConnectResult.Fail("TIMEOUT", $"Timed out connecting to {uri.Host}:{uri.Port}. Check server & Wi-Fi/firewall.");
                }
                return NetConnectResult.Fail("CANCELLED", "Connection cancelled");
            }
            catch (Exception e)
            {
                string detail = ClassifyException(e, uri, isAndroidPlatform);
                UnityEngine.Debug.LogWarning($"[Net] Connect failed ({url}): {e.Message}");
                Close();
                return NetConnectResult.Fail("CONNECT_FAILED", detail);
            }
        }

        private static string ClassifyException(Exception e, Uri uri, bool isAndroid)
        {
            Exception cur = e;
            while (cur != null)
            {
                if (cur is SocketException se)
                {
                    if (se.SocketErrorCode == SocketError.ConnectionRefused)
                        return $"Server refused connection at {uri.Host}:{uri.Port}. Verify the multiplayer server is running.";
                    if (se.SocketErrorCode == SocketError.HostNotFound || se.SocketErrorCode == SocketError.NoData)
                        return $"Host \"{uri.Host}\" could not be resolved. Check the server address.";
                    if (se.SocketErrorCode == SocketError.NetworkUnreachable || se.SocketErrorCode == SocketError.HostUnreachable)
                        return $"Cannot reach {uri.Host}. Make sure both devices are on the same network or use a public wss:// server.";
                }
                if (cur.Message != null && (cur.Message.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            cur.Message.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            cur.Message.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return $"TLS/WSS handshake failed for {uri.Host}. Verify the server SSL certificate.";
                }
                cur = cur.InnerException;
            }

            if (uri.Scheme == "ws" && isAndroid)
                return $"Unable to reach {uri.Host}:{uri.Port}. Check server is running and Android cleartext dev mode or wss:// is enabled.";

            return $"Unable to reach {uri.Host}:{uri.Port}. Verify the server is running and reachable.";
        }

        private async Task ReceiveLoop(CancellationToken ct)
        {
            var buf = new byte[8192];
            try
            {
                while (!ct.IsCancellationRequested && ws != null && ws.State == WebSocketState.Open)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close)
                        {
                            Text.Enqueue("{\"t\":\"closed\"}");
                            return;
                        }
                        ms.Write(buf, 0, r.Count);
                    } while (!r.EndOfMessage);

                    if (r.MessageType == WebSocketMessageType.Text)
                        Text.Enqueue(Encoding.UTF8.GetString(ms.ToArray()));
                    else
                        Binary.Enqueue(ms.ToArray());
                }
            }
            catch (OperationCanceledException)
            {
                // Intentional close
            }
            catch (Exception)
            {
                Text.Enqueue("{\"t\":\"closed\"}");
            }
        }

        private async Task SendRaw(byte[] data, WebSocketMessageType type)
        {
            if (!IsOpen || lifecycleCts == null) return;
            await sendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (IsOpen && !lifecycleCts.IsCancellationRequested)
                    await ws.SendAsync(new ArraySegment<byte>(data), type, true, lifecycleCts.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // ReceiveLoop surfaces disconnection
            }
            finally
            {
                sendLock.Release();
            }
        }

        public void SendBinary(byte[] data)
        {
            _ = SendRaw(data, WebSocketMessageType.Binary);
        }

        public void SendText(string json)
        {
            _ = SendRaw(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text);
        }

        public void Close()
        {
            try
            {
                lifecycleCts?.Cancel();
                ws?.Abort();
                ws?.Dispose();
                lifecycleCts?.Dispose();
            }
            catch
            {
                // Ignore shutdown exceptions
            }
            ws = null;
            lifecycleCts = null;
        }
    }
}
