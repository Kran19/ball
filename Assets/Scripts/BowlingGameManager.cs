using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace PlayzoBowling
{
    public class BowlingGameManager : MonoBehaviour
    {
        private SaveData save;
        private BowlingAudio audioSys;
        private BowlingWorld world;
        private BowlingPhysics physics;
        private BowlingUI ui;
        private BowlingOnline online;
        private BowlingCelebrationController celebration;
        private readonly BowlingReplayController replay = new BowlingReplayController();

        // Match State
        private bool isOnline = false;
        private int firstMover = 0;  // 0 = local throws first each frame (Host / Bot match), 1 = remote throws first (Guest)
        private int currentFrame = 1;
        private int currentShot = 1;
        private int currentTurn = 0; // 0 = Local player, 1 = Bot or Online opponent
        private bool isFreshRack = true;
        private bool isBusy = false;
        private int generation = 0;
        private bool awaitingRemoteThrow = false;
        private NetThrow? pendingRemoteThrow = null;
        private bool lastRackWasDifficultSpare = false;
        private float lastThrowTargetX = 0f;
        private float lastThrowHookSpin = 0f;
        private bool skipReplayRequested = false;
        private bool opponentSettingUp = false;

        private int ActiveMatchFrames => isOnline && online != null ? online.MatchFrames : save.matchFrames;
        private string OpponentDisplayName => isOnline && online != null ? online.OppName : "Opponent";

        private static string GetAvatarInitial(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "P";
            return name.Trim().Substring(0, 1).ToUpperInvariant();
        }

        private void SyncPlayerAndOpponentIdentities()
        {
            if (ui == null || save == null) return;
            int myLvl = BowlingProgressionManager.GetLevel(save.xp);
            ui.SetPlayerName(save.playerName, myLvl);
            int tier = Mathf.Clamp(save.botDifficulty, 0, BowlingCatalog.OpponentTierLevels.Length - 1);
            int oppLvl = BowlingCatalog.OpponentTierLevels[tier];
            ui.SetOpponentName(OpponentDisplayName, oppLvl, isOnline);
        }

        private readonly List<int>[] rolls = { new List<int>(), new List<int>() };
        private readonly List<int>[][] frameRolls = new List<int>[2][];
        private readonly int[] strikeStreak = { 0, 0 };

        // Ball & Drag Input State
        private float ballX = 0f;
        private float lastSlideTickX = 0f;
        private bool isDragging = false;
        private int activeFingerId = -1;
        private Vector2 dragStartPos;
        private float dragStartBallX;
        private bool aimLocked = false;
        private Vector2 lockPos;
        private readonly List<float> dragSamplesX = new List<float>(64);
        private readonly List<RaycastResult> uiRaycastResults = new List<RaycastResult>(16);

        private void Awake()
        {
            Application.targetFrameRate = 60;

            save = SaveData.Load();
            BowlingHapticsController.Enabled = !save.hapticsMuted;

            audioSys = gameObject.AddComponent<BowlingAudio>();
            audioSys.Initialize(save.sound, !save.musicMuted, !save.ambienceMuted);

            var contactBuffer = new BowlingContactBuffer(256);
            world = gameObject.AddComponent<BowlingWorld>();
            BallDefinition eqBall = BowlingCatalog.GetBallByHex(save.equippedBall);
            world.Initialize(
                eqBall.Color,
                contactBuffer,
                imp => physics?.HandleBallPinImpact(imp),
                imp => physics?.HandleRailOrObstacleImpact(imp),
                (pin, imp) => physics?.HandlePinImpact(pin, imp));
            world.OnSurfaceImpact += (surface, imp, x) => physics?.HandleSurfaceImpact(surface, imp, x);
            world.ApplyGraphicsQuality(save.graphics);

            celebration = gameObject.AddComponent<BowlingCelebrationController>();
            celebration.Initialize(world, eqBall.TrailColor);
            celebration.TrailsEnabled = !save.trailsDisabled;

            physics = new BowlingPhysics(world, audioSys);
            physics.OnBallPinContactVisual += (pt, imp) =>
            {
                celebration?.EmitPinImpact(pt, imp);
                if (!isOnline) replay.MarkImpactFrame();
                BowlingHapticsController.PulseImpact();
            };

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var dbg = gameObject.AddComponent<BowlingPhysicsDebugger>();
            dbg.Bind(world, physics);
#endif

            ui = gameObject.AddComponent<BowlingUI>();
            ui.Initialize();
            ui.SyncViewport(world.ViewportRect);
            ui.SetCoins(save.coins);
            SyncPlayerAndOpponentIdentities();

            online = gameObject.AddComponent<BowlingOnline>();
            online.Init(world, audioSys);
            online.MyName = save.playerName;
            online.ServerUrl = save.serverUrl;
            online.OnConnectionStateChanged += HandleOnlineStateChanged;
            online.OnRoomCreated += code => ui.UpdateOnlineLobbyState(OnlineConnectionState.WaitingForOpponent,
                "Room created. Waiting for opponent...", $"Share code {code} with your opponent", code);
            online.OnMatchStarted += StartOnlineMatch;
            online.OnShotResolved += HandleAuthoritativeShotResolved;
            online.OnStateResynced += HandleOnlineStateResynced;
            online.OnPeerDisconnected += HandlePeerDisconnected;
            online.OnPeerReconnected += HandlePeerReconnected;
            online.OnPeerLeft += HandlePeerLeft;
            online.OnRemoteThrow += HandleRemoteThrow;
            online.OnRemoteEmoji += idx =>
            {
                audioSys.PlayEmoji();
                ui.ShowRemoteEmoji(online.OppName, idx);
            };
            online.OnRemoteChat += msg =>
            {
                audioSys.PlayChat();
                ui.ShowToast($"{online.OppName}: {msg}");
            };

            InitFrameArrays();
            WireUIEvents();

            world.RackPins();
            world.ShowBall(0f);
            RefreshBotHud();
            NavigateTo(ScreenId.Home);
        }

        private void InitFrameArrays()
        {
            for (int p = 0; p < 2; p++)
            {
                frameRolls[p] = new List<int>[10];
                for (int f = 0; f < 10; f++)
                    frameRolls[p][f] = new List<int>(3);
            }
        }

        private void WireUIEvents()
        {
            ui.OnAnyButtonClick += () => audioSys.PlayClick();

            ui.OnPlayClicked += () =>
            {
                if (isOnline)
                {
                    online.Disconnect();
                    isOnline = false;
                }
                firstMover = 0;
                SyncPlayerAndOpponentIdentities();
                NavigateTo(ScreenId.None);
                RestartBotMatch(true);
            };

            ui.OnOnlineClicked += () =>
            {
                // Auto-heal corrupted/empty URLs back to configured LAN/Prod server before opening lobby
                if (!BowlingMultiplayerConfig.TryResolveServerUrl(save.serverUrl, out string healed, out _))
                {
                    healed = BowlingMultiplayerConfig.GetDefaultUrl();
                    save.serverUrl = healed;
                    save.Save();
                }
                online.ServerUrl = save.serverUrl;
                ui.ShowOnlineLobbySheet(save.playerName, save.serverUrl);
            };

            ui.OnOnlineTestServer += serverUrl =>
            {
                ApplyOnlineProfile(save.playerName, serverUrl);
                online.TestConnection(serverUrl);
            };

            ui.OnOnlineCreate += (playerName, serverUrl) =>
            {
                ApplyOnlineProfile(playerName, serverUrl);
                online.CreateRoom(save.matchFrames);
            };

            ui.OnOnlineJoin += (roomCode, playerName, serverUrl) =>
            {
                ApplyOnlineProfile(playerName, serverUrl);
                online.JoinRoom(roomCode);
            };

            ui.OnOnlineCancel += () =>
            {
                if (!isOnline && online.State != OnlineConnectionState.Disconnected)
                    online.Disconnect();
            };

            ui.OnNavigate += screen => NavigateTo(screen);

            ui.OnDailyGiftClicked += () =>
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                if (save.dailyGiftDate == today)
                {
                    ui.ShowToast("Come back tomorrow");
                }
                else
                {
                    save.dailyGiftDate = today;
                    save.coins += 25;
                    save.Save();
                    audioSys.PlayCoin();
                    ui.SetCoins(save.coins);
                    ui.SetHomeInfo(save);
                    ui.ShowToast("+25 daily gift!");
                }
            };

            ui.OnBallClicked += idx =>
            {
                BallDefinition def = BowlingCatalog.Balls[idx];
                if (!save.ownedBalls.Contains(def.HexColor))
                {
                    if (save.coins < def.Price)
                    {
                        ui.ShowToast("Not enough coins");
                        return;
                    }
                    save.coins -= def.Price;
                    save.ownedBalls.Add(def.HexColor);
                    audioSys.PlayCoin();
                }

                save.equippedBall = def.HexColor;
                save.Save();
                world.SetBallColor(def.Color);
                celebration?.ApplyTrailColor(def.TrailColor);
                ui.RenderShop(save);
            };

            ui.OnProfileClicked += () => ui.ShowProfileAndMissionsSheet(save);
            ui.OnClaimMissionClicked += idx =>
            {
                if (BowlingProgressionManager.TryClaimDailyMission(save, idx, out int c, out int x))
                {
                    audioSys.PlayCoin();
                    ui.SetCoins(save.coins);
                    SyncPlayerAndOpponentIdentities();
                    ui.SetHomeInfo(save);
                    ui.ShowProfileAndMissionsSheet(save);
                    ui.ShowToast($"+{c} coins  ·  +{x} XP!");
                }
            };
            ui.OnSkipReplayClicked += () => { skipReplayRequested = true; };

            ui.OnToggleSetting += key =>
            {
                bool toggledOn = true;
                if (key == "guide") { save.guide = !save.guide; toggledOn = save.guide; }
                else if (key == "bumper") { save.bumper = !save.bumper; toggledOn = save.bumper; }
                else if (key == "snd")
                {
                    save.sound = !save.sound;
                    audioSys.SoundEnabled = save.sound;
                    toggledOn = save.sound;
                }
                else if (key == "music")
                {
                    save.musicMuted = !save.musicMuted;
                    audioSys.MusicEnabled = !save.musicMuted;
                    toggledOn = !save.musicMuted;
                }
                else if (key == "amb")
                {
                    save.ambienceMuted = !save.ambienceMuted;
                    audioSys.AmbienceEnabled = !save.ambienceMuted;
                    toggledOn = !save.ambienceMuted;
                }
                else if (key == "trail")
                {
                    save.trailsDisabled = !save.trailsDisabled;
                    toggledOn = !save.trailsDisabled;
                    if (celebration != null) celebration.TrailsEnabled = toggledOn;
                }
                else if (key == "replay")
                {
                    save.replaysDisabled = !save.replaysDisabled;
                    toggledOn = !save.replaysDisabled;
                }
                else if (key == "haptics")
                {
                    save.hapticsMuted = !save.hapticsMuted;
                    toggledOn = !save.hapticsMuted;
                    BowlingHapticsController.Enabled = toggledOn;
                }
                audioSys.PlayToggle(toggledOn);
                save.Save();
                ui.RenderSettings(save);
            };

            ui.OnCycleSetting += key =>
            {
                if (key == "nf") save.matchFrames = save.matchFrames == 10 ? 5 : 10;
                else if (key == "diff")
                {
                    save.botDifficulty = (save.botDifficulty + 1) % 3;
                    SyncPlayerAndOpponentIdentities();
                }
                else if (key == "gfx")
                {
                    save.graphics = (save.graphics + 1) % 3;
                    world.ApplyGraphicsQuality(save.graphics);
                }
                save.Save();
                ui.RenderSettings(save);
            };

            ui.OnConfirmResetProgress += () =>
            {
                save.ResetProgress();
                BallDefinition def = BowlingCatalog.GetBallByHex(save.equippedBall);
                world.SetBallColor(def.Color);
                celebration?.ApplyTrailColor(def.TrailColor);
                ui.SetCoins(save.coins);
                SyncPlayerAndOpponentIdentities();
                ui.SetHomeInfo(save);
                ui.RenderSettings(save);
                ui.ShowToast("Progress reset");
            };

            ui.OnPauseClicked += () =>
            {
                if (ui.CurrentScreen == ScreenId.None && !ui.IsSheetOpen)
                    ui.ShowPauseSheet(isOnline);
            };

            ui.OnFullScoreClicked += () =>
            {
                int nf = ActiveMatchFrames;
                int?[] t0 = BowlingScorer.ComputeFrameTotals(rolls[0], nf);
                int?[] t1 = BowlingScorer.ComputeFrameTotals(rolls[1], nf);
                ui.ShowScoreSheet(frameRolls[0], frameRolls[1], t0, t1,
                    BowlingScorer.GetTotal(rolls[0], nf), BowlingScorer.GetTotal(rolls[1], nf), nf);
            };

            ui.OnItemsClicked += () => ui.ShowItemsSheet(save.guide, save.bumper);

            ui.OnToggleItemInSheet += key =>
            {
                if (key == "soon")
                {
                    audioSys.PlayClick();
                    ui.ShowToast("Coming soon");
                    return;
                }
                bool toggledOn = true;
                if (key == "guide") { save.guide = !save.guide; toggledOn = save.guide; }
                else if (key == "bumper") { save.bumper = !save.bumper; toggledOn = save.bumper; }
                audioSys.PlayToggle(toggledOn);
                save.Save();
                ui.ShowItemsSheet(save.guide, save.bumper);
            };

            ui.OnRestartClicked += () => RestartBotMatch(false);

            ui.OnQuitToMenuClicked += () =>
            {
                CancelPendingWork();
                if (isOnline)
                {
                    online.Disconnect();
                    isOnline = false;
                    firstMover = 0;
                }
                SyncPlayerAndOpponentIdentities();
                NavigateTo(ScreenId.Home);
            };

            ui.OnSendChat += msg =>
            {
                audioSys.PlayChat();
                ui.ShowToast($"{save.playerName}: {msg}");
                if (isOnline) online.SendChat(msg);
            };
            ui.OnSendReaction += idx =>
            {
                audioSys.PlayEmoji();
                string label = (idx >= 0 && idx < BowlingUI.ReactionLabels.Length) ? BowlingUI.ReactionLabels[idx] : "!";
                ui.ShowToast("You sent " + label);
                if (isOnline) online.SendEmoji(idx);
            };
        }

        private void ApplyOnlineProfile(string playerName, string serverUrl)
        {
            string cleanName = string.IsNullOrWhiteSpace(playerName) ? "Sam" : playerName.Trim();
            string cleanUrl = string.IsNullOrWhiteSpace(serverUrl) ? BowlingMultiplayerConfig.GetDefaultUrl() : serverUrl.Trim();
            save.playerName = cleanName;
            // Only persist valid server URLs so accidental typos never corrupt future sessions
            if (BowlingMultiplayerConfig.TryResolveServerUrl(cleanUrl, out string validUrl, out _))
                save.serverUrl = validUrl;
            save.Save();

            online.MyName = cleanName;
            online.ServerUrl = cleanUrl;
            SyncPlayerAndOpponentIdentities();
        }

        private void NavigateTo(ScreenId screen)
        {
            ui.CloseSheet();
            ui.ShowScreen(screen);
            ui.SetCoins(save.coins);

            bool showHome3D = screen == ScreenId.Home;
            world.SetHomeSceneActive(showHome3D);
            audioSys.SetContextMode(screen == ScreenId.None ? AudioContextMode.Alley : AudioContextMode.Menu);

            if (screen == ScreenId.Shop) ui.RenderShop(save);
            else if (screen == ScreenId.Settings) ui.RenderSettings(save);
            else if (screen == ScreenId.Home) ui.SetHomeInfo(save);

            if (screen != ScreenId.None)
            {
                CancelDrag();
                ui.HideBanner();
            }
        }

        private void CancelPendingWork()
        {
            generation++;
            StopAllCoroutines();
            skipReplayRequested = false;
            opponentSettingUp = false;
            world?.SetPositionRingStyle(false);
            replay.StopAndRestore(world);
            ui?.SetReplayOverlayVisible(false);
            ui?.SetReadyHintVisible(false);
            ui?.SetOnlineMatchBanner(false);
            physics?.CancelRoll();
            celebration?.ClearBallTrail();
            if (online != null)
            {
                online.StopLocalStream();
                online.CancelRemoteShot();
            }
            awaitingRemoteThrow = false;
            pendingRemoteThrow = null;
            CancelDrag();
            isBusy = false;
        }

        private void OnDestroy()
        {
            physics?.CameraDirector?.StopSlowMo();
        }

        private void RunDelayed(float seconds, Action action)
        {
            int g = generation;
            StartCoroutine(DelayedRoutine(seconds, g, action));
        }

        private IEnumerator DelayedRoutine(float seconds, int expectedGen, Action action)
        {
            yield return new WaitForSeconds(seconds);
            if (generation == expectedGen)
                action?.Invoke();
        }

        // ==================== UPDATE & INPUT ====================

        private void FixedUpdate()
        {
            if (ui != null && ui.CurrentScreen == ScreenId.None && physics != null)
                physics.StepFixed(Time.fixedDeltaTime);
        }

        private bool domainReloadHandled = false;

        private void Update()
        {
            if (world == null || ui == null || physics == null || audioSys == null || save == null)
            {
#if UNITY_EDITOR
                if (!domainReloadHandled && Application.isPlaying)
                {
                    domainReloadHandled = true;
                    Scene active = SceneManager.GetActiveScene();
                    if (active.IsValid())
                    {
                        Debug.Log("[PlayzoBowling] Re-initializing Play Mode cleanly after script reload.");
                        SceneManager.LoadScene(active.buildIndex >= 0 ? active.buildIndex : 0);
                    }
                }
#endif
                return;
            }

            float dt = Time.deltaTime;

            world.UpdateViewport();
            ui.SyncViewport(world.ViewportRect);
            ui.Tick(dt);

            if (ui.CurrentScreen == ScreenId.Home)
            {
                float normPtrX = Screen.width > 0 ? (Input.mousePosition.x / Screen.width) - 0.5f : 0f;
                world.UpdateHomeShowcase(dt, normPtrX);
                audioSys.UpdateRumble(0f, dt);
                return;
            }

            if (ui.CurrentScreen != ScreenId.None)
            {
                audioSys.UpdateRumble(0f, dt);
                return;
            }

            // Desktop Escape shortcut to pause/resume
            if (Input.GetKeyDown(KeyCode.Escape) && !ui.IsChatFocused)
            {
                if (ui.IsSheetOpen) ui.CloseSheet();
                else ui.ShowPauseSheet(isOnline);
            }

            // Highlight replay visual loop (offline only; tap screen or button to skip)
            if (replay.IsPlaying)
            {
                if (Input.GetMouseButtonDown(0) || (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began))
                    skipReplayRequested = true;
                celebration?.SetBallTrailActive(false);
                if (world.PositionRingObject != null) world.PositionRingObject.SetActive(false);
                world.GuideObject.SetActive(false);
                ui.SetReadyHintVisible(false);
                physics.UpdateVisuals(Time.unscaledDeltaTime, false, BowlingShotStage.Replay, ballX, isReplay: true, replayProgress: replay.PlaybackProgress);
                return;
            }

            HandleLaneInput();
            bool spectatingRemote = isOnline && online != null && online.RemoteShotActive;

            if (physics.IsRolling && !isOnline)
                replay.CaptureFrame(world);

            BowlingShotStage stage = BowlingShotStage.Ready;
            if (physics.IsRolling)
                stage = physics.IsInSuspenseSettle ? BowlingShotStage.Suspense : (physics.HasBallHitPinsThisShot ? BowlingShotStage.Impact : BowlingShotStage.Travel);
            else if (spectatingRemote)
                stage = BowlingShotStage.Travel;
            else if (opponentSettingUp)
                stage = BowlingShotStage.Position;
            else if (isDragging)
                stage = aimLocked ? BowlingShotStage.AimPower : BowlingShotStage.Position;

            physics.UpdateVisuals(dt, spectatingRemote, stage, ballX);

            // Cosmetic ball trail during active lane roll only
            celebration?.SetBallTrailActive((physics.IsBallOnLane || spectatingRemote) && world.BallObject != null && world.BallObject.activeSelf);

            // Show glowing cyan approach positioning ring for local player, or coral-pink ring while opponent lines up
            bool ballReadyForLocal = currentTurn == 0 && !physics.IsRolling && !spectatingRemote && world.BallObject.activeSelf;
            bool showRing = (ballReadyForLocal && !aimLocked) || (opponentSettingUp && world.BallObject.activeSelf);
            if (world.PositionRingObject != null)
                world.PositionRingObject.SetActive(showRing);

            // Show unobtrusive bottom ready gesture prompt only when idle & ready for player's throw
            ui.SetReadyHintVisible(ballReadyForLocal && !isBusy && !isDragging && !ui.IsSheetOpen);

            // Show curved gold-cyan trajectory preview when Aim Guide is enabled or actively aiming
            bool showGuide = ballReadyForLocal && (save.guide || (isDragging && aimLocked));
            world.GuideObject.SetActive(showGuide);
            if (showGuide && (!isDragging || !aimLocked))
                physics.ResetAimGuideStraight(ballX);
        }

        private void HandleLaneInput()
        {
            bool canStartInput = ui.CurrentScreen == ScreenId.None && !ui.IsSheetOpen && !ui.IsChatFocused && currentTurn == 0 && !isBusy && !physics.IsRolling;

            if (Input.touchCount > 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    Touch t = Input.GetTouch(i);
                    if (!isDragging)
                    {
                        if (t.phase == TouchPhase.Began && canStartInput)
                        {
                            if (TryBeginDrag(t.position))
                                activeFingerId = t.fingerId;
                        }
                    }
                    else if (t.fingerId == activeFingerId)
                    {
                        if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                            UpdateDrag(t.position);
                        else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                            EndDrag(t.position);
                    }
                }
                return;
            }

            // Mouse fallback (desktop / Editor)
            if (!isDragging)
            {
                if (Input.GetMouseButtonDown(0) && canStartInput)
                    TryBeginDrag(Input.mousePosition);
            }
            else
            {
                if (Input.GetMouseButton(0))
                    UpdateDrag(Input.mousePosition);
                else
                    EndDrag(Input.mousePosition);
            }
        }

        private bool TryBeginDrag(Vector2 screenPos)
        {
            if (IsPointerOverInteractiveUI(screenPos))
                return false;

            Rect vp = world.ViewportRect;
            float normX = (screenPos.x / Mathf.Max(1, Screen.width) - vp.x) / Mathf.Max(0.01f, vp.width);
            float normYFromBottom = (screenPos.y / Mathf.Max(1, Screen.height) - vp.y) / Mathf.Max(0.01f, vp.height);

            // Bottom 45% of play frame (matches HTML y >= 0.55 from top)
            if (normX < 0f || normX > 1f || normYFromBottom < 0f || normYFromBottom > 0.45f)
                return false;

            isDragging = true;
            dragStartPos = screenPos;
            dragStartBallX = ballX;
            lastSlideTickX = ballX;
            aimLocked = false;
            dragSamplesX.Clear();
            return true;
        }

        private void UpdateDrag(Vector2 screenPos)
        {
            Rect vp = world.ViewportRect;
            float wrapW = Mathf.Max(1f, vp.width * Screen.width);
            float wrapH = Mathf.Max(1f, vp.height * Screen.height);
            float pxScale = 900f / wrapH;

            float dyCss = (screenPos.y - dragStartPos.y) * pxScale;

            if (!aimLocked)
            {
                float newBallX = Mathf.Clamp(dragStartBallX + (screenPos.x - dragStartPos.x) / wrapW * 2.6f, -0.96f, 0.96f);
                float lateralDelta = newBallX - ballX;
                ballX = newBallX;
                world.ShowBall(ballX, lateralDelta);
                physics.ResetAimGuideStraight(ballX);

                if (Mathf.Abs(ballX - lastSlideTickX) >= 0.22f)
                {
                    lastSlideTickX = ballX;
                    audioSys.PlaySlideTick(ballX);
                }

                if (dyCss > 28f)
                {
                    aimLocked = true;
                    lockPos = screenPos;
                    dragSamplesX.Clear();
                    dragSamplesX.Add(screenPos.x);
                    audioSys.PlayAimLock();
                    BowlingHapticsController.PulseLight();
                }
            }
            else
            {
                dragSamplesX.Add(screenPos.x);
                float ang = (screenPos.x - lockPos.x) / wrapW * 1.6f;
                float targetX = Mathf.Clamp(ballX + ang * 1.2f, -1.6f, 1.6f);
                float power01 = Mathf.Clamp01(dyCss / 260f);
                float hook = ComputeHook(wrapW);

                physics.UpdateAimGuide(ballX, targetX, hook * 2.0f, power01);
                ui.SetAimFeedback(true, power01, hook);
            }
        }

        private void EndDrag(Vector2 screenPos)
        {
            ui.SetAimFeedback(false, 0f, 0f);
            if (!isDragging) return;

            bool wasLocked = aimLocked;
            Vector2 startP = dragStartPos;
            Vector2 lPos = lockPos;
            isDragging = false;
            aimLocked = false;
            activeFingerId = -1;

            if (!wasLocked) return;

            Rect vp = world.ViewportRect;
            float wrapW = Mathf.Max(1f, vp.width * Screen.width);
            float wrapH = Mathf.Max(1f, vp.height * Screen.height);
            float pxScale = 900f / wrapH;

            float distCss = (screenPos.y - lPos.y) * pxScale;
            if (distCss < 40f) return;

            float totalUpCss = (screenPos.y - startP.y) * pxScale;
            float ang = (screenPos.x - lPos.x) / wrapW * 1.6f;
            float targetX = Mathf.Clamp(ballX + ang * 1.2f, -1.6f, 1.6f);
            float power01 = Mathf.Clamp(totalUpCss / 260f, 0.12f, 1f);
            float launchSpeed = Mathf.Lerp(5.2f, 15.5f, power01);
            float hook = ComputeHook(wrapW);

            isBusy = true;
            audioSys.PlayThrow(power01, ballX);
            world.GuideObject.SetActive(false);
            if (world.PositionRingObject != null) world.PositionRingObject.SetActive(false);
            celebration?.ClearBallTrail();

            float hookSpin = hook * 2.0f;
            lastThrowTargetX = targetX;
            lastThrowHookSpin = hookSpin;

            if (isOnline)
            {
                physics.SetCinematicOptions(allowSlowMo: false, highStakes: false);
                online.SendThrow(new NetThrow
                {
                    seat = online.MySeat,
                    x0 = ballX,
                    x1 = targetX,
                    speed = launchSpeed,
                    hook = hookSpin,
                    bumpers = save.bumper
                });
                physics.StartRoll(ballX, targetX, launchSpeed, hookSpin, save.bumper, OnLocalOnlineShotSettled);
            }
            else
            {
                replay.BeginRecording();
                bool highStakes = currentFrame == ActiveMatchFrames || strikeStreak[0] >= 1 || lastRackWasDifficultSpare;
                physics.SetCinematicOptions(allowSlowMo: true, highStakes: highStakes);
                physics.StartRoll(ballX, targetX, launchSpeed, hookSpin, save.bumper, OnBotMatchShotComplete);
            }
        }

        private float ComputeHook(float wrapW)
        {
            if (dragSamplesX.Count <= 3) return 0f;
            float mid = dragSamplesX[dragSamplesX.Count >> 1];
            float a = dragSamplesX[0];
            float b = dragSamplesX[dragSamplesX.Count - 1];
            return Mathf.Clamp((mid - (a + b) * 0.5f) / wrapW * 4f, -0.45f, 0.45f);
        }

        private void CancelDrag()
        {
            isDragging = false;
            aimLocked = false;
            activeFingerId = -1;
            ui.SetAimFeedback(false, 0f, 0f);
        }

        private bool IsPointerOverInteractiveUI(Vector2 screenPos)
        {
            if (EventSystem.current == null) return false;
            var ped = new PointerEventData(EventSystem.current) { position = screenPos };
            uiRaycastResults.Clear();
            EventSystem.current.RaycastAll(ped, uiRaycastResults);
            return uiRaycastResults.Count > 0;
        }

        // ==================== ONLINE MULTIPLAYER FLOW (SERVER-AUTHORITATIVE) ====================

        private void HandleOnlineStateChanged(OnlineConnectionState state, string statusMsg, string detail)
        {
            ui.UpdateOnlineLobbyState(state, statusMsg, detail,
                state == OnlineConnectionState.WaitingForOpponent ? online.RoomCode : null);

            if (isOnline && ui.CurrentScreen == ScreenId.None)
            {
                if (state == OnlineConnectionState.Reconnecting)
                {
                    isBusy = true;
                    ui.SetOnlineMatchBanner(true, "RECONNECTING...", detail, isError: false);
                }
                else if (state == OnlineConnectionState.PeerDisconnected)
                {
                    isBusy = true;
                    ui.SetOnlineMatchBanner(true, "OPPONENT DISCONNECTED", detail, isError: false);
                }
                else if (state == OnlineConnectionState.InMatch)
                {
                    ui.SetOnlineMatchBanner(false);
                }
                else if (state == OnlineConnectionState.ConnectionFailed)
                {
                    ui.SetOnlineMatchBanner(true, "UNABLE TO CONNECT", detail, isError: true);
                }
            }
            else if (state == OnlineConnectionState.ConnectionFailed && !string.IsNullOrEmpty(statusMsg))
            {
                ui.ShowToast(statusMsg, 2.2f);
            }
        }

        private void StartOnlineMatch(NetMatchState initialState)
        {
            isOnline = true;
            firstMover = online.MySeat == 0 ? 0 : 1;
            ui.CloseSheetSilent();
            SyncPlayerAndOpponentIdentities();
            NavigateTo(ScreenId.None);

            CancelPendingWork();
            world.ClearObstacles();

            ApplyAuthoritativeStateToLocalModel(initialState, resetVisualRack: true);
            ballX = 0f;
            world.SetPositionRingStyle(false);
            world.ShowBall(0f);
            ui.ResetScoreAnimations();
            ui.SetOnlineMatchBanner(false);
            RefreshBotHud();

            if (currentTurn == 0)
            {
                isBusy = false;
                ui.ShowBanner(GetAvatarInitial(save.playerName), false, "FRAME 1 - SHOT 1", true,
                    $"{save.playerName} vs {online.OppName} · {ActiveMatchFrames} frames", duration: 2.0f);
            }
            else
            {
                isBusy = true;
                ui.ShowBanner(GetAvatarInitial(online.OppName), true, "OPPONENT'S TURN", true,
                    $"FRAME 1 · {online.OppName}", duration: 1.6f);
                BeginOpponentTurn();
            }
        }

        private void HandleOnlineStateResynced(NetMatchState state)
        {
            if (!isOnline || state == null) return;
            CancelPendingWork();
            ui.SetOnlineMatchBanner(false);
            ApplyAuthoritativeStateToLocalModel(state, resetVisualRack: true);
            SyncPlayerAndOpponentIdentities();
            RefreshBotHud();

            if (state.matchOver)
            {
                EndOnlineMatch(state);
                return;
            }

            ui.ShowToast("Reconnected — match synchronized!", 1.8f);
            if (currentTurn == 0)
            {
                ballX = 0f;
                world.SetPositionRingStyle(false);
                world.ShowBall(0f);
                isBusy = false;
            }
            else
            {
                BeginOpponentTurn();
            }
        }

        private void HandlePeerDisconnected(string oppName, int graceMs)
        {
            if (!isOnline) return;
            isBusy = true;
            int sec = Mathf.Max(5, graceMs / 1000);
            ui.SetOnlineMatchBanner(true, "OPPONENT DISCONNECTED", $"Waiting up to {sec}s for {oppName} to reconnect...", isError: false);
            ui.ShowToast($"{oppName} disconnected. Waiting...", 2.2f);
        }

        private void HandlePeerReconnected(string oppName, NetMatchState state)
        {
            if (!isOnline) return;
            ui.SetOnlineMatchBanner(false);
            ui.ShowToast($"{oppName} reconnected!", 1.8f);
            if (state != null)
            {
                ApplyAuthoritativeStateToLocalModel(state, resetVisualRack: false);
                RefreshBotHud();
                if (!state.matchOver && currentTurn == 0 && !physics.IsRolling)
                    isBusy = false;
            }
        }

        private void ApplyAuthoritativeStateToLocalModel(NetMatchState state, bool resetVisualRack)
        {
            if (state == null) return;
            int nf = state.matchFrames == 5 ? 5 : 10;
            int mySeat = online.MySeat;
            int[] myRolls = mySeat == 0 ? state.rolls0 : state.rolls1;
            int[] oppRolls = mySeat == 0 ? state.rolls1 : state.rolls0;

            rolls[0].Clear();
            if (myRolls != null) rolls[0].AddRange(myRolls);
            rolls[1].Clear();
            if (oppRolls != null) rolls[1].AddRange(oppRolls);

            RebuildFrameRollsFromFlatList(rolls[0], frameRolls[0], nf);
            RebuildFrameRollsFromFlatList(rolls[1], frameRolls[1], nf);

            strikeStreak[0] = mySeat == 0 ? state.streak0 : state.streak1;
            strikeStreak[1] = mySeat == 0 ? state.streak1 : state.streak0;

            currentFrame = Mathf.Clamp(state.currentFrame, 1, nf + 1);
            currentShot = Mathf.Clamp(state.currentShot, 1, 3);
            currentTurn = state.activeSeat == mySeat ? 0 : 1;
            isFreshRack = state.isFreshRack;
            lastRackWasDifficultSpare = !state.isFreshRack && BowlingShotFeedback.IsDifficultSpareSetup(state.standingMask);

            if (resetVisualRack)
                world.ApplyStandingPinMask(state.standingMask);
        }

        private static void RebuildFrameRollsFromFlatList(List<int> flat, List<int>[] targetFrames, int nf)
        {
            for (int f = 0; f < 10; f++)
                targetFrames[f].Clear();
            if (flat == null) return;

            int idx = 0;
            for (int f = 0; f < nf && idx < flat.Count; f++)
            {
                bool isLast = f == nf - 1;
                if (!isLast)
                {
                    int r0 = flat[idx++];
                    targetFrames[f].Add(r0);
                    if (r0 < 10 && idx < flat.Count)
                        targetFrames[f].Add(flat[idx++]);
                }
                else
                {
                    while (idx < flat.Count && targetFrames[f].Count < 3)
                        targetFrames[f].Add(flat[idx++]);
                }
            }
        }

        private void OnLocalOnlineShotSettled(int knocked)
        {
            if (!isOnline) return;
            int fallenMask = 0;
            for (int i = 0; i < 10; i++)
                if (world.Pins[i].State == PinLifecycleState.Fallen)
                    fallenMask |= 1 << i;

            bool wasGutter = world.Ball != null && world.Ball.EnteredGutter;
            // Submit settled result to server; both clients apply the authoritative shot_resolved broadcast
            online.SubmitShotResult(knocked, fallenMask, wasGutter);
        }

        private void BeginOpponentTurn()
        {
            isBusy = true;
            awaitingRemoteThrow = true;
            online.PrepareForOpponentTurn();
            ui.SetTurnBadge(false);

            if (pendingRemoteThrow.HasValue)
            {
                NetThrow queued = pendingRemoteThrow.Value;
                pendingRemoteThrow = null;
                StartRemoteShot(queued);
            }
        }

        private void HandleRemoteThrow(NetThrow t)
        {
            if (!isOnline) return;
            if (!awaitingRemoteThrow || currentTurn != 1)
            {
                pendingRemoteThrow = t;
                return;
            }
            StartRemoteShot(t);
        }

        private void StartRemoteShot(NetThrow t)
        {
            awaitingRemoteThrow = false;
            StartCoroutine(RemoteShotRoutine(t, generation));
        }

        private IEnumerator RemoteShotRoutine(NetThrow t, int expectedGen)
        {
            opponentSettingUp = true;
            world.SetPositionRingStyle(true);
            float startX = 0f;
            float elapsed = 0f;
            const float glideDur = 0.20f;
            float prevX = startX;
            world.ShowBall(startX);
            while (elapsed < glideDur)
            {
                if (expectedGen != generation || !isOnline)
                {
                    opponentSettingUp = false;
                    world.SetPositionRingStyle(false);
                    yield break;
                }
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / glideDur);
                float s = u * u * (3f - 2f * u);
                float curX = Mathf.Lerp(startX, t.x0, s);
                ballX = curX;
                world.ShowBall(curX, curX - prevX);
                prevX = curX;
                yield return null;
            }
            ballX = t.x0;
            world.ShowBall(t.x0);
            opponentSettingUp = false;
            world.SetPositionRingStyle(false);
            if (expectedGen != generation || !isOnline) yield break;

            float remPower01 = Mathf.InverseLerp(5.2f, 15.5f, t.speed);
            audioSys.PlayThrow(remPower01, t.x0);
            online.BeginRemoteShot();
        }

        private void HandleAuthoritativeShotResolved(NetShotResolution res)
        {
            if (!isOnline || res == null || res.Shot == null || res.State == null) return;
            StartCoroutine(ApplyAuthoritativeShotRoutine(res, generation));
        }

        private IEnumerator ApplyAuthoritativeShotRoutine(NetShotResolution res, int expectedGen)
        {
            int actorTurn = res.Shot.actorSeat == online.MySeat ? 0 : 1;

            // Give remote spectator smoothing a brief 0.16s window to finish the final settled snapshot
            if (actorTurn == 1)
            {
                yield return new WaitForSeconds(0.16f);
                if (expectedGen != generation || !isOnline) yield break;
                opponentSettingUp = false;
                world.SetPositionRingStyle(false);
                online.EndRemoteShot(res.Shot.fallenMask);
            }

            NetShotSummary shot = res.Shot;
            NetMatchState state = res.State;
            int nf = state.matchFrames == 5 ? 5 : 10;
            bool wasFreshBeforeShot = shot.shot == 1 || (shot.frame == nf && shot.isStrike);

            // Hydrate ALL scores, rolls, and turn state strictly from server authoritative state
            ApplyAuthoritativeStateToLocalModel(state, resetVisualRack: false);
            RefreshBotHud();

            string oppName = OpponentDisplayName;
            string avTag = actorTurn == 0 ? GetAvatarInitial(save.playerName) : GetAvatarInitial(oppName);

            ShotFeedbackSummary fb = BowlingShotFeedback.AnalyzeShot(
                shot.knocked,
                shot.standingAfter,
                wasFreshBeforeShot,
                shot.wasGutter,
                wasDifficultSpareAttempt: !wasFreshBeforeShot && lastRackWasDifficultSpare,
                isFinalFrame: shot.frame == nf,
                strikeStreak: shot.strikeStreak,
                lastTargetX: lastThrowTargetX,
                lastHookSpin: lastThrowHookSpin,
                contacts: actorTurn == 0 ? world.ContactBuffer : null);

            if (shot.isStrike)
            {
                audioSys.PlayStrike(shot.strikeStreak, fb.Quality == ThrowQuality.PerfectPocket);
                celebration?.EmitCelebration(shot.strikeStreak >= 2 || shot.frame == nf);
                BowlingHapticsController.PulseCelebration();
            }
            else if (shot.isSpare)
            {
                audioSys.PlaySpare(fb.IsDifficultSpareConversion);
                celebration?.EmitCelebration(fb.IsDifficultSpareConversion);
                BowlingHapticsController.PulseCelebration();
            }
            else if (shot.knocked == 0)
            {
                audioSys.PlayMiss(shot.wasGutter);
            }
            else
            {
                audioSys.PlayPartialScore(shot.knocked, playNiceShotVoice: actorTurn == 0);
            }

            if (actorTurn == 0)
            {
                List<string> newAch = BowlingProgressionManager.RecordLocalShot(
                    save, shot.knocked, shot.isStrike, shot.isSpare, fb.IsDifficultSpareConversion, shot.strikeStreak);
                SyncPlayerAndOpponentIdentities();
                if (newAch.Count > 0)
                    ui.ShowToast($"Achievement unlocked: {newAch[0]} (+25c)!", 2.4f);
            }

            string headline;
            string subtitle;
            string headlineHex = null;
            bool gold = false;

            if (shot.isStrike)
            {
                headline = shot.strikeStreak >= 4 ? "FOUR BAGGER!"
                    : shot.strikeStreak == 3 ? "TURKEY!"
                    : shot.strikeStreak == 2 ? "DOUBLE STRIKE!"
                    : "STRIKE!";
                gold = true;
                subtitle = actorTurn == 0 ? "All 10 pins down!" : $"{oppName} knocked all 10 down";
            }
            else if (shot.isSpare)
            {
                headline = fb.IsDifficultSpareConversion ? "SPLIT SPARE!" : "SPARE!";
                gold = true;
                subtitle = actorTurn == 0 ? "You cleared the remaining pins" : $"{oppName} cleared the remaining pins";
            }
            else if (shot.knocked == 0)
            {
                headline = "MISS!";
                headlineHex = "#ff5a5a";
                subtitle = shot.wasGutter
                    ? (actorTurn == 0 ? "Gutter ball" : $"{oppName} hit the gutter")
                    : (actorTurn == 0 ? "No pins knocked down" : $"{oppName} missed every pin");
            }
            else
            {
                headline = $"{shot.knocked} PIN{(shot.knocked > 1 ? "S" : "")} DOWN";
                headlineHex = "#ffffff";
                string leftTxt = $"{shot.left} pin{(shot.left > 1 ? "s" : "")} left";
                subtitle = actorTurn == 0 ? leftTxt : $"{oppName}: {leftTxt}";
            }

            int?[] totals = BowlingScorer.ComputeFrameTotals(rolls[actorTurn], nf);
            ui.ShowBanner(avTag, actorTurn == 1, headline, gold, subtitle, frameRolls[actorTurn], totals,
                shot.frame, nf, true, 1.85f, headlineHex,
                actorTurn == 0 || shot.isStrike ? fb.QualityTag : null, fb.AccentHex,
                actorTurn == 0 ? fb.CoachingTip : null);

            yield return new WaitForSeconds(1.85f);
            if (expectedGen != generation || !isOnline) yield break;

            if (state.matchOver)
            {
                EndOnlineMatch(state);
                yield break;
            }

            if (!shot.frameDone)
            {
                if (shot.cleared)
                {
                    world.RackPins();
                    audioSys.PlayRackReset();
                }
                else
                {
                    world.SweepFallenPins();
                    audioSys.PlayPinSweep();
                }

                if (currentTurn == 0)
                {
                    ballX = 0f;
                    world.SetPositionRingStyle(false);
                    world.ShowBall(0f);
                    isBusy = false;
                    ui.ShowBanner(GetAvatarInitial(save.playerName), false, $"FRAME {currentFrame} - SHOT {currentShot}", true,
                        lastRackWasDifficultSpare ? "SPLIT CONVERSION CHANCE!" : null, duration: 1.25f);
                }
                else
                {
                    BeginOpponentTurn();
                }
                yield break;
            }

            world.RackPins();
            audioSys.PlayRackReset();
            RefreshBotHud();

            bool enteringFinalFrame = currentFrame == nf;
            if (currentTurn == 1)
            {
                string sub = enteringFinalFrame ? $"FINAL FRAME · {oppName} steps up" : $"FRAME {currentFrame} · {oppName} steps up";
                ui.ShowBanner(GetAvatarInitial(oppName), true, "OPPONENT'S TURN", true, sub, duration: 1.25f);
                BeginOpponentTurn();
            }
            else
            {
                string sub = enteringFinalFrame ? "FINAL FRAME — CLUTCH TIME!" : null;
                ui.ShowBanner(GetAvatarInitial(save.playerName), false, $"FRAME {currentFrame} - SHOT 1", true, sub, duration: 1.25f);
                RunDelayed(1.25f, () =>
                {
                    if (!isOnline || currentTurn != 0) return;
                    ballX = 0f;
                    world.SetPositionRingStyle(false);
                    world.ShowBall(0f);
                    isBusy = false;
                });
            }
        }

        private void EndOnlineMatch(NetMatchState finalState)
        {
            int nf = finalState.matchFrames == 5 ? 5 : 10;
            int?[] t0 = BowlingScorer.ComputeFrameTotals(rolls[0], nf);
            int?[] t1 = BowlingScorer.ComputeFrameTotals(rolls[1], nf);
            int a = online.MySeat == 0 ? finalState.score0 : finalState.score1;
            int b = online.MySeat == 0 ? finalState.score1 : finalState.score0;

            int coinsEarned = Mathf.RoundToInt(a * 0.5f) + (a > b ? 50 : a == b ? 20 : 0);
            int stars = a > b ? 3 : a == b ? 2 : 1;

            if (a > b)
            {
                audioSys.PlayWin();
                celebration?.EmitCelebration(true);
            }
            else if (a == b) audioSys.PlayTie();
            else audioSys.PlayLose();

            save.coins += coinsEarned;
            bool isNewPB = BowlingProgressionManager.RecordMatchEnd(save, a, b, nf, true, frameRolls[0], out List<string> newAch);
            int pbVal = nf == 5 ? save.personalBest5 : save.personalBest10;
            ui.SetCoins(save.coins);
            SyncPlayerAndOpponentIdentities();
            ui.SetHomeInfo(save);
            if (newAch.Count > 0)
                ui.ShowToast($"Achievement unlocked: {newAch[0]} (+25c)!", 2.5f);

            ui.ShowBotMatchEndSheet(a, b, stars, coinsEarned, frameRolls[0], frameRolls[1], t0, t1, nf, true, isNewPB, pbVal);
        }

        private void HandlePeerLeft(string opp, string reason)
        {
            if (!isOnline) return;
            CancelPendingWork();
            isOnline = false;
            firstMover = 0;
            SyncPlayerAndOpponentIdentities();
            string msg = reason == "reconnect_failed" || reason == "reconnect_expired"
                ? "Unable to reconnect to match."
                : reason == "timeout"
                    ? $"{opp} disconnected (timed out) - you win!"
                    : $"{opp} left - you win!";
            ui.ShowToast(msg, 2.5f);
            NavigateTo(ScreenId.Home);
        }

        // ==================== MATCH FLOW (1v1 SOLO & ONLINE) ====================

        private void RestartBotMatch(bool showSwipeHint)
        {
            CancelPendingWork();
            world.ClearObstacles();
            SyncPlayerAndOpponentIdentities();

            currentFrame = 1;
            currentShot = 1;
            currentTurn = 0;
            isFreshRack = true;
            lastRackWasDifficultSpare = false;
            isBusy = false;

            rolls[0].Clear();
            rolls[1].Clear();
            strikeStreak[0] = 0;
            strikeStreak[1] = 0;
            for (int p = 0; p < 2; p++)
                for (int f = 0; f < 10; f++)
                    frameRolls[p][f].Clear();

            world.RackPins();
            ballX = 0f;
            world.SetPositionRingStyle(false);
            world.ShowBall(0f);
            ui.ResetScoreAnimations();
            RefreshBotHud();

            string sub = showSwipeHint
                ? "Slide the ball, then swipe up to throw"
                : $"{save.playerName} vs {OpponentDisplayName} · {ActiveMatchFrames} frames";
            ui.ShowBanner(GetAvatarInitial(save.playerName), false, "FRAME 1 - SHOT 1", true, sub, duration: showSwipeHint ? 2.4f : 1.6f);
        }

        private void RefreshBotHud()
        {
            int nf = ActiveMatchFrames;
            int?[] t0 = BowlingScorer.ComputeFrameTotals(rolls[0], nf);
            int?[] t1 = BowlingScorer.ComputeFrameTotals(rolls[1], nf);
            int s0 = BowlingScorer.GetTotal(rolls[0], nf);
            int s1 = BowlingScorer.GetTotal(rolls[1], nf);
            ui.UpdateBotHud(s0, s1, currentFrame, nf, currentTurn, frameRolls[0], frameRolls[1], t0, t1);
        }

        private void OnBotMatchShotComplete(int knocked)
        {
            if (isOnline) return;
            int p = currentTurn;
            int nf = ActiveMatchFrames;

            List<int> curFr = frameRolls[p][currentFrame - 1];
            bool isLastFrame = currentFrame == nf;
            bool fresh = isFreshRack;

            curFr.Add(knocked);
            rolls[p].Add(knocked);
            RefreshBotHud();

            int left = world.CountStandingPins();
            int standingMaskAfter = world.GetStandingPinMask();
            bool cleared = left == 0;
            bool isStrike = cleared && knocked == 10 && fresh;
            bool isSpare = cleared && !isStrike;
            string oppName = OpponentDisplayName;
            string avTag = p == 0 ? GetAvatarInitial(save.playerName) : GetAvatarInitial(oppName);

            // ---- Skill-Based Shot Feedback & Split Analysis (pure read-only post-settle classification) ----
            bool wasGutter = world.Ball != null && world.Ball.EnteredGutter && !(isOnline && p == 1);
            int nextStreak = isStrike ? strikeStreak[p] + 1 : 0;
            ShotFeedbackSummary fb = BowlingShotFeedback.AnalyzeShot(
                knocked,
                standingMaskAfter,
                fresh,
                wasGutter,
                wasDifficultSpareAttempt: !fresh && lastRackWasDifficultSpare,
                isFinalFrame: isLastFrame,
                strikeStreak: nextStreak,
                lastTargetX: lastThrowTargetX,
                lastHookSpin: lastThrowHookSpin,
                contacts: world.ContactBuffer);

            if (isStrike)
            {
                strikeStreak[p] = nextStreak;
                audioSys.PlayStrike(strikeStreak[p], fb.Quality == ThrowQuality.PerfectPocket);
                celebration?.EmitCelebration(strikeStreak[p] >= 2 || isLastFrame);
                BowlingHapticsController.PulseCelebration();
            }
            else
            {
                strikeStreak[p] = 0;
                if (isSpare)
                {
                    audioSys.PlaySpare(fb.IsDifficultSpareConversion);
                    celebration?.EmitCelebration(fb.IsDifficultSpareConversion);
                    BowlingHapticsController.PulseCelebration();
                }
                else if (knocked == 0)
                {
                    audioSys.PlayMiss(wasGutter);
                }
                else
                {
                    audioSys.PlayPartialScore(knocked, playNiceShotVoice: p == 0);
                }
            }

            // Record local player progression, daily missions & achievement unlocks
            if (p == 0)
            {
                List<string> newAch = BowlingProgressionManager.RecordLocalShot(
                    save, knocked, isStrike, isSpare, fb.IsDifficultSpareConversion, strikeStreak[0]);
                SyncPlayerAndOpponentIdentities();
                if (newAch.Count > 0)
                    ui.ShowToast($"Achievement unlocked: {newAch[0]} (+25c)!", 2.4f);
            }
            else if (!isOnline)
            {
                // Subtle human-like opponent reactions on memorable Solo shots (strike, spare, or miss)
                ScheduleSoloOpponentReaction(oppName, isStrike, isSpare, knocked == 0, strikeStreak[1], fb);
            }

            string who2 = p == 0 ? null : oppName;
            string headline;
            string subtitle = null;
            string headlineHex = null;
            bool gold = false;

            if (isStrike)
            {
                headline = strikeStreak[p] >= 4 ? "FOUR BAGGER!"
                    : strikeStreak[p] == 3 ? "TURKEY!"
                    : strikeStreak[p] == 2 ? "DOUBLE STRIKE!"
                    : "STRIKE!";
                gold = true;
                subtitle = strikeStreak[p] >= 3
                    ? (p == 0 ? $"{strikeStreak[p]} strikes in a row!" : $"{who2}: {strikeStreak[p]} strikes in a row!")
                    : (p == 0 ? "All 10 pins down!" : $"{who2} knocked all 10 down");
            }
            else if (isSpare)
            {
                headline = fb.IsDifficultSpareConversion ? "SPLIT SPARE!" : "SPARE!";
                gold = true;
                subtitle = p == 0 ? "You cleared the remaining pins" : $"{who2} cleared the remaining pins";
            }
            else if (knocked == 0)
            {
                headline = fb.Quality == ThrowQuality.NearMiss ? "SO CLOSE!" : "MISS!";
                headlineHex = fb.Quality == ThrowQuality.NearMiss ? "#ff9f43" : "#ff5a5a";
                subtitle = wasGutter
                    ? (p == 0 ? "Gutter ball" : $"{who2} hit the gutter")
                    : (p == 0 ? "No pins knocked down" : $"{who2} missed every pin");
            }
            else
            {
                headline = $"{knocked} PIN{(knocked > 1 ? "S" : "")} DOWN";
                headlineHex = "#ffffff";
                string leftTxt = $"{left} pin{(left > 1 ? "s" : "")} left";
                subtitle = p == 0 ? leftTxt : $"{who2}: {leftTxt}";
            }

            int?[] totals = BowlingScorer.ComputeFrameTotals(rolls[p], nf);
            string showQualityTag = (p == 0 || isStrike || fb.IsSplit || fb.IsDifficultSpareConversion) ? fb.QualityTag : null;
            string showTip = (p == 0) ? fb.CoachingTip : null;
            ui.ShowBanner(avTag, p == 1, headline, gold, subtitle, frameRolls[p], totals, currentFrame, nf, true, 1.85f,
                headlineHex, showQualityTag, fb.AccentHex, showTip);

            bool frameDone = isLastFrame
                ? (curFr.Count == 3 || (curFr.Count == 2 && curFr[0] < 10 && curFr[0] + curFr[1] < 10))
                : (curFr[0] == 10 || curFr.Count == 2);

            isFreshRack = frameDone || cleared;
            lastRackWasDifficultSpare = !frameDone && !cleared && BowlingShotFeedback.IsDifficultSpareSetup(standingMaskAfter);

            bool triggerReplay = !isOnline && !save.replaysDisabled && fb.DeservesReplay;
            int expectedGen = generation;
            StartCoroutine(PostShotSequenceRoutine(expectedGen, p, nf, curFr, cleared, frameDone, triggerReplay));
        }

        private IEnumerator PostShotSequenceRoutine(int expectedGen, int p, int nf, List<int> curFr, bool cleared, bool frameDone, bool triggerReplay)
        {
            yield return new WaitForSeconds(1.85f);
            if (expectedGen != generation) yield break;

            // Optional alternate-angle highlight replay ONLY for special offline moments (tap to skip)
            if (triggerReplay && replay.TryStartHighlightReplay(world))
            {
                skipReplayRequested = false;
                ui.HideBanner();
                ui.SetReplayOverlayVisible(true);
                while (replay.IsPlaying)
                {
                    if (expectedGen != generation) yield break;
                    if (skipReplayRequested)
                    {
                        replay.StopAndRestore(world);
                        break;
                    }
                    replay.TickReplay(world, Time.unscaledDeltaTime);
                    yield return null;
                }
                ui.SetReplayOverlayVisible(false);
                if (expectedGen != generation) yield break;
            }

            if (!frameDone)
            {
                currentShot = curFr.Count + 1;
                if (cleared)
                {
                    world.RackPins();
                    audioSys.PlayRackReset();
                }
                else
                {
                    world.SweepFallenPins();
                    audioSys.PlayPinSweep();
                }
                StartNextBotMatchShot();
                yield break;
            }

            currentShot = 1;
            world.RackPins();

            int secondMover = 1 - firstMover;
            if (p == secondMover)
                currentFrame++;
            currentTurn = 1 - p;

            if (currentFrame > nf)
            {
                EndBotMatch();
                yield break;
            }

            audioSys.PlayRackReset();
            RefreshBotHud();
            bool enteringFinalFrame = currentFrame == nf;
            int myScore = BowlingScorer.GetTotal(rolls[0], nf);
            int oppScore = BowlingScorer.GetTotal(rolls[1], nf);
            bool closeLateMatch = currentFrame >= Mathf.Max(2, nf - 1) && Mathf.Abs(myScore - oppScore) <= 12;

            if (currentTurn == 1)
            {
                string sub = enteringFinalFrame
                    ? $"FINAL FRAME · {OpponentDisplayName} steps up"
                    : (closeLateMatch ? $"FRAME {currentFrame} · CLOSE 1v1 MATCH!" : $"FRAME {currentFrame} · {OpponentDisplayName} steps up");
                ui.ShowBanner(GetAvatarInitial(OpponentDisplayName), true, "OPPONENT'S TURN", true, sub, duration: 1.25f);
                RunDelayed(1.3f, StartNextBotMatchShot);
            }
            else
            {
                string sub = enteringFinalFrame
                    ? "FINAL FRAME — CLUTCH TIME!"
                    : (closeLateMatch ? "CLOSE MATCH · EVERY PIN COUNTS!" : null);
                ui.ShowBanner(GetAvatarInitial(save.playerName), false, $"FRAME {currentFrame} - SHOT 1", true, sub, duration: 1.25f);
                RunDelayed(1.25f, StartNextBotMatchShot);
            }
        }

        private void ScheduleSoloOpponentReaction(string oppName, bool isStrike, bool isSpare, bool isMiss, int oppStreak, ShotFeedbackSummary fb)
        {
            string reaction = null;
            if (isStrike)
            {
                reaction = (oppStreak >= 2 || fb.Quality == ThrowQuality.PerfectPocket) ? "Fire!" : "Clap!";
            }
            else if (isSpare)
            {
                reaction = fb.IsDifficultSpareConversion ? "Fire!" : "Clap!";
            }
            else if (isMiss && UnityEngine.Random.value < 0.72f)
            {
                reaction = "Whoa!";
            }

            if (string.IsNullOrEmpty(reaction)) return;
            RunDelayed(0.45f, () =>
            {
                audioSys.PlayEmoji();
                ui.ShowToast($"{oppName} reacted: {reaction}", 1.55f);
            });
        }

        private void StartNextBotMatchShot()
        {
            RefreshBotHud();
            if (isOnline && currentTurn == 1)
            {
                BeginOpponentTurn();
                return;
            }

            if (currentTurn == 0)
            {
                opponentSettingUp = false;
                world.SetPositionRingStyle(false);
                ballX = 0f;
                world.ShowBall(0f);
                isBusy = false;
                if (currentShot > 1)
                    ui.ShowBanner(GetAvatarInitial(save.playerName), false, $"FRAME {currentFrame} - SHOT {currentShot}", true,
                        lastRackWasDifficultSpare ? "SPLIT CONVERSION CHANCE!" : null, duration: 1.3f);
            }
            else
            {
                isBusy = true;
                StartCoroutine(SoloOpponentTurnRoutine(generation));
            }
        }

        /// <summary>
        /// Choreographs a lifelike Solo opponent shot: steps onto approach, smoothly slides and rolls the
        /// ball to a strategic board (pocket on fresh rack, cross-alley on corner spares), pauses briefly
        /// to line up the arrows, and releases using the existing internal BowlingAdaptiveBot & 120 Hz PhysX.
        /// </summary>
        private IEnumerator SoloOpponentTurnRoutine(int expectedGen)
        {
            int nf = ActiveMatchFrames;
            int pScore = BowlingScorer.GetTotal(rolls[0], nf);
            int bScore = BowlingScorer.GetTotal(rolls[1], nf);

            // Pick a believable human approach board (pocket side on fresh rack, cross-alley on spare leaves)
            float targetStartX;
            if (isFreshRack)
            {
                float side = UnityEngine.Random.value < 0.65f ? 1f : -1f;
                targetStartX = Mathf.Clamp(side * UnityEngine.Random.Range(0.10f, 0.36f), -0.45f, 0.45f);
            }
            else
            {
                float sumX = 0f;
                int count = 0;
                for (int i = 0; i < world.Pins.Length; i++)
                {
                    if (world.Pins[i] != null && world.Pins[i].State == PinLifecycleState.Standing)
                    {
                        sumX += world.Pins[i].transform.position.x;
                        count++;
                    }
                }
                float avgPinX = count > 0 ? sumX / count : 0f;
                targetStartX = Mathf.Clamp(-avgPinX * 0.55f + UnityEngine.Random.Range(-0.14f, 0.14f), -0.64f, 0.64f);
            }

            // Plan shot using existing internal Bot AI so difficulty balancing stays untouched
            BowlingAdaptiveBot.PlanShot(save.botDifficulty, pScore, bScore, isFreshRack, world.Pins, targetStartX,
                out float x1, out float launchSpeed, out float hook);

            float startFromX = UnityEngine.Random.Range(-0.08f, 0.08f);
            if (Mathf.Abs(targetStartX - startFromX) < 0.16f)
                startFromX = Mathf.Clamp(targetStartX + (targetStartX >= 0f ? -0.22f : 0.22f), -0.60f, 0.60f);

            opponentSettingUp = true;
            world.SetPositionRingStyle(true);
            ui.SetTurnBadge(false);
            ballX = startFromX;
            world.ShowBall(ballX);

            // Brief stance beat before moving laterally on approach
            yield return new WaitForSeconds(0.22f);
            if (expectedGen != generation)
            {
                opponentSettingUp = false;
                world.SetPositionRingStyle(false);
                yield break;
            }

            // Smooth lateral approach slide with realistic ball roll & board ticks
            float slideDur = UnityEngine.Random.Range(0.48f, 0.66f);
            float elapsed = 0f;
            float prevX = startFromX;
            float lastTickX = startFromX;
            while (elapsed < slideDur)
            {
                if (expectedGen != generation)
                {
                    opponentSettingUp = false;
                    world.SetPositionRingStyle(false);
                    yield break;
                }
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / slideDur);
                float smooth = u * u * (3f - 2f * u);
                float curX = Mathf.Lerp(startFromX, targetStartX, smooth);
                ballX = curX;
                world.ShowBall(curX, curX - prevX);
                if (Mathf.Abs(curX - lastTickX) >= 0.20f)
                {
                    lastTickX = curX;
                    audioSys.PlaySlideTick(curX);
                }
                prevX = curX;
                yield return null;
            }

            ballX = targetStartX;
            world.ShowBall(ballX);

            // Human aim-alignment breath before swing release
            yield return new WaitForSeconds(UnityEngine.Random.Range(0.24f, 0.36f));
            if (expectedGen != generation)
            {
                opponentSettingUp = false;
                world.SetPositionRingStyle(false);
                yield break;
            }

            opponentSettingUp = false;
            world.SetPositionRingStyle(false);
            if (world.PositionRingObject != null) world.PositionRingObject.SetActive(false);

            lastThrowTargetX = x1;
            lastThrowHookSpin = hook;
            replay.BeginRecording();
            physics.SetCinematicOptions(allowSlowMo: false, highStakes: false);
            celebration?.ClearBallTrail();

            float oppPower01 = Mathf.InverseLerp(5.2f, 15.5f, launchSpeed);
            audioSys.PlayThrow(oppPower01, targetStartX);
            physics.StartRoll(targetStartX, x1, launchSpeed, hook, false, OnBotMatchShotComplete);
        }

        private void EndBotMatch()
        {
            int nf = ActiveMatchFrames;
            int?[] t0 = BowlingScorer.ComputeFrameTotals(rolls[0], nf);
            int?[] t1 = BowlingScorer.ComputeFrameTotals(rolls[1], nf);
            int a = BowlingScorer.GetTotal(rolls[0], nf);
            int b = BowlingScorer.GetTotal(rolls[1], nf);

            int coinsEarned = Mathf.RoundToInt(a * 0.5f) + (a > b ? 50 : a == b ? 20 : 0);
            int stars = a > b ? 3 : a == b ? 2 : 1;

            if (a > b)
            {
                audioSys.PlayWin();
                celebration?.EmitCelebration(true);
            }
            else if (a == b) audioSys.PlayTie();
            else audioSys.PlayLose();

            save.coins += coinsEarned;
            bool isNewPB = BowlingProgressionManager.RecordMatchEnd(save, a, b, nf, isOnline, frameRolls[0], out List<string> newAch);
            int pbVal = nf == 5 ? save.personalBest5 : save.personalBest10;
            ui.SetCoins(save.coins);
            SyncPlayerAndOpponentIdentities();
            ui.SetHomeInfo(save);
            if (newAch.Count > 0)
                ui.ShowToast($"Achievement unlocked: {newAch[0]} (+25c)!", 2.5f);

            ui.ShowBotMatchEndSheet(a, b, stars, coinsEarned, frameRolls[0], frameRolls[1], t0, t1, nf, isOnline, isNewPB, pbVal);
        }
    }
}
