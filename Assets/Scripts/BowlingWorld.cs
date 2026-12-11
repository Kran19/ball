using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlayzoBowling
{
    public class BowlingWorld : MonoBehaviour
    {
        public const float BallStartZ = BowlingPhysicsConfig.BallStartZ;
        public const float BallRadius = BowlingPhysicsConfig.BallRadius;

        public BowlingPinBody[] Pins { get; private set; }
        public BowlingBallBody Ball { get; private set; }
        public GameObject BallObject => Ball != null ? Ball.gameObject : null;
        public Transform BallTransform => Ball != null ? Ball.transform : null;
        public Light BallLight { get; private set; }
        public GameObject GuideObject { get; private set; }
        public Transform GuideTransform => GuideObject != null ? GuideObject.transform : null;
        public LineRenderer GuideLine { get; private set; }
        public GameObject PositionRingObject { get; private set; }
        public Camera AlleyCamera { get; private set; }
        public float BaseAlleyFov { get; private set; } = 66f;
        public Camera HomeCamera { get; private set; }
        public Rect ViewportRect { get; private set; } = new Rect(0f, 0f, 1f, 1f);
        public BowlingContactBuffer ContactBuffer { get; private set; }

        private Camera bgCamera;
        private GameObject alleyRoot;
        private GameObject homeRoot;
        private Light sunLight;
        private Material ballMat;
        private Material homeBallMat;
        private Material positionRingMat;
        private Transform obstacleGroup;
        private GameObject leftBumperObj;
        private GameObject rightBumperObj;

        // Home showcase animation state
        private Transform homePedestalGroup;
        private Transform homeBallTransform;
        private ParticleSystem homeParticles;
        private ParticleSystem.Particle[] particleBuffer;
        private float[] particleY;
        private Vector2[] particleXZ;

        private bool isHomeActive = true;
        private bool headlessMode = false;

        // Home showcase framing (positions the maple pro-alley turntable cleanly in the center hero window
        // between the top brand header and the bottom frosted-glass command dock)
        private const float HomeCamHeight = 2.35f;
        private const float HomeCamDistance = -7.65f;
        private static readonly Vector3 HomeCamTarget = new Vector3(0f, -0.18f, 0.15f);
        private int lastScreenW;
        private int lastScreenH;

        private Action<float> onBallPinImpact;
        private Action<float> onRailImpact;
        private Action<BowlingPinBody, float> onPinImpact;
        public event Action<BowlingSurfaceKind, float, float> OnSurfaceImpact;
        private readonly Dictionary<Rigidbody, BowlingPinBody> pinByBody = new Dictionary<Rigidbody, BowlingPinBody>(16);
        private bool contactEventSubscribed;

        public void Initialize(
            Color initialBallColor,
            BowlingContactBuffer contactBuffer,
            Action<float> ballPinImpactCallback = null,
            Action<float> railImpactCallback = null,
            Action<BowlingPinBody, float> pinImpactCallback = null,
            bool headless = false)
        {
            headlessMode = headless;
            ContactBuffer = contactBuffer ?? new BowlingContactBuffer();
            onBallPinImpact = ballPinImpactCallback;
            onRailImpact = railImpactCallback;
            onPinImpact = pinImpactCallback;

            BowlingPhysicsConfig.ApplyGlobalPhysicsSettings();

            if (!headlessMode)
            {
                var existingCameras = FindObjectsByType<Camera>();
                foreach (var c in existingCameras)
                    BowlingGraphics.SafeDestroy(c.gameObject);

                var existingLights = FindObjectsByType<Light>();
                foreach (var l in existingLights)
                    BowlingGraphics.SafeDestroy(l.gameObject);

                var bgObj = new GameObject("BackdropCamera");
                bgObj.transform.SetParent(transform, false);
                bgCamera = bgObj.AddComponent<Camera>();
                bgCamera.clearFlags = CameraClearFlags.SolidColor;
                bgCamera.backgroundColor = BowlingGraphics.Hex("#040d15");
                bgCamera.cullingMask = 0;
                bgCamera.depth = -10;
                bgObj.AddComponent<AudioListener>();
            }

            Mesh pinMesh = BowlingGraphics.CreatePinMesh();
            Mesh pinLowerColMesh = BowlingGraphics.CreatePinLowerColliderMesh(BowlingPhysicsConfig.PinMeshScale);
            Texture2D pinTex = BowlingGraphics.CreatePinTexture();
            Material pinMat = BowlingGraphics.CreateStandardMaterial(Color.white, 0.05f, 0.82f, pinTex);

            ballMat = BowlingGraphics.CreateStandardMaterial(initialBallColor, 0.08f, 0.94f);
            homeBallMat = BowlingGraphics.CreateStandardMaterial(initialBallColor, 0.08f, 0.94f);

            BuildAlleyScene(pinMesh, pinLowerColMesh, pinMat);

            if (!contactEventSubscribed)
            {
                Physics.ContactEvent += HandlePhysicsContacts;
                contactEventSubscribed = true;
            }

            if (!headlessMode)
            {
                BuildHomeScene(pinMesh, pinMat);
                SetHomeSceneActive(true);
                UpdateViewport(true);
            }
            else
            {
                isHomeActive = false;
                alleyRoot.SetActive(true);
            }
        }

        private void BuildAlleyScene(Mesh pinMesh, Mesh pinLowerColMesh, Material pinMat)
        {
            alleyRoot = new GameObject("AlleyScene");
            alleyRoot.transform.SetParent(transform, false);

            if (!headlessMode)
            {
                var camObj = new GameObject("AlleyCamera");
                camObj.transform.SetParent(alleyRoot.transform, false);
                camObj.tag = "MainCamera";
                AlleyCamera = camObj.AddComponent<Camera>();
                AlleyCamera.clearFlags = CameraClearFlags.SolidColor;
                AlleyCamera.backgroundColor = BowlingGraphics.Hex("#04040a");
                AlleyCamera.fieldOfView = 66f;
                AlleyCamera.nearClipPlane = 0.1f;
                AlleyCamera.farClipPlane = 60f;
                AlleyCamera.depth = 0;
                camObj.transform.position = new Vector3(0f, 2.3f, -6.9f);
                camObj.transform.LookAt(new Vector3(0f, 0.2f, 5f));

                var sunObj = new GameObject("SunLight");
                sunObj.transform.SetParent(alleyRoot.transform, false);
                sunLight = sunObj.AddComponent<Light>();
                sunLight.type = LightType.Directional;
                sunLight.color = Color.white;
                sunLight.intensity = 1.0f;
                sunLight.shadows = LightShadows.Soft;
                sunLight.shadowStrength = 0.72f;
                sunLight.shadowBias = 0.02f;
                sunLight.shadowNormalBias = 0.2f;
                sunObj.transform.position = new Vector3(1.5f, 9f, -3f);
                sunObj.transform.LookAt(new Vector3(0f, 0f, 5f));

                var deckObj = new GameObject("PinDeckSpot");
                deckObj.transform.SetParent(alleyRoot.transform, false);
                var deckSpot = deckObj.AddComponent<Light>();
                deckSpot.type = LightType.Spot;
                deckSpot.color = BowlingGraphics.Hex("#fff0d0");
                deckSpot.intensity = 2.4f;
                deckSpot.range = 30f;
                deckSpot.spotAngle = 62f;
                deckObj.transform.position = new Vector3(0f, 6f, 6f);
                deckObj.transform.LookAt(new Vector3(0f, 0f, 12f));

                var blObj = new GameObject("BallLight");
                blObj.transform.SetParent(alleyRoot.transform, false);
                BallLight = blObj.AddComponent<Light>();
                BallLight.type = LightType.Point;
                BallLight.color = BowlingGraphics.Hex("#ff6a5a");
                BallLight.intensity = 1.1f;
                BallLight.range = 4.5f;
                blObj.transform.position = new Vector3(0f, 0.9f, BallStartZ - 0.6f);
            }

            // Visual Wood Lane & Approach
            Texture2D woodTex = BowlingGraphics.CreateWoodTexture(4f);
            Material woodMat = BowlingGraphics.CreateStandardMaterial(Color.white, 0.04f, 0.78f, woodTex);
            CreateLaneQuad("LaneWood", alleyRoot.transform, BowlingPhysicsConfig.LaneWidth, 18f, woodMat, new Vector3(0f, 0f, 5f), 1f, 4f);
            CreateLaneQuad("ApproachWood", alleyRoot.transform, 6f, 5f, woodMat, new Vector3(0f, 0.001f, -6.5f), 1f, 1.2f);

            // Real Solid Static PhysX Colliders for Lane, Approach, Gutters, Rails, Pit & Back Cushion
            BuildStaticAlleyColliders();

            // Visual Gutters, Side Metallic Rails, Blue LED Strips, Dark Side Cabinets
            Material darkMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#0d0d14"), 0.05f, 0.4f);
            Material railMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#9fb4cc"), 0.85f, 0.72f, null, BowlingGraphics.Hex("#1b4f8f"), 0.45f);
            Material cabMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#08080d"), 0f, 0.25f);
            Material blueLedMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#111111"), 0f, 0.5f, null, BowlingGraphics.Hex("#39a7ff"), 2.4f);

            int[] sides = { -1, 1 };
            foreach (int s in sides)
            {
                // Gutter trough spans x = 1.05 .. 1.52 (width 0.47m, center 1.285m)
                CreateLaneQuad($"Gutter_{s}", alleyRoot.transform, 0.47f, 18f, darkMat, new Vector3(s * 1.285f, BowlingPhysicsConfig.GutterFloorY, 5f));
                CreateBox($"Rail_{s}", alleyRoot.transform, new Vector3(0.48f, 0.28f, 18f), railMat, new Vector3(s * 1.76f, 0.1f, 5f), false);
                CreateBox($"Cabinet_{s}", alleyRoot.transform, new Vector3(3f, 1.2f, 18f), cabMat, new Vector3(s * 3.5f, -0.2f, 5f), false);
                CreateBox($"LedStrip_{s}", alleyRoot.transform, new Vector3(0.05f, 0.05f, 18f), blueLedMat, new Vector3(s * 1.54f, 0.26f, 5f), false);
            }

            // Visual Pin Pit & Back Wall
            CreateLaneQuad("PinPitFloor", alleyRoot.transform, 3.6f, 2.4f, darkMat, new Vector3(0f, BowlingPhysicsConfig.PitFloorY, 15.1f));
            Material backMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#050509"), 0f, 0.1f);
            CreateBox("BackWall", alleyRoot.transform, new Vector3(8f, 5f, 0.3f), backMat, new Vector3(0f, 1.6f, BowlingPhysicsConfig.BackWallZ), false);

            // (No overhead light bars: they sat inside the approach camera's upper view and showed up as
            //  stray white bars between the scorecards. Lane lighting comes from the sun + deck spotlight.)

            // Pinsetter Hood + Red Accent Light
            Material setterMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#15151f"), 0.6f, 0.6f);
            CreateBox("Pinsetter", alleyRoot.transform, new Vector3(3.6f, 1.6f, 0.8f), setterMat, new Vector3(0f, 2.2f, 14.8f), false);
            Material redLedMat = BowlingGraphics.CreateStandardMaterial(BowlingGraphics.Hex("#111111"), 0f, 0.3f, null, BowlingGraphics.Hex("#ff3b3b"), 2.0f);
            CreateBox("PinsetterLight", alleyRoot.transform, new Vector3(3.2f, 0.06f, 0.05f), redLedMat, new Vector3(0f, 1.5f, 14.38f), false);

            // 7 Lane Aim Arrows
            Mesh arrowMesh = BowlingGraphics.CreateArrowMesh();
            Material arrowMat = BowlingGraphics.CreateUnlitMaterial(BowlingGraphics.Hex("#8d1017"));
            Vector2[] arrowCoords =
            {
                new Vector2(-0.70f, 3.45f),
                new Vector2(-0.45f, 3.95f),
                new Vector2(-0.22f, 4.45f),
                new Vector2( 0.00f, 4.95f),
                new Vector2( 0.22f, 4.45f),
                new Vector2( 0.45f, 3.95f),
                new Vector2( 0.70f, 3.45f)
            };
            for (int i = 0; i < arrowCoords.Length; i++)
            {
                var ao = new GameObject($"Arrow_{i}");
                ao.transform.SetParent(alleyRoot.transform, false);
                ao.transform.position = new Vector3(arrowCoords[i].x, 0.012f, arrowCoords[i].y);
                ao.AddComponent<MeshFilter>().sharedMesh = arrowMesh;
                var mr = ao.AddComponent<MeshRenderer>();
                mr.sharedMaterial = arrowMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // Foul Line
            Material foulMat = BowlingGraphics.CreateUnlitMaterial(BowlingGraphics.Hex("#5a2a10"));
            CreateLaneQuad("FoulLine", alleyRoot.transform, BowlingPhysicsConfig.LaneWidth, 0.05f, foulMat, new Vector3(0f, 0.01f, -2.6f));

            // Curved 3D Aim Trajectory Ribbon (supports straight + oiled/dry backend hook bend)
            GuideObject = new GameObject("AimGuideCurve");
            GuideObject.transform.SetParent(alleyRoot.transform, false);
            GuideLine = GuideObject.AddComponent<LineRenderer>();
            GuideLine.useWorldSpace = true;
            GuideLine.positionCount = 20;
            GuideLine.startWidth = 0.085f;
            GuideLine.endWidth = 0.045f;
            GuideLine.numCapVertices = 4;
            GuideLine.numCornerVertices = 4;
            GuideLine.shadowCastingMode = ShadowCastingMode.Off;
            GuideLine.receiveShadows = false;
            GuideLine.alignment = LineAlignment.TransformZ;
            GuideObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            GuideLine.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            var gGrad = new Gradient();
            gGrad.SetKeys(
                new[] { new GradientColorKey(BowlingGraphics.Hex("#ffe56e"), 0f), new GradientColorKey(BowlingGraphics.Hex("#4ef0ff"), 1f) },
                new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0.55f, 0.72f), new GradientAlphaKey(0.15f, 1f) });
            GuideLine.colorGradient = gGrad;
            GuideObject.SetActive(false);

            // Subtle Glowing Approach Ball Positioning Ring (cyan for player, coral-violet for opponent setup)
            PositionRingObject = new GameObject("BallPositionRing");
            PositionRingObject.transform.SetParent(alleyRoot.transform, false);
            PositionRingObject.transform.position = new Vector3(0f, 0.015f, BallStartZ);
            PositionRingObject.AddComponent<MeshFilter>().sharedMesh = BowlingGraphics.CreateTorusMesh(0.285f, 0.016f, 10, 40);
            var ringMr = PositionRingObject.AddComponent<MeshRenderer>();
            positionRingMat = BowlingGraphics.CreateUnlitMaterial(BowlingGraphics.Hex("#38e8ff", 0.78f), true);
            ringMr.sharedMaterial = positionRingMat;
            ringMr.shadowCastingMode = ShadowCastingMode.Off;
            ringMr.receiveShadows = false;
            PositionRingObject.SetActive(false);

            // 10 Independent Dynamic Rigid-Body Bowling Pins (Standard USBC 2.0x Triangular Rack)
            Pins = new BowlingPinBody[10];
            int idx = 0;
            for (int row = 0; row < 4; row++)
            {
                for (int k = 0; k <= row; k++)
                {
                    float px = (k - row * 0.5f) * BowlingPhysicsConfig.PinSpacingX;
                    float pz = BowlingPhysicsConfig.HeadPinZ + row * BowlingPhysicsConfig.PinSpacingZ;
                    Vector3 homePos = new Vector3(px, 0f, pz);

                    var pinRoot = new GameObject($"Pin_{idx + 1}");
                    pinRoot.transform.SetParent(alleyRoot.transform, false);
                    pinRoot.transform.position = homePos;

                    var meshObj = new GameObject("Mesh");
                    meshObj.transform.SetParent(pinRoot.transform, false);
                    meshObj.transform.localScale = Vector3.one * BowlingPhysicsConfig.PinMeshScale;
                    meshObj.AddComponent<MeshFilter>().sharedMesh = pinMesh;
                    var mr = meshObj.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = pinMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;

                    var pinBody = pinRoot.AddComponent<BowlingPinBody>();
                    pinBody.Initialize(idx, homePos, meshObj.transform, pinLowerColMesh);
                    Pins[idx] = pinBody;
                    pinByBody[pinBody.Body] = pinBody;
                    idx++;
                }
            }

            // Real Dynamic Glossy Bowling Ball
            GameObject ballGo = BowlingGraphics.CreateBallWithHoles("BowlingBall", alleyRoot.transform, ballMat, true);
            Ball = ballGo.AddComponent<BowlingBallBody>();
            Ball.Initialize();
            ShowBall(0f);

            var obsObj = new GameObject("Obstacles");
            obsObj.transform.SetParent(alleyRoot.transform, false);
            obstacleGroup = obsObj.transform;

            Physics.SyncTransforms();
        }

        private void OnDestroy()
        {
            if (contactEventSubscribed)
            {
                Physics.ContactEvent -= HandlePhysicsContacts;
                contactEventSubscribed = false;
            }
        }

        private void HandlePhysicsContacts(PhysicsScene scene, NativeArray<ContactPairHeader>.ReadOnly headerArray)
        {
            if (Ball == null || Pins == null) return;
            Rigidbody ballRb = Ball.Body;

            for (int i = 0; i < headerArray.Length; i++)
            {
                ContactPairHeader header = headerArray[i];
                Rigidbody rbA = header.body as Rigidbody;
                Rigidbody rbB = header.otherBody as Rigidbody;
                if (rbA == null && rbB == null) continue;

                bool aIsBall = rbA == ballRb;
                bool bIsBall = rbB == ballRb;
                BowlingPinBody pinA = (!aIsBall && rbA != null && pinByBody.TryGetValue(rbA, out var pa)) ? pa : null;
                BowlingPinBody pinB = (!bIsBall && rbB != null && pinByBody.TryGetValue(rbB, out var pb)) ? pb : null;

                if (!aIsBall && !bIsBall && pinA == null && pinB == null)
                    continue;

                float relSpeed = (header.bodyLinearVelocity - header.otherBodyLinearVelocity).magnitude;

                for (int j = 0; j < header.pairCount; j++)
                {
                    ContactPair pair = header.GetContactPair(j);
                    if (pair.contactCount == 0) continue;

                    Vector3 impulse = pair.impulseSum;
                    float impMag = impulse.magnitude;
                    if (impMag < 0.005f && relSpeed < 0.05f)
                        continue;

                    ContactPairPoint pt = pair.GetContactPoint(0);

                    if ((aIsBall && pinB != null) || (bIsBall && pinA != null))
                    {
                        BowlingPinBody hitPin = aIsBall ? pinB : pinA;
                        if (hitPin.State == PinLifecycleState.Swept) continue;

                        hitPin.RecordBallContact(impMag);
                        Ball.RecordPinContact(impMag);

                        ContactBuffer?.Add(new BowlingContactRecord
                        {
                            Point = pt.position,
                            Normal = pt.normal,
                            Impulse = impulse,
                            ImpulseMagnitude = impMag,
                            RelativeSpeed = relSpeed,
                            Timestamp = Time.time,
                            IsBallToPin = true,
                            IsPinToPin = false,
                            PinIndexA = -1,
                            PinIndexB = hitPin.Index
                        });

                        if (pair.isCollisionEnter || impMag > 0.5f)
                            onBallPinImpact?.Invoke(impMag);
                    }
                    else if (pinA != null && pinB != null && pinA.Index != pinB.Index)
                    {
                        if (pinA.State == PinLifecycleState.Swept || pinB.State == PinLifecycleState.Swept) continue;

                        pinA.RecordPinContact(pinB.Index, impMag);
                        pinB.RecordPinContact(pinA.Index, impMag);

                        ContactBuffer?.Add(new BowlingContactRecord
                        {
                            Point = pt.position,
                            Normal = pt.normal,
                            Impulse = impulse,
                            ImpulseMagnitude = impMag,
                            RelativeSpeed = relSpeed,
                            Timestamp = Time.time,
                            IsBallToPin = false,
                            IsPinToPin = true,
                            PinIndexA = Mathf.Min(pinA.Index, pinB.Index),
                            PinIndexB = Mathf.Max(pinA.Index, pinB.Index)
                        });

                        if (pair.isCollisionEnter || impMag > 0.35f)
                            onPinImpact?.Invoke(pinA, impMag);
                    }
                    else if ((aIsBall || bIsBall) && (pair.isCollisionEnter || impMag > 1.8f) && impMag > 0.85f)
                    {
                        Collider staticCol = aIsBall ? pair.otherCollider : pair.collider;
                        BowlingSurfaceKind surface = ClassifyStaticSurface(staticCol, pt.position, isBall: true);
                        if (surface != BowlingSurfaceKind.LaneFloor)
                        {
                            if (pair.isCollisionEnter && impMag > 1.2f)
                                onRailImpact?.Invoke(impMag);
                            OnSurfaceImpact?.Invoke(surface, impMag, pt.position.x);
                        }
                    }
                    else if ((pinA != null || pinB != null) && pair.isCollisionEnter && impMag > 0.45f)
                    {
                        Collider staticCol = pinA != null ? pair.otherCollider : pair.collider;
                        BowlingSurfaceKind surface = ClassifyStaticSurface(staticCol, pt.position, isBall: false);
                        OnSurfaceImpact?.Invoke(surface, impMag, pt.position.x);
                    }
                }
            }
        }

        private static BowlingSurfaceKind ClassifyStaticSurface(Collider col, Vector3 pt, bool isBall)
        {
            if (col != null)
            {
                string n = col.gameObject.name;
                if (n.StartsWith("Bumper", StringComparison.Ordinal)) return BowlingSurfaceKind.Bumper;
                if (n.StartsWith("BackCushion", StringComparison.Ordinal)) return BowlingSurfaceKind.BackCushion;
                if (n.StartsWith("Kickback", StringComparison.Ordinal)) return BowlingSurfaceKind.Kickback;
                if (n.StartsWith("GutterOuterWall", StringComparison.Ordinal)) return BowlingSurfaceKind.GutterWall;
                if (n.StartsWith("GutterFloor", StringComparison.Ordinal)) return BowlingSurfaceKind.GutterFloor;
                if (n.StartsWith("Obstacle", StringComparison.Ordinal)) return BowlingSurfaceKind.Obstacle;
                if (n.StartsWith("PinPit", StringComparison.Ordinal)) return BowlingSurfaceKind.BackCushion;
                if (n.StartsWith("LaneFloor", StringComparison.Ordinal) || n.StartsWith("ApproachFloor", StringComparison.Ordinal))
                    return BowlingSurfaceKind.LaneFloor;
            }

            if (pt.z > BowlingPhysicsConfig.LaneEndZ + 0.4f) return BowlingSurfaceKind.BackCushion;
            if (Mathf.Abs(pt.x) > BowlingPhysicsConfig.LaneHalfWidth + 0.05f)
                return isBall ? BowlingSurfaceKind.GutterWall : BowlingSurfaceKind.Kickback;
            return BowlingSurfaceKind.LaneFloor;
        }

        private void BuildStaticAlleyColliders()
        {
            var colRoot = new GameObject("AlleyColliders");
            colRoot.transform.SetParent(alleyRoot.transform, false);

            // Solid 0.50m-thick Wood Lane Slab (top flush at y = 0.000m, z = -4 .. +14, width = 2.10m)
            CreateStaticBoxCollider("LaneFloorCollider", colRoot.transform,
                new Vector3(0f, -0.25f, 5.0f),
                new Vector3(BowlingPhysicsConfig.LaneWidth, 0.50f, 18.0f),
                BowlingPhysicsConfig.LaneMaterial);

            // Solid Approach Slab (top flush at y = 0.000m, z = -9 .. -4)
            CreateStaticBoxCollider("ApproachFloorCollider", colRoot.transform,
                new Vector3(0f, -0.25f, -6.5f),
                new Vector3(6.0f, 0.50f, 5.0f),
                BowlingPhysicsConfig.LaneMaterial);

            // Left & Right Gutter Floor Slabs + Outer Rail Walls + Pin-Deck Kickback Side Walls
            int[] sides = { -1, 1 };
            foreach (int s in sides)
            {
                // Gutter trough floor: top flush at y = -0.09m, x spans 1.05 .. 1.56
                CreateStaticBoxCollider($"GutterFloorCollider_{s}", colRoot.transform,
                    new Vector3(s * 1.305f, BowlingPhysicsConfig.GutterFloorY - 0.25f, 5.0f),
                    new Vector3(0.51f, 0.50f, 18.0f),
                    BowlingPhysicsConfig.GutterMaterial);

                // Outer gutter rail wall: inner face strictly at x = ±1.52m
                CreateStaticBoxCollider($"GutterOuterWall_{s}", colRoot.transform,
                    new Vector3(s * 1.77f, 0.35f, 5.0f),
                    new Vector3(0.50f, 1.10f, 18.0f),
                    BowlingPhysicsConfig.GutterMaterial);

                // Pin deck side kickback walls (z = 10.5 .. 16.0, inner face at x = ±1.52m)
                CreateStaticBoxCollider($"KickbackWall_{s}", colRoot.transform,
                    new Vector3(s * 1.77f, 0.85f, 13.25f),
                    new Vector3(0.50f, 2.20f, 5.5f),
                    BowlingPhysicsConfig.KickbackMaterial);
            }

            // Pin Pit Floor Slab (top at y = -0.45m, z = 14.0 .. 16.6)
            CreateStaticBoxCollider("PinPitFloorCollider", colRoot.transform,
                new Vector3(0f, BowlingPhysicsConfig.PitFloorY - 0.25f, 15.3f),
                new Vector3(4.2f, 0.50f, 2.6f),
                BowlingPhysicsConfig.CushionMaterial);

            // Back Cushion Wall (absorbs ball and flying pins at z = 15.65m)
            CreateStaticBoxCollider("BackCushionCollider", colRoot.transform,
                new Vector3(0f, 0.90f, BowlingPhysicsConfig.BackWallZ),
                new Vector3(4.6f, 3.0f, 0.40f),
                BowlingPhysicsConfig.CushionMaterial);

            // Toggleable Real Physical Bumpers along lane edges (x inner face at ±1.04m)
            leftBumperObj = CreateStaticBoxCollider("BumperLeft", colRoot.transform,
                new Vector3(-1.08f, 0.14f, 4.75f),
                new Vector3(0.08f, 0.28f, 17.5f),
                BowlingPhysicsConfig.BumperMaterial);
            rightBumperObj = CreateStaticBoxCollider("BumperRight", colRoot.transform,
                new Vector3(1.08f, 0.14f, 4.75f),
                new Vector3(0.08f, 0.28f, 17.5f),
                BowlingPhysicsConfig.BumperMaterial);
            SetBumpersActive(false);
        }

        private static GameObject CreateStaticBoxCollider(string name, Transform parent, Vector3 center, Vector3 size, PhysicsMaterial mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            var bc = go.AddComponent<BoxCollider>();
            bc.size = size;
            bc.sharedMaterial = mat;
            return go;
        }

        public void SetBumpersActive(bool active)
        {
            if (leftBumperObj != null) leftBumperObj.SetActive(active);
            if (rightBumperObj != null) rightBumperObj.SetActive(active);
        }

        private void BuildHomeScene(Mesh pinMesh, Material pinMat)
        {
            homeRoot = new GameObject("HomeShowcaseScene");
            homeRoot.transform.SetParent(transform, false);

            var hcamObj = new GameObject("HomeCamera");
            hcamObj.transform.SetParent(homeRoot.transform, false);
            HomeCamera = hcamObj.AddComponent<Camera>();
            HomeCamera.clearFlags = CameraClearFlags.SolidColor;
            HomeCamera.backgroundColor = BowlingGraphics.Hex("#06131e");
            HomeCamera.fieldOfView = 38f;
            HomeCamera.nearClipPlane = 0.1f;
            HomeCamera.farClipPlane = 50f;
            HomeCamera.depth = 0;
            hcamObj.transform.position = new Vector3(0f, HomeCamHeight, HomeCamDistance);
            hcamObj.transform.LookAt(HomeCamTarget);

            // Studio three-point lighting: warm golden key + electric cyan rim + subtle coral-amber back fill
            var keyObj = new GameObject("HomeKeyLight");
            keyObj.transform.SetParent(homeRoot.transform, false);
            var hk = keyObj.AddComponent<Light>();
            hk.type = LightType.Spot;
            hk.color = BowlingGraphics.Hex("#ffe6bd");
            hk.intensity = 3.6f;
            hk.range = 32f;
            hk.spotAngle = 64f;
            hk.shadows = LightShadows.Soft;
            keyObj.transform.position = new Vector3(2.8f, 6.2f, -4.8f);
            keyObj.transform.LookAt(new Vector3(0f, 0.25f, 0f));

            var rimObj = new GameObject("HomeCyanRimLight");
            rimObj.transform.SetParent(homeRoot.transform, false);
            var hr = rimObj.AddComponent<Light>();
            hr.type = LightType.Point;
            hr.color = BowlingGraphics.Hex("#28e5ff");
            hr.intensity = 2.6f;
            hr.range = 15f;
            rimObj.transform.position = new Vector3(-3.8f, 2.2f, 1.8f);

            var warmAccentObj = new GameObject("HomeAmberRimLight");
            warmAccentObj.transform.SetParent(homeRoot.transform, false);
            var ha = warmAccentObj.AddComponent<Light>();
            ha.type = LightType.Point;
            ha.color = BowlingGraphics.Hex("#ff9138");
            ha.intensity = 1.9f;
            ha.range = 13f;
            warmAccentObj.transform.position = new Vector3(3.4f, 1.8f, 2.2f);

            var fillObj = new GameObject("HomeFillLight");
            fillObj.transform.SetParent(homeRoot.transform, false);
            var hf = fillObj.AddComponent<Light>();
            hf.type = LightType.Directional;
            hf.color = BowlingGraphics.Hex("#8cdbf0");
            hf.intensity = 0.65f;
            fillObj.transform.rotation = Quaternion.Euler(38f, -28f, 0f);

            // Subtle dark glossy lounge floor extending smoothly into atmospheric fog (zero hard horizon seam)
            Material loungeFloorMat = BowlingGraphics.CreateStandardMaterial(
                BowlingGraphics.Hex("#071724"), 0.45f, 0.85f);
            CreateLaneQuad("LoungeFloor", homeRoot.transform, 24f, 40f, loungeFloorMat, new Vector3(0f, -0.32f, 12f));

            Material cyanLedMat = BowlingGraphics.CreateUnlitMaterial(BowlingGraphics.Hex("#26e6ff"));
            Material amberLedMat = BowlingGraphics.CreateUnlitMaterial(BowlingGraphics.Hex("#ffb636"));
            int[] sides = { -1, 1 };
            foreach (int s in sides)
            {
                // Sleek converging midnight bowling-club floor accent rails fading softly into distance
                var rail = CreateBox($"BgNeonRail_{s}", homeRoot.transform, new Vector3(0.032f, 0.02f, 22f), cyanLedMat, new Vector3(s * 1.65f, -0.29f, 8.5f), false);
                rail.transform.localRotation = Quaternion.Euler(0f, -s * 4.5f, 0f);

                var outerRail = CreateBox($"BgAmberRail_{s}", homeRoot.transform, new Vector3(0.020f, 0.015f, 20f), amberLedMat, new Vector3(s * 2.15f, -0.29f, 9.0f), false);
                outerRail.transform.localRotation = Quaternion.Euler(0f, -s * 6f, 0f);
            }

            // Sleek Pro-Alley Turntable Stage (brushed dark titanium bezel + honey-maple wood inlay + twin neon rings)
            var grp = new GameObject("PedestalGroup");
            grp.transform.SetParent(homeRoot.transform, false);
            homePedestalGroup = grp.transform;

            var baseBezel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            baseBezel.name = "StageBezel";
            baseBezel.transform.SetParent(homePedestalGroup, false);
            baseBezel.transform.localPosition = new Vector3(0f, -0.04f, 0f);
            baseBezel.transform.localScale = new Vector3(2.38f, 0.14f, 2.38f);
            BowlingGraphics.SafeDestroy(baseBezel.GetComponent<Collider>());
            baseBezel.GetComponent<MeshRenderer>().sharedMaterial = BowlingGraphics.CreateStandardMaterial(
                BowlingGraphics.Hex("#0d2233"), 0.78f, 0.82f, null, BowlingGraphics.Hex("#0c3b52"), 0.35f);

            // Real honey-maple wood top inlay on the turntable
            Texture2D stageWoodTex = BowlingGraphics.CreateWoodTexture(1.35f);
            var woodDeck = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            woodDeck.name = "MapleDeckInlay";
            woodDeck.transform.SetParent(homePedestalGroup, false);
            woodDeck.transform.localPosition = new Vector3(0f, 0.095f, 0f);
            woodDeck.transform.localScale = new Vector3(2.14f, 0.025f, 2.14f);
            BowlingGraphics.SafeDestroy(woodDeck.GetComponent<Collider>());
            woodDeck.GetComponent<MeshRenderer>().sharedMaterial = BowlingGraphics.CreateStandardMaterial(
                BowlingGraphics.Hex("#f5d7a8"), 0.06f, 0.84f, stageWoodTex);

            // Outer glowing electric-cyan LED halo + inner championship amber-gold trim ring
            var cyanRing = new GameObject("CyanHaloRing");
            cyanRing.transform.SetParent(homePedestalGroup, false);
            cyanRing.transform.localPosition = new Vector3(0f, 0.09f, 0f);
            cyanRing.AddComponent<MeshFilter>().sharedMesh = BowlingGraphics.CreateTorusMesh(1.19f, 0.026f, 14, 72);
            cyanRing.AddComponent<MeshRenderer>().sharedMaterial = cyanLedMat;

            var goldRing = new GameObject("GoldInnerRing");
            goldRing.transform.SetParent(homePedestalGroup, false);
            goldRing.transform.localPosition = new Vector3(0f, 0.122f, 0f);
            goldRing.AddComponent<MeshFilter>().sharedMesh = BowlingGraphics.CreateTorusMesh(1.07f, 0.018f, 12, 72);
            goldRing.AddComponent<MeshRenderer>().sharedMaterial = amberLedMat;

            // Subtle inlaid crimson lane aim arrows on the maple turntable deck
            Mesh arrowMesh = BowlingGraphics.CreateArrowMesh();
            Material arrowMat = BowlingGraphics.CreateUnlitMaterial(BowlingGraphics.Hex("#a6181f"));
            Vector2[] deckArrows = { new Vector2(-0.22f, -0.58f), new Vector2(0.00f, -0.44f), new Vector2(0.22f, -0.58f) };
            for (int i = 0; i < deckArrows.Length; i++)
            {
                var ao = new GameObject($"DeckArrow_{i}");
                ao.transform.SetParent(homePedestalGroup, false);
                ao.transform.localPosition = new Vector3(deckArrows[i].x, 0.126f, deckArrows[i].y);
                ao.transform.localScale = Vector3.one * 0.72f;
                ao.AddComponent<MeshFilter>().sharedMesh = arrowMesh;
                var amr = ao.AddComponent<MeshRenderer>();
                amr.sharedMaterial = arrowMat;
                amr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // 6 showcase pins in a crisp triangle on the honey-maple deck
            Vector2[] showcasePins =
            {
                new Vector2(-0.44f,  0.48f),
                new Vector2( 0.00f,  0.48f),
                new Vector2( 0.44f,  0.48f),
                new Vector2(-0.22f,  0.10f),
                new Vector2( 0.22f,  0.10f),
                new Vector2( 0.00f, -0.26f)
            };
            for (int i = 0; i < showcasePins.Length; i++)
            {
                var pObj = new GameObject($"ShowcasePin_{i}");
                pObj.transform.SetParent(homePedestalGroup, false);
                pObj.transform.localPosition = new Vector3(showcasePins[i].x, 0.120f, showcasePins[i].y);
                pObj.transform.localScale = Vector3.one * 0.37f;
                pObj.AddComponent<MeshFilter>().sharedMesh = pinMesh;
                var mr = pObj.AddComponent<MeshRenderer>();
                mr.sharedMaterial = pinMat;
                mr.shadowCastingMode = ShadowCastingMode.On;
            }

            // Equipped glossy hero ball posed prominently front-left on the maple deck
            var hb = BowlingGraphics.CreateBallWithHoles("HeroBall", homePedestalGroup, homeBallMat, true);
            hb.transform.localPosition = new Vector3(-0.54f, 0.120f + BowlingPhysicsConfig.BallRadius * 1.68f, -0.68f);
            hb.transform.localScale = Vector3.one * 1.68f;
            homeBallTransform = hb.transform;

            // Floating champagne-gold & electric-cyan ambient bokeh particles
            var ptObj = new GameObject("FloatingParticles");
            ptObj.transform.SetParent(homeRoot.transform, false);
            homeParticles = ptObj.AddComponent<ParticleSystem>();
            var main = homeParticles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 75;
            main.startLifetime = 9999f;
            main.startSpeed = 0f;
            main.startSize = 0.06f;
            main.startColor = Color.white;
            var emission = homeParticles.emission;
            emission.enabled = false;
            var psr = ptObj.GetComponent<ParticleSystemRenderer>();
            var ptMat = new Material(Shader.Find("Sprites/Default"));
            ptMat.mainTexture = BowlingGraphics.GetCircleSprite(Color.white, Color.clear, 0, 32).texture;
            psr.sharedMaterial = ptMat;

            particleBuffer = new ParticleSystem.Particle[75];
            particleY = new float[75];
            particleXZ = new Vector2[75];
            Color cyanDust = BowlingGraphics.Hex("#3eeeff", 0.55f);
            Color goldDust = BowlingGraphics.Hex("#ffd05c", 0.62f);
            for (int i = 0; i < 75; i++)
            {
                particleXZ[i] = new Vector2(UnityEngine.Random.Range(-2.8f, 2.8f), UnityEngine.Random.Range(-2.5f, 3.2f));
                particleY[i] = UnityEngine.Random.Range(-0.2f, 3.6f);
                particleBuffer[i] = new ParticleSystem.Particle
                {
                    position = new Vector3(particleXZ[i].x, particleY[i], particleXZ[i].y),
                    startSize = UnityEngine.Random.Range(0.035f, 0.072f),
                    startColor = (i % 2 == 0) ? cyanDust : goldDust,
                    remainingLifetime = 999f,
                    startLifetime = 999f
                };
            }
            homeParticles.Play();
            homeParticles.SetParticles(particleBuffer, 75);
        }

        private static GameObject CreateLaneQuad(string name, Transform parent, float width, float length, Material mat, Vector3 pos, float uvX = 1f, float uvY = 1f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<MeshFilter>().sharedMesh = BowlingGraphics.CreateQuadXZ(width, length, uvX, uvY);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.receiveShadows = true;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 scale, Material mat, Vector3 pos, bool castShadows)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            BowlingGraphics.SafeDestroy(go.GetComponent<Collider>());
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        public void SetHomeSceneActive(bool homeActive)
        {
            if (headlessMode) return;

            isHomeActive = homeActive;
            if (homeRoot != null) homeRoot.SetActive(homeActive);
            if (alleyRoot != null) alleyRoot.SetActive(!homeActive);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;

            if (homeActive)
            {
                RenderSettings.ambientSkyColor = BowlingGraphics.Hex("#9ce5f5") * 0.72f;
                RenderSettings.ambientEquatorColor = BowlingGraphics.Hex("#184e68") * 0.65f;
                RenderSettings.ambientGroundColor = BowlingGraphics.Hex("#071622");
                RenderSettings.fogColor = BowlingGraphics.Hex("#06131e");
                RenderSettings.fogStartDistance = 7.5f;
                RenderSettings.fogEndDistance = 18.5f;
            }
            else
            {
                RenderSettings.ambientSkyColor = BowlingGraphics.Hex("#fff1dc") * 0.72f;
                RenderSettings.ambientEquatorColor = BowlingGraphics.Hex("#5c5674") * 0.5f;
                RenderSettings.ambientGroundColor = BowlingGraphics.Hex("#1b1b36");
                RenderSettings.fogColor = BowlingGraphics.Hex("#04040a");
                RenderSettings.fogStartDistance = 17f;
                RenderSettings.fogEndDistance = 32f;
            }
        }

        public void SetPositionRingStyle(bool isOpponent)
        {
            if (positionRingMat != null)
                positionRingMat.color = isOpponent
                    ? BowlingGraphics.Hex("#ff6b8b", 0.75f)
                    : BowlingGraphics.Hex("#38e8ff", 0.78f);
        }

        public void SetBallColor(Color c)
        {
            if (ballMat != null) ballMat.color = c;
            if (homeBallMat != null) homeBallMat.color = c;
        }

        public void ApplyGraphicsQuality(int gfxLevel)
        {
            if (sunLight != null)
                sunLight.shadows = gfxLevel > 0 ? LightShadows.Soft : LightShadows.None;

            QualitySettings.shadowResolution = gfxLevel >= 2
                ? ShadowResolution.VeryHigh
                : gfxLevel == 1 ? ShadowResolution.Medium : ShadowResolution.Low;

            QualitySettings.antiAliasing = gfxLevel >= 2 ? 4 : gfxLevel == 1 ? 2 : 0;
        }

        public void ShowBall(float x, float lateralRollDelta = 0f)
        {
            if (Ball != null)
            {
                Ball.PlaceReadyOnApproach(x);
                if (Mathf.Abs(lateralRollDelta) > 1e-4f)
                    Ball.transform.Rotate(0f, 0f, -lateralRollDelta / BowlingPhysicsConfig.BallRadius * Mathf.Rad2Deg, Space.World);
            }
            if (BallLight != null)
                BallLight.transform.position = new Vector3(x, 0.9f, BallStartZ - 0.6f);
            if (PositionRingObject != null)
                PositionRingObject.transform.position = new Vector3(x, 0.015f, BallStartZ);
            Physics.SyncTransforms();
        }

        public int GetStandingPinMask()
        {
            int mask = 0;
            if (Pins == null) return 0;
            for (int i = 0; i < Pins.Length && i < 10; i++)
            {
                if (Pins[i] != null && Pins[i].State == PinLifecycleState.Standing && Pins[i].gameObject.activeSelf && !Pins[i].IsPhysicallyFallen())
                    mask |= 1 << i;
            }
            return mask;
        }

        public void RackPins()
        {
            ContactBuffer?.Clear();
            for (int i = 0; i < Pins.Length; i++)
                Pins[i].ResetToHome();
            Physics.SyncTransforms();
        }

        public void ApplyPinSubset(int[] activePinIndices)
        {
            var keep = new HashSet<int>(activePinIndices);
            for (int i = 0; i < Pins.Length; i++)
            {
                if (!keep.Contains(i))
                    Pins[i].MarkSwept();
            }
            Physics.SyncTransforms();
        }

        public void ApplyStandingPinMask(int standingMask)
        {
            RackPins();
            for (int i = 0; i < Pins.Length; i++)
            {
                if ((standingMask & (1 << i)) == 0)
                    Pins[i].MarkSwept();
            }
            Physics.SyncTransforms();
        }

        /// <summary>
        /// Sweeps only genuinely Fallen pins after a shot settles, while strictly preserving
        /// the physical positions of all Standing pins for the next shot in the frame.
        /// </summary>
        public void SweepFallenPins()
        {
            for (int i = 0; i < Pins.Length; i++)
            {
                BowlingPinBody pin = Pins[i];
                if (pin.State == PinLifecycleState.Swept)
                    continue;

                if (pin.State == PinLifecycleState.Fallen || pin.IsPhysicallyFallen())
                    pin.MarkSwept();
                else
                    pin.PreserveStandingPoseForNextShot();
            }
            Physics.SyncTransforms();
        }

        public void ClearAllPinShotTelemetry()
        {
            for (int i = 0; i < Pins.Length; i++)
                Pins[i].ClearShotTelemetry();
        }

        public int CountStandingPins()
        {
            int count = 0;
            for (int i = 0; i < Pins.Length; i++)
            {
                if (Pins[i].State == PinLifecycleState.Standing && Pins[i].gameObject.activeSelf && !Pins[i].IsPhysicallyFallen())
                    count++;
            }
            return count;
        }

        public void ClearObstacles()
        {
            if (obstacleGroup == null) return;
            for (int i = obstacleGroup.childCount - 1; i >= 0; i--)
                BowlingGraphics.SafeDestroy(obstacleGroup.GetChild(i).gameObject);
        }

        public void BuildObstacles(ObstacleDef[] obstacles)
        {
            ClearObstacles();
            if (obstacles == null || obstacles.Length == 0)
                return;

            Material obsMat = BowlingGraphics.CreateStandardMaterial(
                BowlingGraphics.Hex("#ff9f1a"), 0.1f, 0.6f, null, BowlingGraphics.Hex("#7a3a00"), 0.7f);

            for (int i = 0; i < obstacles.Length; i++)
            {
                ObstacleDef o = obstacles[i];
                var go = CreateBox($"Barrier_{i}", obstacleGroup, new Vector3(o.Width, 0.45f, 0.3f), obsMat, new Vector3(o.X, 0.23f, o.Z), true);
                var bc = go.AddComponent<BoxCollider>();
                bc.sharedMaterial = BowlingPhysicsConfig.BumperMaterial;
            }
            Physics.SyncTransforms();
        }

        public void UpdateViewport(bool force = false)
        {
            if (headlessMode) return;

            int sw = Screen.width;
            int sh = Screen.height;
            if (!force && sw == lastScreenW && sh == lastScreenH)
                return;

            lastScreenW = sw;
            lastScreenH = sh;

            float screenAspect = (float)sw / Mathf.Max(1, sh);
            const float maxPortraitAspect = 0.56f;
            const float desktopPortraitAspect = 430f / 890f;

            if (screenAspect > maxPortraitAspect)
            {
                float normW = desktopPortraitAspect / screenAspect;
                float normX = (1f - normW) * 0.5f;
                ViewportRect = new Rect(normX, 0f, normW, 1f);
            }
            else
            {
                ViewportRect = new Rect(0f, 0f, 1f, 1f);
            }

            float vpAspect = (ViewportRect.width * sw) / Mathf.Max(1f, ViewportRect.height * sh);
            if (AlleyCamera != null)
            {
                AlleyCamera.rect = ViewportRect;
                BaseAlleyFov = Mathf.Clamp(66f * Mathf.Pow(0.5f / Mathf.Max(0.25f, vpAspect), 0.4f), 60f, 78f);
                AlleyCamera.fieldOfView = BaseAlleyFov;
            }
            if (HomeCamera != null)
            {
                HomeCamera.rect = ViewportRect;
            }
        }

        public void UpdateHomeShowcase(float dt, float pointerNormX)
        {
            if (headlessMode || !isHomeActive) return;
            if (homePedestalGroup == null || homeBallTransform == null || HomeCamera == null) return;

            float t = Time.time;
            // Gentle sway (not a full spin) keeps the hero ball in front of the pins at all times
            homePedestalGroup.localRotation = Quaternion.Euler(0f, Mathf.Sin(t * 0.55f) * 22f, 0f);
            homePedestalGroup.localPosition = new Vector3(0f, Mathf.Sin(t * 1.6f) * 0.05f, 0f);

            homeBallTransform.localRotation = Quaternion.Euler(t * 1.2f * Mathf.Rad2Deg, 0f, t * 0.5f * Mathf.Rad2Deg);

            HomeCamera.transform.position = new Vector3(Mathf.Sin(t * 0.25f) * 0.45f + pointerNormX * 1.0f, HomeCamHeight, HomeCamDistance);
            HomeCamera.transform.LookAt(HomeCamTarget);

            if (homeParticles != null && particleBuffer != null && particleY != null && particleXZ != null)
            {
                float step = dt * 0.36f;
                for (int i = 0; i < particleBuffer.Length; i++)
                {
                    particleY[i] += step;
                    if (particleY[i] > 4f) particleY[i] = 0f;
                    particleBuffer[i].position = new Vector3(particleXZ[i].x, particleY[i], particleXZ[i].y);
                }
                homeParticles.SetParticles(particleBuffer, particleBuffer.Length);
            }
        }
    }
}
