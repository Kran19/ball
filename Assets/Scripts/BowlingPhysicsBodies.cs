using System;
using UnityEngine;

namespace PlayzoBowling
{
    public enum PinLifecycleState
    {
        Standing = 0,
        Moving = 1,
        Fallen = 2,
        Swept = 3
    }

    public static class BowlingPhysicsConfig
    {
        // World scale = 2.0x real USBC ten-pin dimensions
        public const float FixedTimestep = 1f / 120f;
        public const float GravityY = -19.62f; // 2.0x real gravity to match 2.0x linear scale

        // Lane & Alley geometry
        public const float LaneWidth = 2.10f;
        public const float LaneHalfWidth = LaneWidth * 0.5f; // 1.05m
        public const float LaneStartZ = -4.0f;
        public const float LaneEndZ = 14.0f;
        public const float GutterFloorY = -0.22f; // Deeper than BallRadius (0.216m) so gutter balls cannot climb back onto lane
        public const float GutterOuterWallX = 1.52f;
        public const float PitFloorY = -0.45f;
        public const float BackWallZ = 15.8f;

        // Ball dimensions & mass (USBC 2.0x: diameter 0.432m, 15.4 lb = 7.0 kg)
        public const float BallStartZ = -3.7f;
        public const float BallRadius = 0.216f;
        public const float BallMass = 7.0f;

        // Pin dimensions & mass (USBC 2.0x: height 0.762m, belly radius 0.121m, base radius 0.064m, 1.55 kg)
        public const float PinMeshScale = 0.28f;
        public const float PinHeight = 2.72f * PinMeshScale;      // 0.7616m
        public const float PinBellyRadius = 0.432f * PinMeshScale; // 0.1210m
        public const float PinBaseRadius = 0.228f * PinMeshScale;  // 0.0638m
        public const float PinMass = 1.55f;
        public const float PinCenterOfMassY = 0.280f;              // ~36.8% height -> ~12.8 deg natural tip threshold

        // Standard equilateral rack spacing (USBC 2.0x: 12" -> 0.60m, dz = 0.60 * sqrt(3)/2 = 0.5196m)
        public const float HeadPinZ = 11.00f;
        public const float PinSpacingX = 0.60f;
        public const float PinSpacingZ = 0.5196152f;

        // Pin evaluation thresholds (strictly settled orientation + playable deck bounds)
        public const float FallenTiltDegrees = 35f;
        public const float PlayableDeckMaxX = 1.08f;
        public const float PlayableDeckMinZ = 9.50f;
        public const float PlayableDeckMaxZ = 14.05f;
        public const float PlayableDeckMinY = -0.05f;

        // Settle detection thresholds
        public const float SettleLinearSpeed = 0.08f;
        public const float SettleAngularSpeed = 0.25f;
        public const float SettleQuietDuration = 0.45f;
        public const float MaxSettleWaitAfterBall = 4.5f;
        public const float MaxShotDuration = 9.0f;

        // Shared physics materials (cached, zero allocations)
        private static PhysicsMaterial laneMat;
        private static PhysicsMaterial gutterMat;
        private static PhysicsMaterial bumperMat;
        private static PhysicsMaterial cushionMat;
        private static PhysicsMaterial kickbackMat;
        private static PhysicsMaterial ballMat;
        private static PhysicsMaterial pinMat;

        public static void ApplyGlobalPhysicsSettings()
        {
            Time.fixedDeltaTime = FixedTimestep;
            Physics.gravity = new Vector3(0f, GravityY, 0f);
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 6;
            Physics.defaultContactOffset = 0.005f;
            Physics.bounceThreshold = 0.5f;
            Physics.sleepThreshold = 0.015f;
            Physics.defaultMaxAngularSpeed = 60f;
        }

