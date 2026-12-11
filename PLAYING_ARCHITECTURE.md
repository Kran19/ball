# Playzo – Bowling: Playing Architecture Specification

> **Scope:** Deep technical reference for everything that happens **while playing a match** — from pressing **PLAY SOLO** or **ONLINE** through touch/mouse swipe aiming, 120 Hz lane/pin simulation, chase camera, real audio & PA announcer timing, official 5-/10-frame scoring, Bot AI & Online spectator turns, pinsetter transitions, interruptions, and match rewards.  
> **Companion Documents:** [`ARCHITECTURE.md`](ARCHITECTURE.md) (Full System Architecture) · [`DOCUMENTATION.md`](DOCUMENTATION.md) (End-to-End Game Manual)

---

## Table of Contents
1. [Match Entry & Shared Playing Pipeline](#1-match-entry--shared-playing-pipeline)
2. [End-to-End 8-Phase Shot Lifecycle](#2-end-to-end-8-phase-shot-lifecycle)
3. [Phase 1: Turn Setup & Readiness](#3-phase-1-turn-setup--readiness)
4. [Phase 2: Touch & Mouse Swipe Gesture Pipeline](#4-phase-2-touch--mouse-swipe-gesture-pipeline)
5. [Phase 3: Ball Launch, Oil/Dry Hook, Bumpers & Gutters](#5-phase-3-ball-launch-oildry-hook-bumpers--gutters)
6. [Phase 4: Real PhysX Pin Impacts, Chain Reactions & Live Feedback](#6-phase-4-real-physx-pin-impacts-chain-reactions--live-feedback)
7. [Phase 5: Ball Completion, Physics Settling & Deterministic Pin Counting](#7-phase-5-ball-completion-physics-settling--deterministic-pin-counting)
8. [Phase 6: Scoring Rules, Strike Streaks, Audio/Voice & Result Banners](#8-phase-6-scoring-rules-strike-streaks-audiovoice--result-banners)
9. [Phase 7: Pinsetter Transitions (Sweep vs. Rack) & Turn/Frame Handoff](#9-phase-7-pinsetter-transitions-sweep-vs-rack--turnframe-handoff)
10. [Phase 8: Match Completion, Rewards & Persistence](#10-phase-8-match-completion-rewards--persistence)
11. [Opponent Playing Architectures: Bot AI vs. Online Spectator](#11-opponent-playing-architectures-bot-ai-vs-online-spectator)
12. [In-Match Interruptions, Items & Social HUD](#12-in-match-interruptions-items--social-hud)
13. [Gameplay Tuning Reference Table](#13-gameplay-tuning-reference-table)

---

## 1. Match Entry & Shared Playing Pipeline

Both playable modes (**Solo vs. Bot** and **Online 1v1**) execute through the **same unified gameplay pipeline** in `BowlingGameManager`:

| Match Entry | Trigger | Mode Flags | Turn Order (`firstMover`) | Opponent Driver (`currentTurn == 1`) |
|---|---|---|---|---|
| **Play Solo** | Home → **PLAY SOLO** → `RestartBotMatch(true)` | `isOnline = false` | `firstMover = 0` (Local player throws first each frame) | Internal **`BowlingAdaptiveBot`** presented cleanly as 1v1 **`Opponent`** (`LV 2` / `LV 5` / `LV 9` for `Casual` / `Club` / `Pro` tiers — never labeled `"Bot"` or misrepresented as online) |
| **Play Online (Host)** | Home → **ONLINE** → Create Room → Handshake → `StartOnlineMatch()` | `isOnline = true` | `firstMover = 0` (Host throws first each frame; Host's `matchFrames` wins) | **Remote Guest** (`BowlingOnline` 20 Hz spectator stream) |
| **Play Online (Guest)** | Home → **ONLINE** → Join Room → Handshake → `StartOnlineMatch()` | `isOnline = true` | `firstMover = 1` (Guest begins spectating Host's Frame 1) | **Remote Host** (`BowlingOnline` 20 Hz spectator stream) |

### What Happens on Match Start
1. `CancelPendingWork()` increments `generation++`, stops any lingering coroutines, cancels any active roll, and resets drag flags.
2. `NavigateTo(ScreenId.None)` hides Home/menu overlays, deactivates `HomeShowcaseScene`, activates `AlleyScene` and `hudRoot`, and switches `BowlingAudio` from `AudioContextMode.Menu` (lounge music) to `AudioContextMode.Alley` (real 10 s bowling alley room ambience).
3. Match state resets cleanly: `currentFrame = 1`, `currentShot = 1`, `isFreshRack = true`, `strikeStreak = [0, 0]`, `rolls` and `frameRolls` cleared.
4. `world.RackPins()` places all 10 dynamic pins at exact USBC `2.0×` home coordinates (`Sleeping`, `CountedThisFrame = false`), `world.ShowBall(0f)` places the kinematic ball on the approach (`z = -3.7 m`), and `RefreshBotHud()` populates both mini scorecards.

---

## 2. End-to-End 8-Phase Shot Lifecycle

Every single throw — whether local player, Bot AI, or Online opponent — passes through eight deterministic phases:

```mermaid
sequenceDiagram
    participant P as Player / Bot / Online
    participant GM as BowlingGameManager
    participant PH as BowlingPhysics (120 Hz)
    participant W as BowlingWorld (PhysX)
    participant A as BowlingAudio
    participant UI as BowlingUI

    Note over GM,UI: Phase 1 & 2 - Turn Setup & Aim Gesture
    GM->>W: ShowBall(x0) & GuideObject active
    P->>GM: Slide ballX [-0.96, +0.96] -> Lock (>28px) -> Swipe Up (>=40px)
    GM->>A: PlaySlideTick / PlayAimLock -> PlayThrow(power01, x0)

    Note over GM,W: Phase 3 - Launch & Lane Travel (120 Hz FixedUpdate)
    GM->>PH: StartRoll(x0, targetX, speed, hookSpin, bumpers, OnBotMatchShotComplete)
    PH->>W: SetBumpersActive() & Ball.Launch(x0, v0, hookSpin)
    loop Every 1/120s until BallDone
        PH->>W: Ball.StepLaneForces(dt) [Oil z<6m / Dry z>=6m / Gutter drop]
        PH->>A: UpdateRolling(speedNorm, inGutter, ballX) + PlayGutterDrop()
        PH->>W: UpdateCamera() [Smoothstep chase cam + shake]
    end

    Note over W,A: Phase 4 - Real PhysX Collisions
    W-->>PH: Physics.ContactEvent -> Ball-Pin / Pin-Pin / Static Surface
    PH->>A: PlayImpact(impulse, panX) / PlayClack(impulse, panX, pinIdx) / PlaySurfaceHit()

    Note over PH,W: Phase 5 - Settle Gate & Deterministic Count
    loop Until all non-pit pins quiet >= 0.45s (or 4.5s cap)
        PH->>W: Pin.UpdateLiveMotionState() & Pin.IsSettled()
    end
    PH->>W: Pin.FinalizeShotAndCheckNewlyFallen() [tilt >= 35 deg OR out-of-deck]
    PH-->>GM: OnBotMatchShotComplete(newlyFallenCount)

    Note over GM,UI: Phase 6 - Scoring, Streaks, PA Voice & Banner
    GM->>GM: Update BowlingScorer + strikeStreak[p]
    GM->>A: PlayStrike(streak) / PlaySpare() / PlayMiss(gutter) / PlayPartialScore()
    GM->>UI: RefreshBotHud() & ShowBanner(..., 1.8s)

    Note over GM,W: Phase 7 & 8 - Pinsetter Transition (1.8s later) -> Next Shot / Match End
    alt Frame Not Done
        GM->>W: cleared ? RackPins() : SweepFallenPins()
        GM->>A: PlayRackReset() / PlayPinSweep()
    else Frame Done & currentFrame <= nf
        GM->>W: RackPins() & PlayRackReset()
        GM->>GM: Advance frame after secondMover; flip currentTurn
    else currentFrame > nf
        GM->>A: PlayWin() / PlayTie() / PlayLose()
        GM->>UI: ShowBotMatchEndSheet(coins, stars, fullScore)
    end
```

---

## 3. Phase 1: Turn Setup & Readiness

`StartNextBotMatchShot()` determines who controls the lane for the current shot:

1. **Online Opponent (`isOnline && currentTurn == 1`)**: Locks local input (`isBusy = true`), shows the centered purple **`OPPONENT'S TURN`** pill (while displaying the actual remote player's name and cyan `ONLINE` tag in the top-right 1v1 plate), and awaits or consumes `pendingRemoteThrow`.
2. **Local Player (`currentTurn == 0`)**:
   - Resets `ballX = 0f`, places the kinematic ball on the approach (`world.ShowBall(0f)`), and unlocks input (`isBusy = false`).
   - If `currentShot > 1`, flashes `"FRAME X - SHOT Y"` (`1.3 s`).
   - Activates the translucent gold **Aim Guide** ribbon whenever `save.guide == true` (or dynamically during active aim lock).
3. **Bot AI (`!isOnline && currentTurn == 1`)**:
   - Places the ball at a random approach start `ballX ∈ [-0.45, +0.45]`, waits `0.9 s` via `RunDelayed` (guarded by `generation`), computes aim/speed/hook from `BowlingCatalog.BotProfiles[save.botDifficulty]`, plays `PlayThrow()`, and calls `physics.StartRoll()`.

---

## 4. Phase 2: Touch & Mouse Swipe Gesture Pipeline

Implemented in `BowlingGameManager.HandleLaneInput()` with unified support for **mobile multi-touch** (`Input.touches` locked by `activeFingerId`) and **desktop mouse** (`Input.GetMouseButton*`).

### 4.1 Input Eligibility Guards
A drag begins (`TryBeginDrag`) only if **all** conditions pass:
- `ui.CurrentScreen == ScreenId.None` (active gameplay)
- `!ui.IsSheetOpen` and `!ui.IsChatFocused`
- `currentTurn == 0` and `!isBusy` and `!physics.IsRolling`
- `EventSystem.current.RaycastAll(ped)` hits `0` interactive UI elements
- Pointer start falls inside the **bottom 45%** of the portrait `ViewportRect` (`0 <= normX <= 1`, `0 <= normYFromBottom <= 0.45`)

### 4.2 Three-Stage Gesture Math (Resolution-Normalized to `900 px` Virtual Height)
All drag thresholds scale by `pxScale = 900f / wrapH` so swipe sensitivity is identical across small phones, tall phones, and desktop windows:

```mermaid
flowchart LR
    DOWN["Pointer Down<br/>(Bottom 45% zone)"] --> SLIDE["Stage A: Position (!aimLocked)<br/>ballX = Clamp(startX + dx/wrapW * 2.6, -0.96, +0.96)<br/>PlaySlideTick every 0.22m"]
    SLIDE -- "dyCss > 28 virtual px" --> LOCK["Aim Lock!<br/>lockPos = screenPos<br/>PlayAimLock()"]
    LOCK --> AIM["Stage B: Aim & Spin (aimLocked)<br/>ang = (x - lockX)/wrapW * 1.6<br/>targetX = Clamp(ballX + ang * 1.2, -1.6, +1.6)<br/>power01 = Clamp01(dyCss / 260)<br/>Live Power Meter + Gold Aim Guide"]
    AIM -- "Pointer Up (distCss >= 40px)" --> THROW["Stage C: Launch!<br/>power01 = Clamp(totalUpCss / 260, 0.12, 1.0)<br/>launchSpeed = Lerp(5.2, 15.5, power01)<br/>hookSpin = ComputeHook(wrapW) * 2.0"]
    AIM -- "Pointer Up (distCss < 40px)" --> CANCEL["Cancel cleanly<br/>(Ball stays ready)"]
```

- **Curved-Swipe Hook Detection (`ComputeHook`)**: Records every pointer `X` sample after aim lock into `dragSamplesX`. If more than 3 samples exist, measures the bow (midpoint deviation from chord):
  $$\text{hook} = \text{Clamp}\!\left(\frac{x_{\text{mid}} - \tfrac{1}{2}(x_{\text{first}} + x_{\text{last}})}{\text{wrapW}} \times 4,\; -0.45,\; +0.45\right)$$
  - Visual HUD feedback displays `SPIN <<` (`hook < -0.05`), `SPIN -`, or `SPIN >>` (`hook > +0.05`).
  - Final spin passed to PhysX is `hookSpin = hook * 2.0f` (`[-0.90, +0.90]`).

---

## 5. Phase 3: Ball Launch, Oil/Dry Hook, Bumpers & Gutters

### 5.1 Initial Velocity & Zero-Slip Roll (`BowlingBallBody.Launch`)
1. `BowlingPhysics.StartRoll` computes the unit launch direction from `(x0, 0, -3.7)` toward `(targetX, 0, 11.0)` and multiplies by `launchSpeed` (`5.2–15.5 m/s`, hard-clamped `[1.0, 24.0]`).
2. `BowlingBallBody.Launch` sets `Body.isKinematic = false`, applies `linearVelocity = v0`, and sets pure-rolling angular velocity plus side hook spin:
   $$\vec{\omega}_0 = \left(\frac{v_{0z}}{R},\; 0,\; -\frac{v_{0x}}{R} - 10 \cdot \text{hookSpin}\right), \quad R = 0.216\text{ m}$$
   When `hookSpin == 0`, the bottom contact patch has zero slip and rolls dead-straight down the lane.

### 5.2 Oil-to-Dry Lane Hook & Gutter Detection (`StepLaneForces` @ 120 Hz)
Every `FixedUpdate` tick (`0.00833 s`) while `!BallDone`:
- **Gutter Drop Detection**: The lane surface spans `x ∈ [-1.05, +1.05]` (`y = 0`). The recessed gutter trough floor sits at `y = -0.22 m` (deeper than `BallRadius = 0.216 m`). Once `|x| > 1.07 m && y < 0.196 m`:
  - `EnteredGutter = true`, `ActiveHookSpin = 0f` (hook ends immediately).
  - `BowlingPhysics.StepFixed()` detects the `false → true` transition once per shot and fires `audio.PlayGutterDrop(ballX)`.
  - Because the gutter floor is deeper than the ball radius, a gutter ball is **physically trapped** in the trough and can never climb back onto the deck or clip corner pins 7/10.
- **Physical Bumpers**: When `save.bumper == true` on local player's turn (or `t.bumpers` online), `world.SetBumpersActive(true)` activates two real `BoxCollider` rails (`x = ±1.08 m`, `bounciness = 0.48`) before launch and deactivates them automatically on `CompleteSettledShot()` / `CancelRoll()`.
- **Two-Zone Oil/Dry Hook Curve**: While on wood (`!EnteredGutter && !EnteredPit && z < 10.8 m && y >= 0.15 m && v_z > 1.0 m/s`):
  - **Oiled Front Lane (`z < 6.0 m`)**: Low lateral grip (`laneGrip = 3.0`), slow spin burn (`exp(-0.10 * dt)`).
  - **Dry Backend (`z >= 6.0 m`)**: High lateral hook break (`laneGrip = 22.0`), faster spin conversion (`exp(-0.45 * dt)`).
  - Applies real continuous force `Body.AddForce(new Vector3(ActiveHookSpin * laneGrip, 0, 0), ForceMode.Force)`.

### 5.3 Chase Camera & Live Rolling Audio (`BowlingPhysics.UpdateVisuals`)
- **Chase Camera**: Normalized lane progress `p = Clamp01((z + 3.7) / 17.7)` drives `targetFollow = Clamp01((p - 0.04) / 0.72)`, smoothed rapidly forward (`rate = 8/s`) and gently back (`rate = 2.2/s`) through cubic smoothstep `s = cf²(3 - 2cf)`:
  - Camera position glides from `(0, 2.3, -6.9)` → `(cx, 1.5, +3.3)` with `cx = Clamp(ballX * 0.45, -0.75, 0.75) * s`, plus exponentially decaying impact shake (`exp(-7 * dt)`).
  - Look target advances from `(0, 0.2, 5.0)` → `(cx * 0.3, 0.3, 11.5)` directly into the pin deck.
- **Dual-Surface Rolling Audio**: Calls `audio.UpdateRolling(speedNorm, active, inGutter, ballX, dt)` every render frame:
  - Smoothly crossfades between `real_ball_roll_loop.wav` (wood lane, volume `0.18–0.76`, pitch `0.82×–1.18×`) and `real_gutter_roll_loop.wav` (gutter trough, volume `0.20–0.68`, pitch `0.88×–1.15×`), stereo-panned to `ballX`.

---

## 6. Phase 4: Real PhysX Pin Impacts, Chain Reactions & Live Feedback

### 6.1 Standard 10-Pin Triangular Rack Layout
All 10 pins spawn in an equilateral triangle (`PinSpacingX = 0.60 m`, `PinSpacingZ = 0.5196152 m`, minimum belly-to-belly clearance `0.358 m` — zero initial overlap):

```text
         (7)      (8)      (9)      (10)     Row 3: z = 12.559 m, x = -0.90, -0.30, +0.30, +0.90
             (4)      (5)      (6)           Row 2: z = 12.039 m, x = -0.60,  0.00, +0.60
                 (2)      (3)                Row 1: z = 11.520 m, x = -0.30, +0.30
                     (1)                     Row 0: z = 11.000 m, x =  0.00 (Head Pin)
```

### 6.2 Real-Time Contact Dispatch (`BowlingWorld.HandlePhysicsContacts`)
Every PhysX step invokes `Physics.ContactEvent` with exact `ContactPairHeader` and `ContactPairPoint` impulse data:

| Contact Type | Condition | Telemetry Recorded | Audio & Visual Reaction |
|---|---|---|---|
| **Ball → Pin (First strong hit)** | `impulse >= 0.6 N·s` and `!ImpactPlayed` | `hitPin.RecordBallContact(J)`, `Ball.RecordPinContact(J)`, `ContactBuffer.Add(...)` | `audio.PlayImpact(J, panX)` (real CC0 strike crash WAV) + strong camera shake (`0.02–0.12`) |
| **Ball → Pin (Secondary hits)** | `impulse >= 0.3 N·s` | Same as above | `audio.PlayClack(J, panX, pinIdx)` (real single maple pin knock WAV, 8-voice pool) + micro-shake (`0.01–0.05`) |
| **Pin → Pin (Chain reaction)** | `pinA != pinB`, `impulse >= 0.30 N·s` | `pinA/B.RecordPinContact(otherIdx, J)`, `ContactBuffer.Add(...)` | `audio.PlayClack(J, pinX, pinIdx)` (stereo-panned by pin X, gated `18 ms` global / `48 ms` per pin) |
| **Ball / Pin → Static Surface** | `isCollisionEnter`, classified by collider name | Surface kind (`Bumper`, `BackCushion`, `Kickback`, `GutterWall`, `GutterFloor`, `LaneFloor`, `Obstacle`) | `audio.PlaySurfaceHit(surface, J, x)` (rubber bumper boing, padded curtain thud, hardwood knock, or pin floor bounce) |

- **No Ghost Knockdowns**: A pin **never** receives artificial forces. If the ball passes between two pins or drops into a gutter, `TotalBallPinContacts == 0` and all untouched pins remain asleep and standing.

---

## 7. Phase 5: Ball Completion, Physics Settling & Deterministic Pin Counting

Pin counting is strictly forbidden until the **entire physical simulation finishes and settles**:

1. **Ball Completion Gate (`activeRoll.BallDone`)** triggers when any of three conditions holds:
   - **Pit Entry**: `ball.EnteredPit || bp.z > 14.15 m || bp.y < -0.25 m` (hides and stops the ball cleanly).
   - **Stalled on Lane**: `speed < 0.15 m/s` continuously for `0.65 s`.
   - **Safety Timeout**: `Elapsed >= 9.0 s`.
2. **Pin Settle Gate (`QuietElapsed`)**:
   - After `BallDone`, every active non-swept pin not already deep in the pit (`y < -0.25 m || z > 14.4 m`) is checked each fixed step:
     `pin.IsSettled() == (Body.IsSleeping() || (linSpeed < 0.08 m/s && angSpeed < 0.25 rad/s))`
   - Once **all** active pins remain settled continuously for **`0.45 s`** (or `PostBallElapsed >= 4.5 s` safety cap), `CompleteSettledShot()` fires.
3. **Deterministic Final Count (`FinalizeShotAndCheckNewlyFallen`)**:
   - Runs **once per pin** after settle:
     - Skips pins with `State == Swept` or `CountedThisFrame == true` (zero double-counting).
     - Marks `State = Fallen` and `CountedThisFrame = true` iff:
       - `CurrentTiltDegrees >= 35°` **OR**
       - Out of playable deck bounds (`y < -0.05 m`, `|x| > 1.08 m`, `z > 14.05 m`, or `z < 9.50 m`).
     - Otherwise preserves `State = Standing` (a pin grazed lightly that wobbles and recovers upright is **never** falsely counted!).
   - Disables bumpers, hides the ball, records `LastShotFallenIndices`, and invokes `OnBotMatchShotComplete(knocked)`.

---

## 8. Phase 6: Scoring Rules, Strike Streaks, Audio/Voice & Result Banners

`OnBotMatchShotComplete(int knocked)` runs identically for Player, Bot, and Online shots:

### 8.1 Shot Outcome Classification, Audio & Banner Matrix
Let `left = world.CountStandingPins()`, `cleared = (left == 0)`, `isStrike = (cleared && knocked == 10 && isFreshRack)`, `isSpare = (cleared && !isStrike)`, and `wasGutter = (world.Ball.EnteredGutter && !(isOnline && p == 1))`.

| Outcome | Condition | Banner Headline & Color | Subtitle | Audio & PA Announcer Voice |
|---|---|---|---|---|
| **Turkey (3+ Strikes)** | `isStrike && strikeStreak[p] >= 3` | **`TURKEY!`** (Gold) | `N strikes in a row!` | `real_crowd_strike` + subtle fanfare + **`voice_turkey.wav`** (*"Turkey! Three in a row!"*) |
| **Double Strike** | `isStrike && strikeStreak[p] == 2` | **`DOUBLE STRIKE!`** (Gold) | `All 10 pins down!` | `real_crowd_strike` + subtle fanfare + **`voice_double.wav`** (*"Double strike!"*) |
| **Strike** | `isStrike && strikeStreak[p] == 1` | **`STRIKE!`** (Gold) | `All 10 pins down!` | `real_crowd_strike` + subtle fanfare + **`voice_strike.wav`** (*"Strike!"*) |
| **Spare** | `isSpare` | **`SPARE!`** (Gold) | `You cleared the remaining pins` | `real_crowd_spare` + subtle chime + **`voice_spare.wav`** (*"Spare!"*) |
| **Gutter Miss** | `knocked == 0 && wasGutter` | **`MISS!`** (`#ff5a5a` Red) | `Gutter ball` | `real_crowd_aww` + **`voice_gutter.wav`** (*"Gutter ball!"*) |
| **Lane Miss** | `knocked == 0 && !wasGutter` | **`MISS!`** (`#ff5a5a` Red) | `No pins knocked down` | `real_crowd_aww` + **`voice_miss.wav`** (*"Miss!"*) |
| **Great Partial (8–9)** | `knocked >= 8 && !cleared` | **`N PINS DOWN`** (White) | `L pin(s) left` | `real_crowd_applause` + **`voice_nice_shot.wav`** (local player) |
| **Partial (1–7)** | `1 <= knocked <= 7` | **`N PIN(S) DOWN`** (White) | `L pin(s) left` | `real_crowd_applause` (if `7`) + pitch-scaled marimba tally chime |

### 8.2 Official 5- and 10-Frame Bonus Scoring (`BowlingScorer`)
- **Frames `1 .. N-1`**:
  - Frame ends (`frameDone`) when `curFr[0] == 10` (Strike) or `curFr.Count == 2`.
  - Strike scores `10 + next 2 rolls` (blank until both bonus rolls exist); Spare scores `10 + next 1 roll` (blank until next roll exists).
  - A gutter `0` followed by `10` on Shot 2 renders as `- /` (Spare, never Strike), because `isFreshRack` becomes `false` after Shot 1.
- **Final Frame (`Frame N`, 5th or 10th)**:
  - Awards a **3rd bonus ball** if Shot 1 is a Strike (`10`) or Shot 1 + Shot 2 is a Spare (`10`).
  - `frameDone` triggers at `curFr.Count == 3`, or at `curFr.Count == 2` if open (`curFr[0] < 10 && curFr[0] + curFr[1] < 10`).
  - Whenever `cleared == true` mid-final-frame, `isFreshRack = true` and all 10 pins re-rack immediately for the bonus ball(s).

---

## 9. Phase 7: Pinsetter Transitions (Sweep vs. Rack) & Turn/Frame Handoff

After the `1.8 s` result banner display (`RunDelayed(1.8f, ...)`):

```mermaid
flowchart TD
    B["1.8s Result Banner Complete"] --> Q1{"frameDone?"}
    Q1 -- "No (same player continues)" --> Q2{"All 10 pins cleared?"}
    Q2 -- "Yes (Final-frame bonus)" --> R1["world.RackPins()<br/>audioSys.PlayRackReset()"]
    Q2 -- "No (Pins still standing)" --> S1["world.SweepFallenPins()<br/>audioSys.PlayPinSweep()"]
    R1 --> NEXT["StartNextBotMatchShot()"]
    S1 --> NEXT

    Q1 -- "Yes (frame complete)" --> R2["currentShot = 1<br/>world.RackPins()"]
    R2 --> ADV{"p == 1 - firstMover?<br/>(2nd mover finished)"}
    ADV -- "Yes" --> INC["currentFrame++"]
    ADV -- "No" --> FLIP["currentTurn = 1 - p"]
    INC --> FLIP
    FLIP --> Q3{"currentFrame > nf?"}
    Q3 -- "Yes" --> END["EndBotMatch()"]
    Q3 -- "No" --> R3["audioSys.PlayRackReset()<br/>RefreshBotHud() -> Turn Banner -> StartNextBotMatchShot()"]
```

- **Standing Pin Position Preservation**: During `SweepFallenPins()`, fallen pins become `Swept` (inactive), while every standing pin calls `PreserveStandingPoseForNextShot()` — keeping its exact settled deck `(x, z)` position from Shot 1 (zero snapping back to home coordinates, zero velocity carryover, re-sleeping cleanly).

---

## 10. Phase 8: Match Completion, Rewards & Persistence

When `currentFrame > ActiveMatchFrames`, `EndBotMatch()` computes final totals `a = total(0)` (Local) and `b = total(1)` (Opponent):

| Result | Stars Awarded | Coin Bonus Formula | Audio & PA Voice |
|---|---|---|---|
| **Win (`a > b`)** | `⭐⭐⭐` (3) | `Round(a × 0.5) + 50` | `real_fanfare_win.wav` + `real_crowd_strike.wav` + **`voice_you_win.wav`** |
| **Tie (`a == b`)** | `⭐⭐` (2) | `Round(a × 0.5) + 20` | `real_crowd_applause.wav` + chime + **`voice_tie.wav`** |
| **Loss (`a < b`)** | `⭐` (1) | `Round(a × 0.5) + 0` | Warm cadence + **`voice_game_over.wav`** |

- Coins immediately persist via `save.Save()` (`PlayerPrefs` key `pz_bowling_save_v1`) and display on the Match End sheet alongside the complete 5- or 10-frame scorecard.

---

## 11. Opponent Playing Architectures: Bot AI vs. Online Spectator

### 11.1 Solo 1v1 Opponent Presentation & Internal AI Planner (`SoloOpponentTurnRoutine` + `BowlingAdaptiveBot`)
Player-facing UI never displays `"Bot"` or `"Easy / Medium / Hard"` labels on gameplay screens. Instead, Solo mode presents a polished 1v1 match against **`Opponent`** (`LV 2`, `LV 5`, or `LV 9` matching Settings `Opponent tier`: `Casual`, `Club`, `Pro`, while Online mode clearly shows the actual remote player name + `ONLINE` tag):

| Internal Tier (`botDifficulty`) | Settings Label | Displayed Solo Level | Gutter Chance | Aim Error (`±m`) | Hook Range | Spare Intelligence |
|---|---|---|---|---|---|---|
| `0` | **Casual** | `LV 2` | `18%` | `±0.40 m` | `±0.45 × 1.6` | Scans standing pins for live target X; adaptive fairness scales error gently if leading |
| `1` *(default)* | **Club** | `LV 5` | `10%` | `±0.22 m` | `±0.30 × 1.6` | Same live standing-pin targeting with tighter spread and light adaptive balancing |
| `2` | **Pro** | `LV 9` | `3%` | `±0.10 m` | `±0.20 × 1.6` | High-accuracy pocket & spare targeting |

**Human-Like Turn Choreography (`SoloOpponentTurnRoutine`)**:
1. Displays the centered purple **`OPPONENT'S TURN`** pill and opponent's coral-pink approach positioning ring (`world.SetPositionRingStyle(true)`).
2. Chooses a believable approach board (`±0.10–0.36 m` pocket line on fresh racks; cross-alley offset opposite remaining pins on spares).
3. Smoothly slides and rolls the ball laterally across the approach boards over `0.48–0.66 s` (`world.ShowBall(curX, dx)` + subtle `PlaySlideTick` + `BowlingShotStage.Position` camera tracking), pauses `0.24–0.36 s` to line up the arrows, then launches through the exact same `physics.StartRoll()` 120 Hz PhysX pipeline.
4. On strikes, spares, and misses, triggers a delayed natural reaction toast (`"Opponent reacted: Fire!"` / `"Clap!"` / `"Whoa!"` + soft emoji pop) while score bubbles and purple-highlighted opponent mini scorecards pop smoothly into place.

### 11.2 Online Opponent Spectator Loop (`RemoteShotRoutine`)
When playing online (`isOnline == true`):
1. **Active Thrower (`currentTurn == 0`)**:
   - Sends `NetThrow` right before `physics.StartRoll()`.
   - Streams `310-byte` `Snapshot` frames (`ballVisible`, ball pose, 10 pin poses) at `20 Hz` in `BowlingOnline.LateUpdate()`.
   - At top of `OnBotMatchShotComplete(knocked)` (strictly **before** `SweepFallenPins()`), builds the 10-bit `fallenMask` from `Pins[i].State == Fallen` and sends one final authoritative `Snapshot` + `NetResult(knocked, fallenMask)`.
2. **Spectator (`currentTurn == 1`)**:
   - On `NetThrow`, `RemoteShotRoutine` smoothly glides the ball into the remote player's release board `t.x0` (`0.22 s`, coral-pink approach ring), plays `audioSys.PlayThrow(remPower01, t.x0)`, and calls `online.BeginRemoteShot()` (switches active non-swept pins + ball to `isKinematic = true`).
   - Each frame during `RemoteShotActive`, `ApplySmoothedSnapshot()` interpolates transforms toward the latest snapshot (`k = 1 - exp(-22 * dt)`), drives `physics.UpdateVisuals(dt, remoteSpectating: true)` (chase camera + rolling rumble), triggers `PlayGutterDrop()` if ball drops off lane edge, `PlayImpact()` on deck arrival, and stereo `PlayClack()` as individual pins tilt past `11°`.
   - Upon `NetResult`, waits `0.20 s` for final interpolation, calls `online.EndRemoteShot()` (snaps active pins to exact final poses, restores dynamic rigid bodies, calls `pin.ApplyRemoteFinal(fallen)` preserving standing pin positions), and runs `OnBotMatchShotComplete(remoteKnocked)` so both clients stay 100% score- and rack-synchronized.

---

## 12. In-Match Interruptions, Items & Social HUD

- **Pause (`Back` / `3-Dots` / `Esc`)**: Opens Pause sheet (`Resume`, `Restart` [Solo only], `Back to home` / `Leave match`).
- **Mid-Shot Restart / Quit / Disconnect Safety (`CancelPendingWork`)**:
  - Increments `generation++` and invokes `StopAllCoroutines()`.
  - Calls `physics.CancelRoll()` (stops ball, disables bumpers, fades rolling rumble to `0`).
  - Stops local online streaming or cancels kinematic remote spectator lock.
  - Resets `isDragging`, `aimLocked`, `isBusy`, and hides aim feedback.
  - Every `RunDelayed` / `RemoteShotRoutine` checks `expectedGen == generation`, making stale callbacks mathematically impossible.
  - If an online peer drops mid-match (`OnPeerLeft`), cancels work, restores Solo `"Opponent"` identity, toasts `"<OppName> left - you win!"`, and returns cleanly to Home.
- **Live `ITEMS` & `SEE FULL SCORE`**:
  - `SEE FULL SCORE` renders the live 5- or 10-frame scorecard table without interrupting match state.
  - `ITEMS` toggles `Guide line` (takes effect immediately) and `Bumpers` (takes effect on next local shot) with dedicated `PlayToggle(bool)` chimes and immediate `save.Save()`.
- **Social HUD**: Emoji FAB (`Clap!`, `Haha!`, `Whoa!`, `Fire!`) and Chat bar (`Say hello...`) trigger `PlayEmoji()` / `PlayChat()` locally and transmit binary `Emoji` / `Chat` packets to the peer in Online matches.

---

## 13. Gameplay Tuning Reference Table

| Gameplay Feel Parameter | Current Value | Where to Tune |
|---|---|---|
| Swipe Aim-Lock Threshold | `28` virtual px (`900 px` ref) | `BowlingGameManager.UpdateDrag` |
| Minimum Throw Release Swipe | `40` virtual px | `BowlingGameManager.EndDrag` |
| Ball Lateral Slide Bounds | `[-0.96 m, +0.96 m]` | `BowlingGameManager.UpdateDrag` |
| Player Launch Speed Range | `5.2 – 15.5 m/s` | `BowlingGameManager.EndDrag` |
| Max Hook Curvature & Spin Gain | `±0.45` × `2.0` (`±0.90`) | `BowlingGameManager.ComputeHook` / `EndDrag` |
| Oil Zone Cutoff & Grip (Front / Dry) | `z < 6.0 m`: `3.0` · `z >= 6.0 m`: `22.0` | `BowlingBallBody.StepLaneForces` |
| Pin Tip Stability (CoM / Base) | `CoM Y = 0.280 m`, `Base R = 0.0638 m` (`12.8°`) | `BowlingPhysicsConfig` |
| Fallen Tilt & Quiet Settle Gate | `>= 35°` tilt · `0.45 s` quiet (`4.5 s` cap) | `BowlingPhysicsConfig` |
| Pin-to-Pin Clack Audio Gate | `18 ms` global · `48 ms` per-pin · `>= 0.30 N·s` | `BowlingAudio.PlayClack` / `BowlingPhysics` |
| PA Announcer Delay After Result | `0.14 – 0.36 s` (`PlayDelayed`) | `BowlingAudio.PlayStrike/Spare/Miss/Win` |
| Result Banner Duration | `1.8 s` | `BowlingGameManager.OnBotMatchShotComplete` |
| Bot Think Delay | `0.9 s` | `BowlingGameManager.StartNextBotMatchShot` |

> **Verification Reminder:** After adjusting any physics, aiming, or rack constant above, run **`Playzo Bowling > Run All 15 Physics Tests`** (`BowlingPhysicsTestRunner`) to confirm all **22/22** physics and experience regression tests still pass.

---

## 14. Premium Gameplay Experience Layer (`BowlingExperienceSystems.cs`)

Built strictly on top of the 120 Hz PhysX core without altering physical collision determinism or online authority:

- **Curved Trajectory Prediction & Approach Positioning Ring**: 20-segment `LineRenderer` mirrors exact oiled (`z < 6 m`, `grip = 3.0`) and dry (`z >= 6 m`, `grip = 22.0`) hook acceleration in real time, paired with a glowing cyan approach ring, subtle lateral ball roll, and `LOW / GOOD / PERFECT` vertical power meter zones.
- **Skill-Based Shot Feedback & USBC Split Detection (`BowlingShotFeedback`)**: Classifies every settled throw (`PerfectPocket`, `GoodPocket`, `LightHit`, `PoorAngle`, `NearMiss`, `Gutter`), detects genuine USBC splits (`7-10 SPLIT!`, `BIG FOUR SPLIT!`, `BABY SPLIT!`, `4-6 SPLIT!`, `GREEK CHURCH SPLIT!`), tracks difficult spare conversions (`SPLIT SPARE!`), and renders a quality pill + coaching tip on the result banner.
- **Cinematic Camera Director & Highlight Replays (`BowlingCameraDirector`, `BowlingReplayController`)**: Aim focus zoom (`-2.4°`), high-speed travel FOV (`+3.2°`), restrained single-impulse shake, optional brief offline slow-motion (`0.42×`) on high-impact pocket strikes, and a zero-allocation 360-frame ring buffer replaying special strikes/split spares from a low side-deck angle (tap to skip; disabled automatically in Online matches).
- **Cosmetic VFX & Haptics (`BowlingCelebrationController`, `BowlingHapticsController`)**: Ball-matched cosmetic energy trails, pooled contact sparks, pin-deck celebration confetti on Strikes/Split Spares/Wins, and mobile haptics (all toggleable in Settings).
- **Progression, Personal Bests, Daily Missions & Achievements (`BowlingProgressionManager`)**: Tracks XP & Ranks (`LV 1 ROOKIE` → `LEGEND`), 5-frame & 10-frame personal bests, 3 claimable Daily Missions, 8 Achievements, and `FOUR BAGGER!` (`4+` strike streak) callouts via the clickable Home Profile card.
- **Adaptive Fair Bot (`BowlingAdaptiveBot`)**: Scales aim error and gutter probability gently on Easy/Medium so beginners stay competitive while Hard remains a sharp pocket-targeting rival.
