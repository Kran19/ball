using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace PlayzoBowling
{
    public enum OnlineConnectionState
    {
        Disconnected,
        Connecting,
        Connected,
        CreatingRoom,
        WaitingForOpponent,
        JoiningRoom,
        OpponentJoined,
        InMatch,
        Reconnecting,
        PeerDisconnected,
        ConnectionFailed
    }

    /// <summary>
    /// Server-authoritative online multiplayer session controller for Playzo Bowling.
    /// - Validates URL via BowlingMultiplayerConfig (LAN in dev, strict WSS in production).
    /// - Never reports Connected before the WebSocket handshake reaches Open state.
    /// - Streams 20 Hz binary ball+pin snapshots while the active bowler simulates local PhysX.
    /// - Submits settled shot results to the server and applies authoritative match_start,
    ///   shot_resolved, and rejoin state_sync broadcasts so both clients share identical scores and turns.
    /// - Automatically attempts reconnection within the server's 20-second grace window on transient drops.
    /// </summary>
    public sealed class BowlingOnline : MonoBehaviour
    {
        private const float SendInterval = 1f / 20f;

        public string ServerUrl = "";
        public string MyName = "Sam";

        public OnlineConnectionState State { get; private set; } = OnlineConnectionState.Disconnected;
        public string StatusMessage { get; private set; } = "Create a room or enter an opponent's code";
        public string StatusDetail { get; private set; } = "";

        public bool IsHost { get; private set; }
        public int MySeat { get; private set; } = 0; // 0 = host, 1 = guest
        public string RoomCode { get; private set; } = "";
        public string SessionToken { get; private set; } = "";
        public string OppName { get; private set; } = "Opponent";
        public int MatchFrames { get; private set; } = 10;
        public NetMatchState LatestState { get; private set; }

        public bool IsInActiveSession =>
            State == OnlineConnectionState.InMatch ||
            State == OnlineConnectionState.Reconnecting ||
            State == OnlineConnectionState.PeerDisconnected;

        // Session & connection UI events
        public event Action<OnlineConnectionState, string, string> OnConnectionStateChanged;
        public event Action<string> OnInfo;
        public event Action<string> OnRoomCreated;
        public event Action<NetMatchState> OnMatchStarted;
        public event Action<NetMatchState> OnStateResynced;
        public event Action<NetShotResolution> OnShotResolved;
        public event Action<string, int> OnPeerDisconnected;
        public event Action<string, NetMatchState> OnPeerReconnected;
        public event Action<string, string> OnPeerLeft; // (oppName, reason)
        public event Action<NetThrow> OnRemoteThrow;
        public event Action<int> OnRemoteEmoji;
        public event Action<string> OnRemoteChat;

        // Remote spectator visual state
        public bool RemoteShotActive { get; private set; }
        public bool RemoteBallVisible => remoteBallVisible;

        private BowlingNetClient net;
        private BowlingWorld world;
        private BowlingAudio audioSys;
        private Action playImpact;
        private int opSerial;
        private float sendAcc;
        private bool localStreaming;
        private bool impactPlayed;
        private bool remoteGutterPlayed;
        private bool isReconnecting;
        private bool intentionalDisconnect;
        private bool testingConnection;
        private float pingStartTime;
        private readonly bool[] remotePinClacked = new bool[10];

        // Snapshot interpolation buffers (zero per-frame allocations)
        private readonly Vector3[] pPos = new Vector3[10];
        private readonly Quaternion[] pRot = new Quaternion[10];
        private Vector3 bPos;
        private Quaternion bRot = Quaternion.identity;
        private bool remoteBallVisible;
        private bool haveSnapshot;
        private Transform[] pinTf;
        private Rigidbody[] pinRb;

        public void Init(BowlingWorld bowlingWorld, BowlingAudio audio)
        {
            world = bowlingWorld;
            audioSys = audio;
            playImpact = () => audioSys?.PlayImpact();
            if (string.IsNullOrWhiteSpace(ServerUrl))
                ServerUrl = BowlingMultiplayerConfig.GetDefaultUrl();
        }

        private void SetState(OnlineConnectionState next, string message, string detail = "")
        {
            State = next;
            StatusMessage = message ?? "";
            StatusDetail = detail ?? "";
            OnConnectionStateChanged?.Invoke(next, StatusMessage, StatusDetail);
            if (!string.IsNullOrEmpty(StatusMessage))
                OnInfo?.Invoke(StatusMessage);
        }

        // ==================== CONNECTION & ROOM OPS ====================

        public async void TestConnection(string rawUrl)
        {
            int myOp = ++opSerial;
            DisconnectInternal(notifyState: false);

            if (!BowlingMultiplayerConfig.TryResolveServerUrl(rawUrl, out string resolved, out string err))
            {
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", err);
                return;
            }

            ServerUrl = resolved;
            testingConnection = true;
            SetState(OnlineConnectionState.Connecting, "Connecting to server...", resolved);

            int timeoutMs = BowlingMultiplayerConfig.Load().connectTimeoutMs;
            var client = new BowlingNetClient();
            pingStartTime = Time.realtimeSinceStartup;
            NetConnectResult res = await client.ConnectAsync(resolved, timeoutMs);

            if (myOp != opSerial)
            {
                client.Close();
                return;
            }

            if (!res.Ok)
            {
                testingConnection = false;
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", res.ErrorMessage);
                return;
            }

            net = client;
            SetState(OnlineConnectionState.Connected, "Connected.", "Verifying server response...");
            net.SendText("{\"t\":\"ping_check\"}");
        }

        public async void CreateRoom(int matchFrames)
        {
            int myOp = ++opSerial;
            DisconnectInternal(notifyState: false);

            if (!BowlingMultiplayerConfig.TryResolveServerUrl(ServerUrl, out string resolved, out string err))
            {
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", err);
                return;
            }

            ServerUrl = resolved;
            MatchFrames = matchFrames == 5 ? 5 : 10;
            IsHost = true;
            MySeat = 0;

            if (!await ConnectSocketAsync(myOp, resolved))
                return;

            SetState(OnlineConnectionState.CreatingRoom, "Creating room...", "Requesting room code from server");
            net.SendText(BowlingNetMessages.CreateRoomJson(MyName, MatchFrames));
        }

        public async void JoinRoom(string code)
        {
            string clean = (code ?? "").Trim().ToUpperInvariant();
            if (clean.Length != 4)
            {
                SetState(OnlineConnectionState.ConnectionFailed, "Invalid room code.", "Enter the 4-letter room code shown on the host device.");
                return;
            }

            int myOp = ++opSerial;
            DisconnectInternal(notifyState: false);

            if (!BowlingMultiplayerConfig.TryResolveServerUrl(ServerUrl, out string resolved, out string err))
            {
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", err);
                return;
            }

            ServerUrl = resolved;
            IsHost = false;
            MySeat = 1;

            if (!await ConnectSocketAsync(myOp, resolved))
                return;

            SetState(OnlineConnectionState.JoiningRoom, "Joining room...", $"Validating room {clean}");
            net.SendText(BowlingNetMessages.JoinRoomJson(clean, MyName));
        }

        private async Task<bool> ConnectSocketAsync(int myOp, string resolvedUrl)
        {
            SetState(OnlineConnectionState.Connecting, "Connecting to server...", resolvedUrl);

            int timeoutMs = BowlingMultiplayerConfig.Load().connectTimeoutMs;
            var client = new BowlingNetClient();
            NetConnectResult res = await client.ConnectAsync(resolvedUrl, timeoutMs);

            if (myOp != opSerial)
            {
                client.Close();
                return false;
            }

            if (!res.Ok)
            {
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", res.ErrorMessage);
                return false;
            }

            net = client;
            SetState(OnlineConnectionState.Connected, "Connected.", resolvedUrl);
            return true;
        }

        public void Disconnect()
        {
            opSerial++;
            DisconnectInternal(notifyState: true);
        }

        private void DisconnectInternal(bool notifyState)
        {
            intentionalDisconnect = true;
            isReconnecting = false;
            testingConnection = false;

            if (net != null)
            {
                try { net.SendText("{\"t\":\"leave\"}"); } catch { }
                net.Close();
                net = null;
            }

            RoomCode = "";
            SessionToken = "";
            LatestState = null;
            haveSnapshot = false;
            localStreaming = false;
            RemoteShotActive = false;
            remoteBallVisible = false;

            if (notifyState)
                SetState(OnlineConnectionState.Disconnected, "Disconnected.", "");
            else
                State = OnlineConnectionState.Disconnected;

            intentionalDisconnect = false;
        }

        // ==================== MAIN-THREAD PUMP ====================

        private void Update()
        {
            if (net == null) return;

            while (net != null && net.Text.TryDequeue(out string json))
            {
                if (string.IsNullOrEmpty(json)) continue;
                NetCtl ctl = null;
                try { ctl = JsonUtility.FromJson<NetCtl>(json); } catch { }
                if (ctl != null) HandleControl(ctl);
            }

            while (net != null && net.Binary.TryDequeue(out byte[] bytes))
                HandleBinary(bytes);

            if (RemoteShotActive && haveSnapshot)
                ApplySmoothedSnapshot();
        }

        private void LateUpdate()
        {
            if (net == null || !net.IsOpen || !localStreaming || world == null || world.Ball == null)
                return;

            sendAcc += Time.unscaledDeltaTime;
            if (sendAcc < SendInterval)
                return;
            sendAcc = 0f;

            EnsurePinCache();
            net.SendBinary(BowlingNetMessages.Snapshot(world.Ball.transform, world.BallObject.activeSelf, pinTf));
        }

        private void HandleControl(NetCtl c)
        {
            switch (c.t)
            {
                case "connected":
                    // Server acknowledged WebSocket handshake
                    break;

                case "pong_check":
                    if (testingConnection)
                    {
                        testingConnection = false;
                        int rttMs = Mathf.Max(1, Mathf.RoundToInt((Time.realtimeSinceStartup - pingStartTime) * 1000f));
                        net?.Close();
                        net = null;
                        SetState(OnlineConnectionState.Connected, "Connected.", $"Server reachable ({rttMs} ms). Ready to create or join a room.");
                    }
                    break;

                case "created":
                    RoomCode = c.room ?? "";
                    SessionToken = c.token ?? "";
                    MySeat = 0;
                    IsHost = true;
                    MatchFrames = c.matchFrames == 5 ? 5 : 10;
                    SetState(OnlineConnectionState.WaitingForOpponent, "Room created. Waiting for opponent...", $"Share code {RoomCode} with your opponent");
                    OnRoomCreated?.Invoke(RoomCode);
                    break;

                case "joined":
                    RoomCode = c.room ?? "";
                    SessionToken = c.token ?? "";
                    MySeat = 1;
                    IsHost = false;
                    MatchFrames = c.matchFrames == 5 ? 5 : 10;
                    OppName = string.IsNullOrWhiteSpace(c.oppName) ? "Opponent" : c.oppName;
                    SetState(OnlineConnectionState.OpponentJoined, "Opponent joined. Match starting...", $"Connected with {OppName}");
                    break;

                case "peer_joined":
                    OppName = string.IsNullOrWhiteSpace(c.oppName) ? "Opponent" : c.oppName;
                    SetState(OnlineConnectionState.OpponentJoined, "Opponent joined. Match starting...", $"{OppName} entered room {RoomCode}");
                    break;

                case "match_start":
                    if (c.state != null)
                    {
                        LatestState = c.state;
                        MatchFrames = c.state.matchFrames == 5 ? 5 : 10;
                        OppName = MySeat == 0 ? c.state.guestName : c.state.hostName;
                        if (string.IsNullOrWhiteSpace(OppName)) OppName = "Opponent";
                        SetState(OnlineConnectionState.InMatch, "Match starting...", $"{MyName} vs {OppName}");
                        OnMatchStarted?.Invoke(c.state);
                    }
                    break;

                case "rejoined":
                    isReconnecting = false;
                    RoomCode = c.room ?? RoomCode;
                    SessionToken = c.token ?? SessionToken;
                    MySeat = c.seat;
                    IsHost = MySeat == 0;
                    MatchFrames = c.matchFrames == 5 ? 5 : 10;
                    OppName = string.IsNullOrWhiteSpace(c.oppName) ? OppName : c.oppName;
                    if (c.state != null)
                    {
                        LatestState = c.state;
                        SetState(OnlineConnectionState.InMatch, "Connected.", "Reconnected to match");
                        OnStateResynced?.Invoke(c.state);
                    }
                    break;

                case "peer_throw":
                    OnRemoteThrow?.Invoke(new NetThrow
                    {
                        seat = c.seat,
                        x0 = c.x0,
                        x1 = c.x1,
                        speed = c.speed,
                        hook = c.hook,
                        bumpers = c.bumpers
                    });
                    break;

                case "shot_resolved":
                    if (c.shot != null && c.state != null)
                    {
                        LatestState = c.state;
                        localStreaming = false;
                        OnShotResolved?.Invoke(new NetShotResolution
                        {
                            Shot = c.shot,
                            State = c.state
                        });
                    }
                    break;

                case "peer_emoji":
                    OnRemoteEmoji?.Invoke(c.idx);
                    break;

                case "peer_chat":
                    if (!string.IsNullOrEmpty(c.text))
                        OnRemoteChat?.Invoke(c.text);
                    break;

                case "peer_disconnected":
                    if (!string.IsNullOrWhiteSpace(c.oppName)) OppName = c.oppName;
                    SetState(OnlineConnectionState.PeerDisconnected, "Opponent disconnected.",
                        $"Waiting up to {Mathf.Max(5, c.graceMs / 1000)}s for {OppName} to reconnect...");
                    OnPeerDisconnected?.Invoke(OppName, c.graceMs);
                    break;

                case "peer_reconnected":
                    if (!string.IsNullOrWhiteSpace(c.oppName)) OppName = c.oppName;
                    if (c.state != null) LatestState = c.state;
                    SetState(OnlineConnectionState.InMatch, "Connected.", $"{OppName} reconnected");
                    OnPeerReconnected?.Invoke(OppName, c.state);
                    break;

                case "peer_left":
                    {
                        string leftName = string.IsNullOrWhiteSpace(c.oppName) ? OppName : c.oppName;
                        string reason = c.reason ?? "left";
                        bool wasMatch = IsInActiveSession;
                        DisconnectInternal(notifyState: false);
                        SetState(OnlineConnectionState.Disconnected, "Opponent disconnected.", $"{leftName} left the match");
                        if (wasMatch)
                            OnPeerLeft?.Invoke(leftName, reason);
                    }
                    break;

                case "error":
                    {
                        string errText = string.IsNullOrEmpty(c.err) ? "Server error" : c.err;
                        if (c.code == "NOT_YOUR_TURN" || c.code == "INVALID_SHOT")
                        {
                            OnInfo?.Invoke(errText);
                            return;
                        }
                        if (c.code == "REJOIN_EXPIRED" || c.code == "REJOIN_DENIED")
                        {
                            string opp = OppName;
                            DisconnectInternal(notifyState: false);
                            SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", errText);
                            OnPeerLeft?.Invoke(opp, "reconnect_expired");
                            return;
                        }

                        // Lobby errors (ROOM_NOT_FOUND, ROOM_FULL, INVALID_CODE, ROOM_EXPIRED)
                        bool wasMatch = IsInActiveSession;
                        DisconnectInternal(notifyState: false);
                        SetState(OnlineConnectionState.ConnectionFailed, errText, c.code ?? "");
                        if (wasMatch)
                            OnPeerLeft?.Invoke(OppName, "error");
                    }
                    break;

                case "closed":
                    HandleSocketClosed();
                    break;
            }
        }

        private void HandleSocketClosed()
        {
            if (intentionalDisconnect) return;

            if (testingConnection)
            {
                testingConnection = false;
                net?.Close();
                net = null;
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", "Server closed connection unexpectedly.");
                return;
            }

            // If a live match was running and we have a reconnect token, automatically attempt Reconnecting...
            if (IsInActiveSession && !string.IsNullOrEmpty(RoomCode) && !string.IsNullOrEmpty(SessionToken) &&
                (LatestState == null || !LatestState.matchOver))
            {
                if (!isReconnecting)
                    _ = AttemptReconnectAsync(opSerial);
                return;
            }

            net?.Close();
            net = null;
            if (State != OnlineConnectionState.Disconnected && State != OnlineConnectionState.ConnectionFailed)
            {
                SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", "Lost connection to multiplayer server.");
            }
        }

        private async Task AttemptReconnectAsync(int expectedOp)
        {
            isReconnecting = true;
            localStreaming = false;
            net?.Close();
            net = null;

            MultiplayerConfigData cfg = BowlingMultiplayerConfig.Load();
            int maxAttempts = cfg.maxReconnectAttempts;

            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                if (expectedOp != opSerial || intentionalDisconnect)
                {
                    isReconnecting = false;
                    return;
                }

                SetState(OnlineConnectionState.Reconnecting, "Reconnecting...", $"Attempt {attempt}/{maxAttempts} to rejoin room {RoomCode}");
                await Task.Delay(attempt == 1 ? 1000 : 2500);

                if (expectedOp != opSerial || intentionalDisconnect)
                {
                    isReconnecting = false;
                    return;
                }

                var client = new BowlingNetClient();
                NetConnectResult res = await client.ConnectAsync(ServerUrl, Math.Min(cfg.connectTimeoutMs, 4000));
                if (expectedOp != opSerial || intentionalDisconnect)
                {
                    client.Close();
                    isReconnecting = false;
                    return;
                }

                if (res.Ok)
                {
                    net = client;
                    net.SendText(BowlingNetMessages.RejoinRoomJson(RoomCode, SessionToken));
                    return; // Server replies with "rejoined" or "error"
                }
            }

            isReconnecting = false;
            string opp = OppName;
            DisconnectInternal(notifyState: false);
            SetState(OnlineConnectionState.ConnectionFailed, "Unable to connect.", "Could not reconnect to the match.");
            OnPeerLeft?.Invoke(opp, "reconnect_failed");
        }

        private void HandleBinary(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            using var ms = new MemoryStream(data);
            using var r = new BinaryReader(ms);

            var type = (NetMsgType)r.ReadByte();
            try
            {
                if (type == NetMsgType.Snapshot)
                {
                    BowlingNetMessages.ReadSnapshot(r, out remoteBallVisible, out bPos, out bRot, pPos, pRot);
                    haveSnapshot = true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Net] Malformed binary snapshot: " + e.Message);
            }
        }

        // ==================== ACTIVE THROWER SENDERS ====================

        public void SendThrow(NetThrow t)
        {
            if (net == null || !net.IsOpen) return;
            net.SendText(BowlingNetMessages.ThrowJson(t));
            localStreaming = true;
            sendAcc = 0f;
        }

        public void SubmitShotResult(int knocked, int fallenMask, bool wasGutter)
        {
            localStreaming = false;
            if (net == null || !net.IsOpen) return;
            EnsurePinCache();
            // Push one final settled snapshot before authoritative shot_result
            net.SendBinary(BowlingNetMessages.Snapshot(world.Ball.transform, false, pinTf));
            net.SendText(BowlingNetMessages.ShotResultJson(knocked, fallenMask, wasGutter));
        }

        public void StopLocalStream() => localStreaming = false;
        public void SendEmoji(int idx) => net?.SendText(BowlingNetMessages.EmojiJson(idx));
        public void SendChat(string s) => net?.SendText(BowlingNetMessages.ChatJson(s));

        // ==================== REMOTE SPECTATOR VISUAL SYNC ====================

        public void PrepareForOpponentTurn()
        {
            haveSnapshot = false;
            impactPlayed = false;
            remoteGutterPlayed = false;
            Array.Clear(remotePinClacked, 0, remotePinClacked.Length);
            RemoteShotActive = false;
            remoteBallVisible = false;
        }

        public void BeginRemoteShot()
        {
            impactPlayed = false;
            remoteGutterPlayed = false;
            Array.Clear(remotePinClacked, 0, remotePinClacked.Length);
            RemoteShotActive = true;
            EnsurePinCache();

            for (int i = 0; i < 10; i++)
            {
                if (world.Pins[i].State == PinLifecycleState.Swept || !world.Pins[i].gameObject.activeSelf)
                    continue;
                if (pinRb[i] != null)
                {
                    if (!pinRb[i].isKinematic)
                    {
                        pinRb[i].linearVelocity = Vector3.zero;
                        pinRb[i].angularVelocity = Vector3.zero;
                    }
                    pinRb[i].isKinematic = true;
                }
            }

            if (world.Ball != null && world.Ball.Body != null)
            {
                if (!world.Ball.Body.isKinematic)
                {
                    world.Ball.Body.linearVelocity = Vector3.zero;
                    world.Ball.Body.angularVelocity = Vector3.zero;
                }
                world.Ball.Body.isKinematic = true;
                world.BallObject.SetActive(true);
            }
        }

        private void ApplySmoothedSnapshot()
        {
            float k = 1f - Mathf.Exp(-22f * Time.deltaTime);

            if (world.Ball != null)
            {
                if (world.BallObject.activeSelf != remoteBallVisible)
                    world.BallObject.SetActive(remoteBallVisible);

                if (remoteBallVisible)
                {
                    Transform bt = world.Ball.transform;
                    bt.position = Vector3.Lerp(bt.position, bPos, k);
                    bt.rotation = Quaternion.Slerp(bt.rotation, bRot, k);

                    if (!remoteGutterPlayed && Mathf.Abs(bt.position.x) > BowlingPhysicsConfig.LaneHalfWidth + 0.03f && bt.position.y < BowlingPhysicsConfig.BallRadius - 0.01f)
                    {
                        remoteGutterPlayed = true;
                        audioSys?.PlayGutterDrop(bt.position.x);
                    }

                    if (!impactPlayed && bt.position.z > 10.7f && Mathf.Abs(bt.position.x) < BowlingPhysicsConfig.LaneHalfWidth)
                    {
                        impactPlayed = true;
                        if (audioSys != null) audioSys.PlayImpact(9.5f, bt.position.x);
                        else playImpact?.Invoke();
                    }
                }
            }

            for (int i = 0; i < 10; i++)
            {
                if (world.Pins[i].State == PinLifecycleState.Swept || !pinTf[i].gameObject.activeSelf)
                    continue;
                pinTf[i].position = Vector3.Lerp(pinTf[i].position, pPos[i], k);
                pinTf[i].rotation = Quaternion.Slerp(pinTf[i].rotation, pRot[i], k);

                if (audioSys != null && !remotePinClacked[i])
                {
                    float tilt = Vector3.Angle(pinTf[i].up, Vector3.up);
                    if (tilt > 11f)
                    {
                        remotePinClacked[i] = true;
                        audioSys.PlayClack(4.2f, pinTf[i].position.x, i);
                    }
                }
            }
        }

        public void EndRemoteShot(int authoritativeFallenMask)
        {
            RemoteShotActive = false;
            EnsurePinCache();

            for (int i = 0; i < 10; i++)
            {
                BowlingPinBody pin = world.Pins[i];
                if (pin.State == PinLifecycleState.Swept || !pin.gameObject.activeSelf)
                    continue;

                if (haveSnapshot)
                    pinTf[i].SetPositionAndRotation(pPos[i], pRot[i]);

                if (pinRb[i] != null)
                {
                    pinRb[i].isKinematic = false;
                    pinRb[i].position = pinTf[i].position;
                    pinRb[i].rotation = pinTf[i].rotation;
                    pinRb[i].linearVelocity = Vector3.zero;
                    pinRb[i].angularVelocity = Vector3.zero;
                    pinRb[i].Sleep();
                }

                bool fallen = (authoritativeFallenMask & (1 << i)) != 0;
                pin.ApplyRemoteFinal(fallen);
            }

            if (world.Ball != null)
                world.Ball.StopAndHide();

            haveSnapshot = false;
            Physics.SyncTransforms();
        }

        public void CancelRemoteShot()
        {
            RemoteShotActive = false;
            haveSnapshot = false;
            EnsurePinCache();

            for (int i = 0; i < 10; i++)
            {
                if (pinRb != null && pinRb[i] != null && world.Pins[i].State != PinLifecycleState.Swept)
                {
                    pinRb[i].isKinematic = false;
                    pinRb[i].linearVelocity = Vector3.zero;
                    pinRb[i].angularVelocity = Vector3.zero;
                    pinRb[i].Sleep();
                }
            }
        }

        private void EnsurePinCache()
        {
            if (pinTf != null && pinTf[0] != null) return;
            pinTf = new Transform[10];
            pinRb = new Rigidbody[10];
            for (int i = 0; i < 10; i++)
            {
                pinTf[i] = world.Pins[i].transform;
                pinRb[i] = world.Pins[i].Body;
            }
        }

        private void OnDestroy() => DisconnectInternal(notifyState: false);
        private void OnApplicationQuit() => DisconnectInternal(notifyState: false);
    }
}