        public static PhysicsMaterial LaneMaterial => laneMat != null ? laneMat : (laneMat = MakeMat("LaneMat", 0.10f, 0.14f, 0.06f, PhysicsMaterialCombine.Average, PhysicsMaterialCombine.Minimum));
        public static PhysicsMaterial GutterMaterial => gutterMat != null ? gutterMat : (gutterMat = MakeMat("GutterMat", 0.22f, 0.26f, 0.04f, PhysicsMaterialCombine.Average, PhysicsMaterialCombine.Minimum));
        public static PhysicsMaterial BumperMaterial => bumperMat != null ? bumperMat : (bumperMat = MakeMat("BumperMat", 0.12f, 0.12f, 0.48f, PhysicsMaterialCombine.Minimum, PhysicsMaterialCombine.Maximum));
        public static PhysicsMaterial CushionMaterial => cushionMat != null ? cushionMat : (cushionMat = MakeMat("CushionMat", 0.65f, 0.70f, 0.12f, PhysicsMaterialCombine.Maximum, PhysicsMaterialCombine.Minimum));
        public static PhysicsMaterial KickbackMaterial => kickbackMat != null ? kickbackMat : (kickbackMat = MakeMat("KickbackMat", 0.25f, 0.30f, 0.35f, PhysicsMaterialCombine.Average, PhysicsMaterialCombine.Average));
        public static PhysicsMaterial BallMaterial => ballMat != null ? ballMat : (ballMat = MakeMat("BallMat", 0.04f, 0.04f, 0.25f, PhysicsMaterialCombine.Minimum, PhysicsMaterialCombine.Average));
        public static PhysicsMaterial PinMaterial => pinMat != null ? pinMat : (pinMat = MakeMat("PinMat", 0.30f, 0.38f, 0.42f, PhysicsMaterialCombine.Average, PhysicsMaterialCombine.Average));

        private static PhysicsMaterial MakeMat(string name, float dynFric, float statFric, float bounce, PhysicsMaterialCombine fricComb, PhysicsMaterialCombine bounceComb)
        {
            return new PhysicsMaterial(name)
            {
                dynamicFriction = dynFric,
                staticFriction = statFric,
                bounciness = bounce,
                frictionCombine = fricComb,
                bounceCombine = bounceComb
            };
        }
    }

    public struct BowlingContactRecord
    {
        public Vector3 Point;
        public Vector3 Normal;
        public Vector3 Impulse;
        public float ImpulseMagnitude;
        public float RelativeSpeed;
        public float Timestamp;
        public bool IsBallToPin;
        public bool IsPinToPin;
        public int PinIndexA;
        public int PinIndexB;
    }

    /// <summary>
    /// Zero-allocation fixed ring buffer storing real PhysX collision contacts
    /// for audio/shake dispatch, automated physics test verification, and developer debug visualization.
    /// </summary>
    public sealed class BowlingContactBuffer
    {
        private readonly BowlingContactRecord[] records;
        private int head;
        private int count;

        public int Count => count;
        public int TotalBallPinContacts { get; private set; }
        public int TotalPinPinContacts { get; private set; }
        public float MaxRecordedImpulse { get; private set; }

        public BowlingContactBuffer(int capacity = 256)
        {
            records = new BowlingContactRecord[Mathf.Max(16, capacity)];
        }

        public void Clear()
        {
            head = 0;
            count = 0;
            TotalBallPinContacts = 0;
            TotalPinPinContacts = 0;
            MaxRecordedImpulse = 0f;
        }

        public void Add(in BowlingContactRecord rec)
        {
            records[head] = rec;
            head = (head + 1) % records.Length;
            if (count < records.Length) count++;

            if (rec.IsBallToPin) TotalBallPinContacts++;
            if (rec.IsPinToPin) TotalPinPinContacts++;
            if (rec.ImpulseMagnitude > MaxRecordedImpulse)
                MaxRecordedImpulse = rec.ImpulseMagnitude;
        }

        public BowlingContactRecord Get(int indexFromOldest)
        {
            int start = count < records.Length ? 0 : head;
            return records[(start + indexFromOldest) % records.Length];
        }
    }

    public sealed class BowlingPinBody : MonoBehaviour
    {
        public int Index { get; private set; }
        public Vector3 HomePosition { get; private set; }
        public Rigidbody Body { get; private set; }
        public MeshCollider LowerCollider { get; private set; }
        public CapsuleCollider UpperCollider { get; private set; }
        public Transform VisualMeshTransform { get; private set; }

        public PinLifecycleState State { get; private set; } = PinLifecycleState.Standing;
        public bool TouchedByBallThisShot { get; private set; }
        public bool TouchedByPinThisShot { get; private set; }
        public int PinContactMask { get; private set; }
        public int ContactCountThisShot { get; private set; }
        public float MaxImpulseThisShot { get; private set; }
        public bool CountedThisFrame { get; private set; }

        public bool IsActiveOnDeck => State != PinLifecycleState.Swept && gameObject.activeSelf;
        public float CurrentTiltDegrees => Vector3.Angle(transform.up, Vector3.up);

