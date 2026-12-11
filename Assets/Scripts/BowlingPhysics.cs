using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlayzoBowling
{
    /// <summary>
    /// Orchestrates real Unity PhysX rigid-body bowling throws, oil/dry hook forces,
    /// deterministic post-settle pin counting, camera follow, and impact feedback.
    /// Zero proximity knockdown; pins react strictly through genuine PhysX collisions.
    /// </summary>
    public class BowlingPhysics
    {
        public bool IsRolling => activeRoll != null;
        public bool IsBallOnLane => activeRoll != null && !activeRoll.BallDone && world.Ball != null && world.Ball.IsLaunched;
        public bool IsInGutter => world.Ball != null && world.Ball.EnteredGutter;
        public bool HasBallHitPinsThisShot => activeRoll != null && activeRoll.ImpactPlayed;
        public bool IsInSuspenseSettle => activeRoll != null && activeRoll.BallDone;
        public int LastShotKnockedCount { get; private set; }
        public IReadOnlyList<int> LastShotFallenIndices => lastShotFallenIndices;
        public BowlingContactBuffer Contacts => world.ContactBuffer;
        public BowlingCameraDirector CameraDirector => cameraDirector;

        public event Action<Vector3, float> OnBallPinContactVisual;

        private readonly BowlingWorld world;
        private readonly BowlingAudio audio;
        private readonly BowlingCameraDirector cameraDirector = new BowlingCameraDirector();
        private readonly List<int> lastShotFallenIndices = new List<int>(10);
        private readonly Vector3[] guideCurveBuffer = new Vector3[20];

        private RollState activeRoll;
        private bool allowVisualSlowMo;
        private bool isHighStakesShot;

        private class RollState
        {
            public float Elapsed;
            public float BallStoppedElapsed;
            public float PostBallElapsed;
            public float QuietElapsed;
            public float Progress;
            public bool BallDone;
            public bool ImpactPlayed;
            public bool GutterDropPlayed;
            public Action<int> OnComplete;
        }

        public BowlingPhysics(BowlingWorld world, BowlingAudio audio)
        {
            this.world = world;
            this.audio = audio;
        }

        public void HandleBallPinImpact(float impulse)
        {
            if (activeRoll == null) return;

            float panX = world.Ball != null ? world.Ball.Body.position.x : 0f;
            Vector3 contactPt = world.Ball != null ? world.Ball.Body.position : new Vector3(0f, 0.22f, BowlingPhysicsConfig.HeadPinZ);
            int hitPinIdx = -1;
            if (world.ContactBuffer != null && world.ContactBuffer.Count > 0)
            {
                BowlingContactRecord last = world.ContactBuffer.Get(world.ContactBuffer.Count - 1);
                if (last.IsBallToPin)
                {
                    panX = last.Point.x;
                    contactPt = last.Point;
                    hitPinIdx = last.PinIndexB;
                }
            }

            if (!activeRoll.ImpactPlayed && impulse >= 0.6f)
            {
                activeRoll.ImpactPlayed = true;
                cameraDirector.AddImpactPunch(impulse, allowVisualSlowMo, isHighStakesShot);
                audio?.PlayImpact(impulse, panX);
                OnBallPinContactVisual?.Invoke(contactPt, impulse);
            }
            else if (impulse >= 0.3f)
            {
                cameraDirector.AddImpactPunch(impulse * 0.45f, false, false);
                audio?.PlayClack(impulse, panX, hitPinIdx);
                if (impulse >= 4.0f)
                    OnBallPinContactVisual?.Invoke(contactPt, impulse);
            }
        }

        public void HandleRailOrObstacleImpact(float impulse)
        {
            // Surface-classified hits are routed through HandleSurfaceImpact when subscribed.
            // Keep this fallback silent when OnSurfaceImpact is active so impacts never double-play.
        }

        public void HandleSurfaceImpact(BowlingSurfaceKind surface, float impulse, float worldX)
        {
            if (activeRoll == null) return;
            audio?.PlaySurfaceHit(surface, impulse, worldX);
        }

        public void HandlePinImpact(BowlingPinBody pin, float impulse)
        {
            if (activeRoll == null || impulse < 0.30f) return;
            float px = pin != null ? pin.transform.position.x : 0f;
            int idx = pin != null ? pin.Index : -1;
            audio?.PlayClack(impulse, px, idx);
        }

        public void SetCinematicOptions(bool allowSlowMo, bool highStakes)
        {
            allowVisualSlowMo = allowSlowMo;
            isHighStakesShot = highStakes;
            if (!allowSlowMo)
                cameraDirector.StopSlowMo();
        }

        public void CancelRoll()
        {
            activeRoll = null;
            cameraDirector.ResetAll();
            if (world != null)
            {
                world.SetBumpersActive(false);
                if (world.Ball != null)
                    world.Ball.StopAndHide();
            }
            audio?.UpdateRumble(0f, 1f);
        }

        /// <summary>
        /// Launches the bowling ball dynamically toward targetX at the head-pin plane (z = 11.0m).
        /// </summary>
        public void StartRoll(float x0, float targetX, float launchSpeed, float hookSpin, bool bumpersActive, Action<int> onComplete)
        {
            float dz = BowlingPhysicsConfig.HeadPinZ - BowlingPhysicsConfig.BallStartZ;
            Vector3 dir = new Vector3(targetX - x0, 0f, dz).normalized;
            Vector3 velocity = dir * Mathf.Clamp(launchSpeed, 1.0f, 24.0f);
            StartRollWithVelocity(x0, velocity, hookSpin, bumpersActive, onComplete);
        }

        /// <summary>
        /// Launches the bowling ball with an explicit 3D initial velocity vector.
        /// </summary>
        public void StartRollWithVelocity(float x0, Vector3 initialVelocity, float hookSpin, bool bumpersActive, Action<int> onComplete)
        {
            world.ContactBuffer?.Clear();
            world.ClearAllPinShotTelemetry();
            world.SetBumpersActive(bumpersActive);

            activeRoll = new RollState
            {
                Elapsed = 0f,
                BallStoppedElapsed = 0f,
                PostBallElapsed = 0f,
                QuietElapsed = 0f,
                Progress = 0f,
                BallDone = false,
                ImpactPlayed = false,
                OnComplete = onComplete
            };

            world.Ball.Launch(x0, initialVelocity, hookSpin);
            Physics.SyncTransforms();
        }

        public void UpdateAimGuide(float bx, float targetX, float hookSpin = 0f, float power01 = 0.65f)
        {
            if (world.GuideLine == null) return;

            float dzTotal = BowlingPhysicsConfig.HeadPinZ - BowlingPhysicsConfig.BallStartZ;
            float speed = Mathf.Lerp(5.2f, 15.5f, Mathf.Clamp(power01, 0.12f, 1f));
            Vector3 dir = new Vector3(targetX - bx, 0f, dzTotal).normalized;
            float vx = dir.x * speed;
            float vz = Mathf.Max(1.5f, dir.z * speed);

            float x = bx;
            float z = BowlingPhysicsConfig.BallStartZ;
            float spin = hookSpin;
            int count = guideCurveBuffer.Length;
            float simDt = (dzTotal / vz) / (count - 1);

            // Mirror the exact two-zone oil/dry lateral hook acceleration for genuine trajectory prediction
            for (int i = 0; i < count; i++)
            {
                guideCurveBuffer[i] = new Vector3(Mathf.Clamp(x, -1.28f, 1.28f), 0.024f, z);
                if (i == count - 1) break;

                if (Mathf.Abs(x) <= BowlingPhysicsConfig.LaneHalfWidth + 0.02f && Mathf.Abs(spin) > 0.001f && z < 10.8f)
                {
                    float grip = z < 6.0f ? 3.0f : 22.0f;
                    float ax = (spin * grip) / BowlingPhysicsConfig.BallMass;
                    vx += ax * simDt;
                    spin *= Mathf.Exp((z < 6.0f ? -0.10f : -0.45f) * simDt);
                }
                x += vx * simDt;
                z += vz * simDt;
            }

            world.GuideLine.positionCount = count;
            world.GuideLine.SetPositions(guideCurveBuffer);
        }

        public void ResetAimGuideStraight(float bx)
        {
            UpdateAimGuide(bx, bx, 0f, 0.65f);
        }

        /// <summary>
        /// Fixed-timestep physics update. Call from FixedUpdate() during gameplay,
        /// or once per Physics.Simulate(fixedDt) step in deterministic automated tests.
        /// </summary>
        public void StepFixed(float fixedDt)
        {
            if (activeRoll == null)
                return;

            RollState a = activeRoll;
            a.Elapsed += fixedDt;

            BowlingBallBody ball = world.Ball;
            if (!a.BallDone && ball != null)
            {
                bool wasInGutter = ball.EnteredGutter;
                ball.StepLaneForces(fixedDt);
                if (!wasInGutter && ball.EnteredGutter && !a.GutterDropPlayed)
                {
                    a.GutterDropPlayed = true;
                    audio?.PlayGutterDrop(ball.Body.position.x);
                }

                Vector3 bp = ball.Body.position;
                float speed = ball.Body.linearVelocity.magnitude;
                a.Progress = Mathf.Clamp01((bp.z - BowlingPhysicsConfig.BallStartZ) / (BowlingPhysicsConfig.LaneEndZ - BowlingPhysicsConfig.BallStartZ));

                if (speed < 0.15f) a.BallStoppedElapsed += fixedDt;
                else a.BallStoppedElapsed = 0f;

                bool reachedPit = ball.EnteredPit || bp.z > BowlingPhysicsConfig.LaneEndZ + 0.15f || bp.y < -0.25f;
                bool stalled = a.BallStoppedElapsed >= 0.65f;
                bool timedOut = a.Elapsed >= BowlingPhysicsConfig.MaxShotDuration;

                if (reachedPit || stalled || timedOut)
                {
                    a.BallDone = true;
                    a.PostBallElapsed = 0f;
                    a.QuietElapsed = 0f;

                    if (reachedPit)
                        ball.StopAndHide();
                }
            }

            // Update every active pin's live motion state
            BowlingPinBody[] pins = world.Pins;
            bool allSettled = true;
            for (int i = 0; i < pins.Length; i++)
            {
                BowlingPinBody pin = pins[i];
                pin.UpdateLiveMotionState();
                if (!pin.IsSettled())
                    allSettled = false;
            }

            if (a.BallDone)
            {
                a.PostBallElapsed += fixedDt;

                // If ball stalled on the lane, wait until ball has settled too
                if (ball != null && ball.gameObject.activeSelf && !ball.Body.isKinematic)
                {
                    if (ball.Body.position.z > BowlingPhysicsConfig.LaneEndZ + 0.2f || ball.Body.position.y < -0.30f)
                        ball.StopAndHide();
                    else if (ball.Body.linearVelocity.magnitude > 0.12f)
                        allSettled = false;
                }

                if (allSettled) a.QuietElapsed += fixedDt;
                else a.QuietElapsed = 0f;

                if (a.QuietElapsed >= BowlingPhysicsConfig.SettleQuietDuration || a.PostBallElapsed >= BowlingPhysicsConfig.MaxSettleWaitAfterBall)
                {
                    CompleteSettledShot();
                }
            }
        }

        private void CompleteSettledShot()
        {
            RollState a = activeRoll;
            activeRoll = null;
            cameraDirector.StopSlowMo();

            if (world.Ball != null && world.Ball.gameObject.activeSelf)
                world.Ball.StopAndHide();

            world.SetBumpersActive(false);

            lastShotFallenIndices.Clear();
            BowlingPinBody[] pins = world.Pins;
            for (int i = 0; i < pins.Length; i++)
            {
                if (pins[i].FinalizeShotAndCheckNewlyFallen())
                    lastShotFallenIndices.Add(pins[i].Index);
            }

            LastShotKnockedCount = lastShotFallenIndices.Count;
            a?.OnComplete?.Invoke(LastShotKnockedCount);
        }

        /// <summary>
        /// Per-frame visual update (cinematic camera director, ball glow light, dual-surface rolling audio).
        /// Supports local active rolls, aim/position stages, online remote streams, and highlight replays.
        /// </summary>
        public void UpdateVisuals(
            float dt,
            bool remoteSpectating = false,
            BowlingShotStage stage = BowlingShotStage.Ready,
            float approachBallX = 0f,
            bool isReplay = false,
            float replayProgress = 0f)
        {
            dt = Mathf.Min(0.05f, dt);
            cameraDirector.TickTimeScale(Time.unscaledDeltaTime, allowVisualSlowMo && !remoteSpectating && !isReplay);

            bool ballShown = world.BallObject != null && world.BallObject.activeSelf;
            if (world.BallLight != null && world.BallTransform != null && ballShown)
            {
                Vector3 bp = world.BallTransform.position;
                world.BallLight.transform.position = new Vector3(bp.x, 0.9f, bp.z - 0.6f);
            }

            float progress = activeRoll != null ? activeRoll.Progress : 0f;
            float speedNorm = 0f;
            float ballPosX = ballShown && world.BallTransform != null ? world.BallTransform.position.x : approachBallX;

            if (remoteSpectating && world.BallTransform != null)
            {
                progress = ballShown
                    ? Mathf.Clamp01((world.BallTransform.position.z - BowlingPhysicsConfig.BallStartZ) / (BowlingPhysicsConfig.LaneEndZ - BowlingPhysicsConfig.BallStartZ))
                    : 1f;
                speedNorm = ballShown ? 0.72f : 0f;
            }
            else if (IsBallOnLane && world.Ball != null && !world.Ball.Body.isKinematic)
            {
                speedNorm = Mathf.Clamp01(world.Ball.Body.linearVelocity.magnitude / 13.5f);
            }

            BowlingShotStage effectiveStage = stage;
            if (remoteSpectating)
                effectiveStage = BowlingShotStage.Travel;
            else if (activeRoll != null)
                effectiveStage = activeRoll.BallDone ? BowlingShotStage.Suspense : (activeRoll.ImpactPlayed ? BowlingShotStage.Impact : BowlingShotStage.Travel);

            cameraDirector.UpdateCamera(
                world.AlleyCamera,
                dt,
                world.BaseAlleyFov,
                effectiveStage,
                ballPosX,
                progress,
                speedNorm,
                isReplay,
                replayProgress);

            if (audio != null)
            {
                bool rollingActive = false;
                bool inGutter = false;
                float rollSpeed = 0f;
                float ballWorldX = 0f;

                if (!isReplay && IsBallOnLane && world.Ball != null && !world.Ball.Body.isKinematic)
                {
                    float spd = world.Ball.Body.linearVelocity.magnitude;
                    rollSpeed = Mathf.Clamp01(spd / 13.5f);
                    inGutter = world.Ball.EnteredGutter;
                    ballWorldX = world.Ball.Body.position.x;
                    rollingActive = spd > 0.25f && !world.Ball.EnteredPit;
                }
                else if (!isReplay && remoteSpectating && ballShown && world.BallTransform != null && world.BallTransform.position.z < BowlingPhysicsConfig.LaneEndZ)
                {
                    ballWorldX = world.BallTransform.position.x;
                    inGutter = Mathf.Abs(ballWorldX) > BowlingPhysicsConfig.LaneHalfWidth + 0.02f;
                    rollSpeed = 0.72f;
                    rollingActive = true;
                }

                audio.UpdateRolling(rollSpeed, rollingActive, inGutter, ballWorldX, dt);
            }
        }
    }
}
