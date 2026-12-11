using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlayzoBowling
{
    public enum BowlingShotStage
    {
        Ready,
        Position,
        AimPower,
        Release,
        Travel,
        Impact,
        Suspense,
        Result,
        Replay,
        Pinsetter
    }

    public enum ThrowQuality
    {
        PerfectPocket,
        GoodPocket,
        LightHit,
        PoorAngle,
        NearMiss,
        Gutter
    }

    public struct ShotFeedbackSummary
    {
        public ThrowQuality Quality;
        public bool IsSplit;
        public string SplitName;
        public bool IsDifficultSpareConversion;
        public string QualityTag;
        public string CoachingTip;
        public string AccentHex;
        public bool DeservesReplay;
    }

    // ==================== 1. SKILL-BASED SHOT FEEDBACK & SPLIT DETECTOR ====================

    /// <summary>
    /// Pure read-only analyzer that inspects settled PhysX contact telemetry and pin masks
    /// to deliver authentic pocket-hit classification, USBC split detection, and coaching cues.
    /// Never modifies physics or scoring.
    /// </summary>
    public static class BowlingShotFeedback
    {
        private static readonly Vector2[] PinHomeXZ = BuildPinHomeXZ();

        private static Vector2[] BuildPinHomeXZ()
        {
            var arr = new Vector2[10];
            int idx = 0;
            for (int r = 0; r < 4; r++)
                for (int k = 0; k <= r; k++)
                    arr[idx++] = new Vector2((k - r * 0.5f) * BowlingPhysicsConfig.PinSpacingX, BowlingPhysicsConfig.HeadPinZ + r * BowlingPhysicsConfig.PinSpacingZ);
            return arr;
        }

        // Standard pin adjacency pairs in a 10-pin rack (0-based indices: Pin1=0 .. Pin10=9)
        private static readonly (int a, int b)[] AdjacentPairs =
        {
            (0, 1), (0, 2),
            (1, 2), (1, 3), (1, 4),
            (2, 4), (2, 5),
            (3, 4), (3, 6), (3, 7),
            (4, 5), (4, 7), (4, 8),
            (5, 8), (5, 9),
            (6, 7), (7, 8), (8, 9)
        };

        /// <summary>
        /// Standard USBC split rule: Head pin (Pin 1, bit 0) is down, >= 2 pins stand,
        /// and the standing pins are not all connected by adjacent rack neighbors.
        /// </summary>
        public static bool DetectSplit(int standingMask, out string splitName)
        {
            splitName = null;
            // Head pin standing -> never a USBC split
            if ((standingMask & 1) != 0)
                return false;

            int count = 0;
            int first = -1;
            for (int i = 0; i < 10; i++)
            {
                if ((standingMask & (1 << i)) != 0)
                {
                    if (first < 0) first = i;
                    count++;
                }
            }
            if (count < 2) return false;

            // BFS over adjacent pin graph within standingMask
            int visited = 1 << first;
            bool expanded = true;
            while (expanded)
            {
                expanded = false;
                for (int e = 0; e < AdjacentPairs.Length; e++)
                {
                    int bitA = 1 << AdjacentPairs[e].a;
                    int bitB = 1 << AdjacentPairs[e].b;
                    if ((standingMask & bitA) == 0 || (standingMask & bitB) == 0)
                        continue;
                    bool hasA = (visited & bitA) != 0;
                    bool hasB = (visited & bitB) != 0;
                    if (hasA != hasB)
                    {
                        visited |= bitA | bitB;
                        expanded = true;
                    }
                }
            }

            if (visited == standingMask)
                return false; // Single connected cluster -> not a split

            // Named classic splits
            const int M7_10 = (1 << 6) | (1 << 9);
            const int M4_6_7_10 = (1 << 3) | (1 << 5) | (1 << 6) | (1 << 9);
            const int M2_7 = (1 << 1) | (1 << 6);
            const int M3_10 = (1 << 2) | (1 << 9);
            const int M4_6 = (1 << 3) | (1 << 5);
            const int M7_9 = (1 << 6) | (1 << 8);
            const int M8_10 = (1 << 7) | (1 << 9);

            if (standingMask == M7_10) splitName = "7-10 SPLIT!";
            else if (standingMask == M4_6_7_10) splitName = "BIG FOUR SPLIT!";
            else if (standingMask == M2_7 || standingMask == M3_10) splitName = "BABY SPLIT!";
            else if (standingMask == M4_6) splitName = "4-6 SPLIT!";
            else if (standingMask == M7_9 || standingMask == M8_10) splitName = "WIDE SPLIT!";
            else if (count >= 5) splitName = "GREEK CHURCH SPLIT!";
            else splitName = "SPLIT!";
            return true;
        }

        public static bool IsDifficultSpareSetup(int standingMask)
        {
            if (DetectSplit(standingMask, out _))
                return true;

            int count = 0;
            float minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < 10; i++)
            {
                if ((standingMask & (1 << i)) != 0)
                {
                    count++;
                    float x = PinHomeXZ[i].x;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                }
            }
            return count >= 2 && count <= 4 && (maxX - minX) >= 0.90f;
        }

        public static ShotFeedbackSummary AnalyzeShot(
            int knocked,
            int standingMaskAfter,
            bool isFreshRack,
            bool wasGutter,
            bool wasDifficultSpareAttempt,
            bool isFinalFrame,
            int strikeStreak,
            float lastTargetX,
            float lastHookSpin,
            BowlingContactBuffer contacts)
        {
            var res = new ShotFeedbackSummary
            {
                Quality = ThrowQuality.PoorAngle,
                IsSplit = false,
                SplitName = null,
                IsDifficultSpareConversion = false,
                QualityTag = "",
                CoachingTip = "",
                AccentHex = "#ffffff",
                DeservesReplay = false
            };

            bool cleared = standingMaskAfter == 0;
            bool isStrike = cleared && knocked == 10 && isFreshRack;
            bool isSpare = cleared && !isStrike;

            // Inspect real first ball-to-pin contact from PhysX ring buffer
            bool foundBallPin = false;
            int firstPinIdx = -1;
            float firstContactX = 0f;
            float maxBallPinJ = 0f;
            bool hitPin1 = false, hitPin2 = false, hitPin3 = false;

            if (contacts != null)
            {
                for (int i = 0; i < contacts.Count; i++)
                {
                    BowlingContactRecord rec = contacts.Get(i);
                    if (!rec.IsBallToPin) continue;
                    if (!foundBallPin)
                    {
                        foundBallPin = true;
                        firstPinIdx = rec.PinIndexB;
                        firstContactX = rec.Point.x;
                    }
                    if (rec.ImpulseMagnitude > maxBallPinJ) maxBallPinJ = rec.ImpulseMagnitude;
                    if (rec.PinIndexB == 0) hitPin1 = true;
                    else if (rec.PinIndexB == 1) hitPin2 = true;
                    else if (rec.PinIndexB == 2) hitPin3 = true;
                }
            }

            // Detect split left after Shot 1 on a fresh rack
            if (isFreshRack && !cleared && DetectSplit(standingMaskAfter, out string splitLabel))
            {
                res.IsSplit = true;
                res.SplitName = splitLabel;
            }

            // Classify throw quality from genuine physical impact geometry
            if (wasGutter)
            {
                res.Quality = ThrowQuality.Gutter;
                res.QualityTag = "GUTTER";
                res.CoachingTip = lastTargetX < 0f ? "Aim closer to center right" : "Aim closer to center left";
                res.AccentHex = "#ff5a5a";
                return res;
            }

            if (knocked == 0)
            {
                // Check if ball narrowly missed any standing pin
                float minDist = float.MaxValue;
                float nearestPinX = 0f;
                for (int i = 0; i < 10; i++)
                {
                    if ((standingMaskAfter & (1 << i)) == 0) continue;
                    float d = Mathf.Abs(lastTargetX - PinHomeXZ[i].x);
                    if (d < minDist) { minDist = d; nearestPinX = PinHomeXZ[i].x; }
                }

                if (minDist <= 0.52f)
                {
                    res.Quality = ThrowQuality.NearMiss;
                    res.QualityTag = "NEAR MISS";
                    res.CoachingTip = nearestPinX > lastTargetX ? "So close! Aim slightly right" : "So close! Aim slightly left";
                    res.AccentHex = "#ff9f43";
                }
                else
                {
                    res.Quality = ThrowQuality.PoorAngle;
                    res.QualityTag = "MISS";
                    res.CoachingTip = nearestPinX > lastTargetX ? "Line up further right" : "Line up further left";
                    res.AccentHex = "#ff5a5a";
                }
                return res;
            }

            // Pocket detection on fresh rack hits
            float absHitX = Mathf.Abs(firstContactX);
            bool inPocketZone = (hitPin1 && (hitPin2 || hitPin3))
                             || ((firstPinIdx == 0 || firstPinIdx == 1 || firstPinIdx == 2) && absHitX >= 0.055f && absHitX <= 0.29f);
            bool strongCarry = maxBallPinJ >= 8.5f;

            if (isStrike)
            {
                if (inPocketZone && strongCarry)
                {
                    res.Quality = ThrowQuality.PerfectPocket;
                    res.QualityTag = firstContactX >= 0f ? "PERFECT 1-3 POCKET" : "PERFECT 1-2 POCKET";
                    res.CoachingTip = Mathf.Abs(lastHookSpin) > 0.18f ? "Deadly backend hook!" : "Pure pocket power!";
                }
                else
                {
                    res.Quality = ThrowQuality.GoodPocket;
                    res.QualityTag = "EXCELLENT STRIKE";
                    res.CoachingTip = "All 10 pins smashed!";
                }
                res.AccentHex = "#ffe169";
                res.DeservesReplay = strikeStreak >= 2 || isFinalFrame;
                return res;
            }

            if (isSpare)
            {
                res.Quality = ThrowQuality.GoodPocket;
                res.IsDifficultSpareConversion = wasDifficultSpareAttempt;
                res.QualityTag = wasDifficultSpareAttempt ? "CLUTCH SPLIT SPARE!" : "CLEAN SPARE";
                res.CoachingTip = wasDifficultSpareAttempt ? "Incredible precision conversion!" : "All remaining pins cleared";
                res.AccentHex = "#4ef0ff";
                res.DeservesReplay = wasDifficultSpareAttempt || isFinalFrame;
                return res;
            }

            // Partial knockdown (1..9 pins)
            if (res.IsSplit)
            {
                res.Quality = ThrowQuality.LightHit;
                res.QualityTag = res.SplitName;
                res.CoachingTip = absHitX < 0.05f ? "Hit dead nose — try a slight hook!" : "Tough leave — clip the inside edge";
                res.AccentHex = "#ff9f43";
            }
            else if (knocked >= 8 && (inPocketZone || hitPin1))
            {
                res.Quality = ThrowQuality.GoodPocket;
                res.QualityTag = "GREAT POCKET";
                res.CoachingTip = "Clean spare setup!";
                res.AccentHex = "#7ef59a";
            }
            else if (maxBallPinJ < 6.0f || knocked <= 3)
            {
                res.Quality = ThrowQuality.LightHit;
                res.QualityTag = "LIGHT HIT";
                res.CoachingTip = firstContactX < 0f ? "Light left — add power or aim right" : "Light right — add power or aim left";
                res.AccentHex = "#ffd059";
            }
            else
            {
                res.Quality = ThrowQuality.PoorAngle;
                res.QualityTag = "GOOD HIT";
                res.CoachingTip = firstContactX < -0.15f ? "Slightly left — aim toward 1-3 pocket"
                    : firstContactX > 0.15f ? "Slightly right — aim toward 1-2 pocket"
                    : "Hit slightly off-center for a strike";
                res.AccentHex = "#ffffff";
            }

            return res;
        }
    }

    // ==================== 2. CINEMATIC CAMERA DIRECTOR ====================

    /// <summary>
    /// Controls AlleyCamera across Ready, Position, Aim, Ball Follow, Impact, Suspense, and Highlight Replay
    /// without ever obscuring pins or affecting online simulation timing.
    /// </summary>
    public sealed class BowlingCameraDirector
    {
        private float followSmooth;
        private float shakeAmp;
        private float aimZoomBlend;
        private float speedFovBlend;
        private float slowMoTimer;
        private float slowMoDuration;
        private float slowMoScale = 1f;
        private float replayAngleT;

        public bool IsSlowMoActive => slowMoTimer > 0f;

        public void ResetAll()
        {
            followSmooth = 0f;
            shakeAmp = 0f;
            aimZoomBlend = 0f;
            speedFovBlend = 0f;
            StopSlowMo();
        }

        public void AddImpactPunch(float impulse, bool allowSlowMo, bool isHighStakes)
        {
            float amp = Mathf.Clamp(impulse * 0.0055f, 0.015f, 0.11f);
            shakeAmp = Mathf.Max(shakeAmp, amp);

            // Brief visual highlight slow-mo ONLY on offline strong pocket hits / high-stakes shots
            if (allowSlowMo && !IsSlowMoActive && (impulse >= 13.5f || (isHighStakes && impulse >= 9.5f)))
            {
                slowMoDuration = 0.42f;
                slowMoTimer = slowMoDuration;
                slowMoScale = 0.42f;
                Time.timeScale = slowMoScale;
            }
        }

        public void StopSlowMo()
        {
            slowMoTimer = 0f;
            slowMoScale = 1f;
            if (Mathf.Abs(Time.timeScale - 1f) > 0.001f)
                Time.timeScale = 1f;
        }

        public void TickTimeScale(float unscaledDt, bool allowSlowMo)
        {
            if (!allowSlowMo)
            {
                if (IsSlowMoActive) StopSlowMo();
                return;
            }
            if (slowMoTimer <= 0f) return;

            slowMoTimer -= unscaledDt;
            if (slowMoTimer <= 0f)
            {
                StopSlowMo();
            }
            else
            {
                // Smooth ramp back toward 1.0 during final 35% of highlight beat
                float u = 1f - (slowMoTimer / Mathf.Max(0.01f, slowMoDuration));
                float t = u > 0.65f ? Mathf.Lerp(slowMoScale, 1f, (u - 0.65f) / 0.35f) : slowMoScale;
                Time.timeScale = t;
            }
        }

        public void UpdateCamera(
            Camera cam,
            float dt,
            float baseFov,
            BowlingShotStage stage,
            float ballX,
            float progress,
            float speedNorm,
            bool isReplay,
            float replayNormalizedT)
        {
            if (cam == null) return;
            dt = Mathf.Min(0.05f, dt);

            if (isReplay)
            {
                // Dramatic low side-deck replay angle framing the pin deck
                replayAngleT = replayNormalizedT;
                float side = (ballX >= 0f) ? -1f : 1f;
                float angle = Mathf.Lerp(-0.35f, 0.35f, replayAngleT);
                Vector3 camPos = new Vector3(side * (1.85f - 0.35f * replayAngleT), 1.05f + 0.18f * Mathf.Sin(replayAngleT * Mathf.PI), 7.4f + angle * 1.4f);
                cam.transform.position = camPos;
                cam.transform.LookAt(new Vector3(0f, 0.35f, 11.75f));
                cam.fieldOfView = Mathf.Clamp(baseFov - 6f, 52f, 72f);
                return;
            }

            // Target chase progress
            bool chasing = stage == BowlingShotStage.Travel || stage == BowlingShotStage.Impact || stage == BowlingShotStage.Suspense;
            float targetFollow = chasing ? Mathf.Clamp01((progress - 0.03f) / 0.72f) : 0f;
            float rate = targetFollow > followSmooth ? 8.2f : 2.6f;
            followSmooth += (targetFollow - followSmooth) * Mathf.Min(1f, dt * rate);

            float s = followSmooth * followSmooth * (3f - 2f * followSmooth);

            // Subtle lateral tracking while positioning on approach; stronger tracking during lane chase
            float approachLead = (stage == BowlingShotStage.Position || stage == BowlingShotStage.AimPower)
                ? Mathf.Clamp(ballX * 0.14f, -0.18f, 0.18f)
                : 0f;
            float chaseX = Mathf.Clamp(ballX * 0.46f, -0.75f, 0.75f);
            float cx = Mathf.Lerp(approachLead, chaseX, s);

            // Restrained single-impact shake only (zero continuous rolling shake)
            shakeAmp *= Mathf.Exp(-8.5f * dt);
            float shX = shakeAmp > 0.001f ? UnityEngine.Random.Range(-1f, 1f) * shakeAmp : 0f;
            float shY = shakeAmp > 0.001f ? UnityEngine.Random.Range(-1f, 1f) * shakeAmp : 0f;

            cam.transform.position = new Vector3(cx + shX, 2.30f - 0.80f * s + shY, -6.90f + 10.20f * s);
            cam.transform.LookAt(new Vector3(cx * 0.30f, 0.20f + 0.12f * s, 5.0f + 6.6f * s));

            // Dynamic FOV: slight focused zoom on Aim Lock, slight energetic widen on high-speed roll
            float targetAimZoom = stage == BowlingShotStage.AimPower ? 1f : 0f;
            float targetSpeedWiden = (stage == BowlingShotStage.Travel && speedNorm > 0.6f) ? (speedNorm - 0.6f) / 0.4f : 0f;
            aimZoomBlend = Mathf.Lerp(aimZoomBlend, targetAimZoom, Mathf.Min(1f, dt * 8f));
            speedFovBlend = Mathf.Lerp(speedFovBlend, targetSpeedWiden, Mathf.Min(1f, dt * 6f));
            cam.fieldOfView = Mathf.Clamp(baseFov - 2.4f * aimZoomBlend + 3.2f * speedFovBlend, 56f, 82f);
        }
    }

    // ==================== 3. POOLED VFX & CELEBRATION CONTROLLER ====================

    /// <summary>
    /// Manages strictly cosmetic pooled effects: ball energy trail, contact impact sparks,
    /// and pin-deck celebration confetti bursts. Zero physics side effects.
    /// </summary>
    public sealed class BowlingCelebrationController : MonoBehaviour
    {
        public bool TrailsEnabled { get; set; } = true;

        private TrailRenderer ballTrail;
        private ParticleSystem impactSparks;
        private ParticleSystem celebrationConfetti;
        private Color activeTrailColor = new Color(1f, 0.42f, 0.42f, 1f);

        public void Initialize(BowlingWorld world, Color initialTrailColor)
        {
            if (world == null || world.BallObject == null) return;
            activeTrailColor = initialTrailColor;

            // Cosmetic glossy energy trail attached to the ball
            var trailObj = new GameObject("BallCosmeticTrail");
            trailObj.transform.SetParent(world.BallObject.transform, false);
            trailObj.transform.localPosition = new Vector3(0f, -0.06f, 0f);
            ballTrail = trailObj.AddComponent<TrailRenderer>();
            ballTrail.time = 0.28f;
            ballTrail.minVertexDistance = 0.08f;
            ballTrail.startWidth = 0.24f;
            ballTrail.endWidth = 0.02f;
            ballTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ballTrail.receiveShadows = false;
            var trailMat = new Material(Shader.Find("Sprites/Default"));
            ballTrail.sharedMaterial = trailMat;
            ballTrail.emitting = false;
            ApplyTrailColor(initialTrailColor);

            // Pooled contact impact sparks
            impactSparks = CreateBurstParticles("ImpactSparks", transform, maxParticles: 60, startSize: 0.09f, gravity: 4.5f, lifetime: 0.45f);

            // Pooled pin-deck celebration confetti
            celebrationConfetti = CreateBurstParticles("CelebrationConfetti", transform, maxParticles: 110, startSize: 0.14f, gravity: 2.2f, lifetime: 1.65f);
        }

        private static ParticleSystem CreateBurstParticles(string name, Transform parent, int maxParticles, float startSize, float gravity, float lifetime)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = maxParticles;
            main.startLifetime = lifetime;
            main.startSpeed = 4.5f;
            main.startSize = startSize;
            main.gravityModifier = gravity / 9.81f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission;
            em.enabled = false;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.12f;

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.55f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.mainTexture = BowlingGraphics.GetCircleSprite(Color.white, Color.clear, 0, 32).texture;
            psr.sharedMaterial = mat;
            return ps;
        }

        public void ApplyTrailColor(Color c)
        {
            activeTrailColor = c;
            if (ballTrail == null) return;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(c, 0f), new GradientColorKey(Color.white, 0.35f), new GradientColorKey(c, 1f) },
                new[] { new GradientAlphaKey(0.68f, 0f), new GradientAlphaKey(0.32f, 0.5f), new GradientAlphaKey(0f, 1f) });
            ballTrail.colorGradient = grad;
        }

        public void SetBallTrailActive(bool active)
        {
            if (ballTrail == null) return;
            bool emit = active && TrailsEnabled;
            if (!emit) ballTrail.Clear();
            ballTrail.emitting = emit;
        }

        public void ClearBallTrail()
        {
            if (ballTrail == null) return;
            ballTrail.emitting = false;
            ballTrail.Clear();
        }

        public void EmitPinImpact(Vector3 worldPoint, float impulse)
        {
            if (!TrailsEnabled || impactSparks == null || impulse < 3.5f) return;
            impactSparks.transform.position = worldPoint + Vector3.up * 0.12f;
            int count = Mathf.Clamp(Mathf.RoundToInt(impulse * 1.4f), 6, 26);
            var ep = new ParticleSystem.EmitParams
            {
                startColor = Color.Lerp(activeTrailColor, BowlingGraphics.Hex("#ffe47a"), 0.55f),
                startSize = Mathf.Lerp(0.06f, 0.12f, Mathf.Clamp01(impulse / 16f))
            };
            impactSparks.Emit(ep, count);
        }

        public void EmitCelebration(bool bigBurst)
        {
            if (celebrationConfetti == null) return;
            Color[] palette =
            {
                BowlingGraphics.Hex("#ffe169"),
                BowlingGraphics.Hex("#28e5ff"),
                BowlingGraphics.Hex("#ff5c6c"),
                BowlingGraphics.Hex("#7ef59a"),
                Color.white
            };
            int total = bigBurst ? 75 : 42;
            for (int i = 0; i < total; i++)
            {
                var ep = new ParticleSystem.EmitParams
                {
                    position = new Vector3(UnityEngine.Random.Range(-1.1f, 1.1f), UnityEngine.Random.Range(0.7f, 1.8f), UnityEngine.Random.Range(10.8f, 13.0f)),
                    velocity = new Vector3(UnityEngine.Random.Range(-2.6f, 2.6f), UnityEngine.Random.Range(2.8f, 6.2f), UnityEngine.Random.Range(-2.2f, 2.2f)),
                    startColor = palette[i % palette.Length],
                    startSize = UnityEngine.Random.Range(0.09f, 0.17f),
                    startLifetime = UnityEngine.Random.Range(1.0f, 1.75f)
                };
                celebrationConfetti.Emit(ep, 1);
            }
        }
    }

    // ==================== 4. ZERO-ALLOC HIGHLIGHT REPLAY RECORDER ====================

    /// <summary>
    /// Fixed-capacity ring buffer recording visual ball & pin transforms during offline throws,
    /// enabling clean alternate-angle highlight replays on special strikes and clutch spares
    /// without ever altering live PhysX state or online sync.
    /// </summary>
    public sealed class BowlingReplayController
    {
        public const int MaxFrames = 360;

        public struct FrameSample
        {
            public bool BallVisible;
            public Vector3 BallPos;
            public Quaternion BallRot;
            public Vector3[] PinPos;
            public Quaternion[] PinRot;
            public bool[] PinActive;
        }

        private readonly FrameSample[] buffer = new FrameSample[MaxFrames];
        private int writeHead;
        private int recordedCount;
        private int impactFrameOffset = -1;

        // Saved live settled state restored cleanly after replay ends
        private readonly Vector3[] savedPinPos = new Vector3[10];
        private readonly Quaternion[] savedPinRot = new Quaternion[10];
        private readonly bool[] savedPinActive = new bool[10];

        public bool IsPlaying { get; private set; }
        public float PlaybackProgress { get; private set; }
        public int RecordedFrames => recordedCount;

        private int playStartIdx;
        private int playFrameCount;
        private float playCursor;
        private float playbackFps = 36f; // ~0.60x crisp slow-mo of 60Hz capture

        public BowlingReplayController()
        {
            for (int i = 0; i < MaxFrames; i++)
            {
                buffer[i].PinPos = new Vector3[10];
                buffer[i].PinRot = new Quaternion[10];
                buffer[i].PinActive = new bool[10];
            }
        }

        public void BeginRecording()
        {
            IsPlaying = false;
            writeHead = 0;
            recordedCount = 0;
            impactFrameOffset = -1;
            PlaybackProgress = 0f;
        }

        public void MarkImpactFrame()
        {
            if (impactFrameOffset < 0)
                impactFrameOffset = recordedCount;
        }

        public void CaptureFrame(BowlingWorld world)
        {
            if (IsPlaying || world == null || world.Pins == null) return;

            ref FrameSample f = ref buffer[writeHead];
            f.BallVisible = world.BallObject != null && world.BallObject.activeSelf;
            if (world.BallTransform != null)
            {
                f.BallPos = world.BallTransform.position;
                f.BallRot = world.BallTransform.rotation;
            }
            for (int i = 0; i < 10 && i < world.Pins.Length; i++)
            {
                BowlingPinBody p = world.Pins[i];
                f.PinActive[i] = p != null && p.gameObject.activeSelf;
                if (p != null)
                {
                    f.PinPos[i] = p.transform.position;
                    f.PinRot[i] = p.transform.rotation;
                }
            }

            writeHead = (writeHead + 1) % MaxFrames;
            if (recordedCount < MaxFrames) recordedCount++;
        }

        public bool TryStartHighlightReplay(BowlingWorld world)
        {
            if (world == null || world.Pins == null || recordedCount < 25)
                return false;

            // Save settled poses so live physics state is 100% restored when replay completes or is skipped
            for (int i = 0; i < 10 && i < world.Pins.Length; i++)
            {
                BowlingPinBody p = world.Pins[i];
                savedPinActive[i] = p.gameObject.activeSelf;
                savedPinPos[i] = p.transform.position;
                savedPinRot[i] = p.transform.rotation;
                if (p.Body != null)
                {
                    if (!p.Body.isKinematic)
                    {
                        p.Body.linearVelocity = Vector3.zero;
                        p.Body.angularVelocity = Vector3.zero;
                    }
                    p.Body.isKinematic = true;
                }
            }
            if (world.Ball != null && world.Ball.Body != null)
                world.Ball.Body.isKinematic = true;

            // Window ~25 frames before impact through ~75 frames after impact (compact ~2.5s slow-mo highlight)
            int anchor = impactFrameOffset >= 0 ? Mathf.Clamp(impactFrameOffset, 0, recordedCount - 1) : (recordedCount / 2);
            int relStart = Mathf.Max(0, anchor - 24);
            int relEnd = Mathf.Min(recordedCount - 1, anchor + 78);
            if (relEnd - relStart < 20)
            {
                relStart = Mathf.Max(0, recordedCount - 90);
                relEnd = recordedCount - 1;
            }

            int oldest = recordedCount < MaxFrames ? 0 : writeHead;
            playStartIdx = (oldest + relStart) % MaxFrames;
            playFrameCount = relEnd - relStart + 1;
            playCursor = 0f;
            PlaybackProgress = 0f;
            IsPlaying = true;
            ApplySample(world, buffer[playStartIdx]);
            return true;
        }

        /// <summary>Advances replay; returns false when finished.</summary>
        public bool TickReplay(BowlingWorld world, float unscaledDt)
        {
            if (!IsPlaying || world == null) return false;

            playCursor += unscaledDt * playbackFps;
            int idxOffset = Mathf.FloorToInt(playCursor);
            if (idxOffset >= playFrameCount)
            {
                StopAndRestore(world);
                return false;
            }

            PlaybackProgress = Mathf.Clamp01((float)idxOffset / Mathf.Max(1, playFrameCount - 1));
            int bufIdx = (playStartIdx + idxOffset) % MaxFrames;
            ApplySample(world, buffer[bufIdx]);
            return true;
        }

        public void StopAndRestore(BowlingWorld world)
        {
            if (!IsPlaying) return;
            IsPlaying = false;
            PlaybackProgress = 1f;

            if (world == null || world.Pins == null) return;
            for (int i = 0; i < 10 && i < world.Pins.Length; i++)
            {
                BowlingPinBody p = world.Pins[i];
                p.gameObject.SetActive(savedPinActive[i]);
                p.transform.SetPositionAndRotation(savedPinPos[i], savedPinRot[i]);
                if (p.Body != null)
                {
                    p.Body.position = savedPinPos[i];
                    p.Body.rotation = savedPinRot[i];
                    p.Body.isKinematic = false;
                    p.Body.linearVelocity = Vector3.zero;
                    p.Body.angularVelocity = Vector3.zero;
                    p.Body.Sleep();
                }
            }
            if (world.Ball != null)
                world.Ball.StopAndHide();
            Physics.SyncTransforms();
        }

        private static void ApplySample(BowlingWorld world, in FrameSample f)
        {
            if (world.BallObject != null)
            {
                world.BallObject.SetActive(f.BallVisible);
                if (f.BallVisible && world.BallTransform != null)
                    world.BallTransform.SetPositionAndRotation(f.BallPos, f.BallRot);
            }
            for (int i = 0; i < 10 && i < world.Pins.Length; i++)
            {
                BowlingPinBody p = world.Pins[i];
                p.gameObject.SetActive(f.PinActive[i]);
                if (f.PinActive[i])
                    p.transform.SetPositionAndRotation(f.PinPos[i], f.PinRot[i]);
            }
        }
    }

    // ==================== 5. MOBILE HAPTICS CONTROLLER ====================

    public static class BowlingHapticsController
    {
        public static bool Enabled { get; set; } = true;
        private static float lastVibrateTime;

        public static void PulseLight() => TryVibrate(0.08f);
        public static void PulseImpact() => TryVibrate(0.14f);
        public static void PulseCelebration() => TryVibrate(0.25f);

        private static void TryVibrate(float cooldown)
        {
            if (!Enabled) return;
            float now = Time.unscaledTime;
            if (now - lastVibrateTime < cooldown) return;
            lastVibrateTime = now;

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
        }
    }

    // ==================== 6. PROGRESSION, RANKS, DAILY MISSIONS & ACHIEVEMENTS ====================

    public struct DailyMissionView
    {
        public int Index;
        public string Title;
        public int Progress;
        public int Target;
        public int CoinReward;
        public int XpReward;
        public bool Completed;
        public bool Claimed;
    }

    public static class BowlingProgressionManager
    {
        public const int AchFirstStrike = 1 << 0;
        public const int AchTurkey = 1 << 1;
        public const int AchFourBagger = 1 << 2;
        public const int AchSplitSniper = 1 << 3;
        public const int AchCleanGame = 1 << 4;
        public const int AchCentury = 1 << 5;
        public const int AchPro200 = 1 << 6;
        public const int AchOnlineVictor = 1 << 7;

        public static readonly (int bit, string name, string desc)[] Achievements =
        {
            (AchFirstStrike,  "First Strike",  "Roll your first strike"),
            (AchTurkey,       "Turkey Club",   "Roll 3 strikes in a row"),
            (AchFourBagger,   "Four Bagger",   "Roll 4 strikes in a row"),
            (AchSplitSniper,  "Split Sniper",  "Convert a difficult split spare"),
            (AchCleanGame,    "Clean Game",    "Finish a match with no open frames"),
            (AchCentury,      "Century Club",  "Score 100+ in a match"),
            (AchPro200,       "Pro 200+",      "Score 200+ in a 10-frame match"),
            (AchOnlineVictor, "Online Champ",  "Win an Online 1v1 match")
        };

        private static readonly (int minXp, string title)[] Ranks =
        {
            (0,    "ROOKIE"),
            (150,  "REGULAR"),
            (400,  "CURVE PRO"),
            (800,  "STRIKER"),
            (1400, "ALLEY PRO"),
            (2200, "MASTER"),
            (3500, "LEGEND")
        };

        public static int GetLevel(int xp) => 1 + Mathf.FloorToInt(Mathf.Sqrt(Mathf.Max(0, xp) / 45f));

        public static string GetRankTitle(int xp)
        {
            string title = Ranks[0].title;
            for (int i = 0; i < Ranks.Length; i++)
                if (xp >= Ranks[i].minXp) title = Ranks[i].title;
            return title;
        }

        public static DailyMissionView[] GetDailyMissions(SaveData save)
        {
            save.RefreshDailyMissionsIfNeeded(DateTime.Now.ToString("yyyy-MM-dd"));
            return new[]
            {
                MakeMission(0, "Knock down 30 pins", save.dailyPins,    30, 40, 60, save.dailyClaimedMask),
                MakeMission(1, "Score 2 strikes",    save.dailyStrikes,  2, 50, 80, save.dailyClaimedMask),
                MakeMission(2, "Convert 2 spares",   save.dailySpares,   2, 45, 70, save.dailyClaimedMask)
            };
        }

        private static DailyMissionView MakeMission(int idx, string title, int prog, int target, int coins, int xp, int claimedMask)
        {
            int clamped = Mathf.Min(prog, target);
            return new DailyMissionView
            {
                Index = idx,
                Title = title,
                Progress = clamped,
                Target = target,
                CoinReward = coins,
                XpReward = xp,
                Completed = prog >= target,
                Claimed = (claimedMask & (1 << idx)) != 0
            };
        }

        public static int CountClaimableMissions(SaveData save)
        {
            var list = GetDailyMissions(save);
            int c = 0;
            for (int i = 0; i < list.Length; i++)
                if (list[i].Completed && !list[i].Claimed) c++;
            return c;
        }

        public static bool TryClaimDailyMission(SaveData save, int index, out int coinsOut, out int xpOut)
        {
            coinsOut = 0;
            xpOut = 0;
            var list = GetDailyMissions(save);
            if (index < 0 || index >= list.Length) return false;
            var m = list[index];
            if (!m.Completed || m.Claimed) return false;

            save.dailyClaimedMask |= 1 << index;
            save.coins += m.CoinReward;
            save.xp += m.XpReward;
            coinsOut = m.CoinReward;
            xpOut = m.XpReward;
            save.Save();
            return true;
        }

        /// <summary>Records a local player's shot into XP, lifetime counters, daily missions, and achievements.</summary>
        public static List<string> RecordLocalShot(SaveData save, int knocked, bool isStrike, bool isSpare, bool isSplitSpare, int strikeStreak)
        {
            var newlyUnlocked = new List<string>(2);
            save.RefreshDailyMissionsIfNeeded(DateTime.Now.ToString("yyyy-MM-dd"));

            save.totalPins += knocked;
            save.dailyPins += knocked;
            save.xp += knocked;

            if (isStrike)
            {
                save.totalStrikes++;
                save.dailyStrikes++;
                save.xp += 18 + Mathf.Min(strikeStreak, 5) * 6;
                if (strikeStreak > save.bestStreak) save.bestStreak = strikeStreak;

                Unlock(save, AchFirstStrike, "First Strike", newlyUnlocked);
                if (strikeStreak >= 3) Unlock(save, AchTurkey, "Turkey Club", newlyUnlocked);
                if (strikeStreak >= 4) Unlock(save, AchFourBagger, "Four Bagger", newlyUnlocked);
            }
            else if (isSpare)
            {
                save.totalSpares++;
                save.dailySpares++;
                save.xp += isSplitSpare ? 30 : 12;
                if (isSplitSpare)
                {
                    save.totalSplitSpares++;
                    Unlock(save, AchSplitSniper, "Split Sniper", newlyUnlocked);
                }
            }

            save.Save();
            return newlyUnlocked;
        }

        /// <summary>Records match completion, personal bests, clean game check, and match achievements.</summary>
        public static bool RecordMatchEnd(SaveData save, int playerScore, int oppScore, int numFrames, bool isOnline, List<int>[] playerFrames, out List<string> newlyUnlocked)
        {
            newlyUnlocked = new List<string>(3);
            save.gamesPlayed++;
            bool won = playerScore > oppScore;
            if (won) save.gamesWon++;
            save.xp += won ? 45 : (playerScore == oppScore ? 25 : 15);

            bool isNewPersonalBest = false;
            if (numFrames == 5)
            {
                if (playerScore > save.personalBest5)
                {
                    save.personalBest5 = playerScore;
                    isNewPersonalBest = true;
                }
            }
            else
            {
                if (playerScore > save.personalBest10)
                {
                    save.personalBest10 = playerScore;
                    isNewPersonalBest = true;
                }
            }

            // Check clean game (every frame is a strike or spare)
            bool clean = playerFrames != null;
            if (clean)
            {
                for (int f = 0; f < numFrames; f++)
                {
                    var fr = playerFrames[f];
                    if (fr == null || fr.Count == 0) { clean = false; break; }
                    bool frameMark = fr[0] == 10 || (fr.Count >= 2 && fr[0] + fr[1] == 10);
                    if (!frameMark) { clean = false; break; }
                }
            }
            if (clean)
            {
                save.cleanGames++;
                Unlock(save, AchCleanGame, "Clean Game", newlyUnlocked);
            }
            if (playerScore >= 100) Unlock(save, AchCentury, "Century Club", newlyUnlocked);
            if (numFrames >= 10 && playerScore >= 200) Unlock(save, AchPro200, "Pro 200+", newlyUnlocked);
            if (won && isOnline) Unlock(save, AchOnlineVictor, "Online Champ", newlyUnlocked);

            save.Save();
            return isNewPersonalBest;
        }

        private static void Unlock(SaveData save, int bit, string label, List<string> list)
        {
            if ((save.achievementsMask & bit) != 0) return;
            save.achievementsMask |= bit;
            save.coins += 25;
            save.xp += 35;
            list.Add(label);
        }
    }

    // ==================== 7. ADAPTIVE FAIR BOT PLANNER ====================

    public static class BowlingAdaptiveBot
    {
        public static void PlanShot(
            int difficulty,
            int playerScore,
            int botScore,
            bool isFreshRack,
            BowlingPinBody[] pins,
            float startX,
            out float targetX,
            out float launchSpeed,
            out float hookSpin)
        {
            BotProfile prof = BowlingCatalog.BotProfiles[Mathf.Clamp(difficulty, 0, 2)];

            // Gentle fairness tuning on Easy/Medium so beginners aren't steamrolled if trailing badly
            float scoreDiff = botScore - playerScore;
            float errScale = 1f;
            float gutterChance = prof.GutterChance;
            if (difficulty == 0 && scoreDiff > 18)
            {
                errScale = 1.25f;
                gutterChance = Mathf.Min(0.28f, gutterChance + 0.06f);
            }
            else if (difficulty == 1 && scoreDiff > 35)
            {
                errScale = 1.15f;
            }

            bool gutter = UnityEngine.Random.value < gutterChance;

            // Aim for the 1-3 or 1-2 pocket on fresh racks (Hard bot targets pocket cleanly),
            // or target a real standing pin on spare shots.
            float aimBase = difficulty >= 2 ? (UnityEngine.Random.value < 0.5f ? 0.14f : -0.14f) : 0f;
            if (!isFreshRack && pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                {
                    if (pins[i] != null && pins[i].State == PinLifecycleState.Standing && pins[i].gameObject.activeSelf)
                    {
                        aimBase = pins[i].transform.position.x;
                        break;
                    }
                }
            }

            targetX = gutter
                ? (UnityEngine.Random.value < 0.5f ? -1.45f : 1.45f)
                : aimBase + UnityEngine.Random.Range(-prof.AimError * errScale, prof.AimError * errScale);

            launchSpeed = UnityEngine.Random.Range(9.2f, difficulty >= 2 ? 14.8f : 13.8f);
            hookSpin = gutter ? 0f : UnityEngine.Random.Range(-prof.HookRange, prof.HookRange) * 1.5f;
        }
    }
}