        public void Initialize(int index, Vector3 homePos, Transform visualMesh, Mesh lowerColliderMesh)
        {
            Index = index;
            HomePosition = homePos;
            VisualMeshTransform = visualMesh;

            // Lower body flat-base convex MeshCollider (exact belly + flat polygonal foot)
            LowerCollider = gameObject.AddComponent<MeshCollider>();
            LowerCollider.sharedMesh = lowerColliderMesh;
            LowerCollider.convex = true;
            LowerCollider.providesContacts = true;
            LowerCollider.sharedMaterial = BowlingPhysicsConfig.PinMaterial;

            // Upper neck & rounded head CapsuleCollider (narrower than belly, matching real pin profile)
            UpperCollider = gameObject.AddComponent<CapsuleCollider>();
            UpperCollider.direction = 1; // Y-axis
            UpperCollider.center = new Vector3(0f, 0.590f, 0f);
            UpperCollider.radius = 0.068f;
            UpperCollider.height = 0.340f;
            UpperCollider.providesContacts = true;
            UpperCollider.sharedMaterial = BowlingPhysicsConfig.PinMaterial;

            Body = gameObject.AddComponent<Rigidbody>();
            Body.mass = BowlingPhysicsConfig.PinMass;
            Body.linearDamping = 0.05f;
            Body.angularDamping = 0.12f;
            Body.useGravity = true;
            Body.isKinematic = false;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.collisionDetectionMode = CollisionDetectionMode.Continuous;
            Body.centerOfMass = new Vector3(0f, BowlingPhysicsConfig.PinCenterOfMassY, 0f);
            Body.maxAngularVelocity = 55f;

            ResetToHome();
        }

        public void RecordBallContact(float impulseMag)
        {
            if (State == PinLifecycleState.Swept) return;
            TouchedByBallThisShot = true;
            ContactCountThisShot++;
            if (impulseMag > MaxImpulseThisShot)
                MaxImpulseThisShot = impulseMag;
        }

        public void RecordPinContact(int otherPinIndex, float impulseMag)
        {
            if (State == PinLifecycleState.Swept || otherPinIndex == Index) return;
            TouchedByPinThisShot = true;
            if (otherPinIndex >= 0 && otherPinIndex < 31)
                PinContactMask |= 1 << otherPinIndex;
            ContactCountThisShot++;
            if (impulseMag > MaxImpulseThisShot)
                MaxImpulseThisShot = impulseMag;
        }

        public bool WasTouchedByPin(int otherPinIndex)
        {
            if (otherPinIndex < 0 || otherPinIndex >= 31) return false;
            return (PinContactMask & (1 << otherPinIndex)) != 0;
        }

        public void ClearShotTelemetry()
        {
            TouchedByBallThisShot = false;
            TouchedByPinThisShot = false;
            PinContactMask = 0;
            ContactCountThisShot = 0;
            MaxImpulseThisShot = 0f;
        }

        public void ResetToHome()
        {
            gameObject.SetActive(true);
            State = PinLifecycleState.Standing;
            CountedThisFrame = false;
            ClearShotTelemetry();

            transform.SetPositionAndRotation(HomePosition, Quaternion.identity);
            if (Body != null)
            {
                Body.isKinematic = false;
                Body.position = HomePosition;
                Body.rotation = Quaternion.identity;
                Body.linearVelocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
                Body.centerOfMass = new Vector3(0f, BowlingPhysicsConfig.PinCenterOfMassY, 0f);
                Body.Sleep();
            }
        }

        /// <summary>
        /// Places a pin at an explicit deck position (used for splits and automated tests).
        /// </summary>
        public void PlaceStandingAt(Vector3 position)
        {
            gameObject.SetActive(true);
            State = PinLifecycleState.Standing;
            CountedThisFrame = false;
            ClearShotTelemetry();

            transform.SetPositionAndRotation(position, Quaternion.identity);
            if (Body != null)
            {
                Body.isKinematic = false;
                Body.position = position;
                Body.rotation = Quaternion.identity;
                Body.linearVelocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
                Body.Sleep();
            }
        }

        /// <summary>
        /// Preserves a standing pin's actual settled deck position between Shot 1 and Shot 2
        /// while removing residual micro-velocities so it stands calmly for the next throw.
        /// </summary>
        public void PreserveStandingPoseForNextShot()
        {
            if (State != PinLifecycleState.Standing || !gameObject.activeSelf)
                return;

            ClearShotTelemetry();
            Vector3 pos = transform.position;
            pos.y = Mathf.Max(0f, pos.y);
            Quaternion uprightRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            transform.SetPositionAndRotation(pos, uprightRot);
            if (Body != null)
            {
                Body.position = pos;
                Body.rotation = uprightRot;
                Body.linearVelocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
                Body.Sleep();
            }
        }

