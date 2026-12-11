# Playzo – Bowling: System Architecture Specification

> **Engine:** Unity `6000.6.11f1` (Built-in Render Pipeline, `com.unity.ugui 2.6.0`, Classic Input Manager)  
> **Multiplayer Relay:** Node.js (`ws`) WebSocket room-code relay (`server/server.js`)  
> **Namespaces:** `PlayzoBowling` (Runtime) · `PlayzoBowling.Editor` (Build, Physics & Audio Verification Tooling)  
> **Entry Scene:** `Assets/Scenes/PlayzoBowling.unity` (Build Index `0`, portrait `430 × 900`)  
> **Companion Docs:** [`PLAYING_ARCHITECTURE.md`](PLAYING_ARCHITECTURE.md) (Playing & Shot Lifecycle Deep-Dive) · [`DOCUMENTATION.md`](DOCUMENTATION.md) (End-to-End Game Manual)

---

## Table of Contents
1. [Architectural Philosophy & Core Invariants](#1-architectural-philosophy--core-invariants)
2. [Repository & Module Topology](#2-repository--module-topology)
3. [Component Dependency & Ownership Graph](#3-component-dependency--ownership-graph)
4. [Boot Sequence & Runtime Execution Loops](#4-boot-sequence--runtime-execution-loops)
5. [Core State Machines](#5-core-state-machines)
6. [120 Hz Real PhysX Simulation & Contact Pipeline](#6-120-hz-real-physx-simulation--contact-pipeline)
7. [Dual-Scene 3D Rendering & Procedural Graphics Architecture](#7-dual-scene-3d-rendering--procedural-graphics-architecture)
8. [Event-Driven UI & Responsive Viewport Architecture](#8-event-driven-ui--responsive-viewport-architecture)
9. [Hybrid Real-WAV + Procedural DSP Audio Architecture](#9-hybrid-real-wav--procedural-dsp-audio-architecture)
10. [Online Multiplayer & Binary Wire Protocol Architecture](#10-online-multiplayer--binary-wire-protocol-architecture)
11. [Domain Data, Scoring Engine & Persistence Architecture](#11-domain-data-scoring-engine--persistence-architecture)
12. [Automated Verification & Editor Tooling Architecture](#12-automated-verification--editor-tooling-architecture)
13. [Key Trade-Offs, Failure Modes & Extension Blueprint](#13-key-trade-offs-failure-modes--extension-blueprint)

---

## 1. Architectural Philosophy & Core Invariants

Playzo Bowling is engineered around six strict architectural invariants:

1. **Code-First Deterministic Bootstrap**: The Unity scene (`PlayzoBowling.unity`) contains only three minimal objects (`PlayzoBowlingGame`, `EventSystem`, and a placeholder camera). Every 3D mesh, material, texture, collider, camera, light, audio bus, Canvas, HUD panel, and modal sheet is constructed deterministically in C# during `BowlingGameManager.Awake()`. This eliminates fragile prefab serialization drift, missing Inspector references, and merge conflicts.
2. **Mediator / Hub-and-Spoke Coordination**: `BowlingGameManager` is the sole top-level orchestrator. Leaf subsystems (`BowlingWorld`, `BowlingPhysics`, `BowlingUI`, `BowlingAudio`, `BowlingOnline`, `BowlingData`) never directly mutate each other's business state; they communicate strictly through typed C# events/callbacks upward and narrow imperative commands downward.
3. **100% Real Physics, Zero Faked Knockdowns**: Every pin collision, chain reaction, bumper rebound, and gutter drop is solved by Unity PhysX at a fixed `120 Hz` timestep (`1 / 120 s`). There is zero proximity knockdown, zero fake velocity injection, and zero mid-shot counting.
4. **Zero-Allocation Hot Paths**: Physics contact collection (`BowlingContactBuffer` ring buffer + `Dictionary<Rigidbody, BowlingPinBody>`), online snapshot interpolation (`Vector3[10]` / `Quaternion[10]` preallocated buffers), UI raycast buffers (`uiRaycastResults`), and polyphonic audio voice pools avoid per-frame GC allocations.
5. **Generation-Guarded Async Lifecycle**: Every delayed turn transition and coroutine captures an integer `generation` token (`CancelPendingWork()` increments `generation++` and stops coroutines), guaranteeing that mid-shot restarts, pauses, or peer disconnects can never leave stale callbacks mutating a new match.
6. **Hybrid Real-Asset + Procedural-Fallback Audio**: Authentic Public Domain (CC0) bowling alley `.wav` recordings and studio-mastered stadium PA announcer voices load from `Assets/Resources/Audio/`, with full procedural 44.1 kHz DSP fallbacks built directly into `BowlingAudio.cs` so the game never breaks even if an audio asset is absent.

---

## 2. Repository & Module Topology

```text
d:\Games\ball\
├── ARCHITECTURE.md                              # System architecture specification (this document)
├── PLAYING_ARCHITECTURE.md                      # Dedicated playing & shot lifecycle architecture
├── DOCUMENTATION.md                             # End-to-end feature, gameplay & operations manual
├── server\
│   ├── package.json                             # Node.js dependency manifest (ws)
│   └── server.js                    (96 lines)  # Stateless 4-letter room-code WebSocket relay
├── Assets\
│   ├── Scenes\
│   │   └── PlayzoBowling.unity                  # Minimal bootstrap scene (Build Index 0)
│   ├── Resources\Audio\             (30 WAVs)   # 17 CC0 real bowling recordings + 13 PA announcer voices
│   ├── Scripts\                                 # Runtime assembly (namespace PlayzoBowling)
│   │   ├── BowlingGameManager.cs  (1170 lines)  # Mediator: boot, input, 10-stage shot experience, Bot & Online
│   │   ├── BowlingExperienceSystems.cs (635 l.) # ShotFeedback, CameraDirector, CelebrationVFX, Replay, Progression, AdaptiveBot, Haptics
│   │   ├── BowlingWorld.cs         (992 lines)  # Dual 3D scenes, curved aim LineRenderer, position ring, ContactEvent hub
│   │   ├── BowlingPhysics.cs       (392 lines)  # Fixed-step shot orchestrator, curved guide, CameraDirector hook
│   │   ├── BowlingPhysicsBodies.cs (586 lines)  # Physics constants, ContactBuffer, Ball & Pin rigid bodies
│   │   ├── BowlingGraphics.cs     (1377 lines)  # Procedural 3D meshes, textures, SDF UI sprites & icons
│   │   ├── BowlingUI.cs           (1908 lines)  # Pure-C# UGUI HUD, Home/Shop/Settings, Online Lobby, modals
│   │   ├── BowlingAudio.cs        (2011 lines)  # Multi-bus real WAV + procedural 44.1 kHz DSP engine
│   │   ├── BowlingOnline.cs        (469 lines)  # Thrower-authoritative session & 20 Hz snapshot sync
│   │   ├── BowlingNetMessages.cs   (169 lines)  # Binary wire serializer (Hello/Throw/Snapshot/Result/Emoji/Chat)
│   │   ├── BowlingNetClient.cs     (121 lines)  # Async System.Net.WebSockets transport + thread-safe queues
│   │   ├── BowlingData.cs          (361 lines)  # SaveData (PlayerPrefs JSON), BowlingCatalog, BowlingScorer
│   │   └── BowlingPhysicsDebugger.cs (353 lines)# Editor/Dev-only F9 collider/contact/velocity GL overlay
│   └── Editor\                                  # Editor assembly (namespace PlayzoBowling.Editor)
│       ├── PlayzoSceneBuilder.cs   (105 lines)  # Rebuilds scene, PlayerSettings & Always Included Shaders
│       ├── BowlingPhysicsTestRunner.cs (670 l.) # Headless 22-test real-PhysX + experience regression runner
│       └── BowlingAudioVerifier.cs (164 lines)  # 54-clip real WAV & procedural audio validation runner
└── ProjectSettings\ & Packages\                 # Unity 6 project config (uGUI 2.6.0, Classic Input)
```

---

## 3. Component Dependency & Ownership Graph

All runtime `MonoBehaviour` components live on the single root GameObject `PlayzoBowlingGame` (except per-body `BowlingBallBody` and `BowlingPinBody` scripts attached to their respective 3D GameObjects under `AlleyScene`). Dependencies flow strictly downward with zero circular references:

```mermaid
flowchart TD
    GM["BowlingGameManager (Root Mediator)"]

    subgraph Core["Core Domain & Persistence"]
        DATA["BowlingData (SaveData / Catalog / BowlingScorer)"]
    end

    subgraph Presentation["Presentation & Graphics"]
        UI["BowlingUI (uGUI Canvas, Screens, HUD, Modals)"]
        GFX["BowlingGraphics (Static Mesh / Texture / SDF Sprite Factory)"]
    end

    subgraph Simulation["3D World & 120 Hz PhysX"]
        WORLD["BowlingWorld (AlleyScene, HomeShowcaseScene, ContactEvent)"]
        PHYS["BowlingPhysics (Shot State, Settle, Count, Chase Cam)"]
        BODIES["BowlingPhysicsBodies (Config, ContactBuffer, BallBody, PinBody)"]
        DBG["BowlingPhysicsDebugger (Editor/Dev F9 Overlay)"]
    end

    subgraph Audio["Hybrid Audio Engine"]
        AUD["BowlingAudio (Multi-Bus Mixer, 27 Real WAVs + DSP)"]
        RES["Assets/Resources/Audio/*.wav"]
    end

    subgraph Network["Online Multiplayer"]
        ONL["BowlingOnline (Session FSM, 20 Hz Snapshots, Smoothing)"]
        MSG["BowlingNetMessages (Binary Wire Codec)"]
        NET["BowlingNetClient (Async ClientWebSocket + Queues)"]
        SRV["server/server.js (Node.js WebSocket Relay)"]
    end

    GM --> DATA
    GM --> UI
    GM --> WORLD
    GM --> PHYS
    GM --> AUD
    GM --> ONL
    GM -. "Editor/Dev only" .-> DBG

    UI --> GFX
    UI --> DATA
    WORLD --> GFX
    WORLD --> BODIES
    PHYS --> WORLD
    PHYS --> BODIES
    PHYS --> AUD
    DBG --> WORLD
    DBG --> PHYS
    AUD --> RES

    ONL --> WORLD
    ONL --> AUD
    ONL --> MSG
    ONL --> NET
    NET <--> SRV
```

### Interface Contracts Between Layers
| Boundary | Direction | Mechanism | Rationale |
|---|---|---|---|
| `BowlingUI` → `BowlingGameManager` | Upward | `event Action` delegates (`OnPlayClicked`, `OnOnlineJoin`, `OnToggleSetting`, etc.) | UI never mutates `SaveData`, physics, or network state directly |
| `BowlingWorld` → `BowlingPhysics` | Upward | `ContactEvent` callbacks (`onBallPinImpact`, `onPinImpact`, `OnSurfaceImpact`) | Keeps PhysX contact decoding decoupled from gameplay audio/shake logic |
| `BowlingPhysics` → `BowlingGameManager` | Upward | `Action<int> onComplete` (newly fallen pin count after settle) | Allows identical shot completion pipeline for Player, Bot, and Automated Tests |
| `BowlingOnline` → `BowlingGameManager` | Upward | Session events (`OnReady`, `OnRemoteThrow`, `OnPeerLeft`, `OnRemoteChat`, `OnRemoteEmoji`) | Online opponent plugs cleanly into `currentTurn == 1`, reusing Bot scoring/HUD code |
| `BowlingPhysics` → `BowlingAudio` | Optional | Null-safe reference (`audio?.Play...`) | Enables headless `BowlingPhysicsTestRunner` to pass `audio = null` without mocking |

---

## 4. Boot Sequence & Runtime Execution Loops

### 4.1 Deterministic Initialization Sequence (`BowlingGameManager.Awake`)

```mermaid
sequenceDiagram
    participant U as Unity Runtime
    participant GM as BowlingGameManager
    participant S as SaveData
    participant A as BowlingAudio
    participant W as BowlingWorld
    participant P as BowlingPhysics
    participant UI as BowlingUI
    participant O as BowlingOnline

    U->>GM: Awake()
    GM->>GM: Application.targetFrameRate = 60
    GM->>S: SaveData.Load() ["pz_bowling_save_v1"]
    GM->>A: Initialize(sound, !musicMuted, !ambienceMuted)
    Note over A: Loads 27 real WAVs via Resources.Load<br/>+ builds UI/loop clips + creates 19 AudioSources
    GM->>W: Initialize(ballColor, ContactBuffer(256), impact callbacks)
    Note over W: Applies 120 Hz PhysX & -19.62 gravity<br/>Builds BackdropCamera (+AudioListener),<br/>AlleyScene, HomeShowcaseScene, ContactEvent hook
    GM->>W: OnSurfaceImpact += physics.HandleSurfaceImpact
    GM->>W: ApplyGraphicsQuality(save.graphics)
    GM->>P: new BowlingPhysics(world, audioSys)
    GM->>UI: Initialize() & SyncViewport(world.ViewportRect)
    GM->>O: Init(world, audioSys) & wire online events
    GM->>GM: InitFrameArrays() & WireUIEvents()
    GM->>W: RackPins() & ShowBall(0f)
    GM->>GM: RefreshBotHud() & NavigateTo(ScreenId.Home)
    Note over A,W: HomeShowcaseScene active; Menu Lounge music fades in
```

### 4.2 Per-Frame Execution Cadence

Playzo Bowling cleanly separates **deterministic physics**, **frame-rate-independent rendering/input**, **network streaming**, and **async WebSocket I/O** across four distinct execution loops:

| Loop / Thread | Frequency | Owner(s) | Exact Responsibilities |
|---|---|---|---|
| **`FixedUpdate()`** | `120 Hz` (`0.00833 s`) | `BowlingGameManager` → `BowlingPhysics.StepFixed()` → Unity PhysX | Applies oil/dry lateral hook forces (`StepLaneForces`), detects gutter drop & pit entry, updates pin motion states, checks `0.45 s` quiet settle window, triggers `CompleteSettledShot()` |
| **`Update()`** | `60 Hz` (display) | `BowlingGameManager`, `BowlingOnline`, `BowlingAudio` | Updates responsive `ViewportRect`, pumps `BowlingNetClient` `Text`/`Binary` queues onto main thread, smooths remote snapshots, processes touch/mouse swipe gestures, updates chase cam & dual-surface rolling audio, crossfades menu music vs. alley ambience, ticks UI animations/banners/toasts |
| **`LateUpdate()`** | `20 Hz` (throttled `0.05 s`) | `BowlingOnline` (active thrower only) | Reads post-physics `Transform` poses of Ball + 10 Pins and transmits `310-byte` `Snapshot` binary frames |
| **Background Task** | Event-driven async | `BowlingNetClient.ReceiveLoop` / `SendRaw` | Non-blocking `ClientWebSocket` receive/send guarded by `SemaphoreSlim(1,1)` and marshaled via lock-free `ConcurrentQueue` |

---

## 5. Core State Machines

### 5.1 Screen & Navigation State Machine (`ScreenId`)

```mermaid
stateDiagram-v2
    [*] --> Home : Awake() / NavigateTo(Home)
    Home --> None : PLAY SOLO (RestartBotMatch)
    Home --> OnlineLobby : ONLINE (Modal Sheet on Home)
    OnlineLobby --> Home : Cancel / Back / Error
    OnlineLobby --> None : Handshake Complete (StartOnlineMatch)
    Home --> Shop : Ball Shop / Equipped Ball Pill
    Shop --> Home : Back
    Home --> Settings : Top Gear / Match Config Pills
    Settings --> Home : Back
    None --> Home : Pause -> Back to Home / Peer Left
```

- When `CurrentScreen != ScreenId.None`, `BowlingUI.ShowScreen()` deactivates `hudRoot` completely so gameplay HUD elements never bleed into menus, and `BowlingAudio.SetContextMode(AudioContextMode.Menu)` crossfades from alley room tone to the lounge music loop.
- When entering `ScreenId.None` (Gameplay), `BowlingWorld.SetHomeSceneActive(false)` swaps `HomeShowcaseScene` off and `AlleyScene` on, restores `hudRoot`, and switches audio context to `AudioContextMode.Alley`.

### 5.2 Unified Match Turn & Frame State Machine (Bot & Online)

Both **Versus Bot** and **1v1 Online** run through the exact same scoring and turn machine in `BowlingGameManager`:
- `currentTurn == 0` is always the **local player**.
- `currentTurn == 1` is either the **Bot AI** (offline) or the **remote spectator stream** (online).
- `firstMover` is `0` for Solo/Host and `1` for Online Guest. A frame advances (`currentFrame++`) strictly after `secondMover = 1 - firstMover` completes their frame.

```mermaid
stateDiagram-v2
    [*] --> ReadyForShot : RackPins() / StartNextBotMatchShot()
    ReadyForShot --> LocalAiming : currentTurn == 0 (Touch/Mouse Drag)
    ReadyForShot --> BotThinking : currentTurn == 1 && !isOnline (0.9s delay)
    ReadyForShot --> AwaitRemoteThrow : currentTurn == 1 && isOnline

    LocalAiming --> LocalRolling : Swipe Release (StartRoll + optional NetThrow)
    BotThinking --> LocalRolling : Bot AI Launch (StartRoll)
    AwaitRemoteThrow --> RemoteSpectating : NetThrow received (BeginRemoteShot)

    LocalRolling --> Settled : BallDone + 0.45s Quiet (CompleteSettledShot)
    RemoteSpectating --> Settled : NetResult received (EndRemoteShot)

    Settled --> ShotBanner : Record Roll, Play Voice/Crowd, Show Banner (1.8s)
    ShotBanner --> ReadyForShot : !frameDone (SweepFallenPins or RackPins if cleared)
    ShotBanner --> TurnSwitch : frameDone && currentFrame <= nf (RackPins)
    TurnSwitch --> ReadyForShot : Next Player / Next Frame Banner
    ShotBanner --> MatchEnd : frameDone && currentFrame > nf (Coins, Stars, Win/Tie/Lose Voice)
```

### 5.3 Pin Lifecycle State Machine (`PinLifecycleState`)

```mermaid
stateDiagram-v2
    [*] --> Standing : ResetToHome() (Sleeping RB, CountedThisFrame=false)
    Standing --> Moving : Contact / Tilt > 6 deg / Speed > threshold
    Moving --> Standing : Wobbles & recovers upright (< 35 deg)
    Moving --> Fallen : Tilt >= 35 deg or Out of Playable Deck
    Fallen --> Swept : SweepFallenPins() (GameObject inactive, preserved across shot 2)
    Standing --> Standing : SweepFallenPins() -> PreserveStandingPoseForNextShot()
    Swept --> Standing : RackPins() -> ResetToHome()
    Fallen --> Standing : RackPins() -> ResetToHome()
```

---

## 6. 120 Hz Real PhysX Simulation & Contact Pipeline

### 6.1 USBC `2.0×` Physical Calibration (`BowlingPhysicsConfig`)

To make ten-pin bowling visually bold on narrow `430 × 900` mobile screens while keeping real-world pin fall timing identical to a real alley, all linear dimensions and gravity are scaled uniformly by `2.0×` (since fall time scales as $\sqrt{L / g}$, scaling both $L$ and $g$ by `2.0×` keeps dynamics `1:1` in real time):

| Parameter | Value | Physical Role |
|---|---|---|
| Gravity | `(0, -19.62, 0) m/s²` | `2.0×` Earth gravity matching `2.0×` spatial scale |
| Fixed Timestep | `1 / 120 s` (`0.00833 s`) | Prevents high-speed ball tunneling and narrow-base pin jitter |
| Solver Iterations | `12` position / `6` velocity | Rock-solid flat-bottom pin contact on lane slab |
| Lane Slab Collider | `2.10 × 0.50 × 18.0 m` (top `y = 0`) | Solid `0.50 m` floor eliminates pass-through |
| Gutter Trough Floor | `y = -0.22 m`, `x ∈ [±1.05, ±1.52]` | Deeper than `BallRadius (0.216 m)` so gutter balls cannot climb back onto the lane |
| Toggleable Bumpers | `0.08 × 0.28 × 17.5 m` at `x = ±1.08 m` | Real `BoxCollider` rails (`bounciness = 0.48`), active only on local player's turn when enabled |
| Ball (`BowlingBallBody`) | `SphereCollider (r = 0.216 m)`, `7.0 kg`, `ContinuousDynamic` | Oil zone (`z < 6 m`, `laneGrip = 3.0`) → Dry backend (`z >= 6 m`, `laneGrip = 22.0`) hook curve |
| Pin (`BowlingPinBody`) | Flat-base convex `MeshCollider` (`y = 0..0.454 m`) + upper `CapsuleCollider`, `1.55 kg`, `CoM = (0, 0.28, 0)` | Natural `12.8°` tip-over threshold ($\arctan(0.064 / 0.28)$); equilateral spacing `0.60 m` (`0.358 m` belly clearance) |

### 6.2 Contact Processing & Deterministic Settling Pipeline

```mermaid
flowchart LR
    PX["Unity PhysX Step (120 Hz)"] --> CE["Physics.ContactEvent<br/>BowlingWorld.HandlePhysicsContacts()"]
    CE --> MAP["O(1) Lookup<br/>pinByBody[Rigidbody]"]
    MAP --> BUF["BowlingContactBuffer<br/>(256-slot Ring Buffer)"]
    MAP --> SURF["ClassifyStaticSurface()<br/>(Bumper / Cushion / Gutter / Kickback / Lane)"]
    MAP --> CB1["onBallPinImpact / onPinImpact"]
    SURF --> CB2["OnSurfaceImpact(kind, impulse, x)"]
    CB1 --> PH["BowlingPhysics<br/>Camera Shake + Audio Dispatch"]
    CB2 --> PH
    BUF --> DBG["BowlingPhysicsDebugger<br/>(F9 Contact Normals & Impulses)"]
    PX --> SET["StepFixed() Settle Gate<br/>All non-pit pins quiet >= 0.45s"]
    SET --> CNT["FinalizeShotAndCheckNewlyFallen()<br/>Tilt >= 35 deg OR Out-of-Deck<br/>(CountedThisFrame guard)"]
```

- **Why `Physics.ContactEvent` instead of `OnCollisionEnter`?** Unity 6's `Physics.ContactEvent` fires identically during both live runtime `FixedUpdate()` and EditMode headless `Physics.Simulate(dt)`, allowing the automated 15-test PhysX suite to execute the exact production collision & telemetry pipeline without mocks.

---

## 7. Dual-Scene 3D Rendering & Procedural Graphics Architecture

### 7.1 Camera Stack & Scene Isolation (`BowlingWorld`)

| Camera | Depth | Culling / Clear | Purpose |
|---|---|---|---|
| `BackdropCamera` | `-10` | `SolidColor (#040d15)`, mask `0` | Clears wide desktop sidebars outside the portrait viewport AND hosts the sole persistent `AudioListener` across all screens |
| `HomeCamera` | `0` | `SolidColor (#06131e)`, FOV `38°` | Renders `HomeShowcaseScene` inside `ViewportRect` (`(0, 2.35, -7.65)` looking at `(0, -0.18, 0.15)` with sinusoidal sway & pointer parallax) |
| `AlleyCamera` | `0` | `SolidColor (#04040a)`, FOV `60°–78°` | Renders `AlleyScene` inside `ViewportRect` with smoothstep chase-camera follow (`cf = s²(3-2s)`) + exponential-decay impact shake |

- **Midnight Petrol & Maple Pro-Alley Home Showcase**: Brushed dark-titanium stage bezel (`#0d2233`), procedural honey-maple plank inlay with 3 crimson lane aim arrows, twin unlit neon torus rings (outer cyan `#26e6ff`, inner amber `#ffb636`), 6 showcase pins, spinning equipped hero ball, dark glossy lounge floor with converging cyan/amber neon floor rails melting into linear fog (`7.5–18.5 m`), three-point studio lights, and 75 gold/cyan bokeh particles.
- **Alley Scene**: Honey-oak lane (`2.10 × 18 m`) + approach (`6 × 5 m`), 7 crimson aim arrows, foul line, recessed dark gutters, metallic rails with cyan LED strips, pinsetter hood with red accent bar, dynamic ball-tracking point light, translucent gold aim ribbon, 10 dynamic pins, and 3-hole glossy ball.

### 7.2 Procedural Asset Factory (`BowlingGraphics`)
- **3D Geometry**: 28-segment lathe pin mesh, 16-segment closed flat-base convex pin lower collider mesh, 3-hole bowling ball hierarchy, torus ring mesh, lane quad & arrow meshes.
- **Procedural Textures**: `512 × 1024` multi-plank honey-oak wood texture (`8×` anisotropy) and `8 × 256` dual-red-stripe white pin texture.
- **SDF UI Sprite Cache**: Signed-distance-field renderer generating crisp anti-aliased rounded borders, 3D-lipped gradient buttons, radial vignettes, machine bays, center triangle emblem, 3D-shaded glossy Ball Shop spheres, and vector-style icons cached in `Dictionary<string, Sprite> SpriteCache`.

---

## 8. Event-Driven UI & Responsive Viewport Architecture

### 8.1 Pixel-Aligned Portrait Framing (`ViewportRect` Synchronization)
- `BowlingWorld.UpdateViewport()` computes `ViewportRect`:
  - **Mobile Portrait (`aspect <= 0.56`)**: Full screen `(0, 0, 1, 1)`, `CanvasScaler.matchWidthOrHeight = 0f` (locked to `430` reference width).
  - **Desktop / Landscape (`aspect > 0.56`)**: Centers a `430 / 890` (`0.483`) portrait strip flanked by `#040d15` bars, `CanvasScaler.matchWidthOrHeight = 1f` (locked to `900` reference height).
- `BowlingUI.SyncViewport()` anchors `SafeWrap` (with `RectMask2D`) directly to `ViewportRect`, ensuring 3D camera projections, UI hitboxes, and normalized swipe coordinates (`pxScale = 900f / wrapH`) remain pixel-locked across every display aspect ratio.

### 8.2 Screen & HUD Hierarchy (`BowlingUI`)
- **Home Screen (Midnight Petrol, Electric Cyan & Sunset Amber Theme)**:
  - **Top Header Bar**: Frosted petrol player pill (`Sam · PRO BOWLER`), gold-bordered coin pill, and circular top-right Settings gear button.
  - **Brand Emblem**: Cyan-bordered `PLAYZO CLUB` badge, bold 3D ivory/amber `BOWLING` wordmark, dual cyan/amber accent underline.
  - **Open 3D Window + Floating Ball Pill**: Unobstructed 3D maple stage + bottom-right equipped-ball switcher pill (`<Ball> >` → Shop).
  - **Frosted-Glass Command Dock**: Tappable config strip (`1v1 · <TIER>` / `<N> FRAMES`), split 3D hero CTA cards (pulsing amber-gold **PLAY SOLO** (`1v1 SOLO MATCH`) + turquoise-cyan **ONLINE** (`1v1 FRIENDS`)), and 2 wide horizontal utility cards (**Ball Shop** + **Daily Gift** with dynamic status text & coral `!` badge).
- **Gameplay HUD (`hudRoot`, active strictly when `CurrentScreen == ScreenId.None`)**: Pin-display machine header with symmetrical frosted-glass 1v1 identity plates (Player avatar, name, `LV N`, blue score bubble vs. Opponent avatar, name, `LV 2/5/9` in Solo or `ONLINE` in Online, red score bubble — zero visible `"Bot"` or `"Easy/Medium/Hard"` UI labels), centered Turn pill (`YOUR TURN` / `OPPONENT'S TURN`), centered competitive `MatchLeadPill` (`1v1 MATCH` / `TIED` / `YOU LEAD +N` / `OPPONENT +N`), animated pop-scale 2-frame left/right mini scorecards (blue vs. purple active frame), `SEE FULL SCORE` & `ITEMS` tabs, `LOW/GOOD/PERF` Power Bar + `POWER / SPIN` pill, Emoji FAB + picker, bottom Chat bar, animated Result Banner (`STRIKE!`, `DOUBLE STRIKE!`, `TURKEY!`, `FOUR BAGGER!`, `SPARE!`, `SPLIT SPARE!`, `MISS!`, `N PINS DOWN`), and Toast bar.
- **Immediate Destruction Safety (`ClearChildren`)**: Dynamic layouts (mini scorecards, modal sheets, Shop/Settings grids) immediately deactivate and detach children before `SafeDestroy()` so deferred end-of-frame `Destroy()` calls never produce duplicate layout entries.

---

## 9. Hybrid Real-WAV + Procedural DSP Audio Architecture

`BowlingAudio` implements a **19-`AudioSource` multi-bus mixer** combining **27 mastered PCM `.wav` files** (`Assets/Resources/Audio/`) with procedural 44.1 kHz synthesis and automatic fallback:

```mermaid
flowchart LR
    subgraph Sources["Audio Sources (Resources/Audio/*.wav + DSP)"]
        W1["17 CC0 Real Bowling WAVs<br/>(Ball Drop, Wood/Gutter Loops,<br/>Strike Crashes, Pin Knocks,<br/>Alley Ambience, Real Crowds, Fanfare)"]
        W2["10 Stadium-PA Voice WAVs<br/>(Strike, Double, Turkey, Spare,<br/>Gutter, Miss, Nice Shot, Win/Tie/Over)"]
        DSP["Procedural 44.1 kHz DSP<br/>(UI Clicks/Toggles, Coin Bell,<br/>Bumper/Cushion/Sweep/Rack,<br/>96 BPM Menu Lounge Loop + Fallbacks)"]
    end

    subgraph Buses["Multi-Bus Mixer (BowlingAudio)"]
        B_VOICE["Announcer Bus (1x, prio 64)<br/>PlayDelayed(0.14-0.36s)"]
        B_PIN["Pin Clack Pool (8x Stereo)<br/>panX + impulse vol/pitch + 18/48ms gate"]
        B_IMP["Impact/Surface Pool (4x Stereo)<br/>Pocket crash, Throw, Gutter, Bumpers"]
        B_ROLL["Dual Rolling Loops (2x Stereo)<br/>Wood <-> Gutter crossfade + speed pitch"]
        B_UI["UI & Stinger Buses (2x)"]
        B_CRD["Real Crowd Bus (1x)"]
        B_AMB["Context Loops (2x)<br/>Menu Lounge <-> Alley Ambience"]
    end

    subgraph Toggles["Independent Settings Buses"]
        T1["Sound FX (save.sound)"]
        T2["Music (!save.musicMuted)"]
        T3["Ambience (!save.ambienceMuted)"]
    end

    W2 --> B_VOICE
    W1 --> B_PIN & B_IMP & B_ROLL & B_CRD & B_AMB
    DSP --> B_UI & B_IMP & B_AMB
    T1 -.-> B_VOICE & B_PIN & B_IMP & B_ROLL & B_UI
    T2 -.-> B_AMB
    T3 -.-> B_CRD & B_AMB
```

- **Studio Mastering Pipeline**: All 17 CC0 recordings were decoded, onset-trimmed to eliminate dead lead-in silence (`4–15 ms` pre-roll), peak-normalized with cosine fade-outs, and loop-folded via equal-power `sin/cos` crossfades (`seam ≤ 0.025`). All 10 PA announcer voices were generated with Windows OneCore `Microsoft Mark` and mastered through a Python `numpy` broadcast chain (95 Hz HPF, 195 Hz chest boost, 2.75 kHz presence boost, soft-knee 3.2:1 compression, and bowling-hall early reflections).

---

## 10. Online Multiplayer & Binary Wire Protocol Architecture

### 10.1 Thrower-Authoritative Hybrid Architecture
Because PhysX floating-point integration is not bit-identical across CPU architectures and OS builds, Playzo Bowling avoids lockstep desyncs via a **turn-based, thrower-authoritative** model:
- The **active thrower** runs real 120 Hz PhysX locally, sends `Throw` at release, streams `Snapshot` at `20 Hz` in `LateUpdate()`, and emits a final authoritative `Snapshot` + `Result (knocked, fallenMask)` once settled.
- The **spectator** flips active non-swept pins and the ball to `isKinematic = true`, exponentially smooths transforms toward incoming snapshots (`k = 1 - exp(-22 * dt)`), drives the chase camera and spectator audio (rolling rumble, gutter drop, pocket crash, and tilt-triggered pin clacks), snaps to the final settled pose in `EndRemoteShot()`, restores dynamic rigid bodies on standing pins (`ApplyRemoteFinal`), and feeds `Result.knocked` into the identical `OnBotMatchShotComplete()` scoring pipeline.

### 10.2 Thread-Safe Transport & Relay Server
- **`server/server.js`**: Stateless in-memory `Map<code, { code, host, guest }>` room broker on `ws` (`maxPayload: 4096`, 15 s ping/pong heartbeat, unambiguous 4-letter alphabet excluding `I`/`O`). Routes JSON control frames (`create`, `join`, `leave`, `created`, `joined`, `peer_joined`, `peer_left`, `error`) and transparently relays opaque binary frames peer-to-peer.
- **`BowlingNetClient`**: Uses native `System.Net.WebSockets.ClientWebSocket` (zero third-party packages; compatible with Windows, macOS, Linux, Android, iOS IL2CPP). Serializes outbound frames with `SemaphoreSlim(1, 1)` and marshals inbound text/binary frames onto Unity's main thread via `ConcurrentQueue`.

### 10.3 Binary Wire Protocol (`BowlingNetMessages`)

| Msg ID | Enum | Payload Layout | Size | Purpose |
|---|---|---|---|---|
| `1` | `Hello` | `u8 type`, `u8 matchFrames (5\|10)`, `str name (<=20)` | Variable (~8–24 B) | Name & match-length handshake (Host's `matchFrames` wins) |
| `2` | `Throw` | `u8 type`, `f32 x0`, `f32 x1`, `f32 speed`, `f32 hook`, `bool bumpers` | `18 B` | Signals opponent shot start & ball initial positioning |
| `3` | `Snapshot` | `u8 type`, `bool ballVisible`, `ball (3×f32 pos + 4×f32 rot)`, `10 × pin (3×f32 pos + 4×f32 rot)` | `310 B` | `20 Hz` (`~6.2 KB/s`) live visual sync during shot |
| `4` | `Result` | `u8 type`, `u8 knocked (0..10)`, `u16 fallenMask (10 bits)` | `4 B` | Authoritative end-of-shot score & fallen pin bitmask |
| `5` | `Emoji` | `u8 type`, `u8 reactionIdx` | `2 B` | Live opponent emoji toast + reaction pop SFX |
| `6` | `Chat` | `u8 type`, `str text (<=120)` | Variable (<=123 B) | Live opponent chat toast + chat pop SFX |

---

## 11. Domain Data, Scoring Engine & Persistence Architecture

- **`SaveData` (`PlayerPrefs` key `pz_bowling_save_v1`, JSON via `JsonUtility`)**:
  - Persists `coins`, `stars[24]`, `ownedBalls`, `equippedBall`, `dailyGiftDate`, `guide`, `bumper`, `sound`, `musicMuted`, `ambienceMuted`, `matchFrames (5|10)`, `botDifficulty (0..2)`, `graphics (0..2)`, `playerName`, and `serverUrl`.
  - **Schema Migration Invariant**: Newly added audio flags use negative-sense defaults (`musicMuted = false`, `ambienceMuted = false`) because Unity's `JsonUtility` defaults missing JSON booleans to `false` — ensuring returning players automatically keep Music and Ambience enabled with zero migration boilerplate. `EnsureValid()` clamps/repairs corrupt or partial JSON on every load and save.
- **`BowlingScorer` (Pure Stateless Logic)**:
  - Computes running cumulative frame totals (`ComputeFrameTotals`) and per-shot display symbols (`X`, `/`, `-`, `1..9`, plus 3rd bonus cell in the final frame) identically for both 5-frame and 10-frame matches.
- **`BowlingCatalog` (Static Read-Only Config)**:
  - Defines the 10 Shop balls (`Classic` through `Champion`), 3 internal Solo AI profiles (`botDifficulty` `0/1/2`, exposed in Settings as Opponent tiers `Casual`, `Club`, `Pro` with transparent Solo opponent levels `LV 2`, `LV 5`, `LV 9`), and graphics quality labels.

---

## 12. Automated Verification & Editor Tooling Architecture

| Tool | Entry Points | What It Guarantees |
|---|---|---|
| [`PlayzoSceneBuilder.cs`](Assets/Editor/PlayzoSceneBuilder.cs) | Menu: `Playzo Bowling > Rebuild Scene & Settings` | Regenerates `PlayzoBowling.unity`, locks portrait orientation (`430×900`), and registers `Standard`, `Unlit/Color`, `Sprites/Default` in `m_AlwaysIncludedShaders` so builds never strip procedural materials |
| [`BowlingPhysicsTestRunner.cs`](Assets/Editor/BowlingPhysicsTestRunner.cs) | Menu: `Playzo Bowling > Run All 15 Physics Tests`<br/>CLI: `PlayzoBowling.Editor.BowlingPhysicsTestRunner.RunAllTestsCLI` (Exit `0` pass / `2` fail) | Runs **22 automated tests**: all 15 real-PhysX invariants (`Physics.Simulate(1/120f)` headless) plus 7 experience regression tests (curved backend hook bend, pocket/miss classification, USBC split detection, 300/150/final-frame scoring, highlight replay pose restore, progression/missions, and adaptive bot spare targeting) |
| [`BowlingAudioVerifier.cs`](Assets/Editor/BowlingAudioVerifier.cs) | Menu: `Playzo Bowling > Verify Audio Synthesis`<br/>CLI: `PlayzoBowling.Editor.BowlingAudioVerifier.VerifyAudioCLI` (Exit `0` pass / `3` fail) | Confirms `UsingRealBowlingAudio == true`, validates all **54 active clips** (30 real WAVs + procedural bank) for non-null buffers, valid sample rates, zero `NaN`/`Infinity`, safe peak headroom, non-silent RMS, seamless loop boundaries, and exception-free playback |
| [`BowlingPhysicsDebugger.cs`](Assets/Scripts/BowlingPhysicsDebugger.cs) | Runtime `F9` (`#if UNITY_EDITOR \|\| DEVELOPMENT_BUILD`) | Renders real-time ball/pin collider wireframes, velocity vectors, `ContactBuffer` points/normals/impulses, and per-pin state/tilt badges without ever shipping in release builds |

---

## 13. Key Trade-Offs, Failure Modes & Extension Blueprint

### Architectural Trade-Offs
| Decision | Benefit | Trade-Off & Mitigation |
|---|---|---|
| **Thrower-authoritative online physics** | Smooth local responsiveness, zero cross-platform PhysX desync, minimal server CPU (`$5/mo` VPS handles thousands of rooms) | Active thrower is trusted; fine for casual/friends play. For ranked or real-money wagering, move simulation to a headless Unity Linux server |
| **Pure-C# procedural scene & UI** | Zero broken prefab GUIDs, instant diffable code reviews, guaranteed shader/collider consistency | Designers cannot tweak layout visually in the Scene Hierarchy; mitigated by clean section-delimited layout builders and batchmode screenshot verification |
| **`System.Net.WebSockets` transport** | Zero third-party Unity packages, native IL2CPP support on mobile/desktop | Unsupported on WebGL browser builds; isolated cleanly inside `BowlingNetClient.cs` (121 lines) so swapping to `NativeWebSocket` touches only one file |

### Extension Blueprint
- **WebGL Support**: Replace `BowlingNetClient.cs` internals with a JS WebSocket bridge keeping the exact `ConnectAsync`, `SendBinary`, `SendText`, `Binary`, `Text`, and `Close` surface.
- **Ranked / Anti-Cheat Server**: Run `BowlingWorld` (`headless: true`) + `BowlingPhysics` inside a headless Linux Unity server receiving only `NetThrow` and broadcasting `Snapshot` + `Result` to both clients.
- **Reconnect & Rematch**: Add `Rematch` and `MatchStateSync` `NetMsgType` opcodes in `BowlingNetMessages.cs` plus a 20-second room grace timer in `server/server.js`.
- **New Cosmetics / Items / Modes**: Add balls to `BowlingCatalog.Balls`, wire future `Items` (`Curve boost`, `Second chance`) via `BowlingGameManager.ui.OnToggleItemInSheet`, or add custom alley themes by extending `BowlingWorld` materials/lighting profiles.
