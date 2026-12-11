# Playzo – Bowling (Unity 6) — End-to-End Documentation

> **Engine:** Unity `6000.6.11f1` (Built-in Render Pipeline, uGUI `2.6.0`, Classic Input Manager)  
> **Primary Scene:** `Assets/Scenes/PlayzoBowling.unity`  
> **Namespace:** `PlayzoBowling` (Runtime) / `PlayzoBowling.Editor` (Editor & Automated Tests)  
> **Companion Specs:** [`ARCHITECTURE.md`](ARCHITECTURE.md) (System Architecture) · [`PLAYING_ARCHITECTURE.md`](PLAYING_ARCHITECTURE.md) (Dedicated Playing Architecture)

---

## Table of Contents
1. [Project Overview](#1-project-overview)
2. [Directory & File Reference](#2-directory--file-reference)
3. [Startup & Boot Architecture (Launch to Home Screen)](#3-startup--boot-architecture-launch-to-home-screen)
4. [System Architecture & Runtime Loop](#4-system-architecture--runtime-loop)
5. [Playing Architecture: End-to-End Shot Lifecycle](#5-playing-architecture-end-to-end-shot-lifecycle)
6. [Versus Bot Match Architecture (Player vs. Bot)](#6-versus-bot-match-architecture-player-vs-bot)
7. [Player Controls & Input Pipeline](#7-player-controls--input-pipeline)
8. [3D Scenes & Procedural Graphics](#8-3d-scenes--procedural-graphics)
9. [Physics Engine & Collision Architecture](#9-physics-engine--collision-architecture)
10. [Scoring, Economy, Shop & Persistence](#10-scoring-economy-shop--persistence)
11. [UI, HUD & Responsive Portrait Framing](#11-ui-hud--responsive-portrait-framing)
12. [Real Bowling Audio & Stadium PA Announcer System](#12-real-bowling-audio--stadium-pa-announcer-system)
13. [Developer Physics Debugger](#13-developer-physics-debugger)
14. [Automated PhysX Test Suite (15 Scenarios)](#14-automated-physx-test-suite-15-scenarios)
15. [Building, Extending & Troubleshooting](#15-building-extending--troubleshooting)
16. [Online Multiplayer Architecture](#16-online-multiplayer-architecture)

---

## 1. Project Overview

**Playzo – Bowling** is a portrait-oriented 3D ten-pin bowling game built for Unity 6 with **zero external binary art or audio dependencies**. Every 3D mesh, wood/pin texture, glossy UI sprite, vector-style icon, and sound effect is generated procedurally at runtime, paired with a real **120 Hz Unity PhysX 3D rigid-body simulation**.

### Core Capabilities
- **Direct-to-Game Flow**: Launch onto a live 3D rotating showcase Home screen and tap **PLAY** to jump directly into a Versus Bot bowling match (no level-picker gate).
- **Authentic 3D Ten-Pin Physics**: Real dynamic `Rigidbody` ball and 10 independent dynamic pins with flat-base compound colliders, true USBC `2.0x` equilateral spacing, deep physical gutters, toggleable physical bumpers, momentum-conserving pin-to-pin chain reactions, and post-settle orientation/bounds pin counting.
- **Official Bowling Rules**: Full 5-frame or 10-frame scoring with strikes, spares, running totals, and 3-ball final-frame bonus rules.
- **Playzo Portrait HUD & Meta Systems**: Gold pin-display machine header, mini & full scoreboards, in-game Items (`Guide line`, `Bumpers`), emoji reactions, chat bar, 10-ball Shop, Settings (`Aim guide`, `Bumpers`, `Sound`, `Match length`, `Bot level`, `Graphics`, 2-tap progress reset), and Daily Gift (`+25` coins/day).
- **Verification & Debug Tooling**: Developer-only (`F9`) 3D physics debugger and a 15-scenario automated real-PhysX test suite runnable from the Unity Editor menu or CLI batchmode.

---

## 2. Directory & File Reference

```text
d:\Games\ball\
├── ARCHITECTURE.md                               # Deep system architecture specification
├── PLAYING_ARCHITECTURE.md                       # Dedicated playing & shot lifecycle architecture
├── DOCUMENTATION.md                              # End-to-end technical & design documentation
├── server\
│   ├── package.json                              # Node.js relay manifest (ws)
│   └── server.js                                 # WebSocket room-code relay server
├── Packages\
│   └── manifest.json                             # Unity packages (includes com.unity.ugui 2.6.0)
├── ProjectSettings\                              # Unity 6 project, graphics, input & quality settings
└── Assets\
    ├── Scenes\
    │   └── PlayzoBowling.unity                   # Main entry scene (Build Index 0)
    ├── Resources\
    │   └── Audio\                                # 17 real CC0 bowling WAVs + 10 stadium PA announcer WAVs
    ├── Scripts\
    │   ├── BowlingGameManager.cs                 # Top-level coordinator, input, bot & online match loop
    │   ├── BowlingWorld.cs                       # Dual 3D scenes, static PhysX colliders, ContactEvent hub
    │   ├── BowlingPhysicsBodies.cs               # Physics config, contact ring buffer, Ball & Pin rigid bodies
    │   ├── BowlingPhysics.cs                     # Fixed-step shot controller, settling, counting, chase cam
    │   ├── BowlingNetClient.cs                   # Package-free System.Net.WebSockets client transport
    │   ├── BowlingNetMessages.cs                 # Compact binary wire protocol (Hello/Throw/Snapshot/Result/Emoji/Chat)
    │   ├── BowlingOnline.cs                      # Turn-based thrower-authoritative session & 20 Hz snapshot sync
    │   ├── BowlingGraphics.cs                    # Procedural 3D meshes, textures, SDF UI sprites & icons
    │   ├── BowlingUI.cs                          # Full Playzo Canvas HUD, Online Lobby, modals & screens
    │   ├── BowlingData.cs                        # Ball catalog, bot profiles, SaveData, BowlingScorer
    │   ├── BowlingAudio.cs                       # Hybrid real-WAV + procedural DSP multi-bus audio engine
    │   └── BowlingPhysicsDebugger.cs             # Developer-only (Editor/Dev build) F9 physics overlay
    └── Editor\
        ├── PlayzoSceneBuilder.cs                 # Menu/CLI scene & PlayerSettings/shader builder
        ├── BowlingPhysicsTestRunner.cs           # Menu/CLI automated runner for all 15 real-PhysX tests
        └── BowlingAudioVerifier.cs               # Menu/CLI automated verifier for all 51 active audio clips
```

---

## 3. Startup & Boot Architecture (Launch to Home Screen)

When the application launches, Unity loads `Assets/Scenes/PlayzoBowling.unity` (Build Index `0`). The scene intentionally contains only three root objects:
- `PlayzoBowlingGame` (hosting `BowlingGameManager`)
- `EventSystem` (with `StandaloneInputModule`)
- A placeholder `Main Camera` (cleanly replaced at runtime by `BowlingWorld`)

Everything else is bootstrapped deterministically inside `BowlingGameManager.Awake()` in **11 ordered stages** so there are zero missing references, zero scene deserialization race conditions, and guaranteed shader/physics readiness:

```mermaid
sequenceDiagram
    participant Unity as Unity Engine
    participant GM as BowlingGameManager
    participant Save as SaveData (PlayerPrefs)
    participant Audio as BowlingAudio
    participant World as BowlingWorld
    participant Phys as BowlingPhysics
    participant UI as BowlingUI

    Unity->>GM: Awake()
    GM->>GM: Application.targetFrameRate = 60
    GM->>Save: SaveData.Load() ("pz_bowling_save_v1")
    Save-->>GM: coins, equippedBall, settings (guide/bumper/sound/nf/diff/gfx)
    GM->>Audio: Initialize(save.sound)
    Note over Audio: Synthesizes 10 SFX clips + looping 260 Hz rumble at 44.1 kHz
    GM->>World: Initialize(ballColor, ContactBuffer, impact callbacks)
    Note over World: Applies 120 Hz PhysX & -19.62 gravity<br/>Builds AlleyScene + Static Colliders + 10 Pins + Ball<br/>Builds HomeShowcaseScene + Subscribes Physics.ContactEvent
    GM->>World: ApplyGraphicsQuality(save.graphics)
    GM->>Phys: new BowlingPhysics(world, audioSys)
    Note over GM: #if UNITY_EDITOR || DEVELOPMENT_BUILD<br/>Attaches BowlingPhysicsDebugger (OFF by default)
    GM->>UI: Initialize() & SyncViewport(world.ViewportRect)
    Note over UI: Builds SafeWrap Canvas, HUD, Home, Shop, Settings, Modals, Banner, Toast
    GM->>GM: InitFrameArrays() & WireUIEvents()
    GM->>World: RackPins() & ShowBall(0f)
    GM->>UI: RefreshBotHud() & NavigateTo(ScreenId.Home)
    Note over World,UI: Home 3D rotating showcase active; AlleyScene paused/hidden
```

### Boot Invariants Guaranteed Before Frame 1
1. **Physics Configured First**: `BowlingPhysicsConfig.ApplyGlobalPhysicsSettings()` sets `Time.fixedDeltaTime = 1/120`, `Physics.gravity = (0, -19.62, 0)`, solver iterations (`12/6`), and sleep/contact thresholds before any `Rigidbody` steps.
2. **Audio Listener Persistence**: `BackdropCamera` stays enabled across all screens and owns the sole `AudioListener`, so UI clicks, coin chimes, and daily-gift SFX work identically on Home, Shop, Settings, and Gameplay.
3. **Synced Cosmetics & Settings**: Equipped ball color applies immediately to **both** the playable lane ball and the spinning Home pedestal hero ball; graphics quality (`Low/Medium/High`) configures soft shadows and MSAA on frame 1.
4. **Clean Starting State**: All 10 pins sit at exact USBC `2.0x` home coordinates with zero velocity and sleeping rigid bodies; `NavigateTo(ScreenId.Home)` activates the rotating 3D showcase and overlays the transparent Home UI.

---

## 4. System Architecture & Runtime Loop

`PlayzoBowling.unity` stays intentionally minimal (`PlayzoBowlingGame` + `EventSystem` + placeholder `Main Camera`). On `Awake()`, `BowlingGameManager` bootstraps every runtime subsystem in deterministic order so there are no broken asset or prefab references.

```mermaid
flowchart TD
    GM["BowlingGameManager<br/>(Awake / FixedUpdate / Update)"]
    SD["SaveData & BowlingScorer<br/>(PlayerPrefs JSON)"]
    AU["BowlingAudio<br/>(Procedural SFX + Rumble)"]
    BW["BowlingWorld<br/>(Alley + Home 3D + Colliders)"]
    BP["BowlingPhysics<br/>(Throw, Settle, Count, Cam)"]
    UI["BowlingUI<br/>(HUD, Screens, Modals)"]
    DBG["BowlingPhysicsDebugger<br/>(Editor / Dev Build Only)"]
    PHYSX["Unity PhysX 120 Hz<br/>(Physics.ContactEvent)"]
    BALL["BowlingBallBody<br/>(7.0 kg SphereCollider)"]
    PINS["10x BowlingPinBody<br/>(1.55 kg Compound Colliders)"]
    BUF["BowlingContactBuffer<br/>(Zero-Alloc Ring Buffer)"]

    GM --> SD
    GM --> AU
    GM --> BW
    GM --> BP
    GM --> UI
    GM -. "UNITY_EDITOR || DEVELOPMENT_BUILD" .-> DBG

    BW --> BALL
    BW --> PINS
    BW <--> PHYSX
    PHYSX --> BUF
    BP --> BALL
    BP --> PINS
    BP --> AU
    DBG --> BW
    DBG --> BUF
    UI -- "UI Events" --> GM
```

### Runtime Lifecycle Split
| Unity Callback | Owner | Responsibilities |
|---|---|---|
| `Awake()` | `BowlingGameManager` | Loads `SaveData`, initializes `BowlingAudio`, `BowlingWorld` (applies global 120 Hz PhysX settings), `BowlingPhysics`, `BowlingUI`, binds UI events, racks pins, opens Home screen |
| `FixedUpdate()` | `BowlingGameManager` → `BowlingPhysics.StepFixed()` | Runs only while `CurrentScreen == ScreenId.None`. Steps ball oil/dry hook forces, monitors pit/stall completion, tracks pin motion & settle quiet timer, evaluates fallen pins strictly post-settle |
| `Physics.ContactEvent` | `BowlingWorld.HandlePhysicsContacts()` | Zero-allocation native contact callback capturing every ball-to-pin, pin-to-pin, and ball-to-rail contact point, normal, and impulse into `BowlingContactBuffer` |
| `Update()` | `BowlingGameManager` | Syncs portrait viewport & `SafeWrap`, ticks UI animations/toasts, updates Home 3D showcase OR lane input + aim guide + `BowlingPhysics.UpdateVisuals()` (chase camera, ball glow, speed-scaled rumble) |

### Screen Navigation State Machine
```mermaid
stateDiagram-v2
    [*] --> HomeScreen: Launch Scene
    HomeScreen --> BallShop: Tap "Ball Shop"
    HomeScreen --> SettingsScreen: Tap "Settings"
    HomeScreen --> HomeScreen: Tap "Daily gift" (+25 coins/day)
    BallShop --> HomeScreen: Tap "Back"
    SettingsScreen --> HomeScreen: Tap "Back"

    HomeScreen --> ActiveMatch: Tap "PLAY" (Direct Entry)
    ActiveMatch --> PauseSheet: Tap Back / Dots / Esc
    PauseSheet --> ActiveMatch: Resume / Restart
    PauseSheet --> HomeScreen: Back to home

    ActiveMatch --> ScoreSheet: Tap "SEE FULL SCORE"
    ActiveMatch --> ItemsSheet: Tap "ITEMS"
    ScoreSheet --> ActiveMatch: Continue / Backdrop
    ItemsSheet --> ActiveMatch: Done / Backdrop

    ActiveMatch --> MatchEndSheet: Final Frame Complete
    MatchEndSheet --> ActiveMatch: Play again
    MatchEndSheet --> HomeScreen: Back to home
```

---

## 5. Playing Architecture: End-to-End Shot Lifecycle

Every single shot—whether thrown by the player or the Bot—passes through the exact same **real-time PhysX execution pipeline**. There are no scripted trajectories and no shortcut knockdown paths.

```mermaid
sequenceDiagram
    participant Player as Player Input (Update)
    participant GM as BowlingGameManager
    participant Phys as BowlingPhysics (FixedUpdate)
    participant PhysX as Unity PhysX 120 Hz
    participant World as BowlingWorld (ContactEvent)
    participant Audio as BowlingAudio
    participant UI as BowlingUI

    Player->>GM: PointerDown in bottom 45% (no UI hit)
    Player->>GM: Drag left/right (Slide ballX in [-0.96, +0.96])
    GM->>World: ShowBall(ballX) & ResetAimGuideStraight(ballX)
    Player->>GM: Swipe up > 28 virtual px (Aim Locked)
    GM->>UI: Show Power Meter + Power/Spin Pill + Aim Guide
    Player->>GM: Release (upward drag >= 40 virtual px)
    GM->>Audio: PlayThrow()
    GM->>Phys: StartRoll(ballX, targetX, speed, hookSpin, bumpers)
    Phys->>World: Clear contacts & telemetry, toggle Bumper colliders
    Phys->>World: Ball.Launch(x0, velocity, hookSpin)

    loop Every FixedUpdate (120 Hz) until Ball Done
        Phys->>World: Ball.StepLaneForces(fixedDt) (oil vs dry hook)
        PhysX->>World: Physics.ContactEvent (real collisions)
        World->>Audio: Impact / Clack SFX (impulse-scaled)
        Phys->>Phys: Update chase camera & speed-scaled rumble
    end

    Note over Phys: Ball enters pit (z > 14.15) or stalls -> BallDone = true
    loop Settle Phase (quietElapsed < 0.45s, max 4.5s)
        PhysX->>World: Pins finish tumbling & colliding naturally
        Phys->>World: Check every active pin.IsSettled()
    end

    Phys->>World: FinalizeShotAndCheckNewlyFallen() (tilt >= 35 deg or out of deck)
    Phys-->>GM: onComplete(knockedCount)
    GM->>UI: Update scores, mini tables & result banner (STRIKE / SPARE / pins)
```

### Detailed Phase Breakdown
1. **Ready & Positioning**: The ball is `isKinematic = true` at `(ballX, 0.216, -3.7)`. Sliding horizontally updates both `ballX` and the dynamic `BallLight`. If `Aim guide` is enabled in Settings/Items, the straight gold ribbon is visible immediately.
2. **Aim Lock & Preview**: Once upward drag exceeds `28 px`, horizontal ball position freezes and lateral drag steers the aim angle (`targetX`). Both the 3D gold ribbon and bottom-left HUD meter (`POWER XX% · SPIN << / - / >>`) update in real time.
3. **Dynamic Launch**: On release (`>= 40 px` upward), `isBusy = true` locks out double-throws, `GuideObject` hides, `Ball.Launch()` switches `isKinematic = false`, and sets physical linear + rolling/hook angular velocity.
4. **Live Flight & Real Collisions**:
   - The chase camera interpolates smoothly from approach `(0, 2.3, -6.9)` down to `(cx, 1.5, +3.3)` tracking `BallTransform.position.x`.
   - `Physics.ContactEvent` fires on every real contact pair (ball-to-pin, pin-to-pin, ball-to-bumper/rail), logging contact geometry into `BowlingContactBuffer`, triggering audio cues, and adding impulse-proportional camera shake.
5. **Settling Gate**: Once the ball exits into the pit (`z > 14.15 m` or `y < -0.25 m`) or stalls (`speed < 0.15 m/s` for `0.65 s`), the ball hides cleanly and `BowlingPhysics` waits until **every** non-pit pin is sleeping or nearly motionless for `0.45 s` continuously.
6. **Exact Post-Settle Counting**: Only after settling does each pin execute `FinalizeShotAndCheckNewlyFallen()`. Standing pins that wobbled and stayed upright are preserved for the next shot; newly fallen pins are counted exactly once.

---

## 6. Versus Bot Match Architecture (Player vs. Bot)

Tapping **PLAY** on the Home screen invokes `NavigateTo(ScreenId.None)` followed immediately by `RestartBotMatch(showSwipeHint: true)`, dropping the player straight onto Frame 1 against the Bot.

### Match State Model (`BowlingGameManager`)
| Field | Type | Purpose |
|---|---|---|
| `currentFrame` | `int` (`1..matchFrames`) | Current frame index (`5` or `10` frames, persisted in Settings) |
| `currentShot` | `int` (`1..3`) | Current shot number within the active player's frame |
| `currentTurn` | `int` (`0` = Player, `1` = Bot) | Controls HUD turn badge, input gating, bumper eligibility, and scorecard ownership |
| `isFreshRack` | `bool` | Distinguishes a Strike (`10` on fresh rack) from a Spare (`10` after a gutter on shot 1, or clearing remaining pins) |
| `rolls[2]` | `List<int>[]` | Flat roll history per competitor fed into `BowlingScorer.ComputeFrameTotals()` |
| `frameRolls[2][10]` | `List<int>[][]` | Per-frame roll buckets (`1–3` rolls each) used to render mini and full scorecards |
| `generation` | `int` | Monotonic guard incremented on `CancelPendingWork()` so delayed turn coroutines from a restarted/abandoned match can never fire |

### Player vs. Bot Turn Handoff Sequence
```mermaid
sequenceDiagram
    participant P as Player (Turn 0)
    participant GM as BowlingGameManager
    participant Bot as Bot AI (Turn 1)
    participant World as BowlingWorld & PhysX
    participant UI as BowlingUI

    Note over GM,UI: Frame F Begins (Fresh 10-Pin Rack)
    GM->>UI: Turn Badge = Blue "Your Turn", Banner "FRAME F - SHOT 1"
    P->>World: Slide & Swipe Throw (Bumpers honored if enabled)
    World-->>GM: OnBotMatchShotComplete(knocked)
    GM->>UI: Show Result Banner + Updated Mini Scorecard

    alt Player Strike (frames 1..N-1) or Frame Complete
        GM->>World: Wait 1.8s -> RackPins() (Fresh 10 pins)
        GM->>GM: Switch currentTurn = 1 (Bot)
        GM->>UI: Turn Badge = Purple "Bot's Turn", Banner "FRAME F · Bot's turn"
    else Player Has Shot 2 (or Final-Frame Bonus Shot)
        GM->>World: Wait 1.8s -> cleared ? RackPins() : SweepFallenPins()
        GM->>UI: Banner "FRAME F - SHOT 2/3" (Standing pins preserved!)
        P->>World: Next Player Throw
    end

    Note over Bot,World: Bot Turn Starts (Wait 1.3s -> Spawn Ball -> Wait 0.9s -> Throw)
    Bot->>Bot: Pick spawn x0 in [-0.45, +0.45]<br/>Roll gutter chance (Easy 18% / Med 10% / Hard 3%)<br/>Shot 1: aim ~0 + AimError | Shot 2: aim at standing pin X + AimError
    Bot->>World: StartRoll(x0, x1, speed 9.5..14.5 m/s, hook, bumpers=false)
    World-->>GM: OnBotMatchShotComplete(knocked)

    alt Bot Frame Not Complete
        GM->>World: Wait 1.8s -> cleared ? RackPins() : SweepFallenPins()
        Bot->>World: Bot Shot 2 (targets remaining standing pin!)
    else Bot Frame Complete
        GM->>World: Wait 1.8s -> RackPins()
        GM->>GM: currentFrame++, currentTurn = 0
        alt currentFrame <= save.matchFrames
            GM->>UI: Banner "FRAME F+1 - SHOT 1" -> Next Frame
        else Match Finished (currentFrame > save.matchFrames)
            GM->>GM: EndBotMatch() -> Award Coins & Stars -> SaveData.Save()
            GM->>UI: Show Match End Sheet (Winner, Stars, Coins, Full Scorecard)
        end
    end
```

### Bot AI Decision Logic (`StartNextBotMatchShot`)
When `currentTurn == 1`, player input is locked and the Bot executes through the exact same `BowlingPhysics.StartRoll()` PhysX pipeline:
1. **Approach Placement**: Places the ball at random starting lane position `x0 ∈ [-0.45, +0.45]` and pauses `0.9 s` so the player clearly sees the Bot line up.
2. **Gutter Roll Check**: Draws `Random.value < prof.GutterChance` (`18%` Easy / `10%` Medium / `3%` Hard). If true, aims straight into the left or right gutter (`x1 = ±1.45 m`, `hook = 0`)—which genuinely drops into the physical `-0.22 m` gutter trough.
3. **Target Selection (Fresh Rack vs. Spare Shot)**:
   - On a **fresh rack** (`isFreshRack == true`), `aimBase = 0f` (head pin / pocket).
   - On a **spare shot** (`isFreshRack == false`), scans `world.Pins[]` for the first active `Standing` pin and sets `aimBase = pin.transform.position.x`, then adds difficulty noise `Random.Range(-AimError, +AimError)`.
4. **Speed, Hook & Fair Play**:
   - Launch speed: `Random.Range(9.5f, 14.5f) m/s`.
   - Hook spin: `Random.Range(-HookRange, +HookRange) * 1.6f`.
   - **Bumpers are strictly `false`** for the Bot even if the player enabled Bumpers in Items/Settings.

### Bot Difficulty Comparison (`BowlingCatalog.BotProfiles`)
| Difficulty | Index | Gutter Chance | Aim Error (`±X`) | Hook Range (`±`) | Typical Play Style |
|---|---|---|---|---|---|
| **Easy** | `0` | `18%` | `±0.40 m` | `±0.45` | Frequent misses & gutters, wide aim variance |
| **Medium** | `1` *(default)* | `10%` | `±0.22 m` | `±0.30` | Balanced casual opponent, solid spares |
| **Hard** | `2` | `3%` | `±0.10 m` | `±0.20` | Tight pocket accuracy, strong spare conversion |

### Shot Result Labels (`OnBotMatchShotComplete`)
After every shot settles, the banner states exactly what happened (the scorecard uses the standard `X` / `/` / `-` symbols):

| Situation | Banner headline | Subtitle |
|---|---|---|
| All 10 pins down on the **first ball** of a fresh rack | **STRIKE!** (gold) | `All 10 pins down!` |
| Remaining pins cleared on a later ball (not a fresh 10) | **SPARE!** (gold) | `You cleared the remaining pins` |
| **Nothing knocked down** | **MISS!** (red) | `No pins knocked down`, or `Gutter ball` if the ball dropped into the gutter |
| Some pins down | **`N PINS DOWN`** (white) | `M pins left` |

For the opponent (Bot or online player) the subtitle is prefixed with their name (e.g. `Bot: 3 pins left`). `isFreshRack` is what separates a strike from a spare, so a miss followed by a clear-all-10 is a **SPARE**, never a strike.

### Frame Completion & Final-Frame 3-Ball Rules
Let `curFr = frameRolls[turn][currentFrame - 1]` and `isLastFrame = (currentFrame == save.matchFrames)`:
- **Standard Frames (`1 .. N-1`)**:
  - `frameDone = (curFr[0] == 10) || (curFr.Count == 2)`
  - After Shot 1 (`curFr[0] < 10`), `SweepFallenPins()` removes knocked pins and preserves standing pins at their settled coordinates for Shot 2.
- **Final Frame (`Frame 5` or `Frame 10`)**:
  - `frameDone = (curFr.Count == 3) || (curFr.Count == 2 && curFr[0] < 10 && curFr[0] + curFr[1] < 10)`
  - Whenever all standing pins are cleared (`left == 0`) before `frameDone`, `isFreshRack` resets to `true` and `world.RackPins()` sets a fresh 10-pin rack for the bonus shot(s) (allowing up to `X X X` in the final frame, maximum score `300` in 10 frames or `150` in 5 frames).

### In-Match Interruptions & Safety (`generation` Guard)
- **Pause (`Back` / `3-Dots` / `Esc`)**: Opens Pause sheet (`Resume`, `Restart`, `Back to home`).
- **Mid-Shot Restart or Quit**: Calling `CancelPendingWork()` increments `generation++`, calls `StopAllCoroutines()`, invokes `physics.CancelRoll()` (stopping the ball and clearing bumper colliders), cancels any active drag, and clears `isBusy`. Any delayed turn-transition coroutine scheduled before the cancellation immediately aborts on wake-up (`if (generation == expectedGen)`), preventing double turns or corrupted frames.
- **Live Score & Items**: `SEE FULL SCORE` renders the live 5- or 10-frame scorecard table without disrupting the match; `ITEMS` toggles `Guide line` and `Bumpers` live and saves immediately to `SaveData`.
- **Social HUD**: Emoji FAB sends quick reactions (`Clap!`, `Haha!`, `Whoa!`, `Fire!`) and the bottom Chat bar (`onSubmit`) displays toast messages (`Sam: <text>`).

---

## 7. Player Controls & Input Pipeline

Input is processed in `BowlingGameManager.HandleLaneInput()` supporting **both mobile touch (`Input.touches`, tracked by `fingerId`) and desktop mouse (`Input.GetMouseButton*`)**.

### Gesture Rules
1. **Eligibility Guards**: Input begins only when:
   - Active screen is `ScreenId.None` (gameplay), no modal sheet is open, chat input is unfocused, it is the player's turn (`currentTurn == 0`), not busy, and `!physics.IsRolling`.
   - `EventSystem.current.RaycastAll` returns `0` interactive UI hits (non-interactive HUD panels have `raycastTarget = false`).
   - Pointer down occurs inside the bottom **45%** of the portrait `ViewportRect` (`normYFromBottom <= 0.45`).
2. **Phase 1 — Horizontal Positioning (`!aimLocked`)**:
   - Dragging left/right slides the kinematic ball across `[-0.96 m, +0.96 m]` (`dragStartBallX + deltaX / wrapWidth * 2.6`).
   - All horizontal and vertical thresholds are normalized to a `900 px` virtual portrait height (`pxScale = 900f / wrapH`) so throws feel identical across phone resolutions and desktop windows.
   - Dragging upward more than `28` virtual pixels locks `ballX` and enters aim mode (`aimLocked = true`).
3. **Phase 2 — Aim, Power & Curve Hook (`aimLocked`)**:
   - Shows the bottom-left **Power Meter** (`0–100%`), **Power & Spin Pill** (`POWER XX% · SPIN << / - / >>`), and 3D gold **Aim Guide** rotated toward `targetX = Clamp(ballX + ang * 1.2, -1.6, 1.6)`.
   - Samples pointer `X` coordinates into `dragSamplesX` to measure swipe curvature:
     $$\text{hook} = \text{Clamp}\!\left(\frac{x_{\text{mid}} - \tfrac{1}{2}(x_{\text{start}} + x_{\text{end}})}{\text{wrapW}} \times 4,\; -0.45,\; +0.45\right)$$
4. **Phase 3 — Release (`EndDrag`)**:
   - Requires upward drag `>= 40` virtual pixels past lock point (otherwise cancels cleanly).
   - Maps power `Clamp(totalUpCss / 260, 0.12, 1.0)` linearly to launch speed **`5.2 – 15.5 m/s`** and hook spin `hook * 2.0f`.
5. **Keyboard Shortcuts**:
   - `Escape`: Pause / close active modal sheet during gameplay.
   - `Return` / `KeypadEnter`: Submit chat message in the bottom chat bar.
   - `F9` *(Editor / Development builds only)*: Toggle 3D Physics Debug overlay.

---

## 8. 3D Scenes & Procedural Graphics

### Dual 3D Scene Architecture (`BowlingWorld`)
`BowlingWorld` maintains two mutually exclusive 3D hierarchies toggled by `SetHomeSceneActive(bool)` (plus an always-active `BackdropCamera` at depth `-10` clearing wide desktop sidebars to `#040d15` and hosting the persistent `AudioListener`):

1. **Home Showcase Scene (`HomeShowcaseScene` — Midnight Petrol & Maple Pro-Alley Theme)**:
   - Camera FOV `38°`, framed at `(0, 2.35, -7.65)` looking at `(0, -0.18, 0.15)` with gentle sinusoidal sway (`±22°` pedestal yaw) and mouse X parallax (`±1.0` units).
   - Deep midnight-petrol backdrop & linear fog (`#06131e`, `7.5–18.5 m`) melting the dark glossy lounge floor and converging cyan (`#26e6ff`) / amber (`#ffb636`) neon lane rails smoothly into the horizon.
   - Three-point studio lighting: warm golden key spot (`#ffe6bd`), electric-cyan left rim point light (`#28e5ff`), coral-amber right rim point light (`#ff9138`), and cool fill light.
   - Pro-Alley Turntable Stage: brushed dark-titanium bezel (`#0d2233`), real honey-maple wood plank top inlay with 3 crimson lane aim arrows, outer electric-cyan LED halo ring, inner amber-gold trim ring, 6 showcase pins, spinning hero ball synced live with the equipped Shop color, and 75 upward-drifting champagne-gold & cyan bokeh particles.
2. **Bowling Alley Scene (`AlleyScene`)**:
   - Camera FOV dynamically clamped `60°–78°` (`66 * (0.5 / aspect)^0.4`), dark night-alley backdrop & fog (`#04040a`, `17–32 m`).
   - Soft-shadow directional sun light, warm overhead pin-deck spotlight, dynamic red-orange point light tracking the ball, 4 emissive ceiling light bars, emissive blue rail LEDs, and pinsetter hood with red accent strip.
   - Honey-oak wood lane (`2.10 m × 18 m`) + approach deck (`6 m × 5 m`), 7 crimson aim arrows, foul line, recessed dark gutters, side rails/cabinets, dark pin pit, translucent gold aim guide ribbon, 10 pins, and 3-hole glossy ball.

### Procedural Asset Generation (`BowlingGraphics`)
- **3D Meshes**:
  - `CreatePinMesh()`: 28-segment lathe mesh with USBC `2.0x` profile (scaled `0.28f` → `0.762 m` tall, `0.121 m` belly radius, `0.064 m` flat base radius).
  - `CreatePinLowerColliderMesh()`: 16-segment closed, flat-bottom convex mesh matching `y = 0..0.454 m` of the visual pin.
  - `CreateBallWithHoles()`: Visual sphere diameter `0.432 m` (`r = 0.216 m`) with 3 dark finger-hole cylinders.
  - `CreateWoodTexture()`: `512 × 1024` procedural multi-plank wood texture with grain streaks, cross-joints, seams, and `8x` anisotropic filtering.
  - `CreatePinTexture()`: `8 × 256` crisp white pin body with twin `#d6202a` red neck stripes.
- **UI Sprites & Icons**:
  - All rounded rectangles, bordered pills, 3D-lipped gradient buttons, radial vignettes, power-bar gradient, gold striped machine bays, center blue triangle emblem, 3D-shaded glossy Ball Shop spheres, and every icon (coin, filled/empty star, lock, back arrow, 3-dots, chat bubble, note, smiley, 4 reactions, shop/gear/gift tiles) are rendered via anti-aliased signed distance fields (SDF) and cached in `SpriteCache`.

---

## 9. Physics Engine & Collision Architecture

All simulation runs on **Unity PhysX** at a fixed `120 Hz` timestep (`BowlingPhysicsConfig.ApplyGlobalPhysicsSettings()`). There are **no proximity-based pin knockdowns, no random pin velocities, and no artificial energy multiplication**.

### Physical Specification (`2.0x` Real USBC Scale)

| Property | Value | Engineering Rationale |
|---|---|---|
| World Scale | `2.0x` USBC real-world meters | Bold readability on mobile portrait screens |
| Gravity | `(0, -19.62, 0) m/s²` | `2.0x` gravity matches `2.0x` length so pin tip/fall timing matches real physics 1:1 |
| Fixed Timestep | `1 / 120 s` (`0.00833 s`) | Zero tunneling at high speed; rock-solid narrow-base pin contact |
| Solver Iterations | `12` position / `6` velocity | Eliminates resting jitter on flat-base pins |
| Contact Offset / Sleep | `0.005 m` / `0.015` | Tight contact margins, clean resting sleep |
| Lane Slab Collider | `2.10 × 0.50 × 18.0 m` (top `y = 0`) | `0.50 m` solid slab prevents objects from ever falling through |
| Gutter Trough Floor | `y = -0.22 m`, width `0.47 m` (`x ∈ [1.05, 1.52]`) | Deeper than `BallRadius (0.216 m)` so gutter balls have center `y = -0.004 m < 0` and cannot climb back onto the lane or touch corner pins |
| Bumpers (when enabled) | `0.08 × 0.28 × 17.5 m` at `x = ±1.08 m` | Real physical `BoxCollider` rails (`bounciness = 0.48`) |
| Pin Pit & Back Cushion | Pit floor `y = -0.45 m` (`z > 14.0`), back wall `z = 15.8 m`, side kickbacks `x = ±1.52 m` | Realistic pit drop-off and kickback containment |
| Ball (`BowlingBallBody`) | `SphereCollider(r = 0.216 m)`, `mass = 7.0 kg`, `ContinuousDynamic`, `Interpolate` | Exact `2.0x` USBC 15.4 lb ball; `dynamicFriction = 0.04`, `bounciness = 0.25` |
| Pin (`BowlingPinBody`) | Compound: flat-base convex `MeshCollider` + upper `CapsuleCollider(r = 0.068, h = 0.34)`, `mass = 1.55 kg`, `CoM = (0, 0.28, 0)`, `Continuous` | Flat base (`r = 0.064 m`) gives `atan(0.064/0.28) = 12.8°` natural tip threshold; `dynamicFriction = 0.30`, `bounciness = 0.42` |

### Standard Triangular 10-Pin Rack Coordinates
Equilateral spacing: `PinSpacingX = 0.60 m`, `PinSpacingZ = 0.5196152 m` (`0.60 * √3 / 2`), Head Pin at `z = 11.00 m`. Minimum gap between adjacent pin bellies is `0.358 m` (zero collider overlap).

| Pin # | Array Index | Row | World `(X, Z)` | Role |
|---|---|---|---|---|
| **1** | `0` | 0 | `( 0.00, 11.000)` | Head pin |
| **2** | `1` | 1 | `(-0.30, 11.520)` | Left pocket |
| **3** | `2` | 1 | `(+0.30, 11.520)` | Right pocket |
| **4** | `3` | 2 | `(-0.60, 12.039)` | Left mid |
| **5** | `4` | 2 | `( 0.00, 12.039)` | Kingpin |
| **6** | `5` | 2 | `(+0.60, 12.039)` | Right mid |
| **7** | `6` | 3 | `(-0.90, 12.559)` | Leftmost corner (`0.15 m` center clearance from gutter) |
| **8** | `7` | 3 | `(-0.30, 12.559)` | Back left-center |
| **9** | `8` | 3 | `(+0.30, 12.559)` | Back right-center |
| **10** | `9` | 3 | `(+0.90, 12.559)` | Rightmost corner |

### Ball Launch, Rolling & Oil/Dry Hook Mechanics
- At launch (`BowlingBallBody.Launch`), `rb.linearVelocity = v0` and `rb.angularVelocity = (v0.z / R, 0, -v0.x / R - hookSpin * 10)`. When `hookSpin == 0`, the bottom contact patch has zero slip and travels dead-straight.
- During `StepLaneForces(fixedDt)`, if `!EnteredGutter && !EnteredPit && |ActiveHookSpin| > 0.001 && z < 10.8 && y >= 0.15`, a lateral friction force is applied (`laneGrip = 3.0` on oiled front `z < 6 m`, `22.0` on dry backend `z >= 6 m`) while spin decays exponentially as it converts into lateral break.

### Zero-Allocation Contact Tracking (`Physics.ContactEvent`)
- Ball and pin colliders set `providesContacts = true`.
- `BowlingWorld.HandlePhysicsContacts()` uses a pre-populated `Dictionary<Rigidbody, BowlingPinBody>` (O(1), zero GC) to record exact `ContactPairPoint.position`, `normal`, `pair.impulseSum`, and relative speed into `BowlingContactBuffer` (fixed ring buffer of 256 records), update per-pin contact telemetry (`TouchedByBallThisShot`, `TouchedByPinThisShot`, `PinContactMask`, `MaxImpulseThisShot`), and trigger impulse-scaled impact audio & camera shake.

### Pin Lifecycle, Settling & Pin Counting
1. Each pin tracks `PinLifecycleState`: `Standing`, `Moving`, `Fallen`, `Swept`.
2. A shot enters its settle phase once the ball enters the pit (`z > 14.15 m` or `y < -0.25 m`), stalls (`speed < 0.15 m/s` for `0.65 s`), or hits `MaxShotDuration (9.0 s)`.
3. Settling completes only when **all** active non-pit pins satisfy `rb.IsSleeping() || (linVel < 0.08 && angVel < 0.25)` continuously for **`0.45 s`** (safety cap `4.5 s`).
4. `FinalizeShotAndCheckNewlyFallen()` runs **once per pin** after settle:
   - Counts a pin as `Fallen` iff `CurrentTiltDegrees >= 35°` OR out of playable deck bounds (`y < -0.05`, `|x| > 1.08`, `z > 14.05`, `z < 9.50`).
   - `CountedThisFrame` guarantees no pin is ever counted twice.
   - Touched pins that wobble and recover upright remain `Standing` and are **not** counted.
5. `SweepFallenPins()` marks fallen pins `Swept` (inactive) and calls `PreserveStandingPoseForNextShot()` on standing pins, preserving their exact settled deck positions for Shot 2.

---

## 10. Scoring, Economy, Shop & Persistence

### Official Scoring (`BowlingScorer`)
Supports both **5-frame** and **10-frame** matches:
- **Strike (`X`)**: `10` + next `2` rolls (score stays blank until both bonus rolls are completed).
- **Spare (`/`)**: `10` + next `1` roll (a gutter `0` followed by `10` is scored as `- /`, never `X`).
- **Open Frame**: Sum of 2 rolls (`0` displays as `-`).
- **Final Frame (Frame 5 or 10)**: Awards a 3rd bonus ball on a strike or spare, re-racking pins whenever all 10 are cleared, and renders a 3rd shot cell in both mini and full scorecards.

#### Worked Scoring Example (5-Frame Match)
| Frame | Rolls | Displayed Symbols | Calculation | Cumulative Total |
|---|---|---|---|---|
| 1 | `10` | `X` | `10 + 7 + 3` | `20` |
| 2 | `7, 3` | `7 /` | `20 + 10 + 9` | `39` |
| 3 | `9, 0` | `9 -` | `39 + 9` | `48` |
| 4 | `10` | `X` | `48 + 10 + 10 + 8` | `76` |
| 5 | `10, 8, 2` | `X 8 /` | `76 + 10 + 8 + 2` | `96` |

### Economy, Match Rewards & Ball Shop (`BowlingCatalog.Balls`)
- **Match End Rewards (`EndBotMatch`)**:
  - **Coins**: `Round(playerTotal * 0.5) + (Win ? 50 : Tie ? 20 : 0)`
  - **Stars**: `3` stars (Win), `2` stars (Tie), `1` star (Loss)
  - **Audio**: `PlayWin()` on Win/Tie, `PlayLose()` on Loss
- **Daily Gift**: `+25` coins once per calendar date (`yyyy-MM-dd`).
- **10 Unlockable Balls** (equipping immediately updates both the playable lane ball and Home showcase ball):

| Ball | Color | Price | Ball | Color | Price |
|---|---|---|---|---|---|
| Classic | `#d4172a` | Free | Midnight | `#2a2a3a` | 400 |
| Ocean | `#1f73d6` | 100 | Galaxy | `#3a1c8f` | 500 |
| Lime | `#43b02a` | 150 | Firestorm | `#ff5a1f` | 600 |
| Violet | `#7b3bd0` | 200 | Diamond | `#8fe3ff` | 800 |
| Gold | `#e8b53a` | 300 | Champion | `#b8860b` | 1000 |

### Persistence (`SaveData`)
Stored via `PlayerPrefs` JSON under key **`pz_bowling_save_v1`**:
```json
{
  "coins": 0,
  "stars": [0, 0, ...],
  "ownedBalls": ["#d4172a"],
  "equippedBall": "#d4172a",
  "dailyGiftDate": "",
  "guide": false,
  "bumper": false,
  "sound": true,
  "musicMuted": false,
  "ambienceMuted": false,
  "matchFrames": 10,
  "botDifficulty": 1,
  "graphics": 2,
  "playerName": "Sam",
  "serverUrl": "ws://127.0.0.1:8080"
}
```
Resetting progress in Settings requires a **2-tap confirmation** (`Tap again to confirm`, 3-second window) and preserves current user settings while clearing coins, owned balls (keeping Classic), and daily gift date.

---

## 11. UI, HUD & Responsive Portrait Framing

### Responsive Canvas & Viewport Synchronization
- `BowlingWorld.UpdateViewport()` checks `Screen.width / Screen.height`:
  - **Portrait devices (`aspect <= 0.56`)**: `ViewportRect = (0, 0, 1, 1)`, `CanvasScaler.matchWidthOrHeight = 0f` (locked to `430` reference width).
  - **Wide desktop / landscape (`aspect > 0.56`)**: Centers a `430 / 890` (`0.483`) portrait column flanked by `#07060f` sidebars, `CanvasScaler.matchWidthOrHeight = 1f` (locked to `900` reference height).
- `BowlingUI.SyncViewport()` anchors `SafeWrap` (with `RectMask2D`) to the exact normalized `ViewportRect`, keeping 3D cameras, HUD, and touch/mouse coordinates pixel-aligned on every resolution.

### Screens & HUD Components
- **Home Screen (Midnight Petrol, Electric Cyan & Sunset Amber Theme)**: Completely rebuilt layout over the live 3D maple pro-alley showcase. Top header bar: frosted glass player badge (turquoise-gold avatar, name, `LV N · <RANK>` with red mission alert badge when claimable), gold-bordered coin pill, and circular top-right Settings gear button. Brand header: cyan-bordered `PLAYZO CLUB` pill, bold 3D ivory-and-amber `BOWLING` wordmark, and dual cyan/amber accent bar. Center hero window: unobstructed 3D maple turntable + floating equipped-ball quick-switcher pill (`<BallName> >` → Shop). Bottom Frosted-Glass Command Dock: tappable match-config strip (`1v1 · <TIER>`, `<N> FRAMES` → Settings), asymmetric split hero CTA cards (pulsing sunset amber-gold **PLAY SOLO / 1v1 SOLO MATCH** and electric turquoise-cyan **ONLINE / 1v1 FRIENDS**), and 2 wide horizontal utility cards (**Ball Shop** and **Daily Gift** with dynamic `Claim +25` / `Claimed` label and live coral-red `!` badge). Shop, Settings, and Modal Sheets share the cohesive Midnight Petrol palette (`#11344a → #05111b`). The gameplay HUD (`hudRoot`) stays hidden on menu screens.
- **Gameplay HUD (1v1 Match Broadcast Layout)**:
  - Top pin-display machine header (`132 px` high) with LED dots, 3 gold diagonal-striped bays, compact center blue triangle emblem, Back & 3-dots Pause buttons, and symmetrical frosted-glass 1v1 identity plates: Player (`Sam · LV N`, cyan-gold avatar, blue score bubble) vs. Opponent (`Opponent · LV 2/5/9` in Solo, or `<RemoteName> · ONLINE` in Online, coral-ring avatar, red score bubble) — zero visible `"Bot"` or `"Easy/Medium/Hard"` labels anywhere on screen.
  - Centered broadcast Turn pill (`YOUR TURN` in blue / `OPPONENT'S TURN` in purple), centered 1v1 competitive lead pill (`1v1 MATCH`, `TIED`, `YOU LEAD +N`, or `OPPONENT +N`), and animated scale-pop 2-frame Mini Score Tables (blue active player header, purple active opponent header) alongside `SEE FULL SCORE` and `★ ITEMS` tabs.
  - Gold-ring Emoji FAB toggling 4 reactions (`Clap!`, `Haha!`, `Whoa!`, `Fire!`), zoned `LOW/GOOD/PERF` vertical Power Bar + `POWER / SPIN` pill, bottom-right `FRAME X/N`, bottom Chat bar (`Say hello...`), animated pop Banner with coral/cyan initial avatars, and non-overlapping Toast notifications (`top = 176 px`).
- **Modal Sheets**: `Paused`, `Score` (full 5- or 10-frame 1v1 table with color-coded `Sam` vs `Opponent` rows), `Items` (`Guide line`, `Bumpers`, `Curve boost`, `Second chance`), `Profile & Daily Missions`, and `Match End`.
- **Ball Shop & Settings Screens**: Scrollable 3-column glossy ball grid and persisted Settings grid (`Aim guide`, `Bumpers`, `Sound FX`, `Music`, `Ambience`, `Ball trails`, `Replays`, `Haptics`, `Match length`, `Opponent tier` [`Casual` / `Club` / `Pro`], `Graphics`).

---

## 12. Real Bowling Audio & Stadium PA Announcer System

`BowlingAudio` ([BowlingAudio.cs](file:///d:/Games/ball/Assets/Scripts/BowlingAudio.cs)) combines **27 real mastered PCM `.wav` assets** in `Assets/Resources/Audio/` (**17 Public Domain / CC0 real bowling alley recordings** + **10 studio-mastered stadium PA announcer voice callouts**) with procedural UI/surface audio and automatic procedural fallbacks.

### Mixer Buses & Voice Pooling
- **Dedicated PA Announcer Voice Bus (`voiceSource`, priority 64)**: Plays spoken stadium callouts (`PlayDelayed(0.14–0.36 s)`) cleanly after the physical pin crash and crowd eruption, automatically interrupting prior callouts so voices never overlap.
- **Pin Clack Pool (`8` `AudioSource`s)**: Plays real single-pin maple wood knocks (`real_pin_knock_1/2/3.wav`) stereo-panned by each pin's world `X` (`panStereo = Clamp(x / 1.35, -0.78, +0.78)`), velocity-mapped from real PhysX `impulse`, with `18 ms` global / `48 ms` per-pin gating.
- **Impact & Surface Pool (`4` `AudioSource`s)**: Stereo-panned real bowling strike pin crashes (`real_strike_crash_1/2/3.wav`, `real_pins_burst.wav`), real heavy ball-drop loft thuds (`real_ball_drop_throw.wav`, `real_ball_loft_alt.wav`), gutter drops, bumper bounces, kickbacks, back-cushion thuds, and mechanical pinsetter sweeps/racks.
- **Dual-Surface Rolling Loops (`woodRollSource` + `gutterRollSource`)**: Seamless equal-power crossfaded real bowling ball rolling recordings (`real_ball_roll_loop.wav`, `real_gutter_roll_loop.wav`) whose volume (`0.18–0.76`), pitch (`0.82×–1.18×`), and stereo pan track live ball speed and lane/gutter state.
- **Real Crowd & Ambience Buses (`crowdSource` + `alleyAmbienceSource` + `menuMusicSource`)**: Real recorded crowd cheers, applause, and sympathetic *"Aww!"* reactions (`real_crowd_*.wav`), real 10-second seamless bowling alley room atmosphere (`real_alley_ambience_loop.wav`), and a chill 96 BPM Rhodes/marimba menu lounge loop.
- **Independent Settings Toggles**: `Sound FX` (`save.sound` — bowling SFX, announcer voice, UI), `Music` (`!save.musicMuted` — menu lounge music), and `Ambience` (`!save.ambienceMuted` — real bowling alley room bed & crowd reactions).

### Real Recorded Audio Assets (`Assets/Resources/Audio/`)

| Asset(s) | Source / Role | Trigger |
|---|---|---|
| `real_ball_drop_throw.wav`, `real_ball_loft_alt.wav` | Real CC0 heavy ball lane-drop thuds (onset-trimmed) | `PlayThrow(power01, worldX)` |
| `real_ball_roll_loop.wav`, `real_gutter_roll_loop.wav` | Real CC0 seamless equal-power crossfaded lane & gutter rolling loops | `UpdateRolling(speed, active, inGutter, x, dt)` |
| `real_strike_crash_1/2/3.wav`, `real_pins_burst.wav` | Real CC0 hard bowling strike & multi-pin crash recordings (trimmed to impact onset) | `PlayImpact(impulse, worldX)` |
| `real_pin_knock_1/2/3.wav` | Real CC0 single maple pin knock & hardwood clack variations | `PlayClack(impulse, worldX, pinIndex)` & kickbacks |
| `real_alley_ambience_loop.wav` | Real CC0 10 s seamless bowling alley background ambience | Gameplay (`AudioContextMode.Alley`) |
| `real_crowd_strike.wav`, `real_crowd_spare.wav`, `real_crowd_applause.wav`, `real_crowd_aww.wav` | Real CC0 stadium cheers, indoor applause, and human crowd *"Aww"* | Strike/Win, Spare, 7–9 pins, Miss/Gutter |
| `real_fanfare_win.wav` | Real CC0 brass trumpet victory fanfare | `PlayWin()` |
| `voice_strike.wav`, `voice_double.wav`, `voice_turkey.wav` | Stadium-PA mastered announcer: *"Strike!"*, *"Double strike!"*, *"Turkey! Three in a row!"* | `PlayStrike(streak)` (consecutive strikes tracked per player) |
| `voice_spare.wav`, `voice_nice_shot.wav` | Stadium-PA announcer: *"Spare!"*, *"Nice shot!"* | `PlaySpare()`, local 8–9 pin throws |
| `voice_gutter.wav`, `voice_miss.wav` | Stadium-PA announcer: *"Gutter ball!"*, *"Miss!"* | `PlayMiss(wasGutter)` |
| `voice_you_win.wav`, `voice_tie.wav`, `voice_game_over.wav` | Stadium-PA announcer: *"You win! Great game!"*, *"It is a tie!"*, *"Good game! Try again!"* | `PlayWin()`, `PlayTie()`, `PlayLose()` |

### Audio Verification Tool
Implemented in [BowlingAudioVerifier.cs](file:///d:/Games/ball/Assets/Editor/BowlingAudioVerifier.cs) (**`Playzo Bowling > Verify Audio Synthesis`** / CLI `PlayzoBowling.Editor.BowlingAudioVerifier.VerifyAudioCLI`): asserts `UsingRealBowlingAudio == true`, validates all 51 active clips for valid PCM buffers, zero `NaN`/`Infinity`, safe normalized peaks, non-silent RMS, click-free loop seams, and smoke-tests every playback API.

---

## 13. Developer Physics Debugger

Implemented in [BowlingPhysicsDebugger.cs](file:///d:/Games/ball/Assets/Scripts/BowlingPhysicsDebugger.cs).

- **Safety**: All runtime hooks are wrapped in `#if UNITY_EDITOR || DEVELOPMENT_BUILD` and `debugEnabled` defaults to **`false`**, ensuring zero debug visuals ever appear in normal gameplay or release builds.
- **Activation**: Press **`F9`** during Editor Play Mode (or Development Build), or toggle `Debug Enabled` on `PlayzoBowlingGame` in the Inspector.
- **Visual Legend** (rendered in both Scene View Gizmos and Game View GL + HUD):
  - **Cyan Wire Sphere**: Ball `SphereCollider` (`r = 0.216 m`)
  - **Colored Pin Wireframes**: Individual lower convex mesh + upper capsule colliders — **Green** (`Standing`), **Yellow** (`Moving`), **Red** (`Fallen`)
  - **Green Rays**: Rigid-body linear velocity vectors (`Ball` and moving `Pins`)
  - **Magenta Cross / Sphere**: Exact `Physics.ContactEvent` contact points
  - **Cyan Rays (at contacts)**: Collision contact normals
  - **Yellow Rays (at contacts)**: Contact impulse vectors (`N·s`)
  - **HUD & Floating Labels**: Live ball speed, gutter flag, contact counts, max impulse, and per-pin `#N STATE (tilt°) / J` badges.

---

## 14. Automated PhysX Test Suite (15 Scenarios)

Implemented in [BowlingPhysicsTestRunner.cs](file:///d:/Games/ball/Assets/Editor/BowlingPhysicsTestRunner.cs).

### How to Run
- **From Unity Editor**: Menu bar → **`Playzo Bowling > Run All 15 Physics Tests`** (results printed to Console in ~1 second).
- **From CLI Batchmode**:
  ```powershell
  "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe" -batchmode -nographics -quit -projectPath "d:\Games\ball" -executeMethod PlayzoBowling.Editor.BowlingPhysicsTestRunner.RunAllTestsCLI -logFile tests.log
  ```
  Exits with code `0` when all 15 tests pass, or `2` on any failure.

### Verified Test Matrix (15 / 15 Passing)

| # | Scenario | What It Validates |
|---|---|---|
| 1 | Straight centre throw | Head pin contacted & felled, realistic multi-pin center split, **0 ghost falls** |
| 2 | Extreme left throw | Enters left gutter, `0` ball-pin contacts, `10/10` standing |
| 3 | Extreme right throw | Enters right gutter, `0` ball-pin contacts, `10/10` standing |
| 4 | Ball misses all pins | Ball stays on wood lane (`gutter=False`), `0` contacts, standing pins untouched |
| 5 | Ball hits only leftmost pin | Full rack, lane-edge shot (`x = -0.98`) knocks **only Pin 7** (`9/10` standing) |
| 6 | Ball hits only rightmost pin | Full rack, lane-edge shot (`x = +0.98`) knocks **only Pin 10** (`9/10` standing) |
| 7 | Ball hits head pin | First recorded contact is `Ball → Pin 1`, realistic impact impulse, **0 ghost falls** |
| 8 | Ball passes between two pins | Ball (`0.432 m`) passes cleanly through `0.598 m` gap with `0` contacts, `2/2` standing |
| 9 | Weak ball contact | Slow grazing contact transfers low impulse (`~1.66 N·s`) and small displacement (`~0.23 m`); count matches true settled state |
| 10 | Strong ball contact | High-speed center impact transfers high impulse (`~22.76 N·s`, `> 3x` weak) and drives pin into pit |
| 11 | Pin-to-pin chain reaction | Ball hits Pin 1 (`pin1Ball=True`), **never touches Pin 3** (`pin3Ball=False`), Pin 1 strikes & knocks Pin 3 (`pin3ByPin1=True`), distant Pin 7 remains `Standing` |
| 12 | Gutter ball | Angled edge throw drops into `-0.22 m` gutter and cannot climb out (`0` contacts, `10/10` standing) |
| 13 | Restart during an active shot | `CancelRoll()` + `RackPins()` mid-collision suppresses stale callback and restores calm rack & kinematic ball |
| 14 | Rack reset after a completed shot | Post-shot `RackPins()` passes full baseline check: exact home positions, zero overlap across all 45 pin pairs (`ComputePenetration`), zero jitter over 120 calm steps, `CountedThisFrame` cleared |
| 15 | Standing pins remain standing after next shot | Shot 1 knocks Pin 7 (`1`), `SweepFallenPins()` sweeps only Pin 7 & preserves 9 standing pins' positions, Shot 2 knocks Pin 10 (`1`), `8/10` untouched pins remain standing |

---

## 15. Building, Extending & Troubleshooting

### Opening & Rebuilding the Scene
1. Open `d:\Games\ball` in **Unity Hub** (`Unity 6000.6.11f1`).
2. Open `Assets/Scenes/PlayzoBowling.unity` and press **Play**.
3. If you ever need to regenerate the scene or re-apply `PlayerSettings` / `Always Included Shaders`, run **`Playzo Bowling > Rebuild Scene & Settings`** from the Unity menu bar (`PlayzoSceneBuilder.BuildSceneAndConfigure`).

### Target Platform Notes
- **Shaders in Builds**: `PlayzoSceneBuilder` registers `Standard`, `Unlit/Color`, and `Sprites/Default` in `ProjectSettings/GraphicsSettings.asset` (`m_AlwaysIncludedShaders`) so procedural runtime materials never strip or render pink in standalone/mobile builds.
- **Desktop / Mobile Orientation**: Configured for `430 × 900` windowed portrait on desktop and locked Portrait on mobile (`PlayerSettings.defaultInterfaceOrientation = Portrait`).
- **Fonts**: Uses Unity's built-in `LegacyRuntime.ttf` (with OS font fallback), ensuring consistent cross-platform text rendering without external font imports.

### Common Extension Points
- **Add New Bowling Balls**: Append entries to `BowlingCatalog.Balls` in `BowlingData.cs` — `BowlingUI.RenderShop()` automatically generates their glossy 3D icons and purchase/equip flow.
- **Tune Lane Oil / Friction / Pin Stability**: Edit constants in `BowlingPhysicsConfig` inside `BowlingPhysicsBodies.cs`, then re-run **`Playzo Bowling > Run All 15 Physics Tests`** to confirm all 15 physical invariants still hold.
- **Add Future Items (`Curve boost`, `Second chance`)**: Hook their toggles in `BowlingGameManager` (`ui.OnToggleItemInSheet`) and `BowlingUI.ShowItemsSheet()`.

---

## 16. Online Multiplayer Architecture

Playzo Bowling supports 1v1 online matches using a **turn-based, thrower-authoritative** model over a lightweight WebSocket relay server (`server/server.js`).

### Why Thrower-Authoritative?
PhysX is not bit-exact deterministic across different CPU architectures and OS builds. Instead of simulating independently on both clients and diverging, the active thrower runs local 120 Hz PhysX, streams **20 Hz ball + 10-pin snapshots** (`310 bytes` each), and sends an authoritative `Result (knocked, fallenMask)` once the pins settle. The spectator switches active bodies to kinematic, interpolates smoothly toward incoming snapshots (`exp(-22 * dt)`), snaps to the final settled pose, restores local dynamic physics for standing pins (leaving already-`Swept` pins untouched), and runs the shared scoring/turn pipeline.

```mermaid
sequenceDiagram
    participant A as Player A (Host, firstMover=0)
    participant S as Relay Server (server.js)
    participant B as Player B (Guest, firstMover=1)

    A->>S: {"t":"create"}
    S-->>A: {"t":"created","room":"ABCD"}
    B->>S: {"t":"join","room":"ABCD"}
    S-->>B: {"t":"joined","room":"ABCD"}
    S-->>A: {"t":"peer_joined"}
    A->>S: Binary Hello(frames, hostName)
    S-->>B: Binary Hello
    B->>S: Binary Hello(frames, guestName)
    S-->>A: Binary Hello
    Note over A,B: Both clients start match (Host throws first each frame)

    A->>S: Binary Throw(x0, x1, speed, hook, bumpers)
    S-->>B: Binary Throw
    loop 20 Hz while shot runs
        A->>S: Binary Snapshot(ballVisible, ballPose, 10x pinPose)
        S-->>B: Binary Snapshot (interpolated + chase cam)
    end
    A->>S: Final Snapshot + Result(knocked, fallenMask)
    S-->>B: Final Snapshot + Result
    Note over B: EndRemoteShot() snaps poses -> OnBotMatchShotComplete(knocked)
```

### Networking Files
- **`server/server.js` + `server/package.json`**: Stateless room-code WebSocket relay (`ws`, 4-letter codes, 15 s heartbeat, `peer_left` disconnect notifications). Start locally with `cd server && npm install && node server.js`.
- **`Assets/Scripts/BowlingNetClient.cs`**: Package-free `System.Net.WebSockets.ClientWebSocket` transport with `SemaphoreSlim` send lock and thread-safe `ConcurrentQueue` text/binary queues (works on Windows, macOS, Linux, Android, and iOS IL2CPP; swap for `NativeWebSocket` for WebGL).
- **`Assets/Scripts/BowlingNetMessages.cs`**: Binary wire encoder/decoder for `Hello (1)`, `Throw (2)`, `Snapshot (3)`, `Result (4)`, `Emoji (5)`, and `Chat (6)`.
- **`Assets/Scripts/BowlingOnline.cs`**: Session phase machine (`Offline / Connecting / Waiting / Ready`), 20 Hz snapshot streaming, exponential spectator smoothing, and authoritative pose handoff via `BowlingPinBody.ApplyRemoteFinal(bool fallen)`.
- **UI & Lobby Integration**: Home **PLAY ONLINE** button opens the Play Online lobby (`Create Room` with 4-letter code badge, `Join` with 4-letter input, persisted `playerName` and `serverUrl` in `SaveData`), live opponent naming on HUD/scorecards, remote chat/emoji relay, and clean disconnect handling (`"<Opponent> left - you win!"`).

### Running & Testing Online Locally
1. Start the relay server:
   ```powershell
   cd d:\Games\ball\server
   node server.js
   ```
2. Open two instances (Unity Editor + standalone build, or two builds) pointed at `ws://127.0.0.1:8080` (or `wss://` in production).
3. **Instance A**: Tap **PLAY ONLINE** → **Create Room** → share the 4-letter code.
4. **Instance B**: Tap **PLAY ONLINE** → enter the 4-letter code → **Join**.
5. Verify Host throws first, Guest sees real-time ball/pin motion + chase camera, both scorecards stay identical across spares and Frame 10 bonus balls, chat & emoji sync live, and closing one client notifies the other.

### Future Hardening Ideas
- Add a turn-inactivity timeout and a 20-second reconnect window resending current match state.
- Add a post-match **Rematch** handshake packet.
- Move simulation to a headless Unity server for ranked or competitive coin-wagering modes.