        public void MarkSwept()
        {
            State = PinLifecycleState.Swept;
            CountedThisFrame = true;
            if (Body != null)
            {
                Body.linearVelocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
                Body.Sleep();
            }
            gameObject.SetActive(false);
        }

        public void UpdateLiveMotionState()
        {
            if (State == PinLifecycleState.Swept || !gameObject.activeSelf)
                return;

            if (IsOutOfPlayableDeck())
            {
                State = PinLifecycleState.Fallen;
                return;
            }

            float tilt = CurrentTiltDegrees;
            float linSpd = Body != null ? Body.linearVelocity.magnitude : 0f;
            float angSpd = Body != null ? Body.angularVelocity.magnitude : 0f;

            if (tilt >= BowlingPhysicsConfig.FallenTiltDegrees)
            {
                State = (linSpd > BowlingPhysicsConfig.SettleLinearSpeed || angSpd > BowlingPhysicsConfig.SettleAngularSpeed)
                    ? PinLifecycleState.Moving
                    : PinLifecycleState.Fallen;
            }
            else if (linSpd > 0.12f || angSpd > 0.35f || tilt > 6f)
            {
                State = PinLifecycleState.Moving;
            }
            else
            {
                State = PinLifecycleState.Standing;
            }
        }

        public bool IsOutOfPlayableDeck()
        {
            Vector3 p = transform.position;
            return p.y < BowlingPhysicsConfig.PlayableDeckMinY
                || Mathf.Abs(p.x) > BowlingPhysicsConfig.PlayableDeckMaxX
                || p.z > BowlingPhysicsConfig.PlayableDeckMaxZ
                || p.z < BowlingPhysicsConfig.PlayableDeckMinZ;
        }

        public bool IsPhysicallyFallen()
        {
            if (State == PinLifecycleState.Swept || !gameObject.activeSelf)
                return true;

            if (IsOutOfPlayableDeck())
                return true;

            return CurrentTiltDegrees >= BowlingPhysicsConfig.FallenTiltDegrees;
        }

        public bool IsSettled()
        {
            if (State == PinLifecycleState.Swept || !gameObject.activeSelf)
                return true;

            // Pins dropped well into the pit do not need to hold up shot settling
            Vector3 p = transform.position;
            if (p.y < -0.25f || p.z > 14.4f)
                return true;

            if (Body == null || Body.IsSleeping())
                return true;

            return Body.linearVelocity.magnitude < BowlingPhysicsConfig.SettleLinearSpeed
                && Body.angularVelocity.magnitude < BowlingPhysicsConfig.SettleAngularSpeed;
        }

        /// <summary>
        /// Called strictly once per shot AFTER the physics simulation settles.
        /// Returns true if this pin fell on THIS shot (never double-counted).
        /// </summary>
        public bool FinalizeShotAndCheckNewlyFallen()
        {
            if (State == PinLifecycleState.Swept || CountedThisFrame)
                return false;

            if (IsPhysicallyFallen())
            {
                State = PinLifecycleState.Fallen;
                CountedThisFrame = true;
                return true;
            }

            State = PinLifecycleState.Standing;
            return false;
        }

        /// <summary>
        /// Applies the thrower's authoritative end-of-shot state on the spectator client
        /// without modifying pins already swept earlier in the frame.
        /// </summary>
        public void ApplyRemoteFinal(bool fallen)
        {
            if (State == PinLifecycleState.Swept || !gameObject.activeSelf)
                return;

            if (fallen)
            {
                State = PinLifecycleState.Fallen;
                CountedThisFrame = true;
            }
            else
            {
                State = PinLifecycleState.Standing;
                CountedThisFrame = false;
                PreserveStandingPoseForNextShot();
            }
        }
    }

    public sealed class BowlingBallBody : MonoBehaviour
    {
        public Rigidbody Body { get; private set; }
        public SphereCollider Sphere { get; private set; }

        public bool IsLaunched { get; private set; }
        public bool EnteredGutter { get; private set; }
        public bool EnteredPit { get; private set; }
        public float ActiveHookSpin { get; private set; }
        public int PinHitCountThisShot { get; private set; }
        public float MaxPinImpulseThisShot { get; private set; }

        public void Initialize()
        {
            Sphere = gameObject.AddComponent<SphereCollider>();
            Sphere.radius = BowlingPhysicsConfig.BallRadius;
            Sphere.center = Vector3.zero;
            Sphere.providesContacts = true;
            Sphere.sharedMaterial = BowlingPhysicsConfig.BallMaterial;

            Body = gameObject.AddComponent<Rigidbody>();
            Body.mass = BowlingPhysicsConfig.BallMass;
            Body.linearDamping = 0.02f;
            Body.angularDamping = 0.05f;
            Body.useGravity = true;
            Body.isKinematic = true;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.maxAngularVelocity = 60f;
        }

        public void RecordPinContact(float impulseMag)
        {
            if (!IsLaunched) return;
            PinHitCountThisShot++;
            if (impulseMag > MaxPinImpulseThisShot)
                MaxPinImpulseThisShot = impulseMag;
        }

        public void PlaceReadyOnApproach(float x)
        {
            gameObject.SetActive(true);
            IsLaunched = false;
            EnteredGutter = false;
            EnteredPit = false;
            ActiveHookSpin = 0f;
            PinHitCountThisShot = 0;
            MaxPinImpulseThisShot = 0f;

            Vector3 pos = new Vector3(x, BowlingPhysicsConfig.BallRadius, BowlingPhysicsConfig.BallStartZ);
            if (Body != null)
            {
                if (!Body.isKinematic)
                {
                    Body.linearVelocity = Vector3.zero;
                    Body.angularVelocity = Vector3.zero;
                }
                Body.isKinematic = true;
                Body.position = pos;
                Body.rotation = Quaternion.identity;
            }
            transform.SetPositionAndRotation(pos, Quaternion.identity);
        }

        public void Launch(float x0, Vector3 initialVelocity, float hookSpin)
        {
            gameObject.SetActive(true);
            IsLaunched = true;
            EnteredGutter = false;
            EnteredPit = false;
            ActiveHookSpin = hookSpin;
            PinHitCountThisShot = 0;
            MaxPinImpulseThisShot = 0f;

            Vector3 startPos = new Vector3(x0, BowlingPhysicsConfig.BallRadius, BowlingPhysicsConfig.BallStartZ);
            transform.SetPositionAndRotation(startPos, Quaternion.identity);

            Body.isKinematic = false;
            Body.position = startPos;
            Body.rotation = Quaternion.identity;
            Body.WakeUp();
            Body.linearVelocity = initialVelocity;

            // Natural forward roll angular velocity + optional side hook spin
            float rollX = initialVelocity.z / BowlingPhysicsConfig.BallRadius;
            float rollZ = -initialVelocity.x / BowlingPhysicsConfig.BallRadius;
            Body.angularVelocity = new Vector3(rollX, 0f, rollZ - hookSpin * 10f);
        }

        public void StopAndHide()
        {
            IsLaunched = false;
            if (Body != null)
            {
                if (!Body.isKinematic)
                {
                    Body.linearVelocity = Vector3.zero;
                    Body.angularVelocity = Vector3.zero;
                }
                Body.isKinematic = true;
            }
            gameObject.SetActive(false);
        }

        public void StepLaneForces(float fixedDt)
        {
            if (!IsLaunched || Body == null || Body.isKinematic)
                return;

            Vector3 pos = Body.position;

            // Detect genuine physical drop into gutter trough (past lane edge 1.05m)
            if (!EnteredGutter && Mathf.Abs(pos.x) > BowlingPhysicsConfig.LaneHalfWidth + 0.02f && pos.y < BowlingPhysicsConfig.BallRadius - 0.02f)
            {
                EnteredGutter = true;
                ActiveHookSpin = 0f;
            }

            if (pos.z > BowlingPhysicsConfig.LaneEndZ + 0.1f || pos.y < -0.22f)
            {
                EnteredPit = true;
            }

            // Apply genuine lateral friction hook force only on the wood lane when spin != 0
            if (!EnteredGutter && !EnteredPit && Mathf.Abs(ActiveHookSpin) > 0.001f && pos.z < 10.8f && pos.y >= 0.15f)
            {
                float speedFwd = Body.linearVelocity.z;
                if (speedFwd > 1.0f)
                {
                    // Front lane is oiled (low hook grip); back end (z >= 6m) is dry (stronger hook grip)
                    float laneGrip = pos.z < 6.0f ? 3.0f : 22.0f;
                    float lateralForce = ActiveHookSpin * laneGrip;
                    Body.AddForce(new Vector3(lateralForce, 0f, 0f), ForceMode.Force);
                    // Spin gradually burns up as friction converts it into lateral break
                    ActiveHookSpin *= Mathf.Exp((pos.z < 6.0f ? -0.10f : -0.45f) * fixedDt);
                }
            }
        }
    }
}
