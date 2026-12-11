using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PlayzoBowling.Editor
{
    /// <summary>
    /// Runs all 15 critical ten-pin bowling physics tests through the REAL Unity PhysX engine
    /// (120 Hz fixed-step Physics.Simulate using the exact production BowlingWorld, BowlingBallBody,
    /// BowlingPinBody, and BowlingPhysics classes — zero mocks).
    /// </summary>
    public static class BowlingPhysicsTestRunner
    {
        private struct TestResult
        {
            public int Number;
            public string Name;
            public bool Passed;
            public string Details;
        }

        [MenuItem("Playzo Bowling/Run All 15 Physics Tests")]
        public static void RunAllTestsMenu()
        {
            RunAllTestsInternal(exitOnFail: false);
        }

        public static void RunAllTestsCLI()
        {
            bool allPassed = RunAllTestsInternal(exitOnFail: true);
            if (!allPassed)
                EditorApplication.Exit(2);
        }

        private static bool RunAllTestsInternal(bool exitOnFail)
        {
            SimulationMode prevSimMode = Physics.simulationMode;
            float prevFixedDt = Time.fixedDeltaTime;
            Vector3 prevGravity = Physics.gravity;

            Scene originalScene = SceneManager.GetActiveScene();
            bool useAdditive = originalScene.IsValid() && !string.IsNullOrEmpty(originalScene.path);
            Scene testScene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                useAdditive ? NewSceneMode.Additive : NewSceneMode.Single);
            SceneManager.SetActiveScene(testScene);

            var results = new List<TestResult>(15);
            GameObject rootObj = null;

            try
            {
                BowlingPhysicsConfig.ApplyGlobalPhysicsSettings();
                Physics.simulationMode = SimulationMode.Script;

                rootObj = new GameObject("PhysicsTestHarness");
                var contacts = new BowlingContactBuffer(512);
                var world = rootObj.AddComponent<BowlingWorld>();
                BowlingPhysics physics = null;

                world.Initialize(
                    BowlingGraphics.Hex("#d4172a"),
                    contacts,
                    imp => physics?.HandleBallPinImpact(imp),
                    imp => physics?.HandleRailOrObstacleImpact(imp),
                    (pin, imp) => physics?.HandlePinImpact(pin, imp),
                    headless: true);

                physics = new BowlingPhysics(world, null);

                // Validate baseline rack stability before running throw scenarios
                ValidateRackBaseline(world, out string baselineErr);
                if (!string.IsNullOrEmpty(baselineErr))
                    Debug.LogError("[PhysicsTest] Baseline Rack Validation FAILED: " + baselineErr);

                float weakImpulseMeasured = 0f;

                results.Add(RunTest(1, "Straight centre throw", () => Test01_StraightCentreThrow(world, physics)));
                results.Add(RunTest(2, "Extreme left throw", () => Test02_ExtremeLeftThrow(world, physics)));
                results.Add(RunTest(3, "Extreme right throw", () => Test03_ExtremeRightThrow(world, physics)));
                results.Add(RunTest(4, "Ball misses all pins", () => Test04_BallMissesAllPins(world, physics)));
                results.Add(RunTest(5, "Ball hits only leftmost pin", () => Test05_HitsOnlyLeftmostPin(world, physics)));
                results.Add(RunTest(6, "Ball hits only rightmost pin", () => Test06_HitsOnlyRightmostPin(world, physics)));
                results.Add(RunTest(7, "Ball hits head pin", () => Test07_HitsHeadPin(world, physics)));
                results.Add(RunTest(8, "Ball passes between two pins", () => Test08_PassesBetweenTwoPins(world, physics)));
                results.Add(RunTest(9, "Weak ball contact", () => Test09_WeakBallContact(world, physics, out weakImpulseMeasured)));
                results.Add(RunTest(10, "Strong ball contact", () => Test10_StrongBallContact(world, physics, weakImpulseMeasured)));
                results.Add(RunTest(11, "Pin-to-pin chain reaction", () => Test11_PinToPinChainReaction(world, physics)));
                results.Add(RunTest(12, "Gutter ball", () => Test12_GutterBall(world, physics)));
                results.Add(RunTest(13, "Restart during an active shot", () => Test13_RestartDuringActiveShot(world, physics)));
                results.Add(RunTest(14, "Rack reset after a completed shot", () => Test14_RackResetAfterCompletedShot(world, physics)));
                results.Add(RunTest(15, "Standing pins remain standing after next shot", () => Test15_StandingPinsRemainStanding(world, physics)));
                results.Add(RunTest(16, "Curved hook throw bends on dry backend", () => Test16_CurvedHookThrowBendsPhysically(world, physics)));
                results.Add(RunTest(17, "Pocket-hit & miss skill classification", () => Test17_PocketAndSkillClassification(world, physics)));
                results.Add(RunTest(18, "USBC split detection & difficult spare rules", () => Test18_UsbcSplitDetection()));
                results.Add(RunTest(19, "Final-frame 5f & 10f scoring & 300 perfect game", () => Test19_OfficialScoringAndFinalFrame()));
                results.Add(RunTest(20, "Highlight replay ring buffer restores live PhysX cleanly", () => Test20_ReplayRingBufferAndRestore(world, physics)));
                results.Add(RunTest(21, "Progression, daily missions, personal best & achievements", () => Test21_ProgressionAndMissions()));
                results.Add(RunTest(22, "Adaptive bot shot planner & spare targeting", () => Test22_AdaptiveBotPlanner(world)));
                results.Add(RunTest(23, "Full 5-frame Solo 1v1 match E2E (real PhysX + AI + sweeps + scoring)", () => Test23_FullFiveFrameSoloMatchE2E(world, physics)));
            }
            finally
            {
                if (rootObj != null)
                    UnityEngine.Object.DestroyImmediate(rootObj);

                if (useAdditive)
                {
                    if (originalScene.IsValid())
                        SceneManager.SetActiveScene(originalScene);
                    EditorSceneManager.CloseScene(testScene, true);
                }

                Physics.simulationMode = prevSimMode;
                Time.fixedDeltaTime = prevFixedDt;
                Physics.gravity = prevGravity;
            }

            int passCount = 0;
            var sb = new StringBuilder();
            sb.AppendLine("================ PLAYZO BOWLING PHYSICS TEST REPORT ================");
            foreach (var r in results)
            {
                if (r.Passed) passCount++;
                sb.AppendLine($"[{(r.Passed ? "PASS" : "FAIL")}] #{r.Number:00} {r.Name} :: {r.Details}");
            }
            sb.AppendLine($"TOTAL: {passCount}/{results.Count} PASSED");
            sb.AppendLine("====================================================================");

            if (passCount == results.Count)
                Debug.Log(sb.ToString());
            else
                Debug.LogError(sb.ToString());

            return passCount == results.Count;
        }

        private static TestResult RunTest(int num, string name, Func<(bool ok, string info)> fn)
        {
            try
            {
                var (ok, info) = fn();
                return new TestResult { Number = num, Name = name, Passed = ok, Details = info };
            }
            catch (Exception ex)
            {
                return new TestResult { Number = num, Name = name, Passed = false, Details = "EXCEPTION: " + ex.Message };
            }
        }

        // ==================== SIMULATION HELPERS ====================

        private static void StepWorld(BowlingPhysics physics, int steps)
        {
            float dt = BowlingPhysicsConfig.FixedTimestep;
            for (int i = 0; i < steps; i++)
            {
                physics.StepFixed(dt);
                Physics.Simulate(dt);
            }
        }

        private static int ThrowAndSettle(BowlingWorld world, BowlingPhysics physics,
            float x0, float targetX, float speed, float hook = 0f, bool bumpers = false)
        {
            int reported = -1;
            bool completed = false;
            physics.StartRoll(x0, targetX, speed, hook, bumpers, count =>
            {
                reported = count;
                completed = true;
            });

            int maxSteps = Mathf.CeilToInt(14.0f / BowlingPhysicsConfig.FixedTimestep);
            for (int i = 0; i < maxSteps && !completed; i++)
            {
                physics.StepFixed(BowlingPhysicsConfig.FixedTimestep);
                Physics.Simulate(BowlingPhysicsConfig.FixedTimestep);
            }

            if (!completed)
                throw new Exception("Shot did not settle within 14s timeout");

            return reported;
        }

        private static string FormatFallenList(BowlingPhysics physics)
        {
            if (physics.LastShotFallenIndices.Count == 0) return "none";
            var sb = new StringBuilder();
            for (int i = 0; i < physics.LastShotFallenIndices.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(physics.LastShotFallenIndices[i] + 1);
            }
            return sb.ToString();
        }

        private static bool VerifyAllFallenPinsHadPhysicalContact(BowlingWorld world, out string ghostPin)
        {
            ghostPin = null;
            for (int i = 0; i < world.Pins.Length; i++)
            {
                BowlingPinBody p = world.Pins[i];
                if (p.State == PinLifecycleState.Fallen && !p.TouchedByBallThisShot && !p.TouchedByPinThisShot)
                {
                    ghostPin = $"Pin #{p.Index + 1} fell with ZERO ball/pin contact!";
                    return false;
                }
            }
            return true;
        }

        private static bool ValidateRackBaseline(BowlingWorld world, out string err)
        {
            world.RackPins();
            if (world.Pins.Length != 10)
            {
                err = $"Expected 10 pins, got {world.Pins.Length}";
                return false;
            }

            // Verify zero overlapping colliders across all 45 pairs
            for (int i = 0; i < 10; i++)
            {
                for (int j = i + 1; j < 10; j++)
                {
                    var a = world.Pins[i];
                    var b = world.Pins[j];
                    float dist = Vector3.Distance(a.transform.position, b.transform.position);
                    if (dist < BowlingPhysicsConfig.PinSpacingX - 0.01f)
                    {
                        err = $"Pin #{i + 1} & #{j + 1} too close ({dist:F3}m)";
                        return false;
                    }
                    if (Physics.ComputePenetration(
                            a.LowerCollider, a.transform.position, a.transform.rotation,
                            b.LowerCollider, b.transform.position, b.transform.rotation,
                            out _, out float pen) && pen > 0.0001f)
                    {
                        err = $"Overlap detected between Pin #{i + 1} and Pin #{j + 1} (pen={pen:F4}m)";
                        return false;
                    }
                }
            }

            // Simulate 1.0 second with NO ball thrown to verify zero jitter / rock-solid lane contact
            for (int step = 0; step < 120; step++)
                Physics.Simulate(BowlingPhysicsConfig.FixedTimestep);

            for (int i = 0; i < 10; i++)
            {
                BowlingPinBody p = world.Pins[i];
                float disp = Vector3.Distance(p.transform.position, p.HomePosition);
                float tilt = p.CurrentTiltDegrees;
                if (disp > 0.005f || tilt > 0.5f || p.IsPhysicallyFallen())
                {
                    err = $"Pin #{i + 1} unstable at rest (disp={disp:F4}m, tilt={tilt:F2}deg)";
                    return false;
                }
            }

            err = null;
            return true;
        }

        // ==================== THE 15 CRITICAL TEST SCENARIOS ====================

        private static (bool, string) Test01_StraightCentreThrow(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            int knocked = ThrowAndSettle(world, physics, 0f, 0f, 13.5f);
            bool noGhosts = VerifyAllFallenPinsHadPhysicalContact(world, out string ghost);
            bool headHit = world.Pins[0].TouchedByBallThisShot && world.Pins[0].State == PinLifecycleState.Fallen;
            bool ok = headHit && knocked >= 5 && noGhosts;
            return (ok, $"knocked={knocked} [{FormatFallenList(physics)}], headHit={headHit}, ballContacts={world.ContactBuffer.TotalBallPinContacts}, pinContacts={world.ContactBuffer.TotalPinPinContacts}" + (noGhosts ? "" : " | " + ghost));
        }

        private static (bool, string) Test02_ExtremeLeftThrow(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            int knocked = ThrowAndSettle(world, physics, -0.65f, -1.75f, 12.0f, 0f, false);
            bool ok = knocked == 0 && world.Ball.EnteredGutter && world.ContactBuffer.TotalBallPinContacts == 0 && world.CountStandingPins() == 10;
            return (ok, $"knocked={knocked}, gutter={world.Ball.EnteredGutter}, ballPinContacts={world.ContactBuffer.TotalBallPinContacts}, standing={world.CountStandingPins()}");
        }

        private static (bool, string) Test03_ExtremeRightThrow(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            int knocked = ThrowAndSettle(world, physics, 0.65f, 1.75f, 12.0f, 0f, false);
            bool ok = knocked == 0 && world.Ball.EnteredGutter && world.ContactBuffer.TotalBallPinContacts == 0 && world.CountStandingPins() == 10;
            return (ok, $"knocked={knocked}, gutter={world.Ball.EnteredGutter}, ballPinContacts={world.ContactBuffer.TotalBallPinContacts}, standing={world.CountStandingPins()}");
        }

        private static (bool, string) Test04_BallMissesAllPins(BowlingWorld world, BowlingPhysics physics)
        {
            // Keep only right-side pins (Pin 6 & Pin 10); throw straight down left lane staying ON wood
            world.RackPins();
            world.ApplyPinSubset(new[] { 5, 9 });
            int knocked = ThrowAndSettle(world, physics, -0.45f, -0.45f, 11.5f);
            bool ok = !world.Ball.EnteredGutter && knocked == 0 && world.ContactBuffer.TotalBallPinContacts == 0 && world.CountStandingPins() == 2;
            return (ok, $"knocked={knocked}, gutter={world.Ball.EnteredGutter}, ballPinContacts={world.ContactBuffer.TotalBallPinContacts}, standing={world.CountStandingPins()}/2");
        }

        private static (bool, string) Test05_HitsOnlyLeftmostPin(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            // x = -0.98 stays inside lane (half-width 1.05), misses Pin 4 (-0.60) by >4cm, hits ONLY Pin 7 (-0.90)
            int knocked = ThrowAndSettle(world, physics, -0.98f, -0.98f, 11.5f);
            bool onlyPin7 = knocked == 1 && world.Pins[6].State == PinLifecycleState.Fallen && world.Pins[6].TouchedByBallThisShot;
            bool othersClean = world.CountStandingPins() == 9;
            bool ok = onlyPin7 && othersClean;
            return (ok, $"knocked={knocked} [{FormatFallenList(physics)}], standing={world.CountStandingPins()}/10, gutter={world.Ball.EnteredGutter}, ballContacts={world.ContactBuffer.TotalBallPinContacts}");
        }

        private static (bool, string) Test06_HitsOnlyRightmostPin(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            // x = +0.98 stays inside lane (half-width 1.05), misses Pin 6 (+0.60) by >4cm, hits ONLY Pin 10 (+0.90)
            int knocked = ThrowAndSettle(world, physics, 0.98f, 0.98f, 11.5f);
            bool onlyPin10 = knocked == 1 && world.Pins[9].State == PinLifecycleState.Fallen && world.Pins[9].TouchedByBallThisShot;
            bool othersClean = world.CountStandingPins() == 9;
            bool ok = onlyPin10 && othersClean;
            return (ok, $"knocked={knocked} [{FormatFallenList(physics)}], standing={world.CountStandingPins()}/10, gutter={world.Ball.EnteredGutter}, ballContacts={world.ContactBuffer.TotalBallPinContacts}");
        }

        private static (bool, string) Test07_HitsHeadPin(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            int knocked = ThrowAndSettle(world, physics, 0f, 0f, 10.0f);
            bool firstWasHead = world.ContactBuffer.Count > 0 && world.ContactBuffer.Get(0).IsBallToPin && world.ContactBuffer.Get(0).PinIndexB == 0;
            bool headFallen = world.Pins[0].TouchedByBallThisShot && world.Pins[0].State == PinLifecycleState.Fallen;
            bool noGhosts = VerifyAllFallenPinsHadPhysicalContact(world, out string ghost);
            bool ok = firstWasHead && headFallen && noGhosts;
            return (ok, $"firstContactHeadPin={firstWasHead}, knocked={knocked} [{FormatFallenList(physics)}], headMaxJ={world.Pins[0].MaxImpulseThisShot:F2} N*s" + (noGhosts ? "" : " | " + ghost));
        }

        private static (bool, string) Test08_PassesBetweenTwoPins(BowlingWorld world, BowlingPhysics physics)
        {
            // Keep Pin 4 (-0.60, 12.04) and Pin 6 (+0.60, 12.04) and also test tight gap at ±0.42m
            world.RackPins();
            world.ApplyPinSubset(new[] { 3, 5 });
            world.Pins[3].PlaceStandingAt(new Vector3(-0.42f, 0f, 12.0f));
            world.Pins[5].PlaceStandingAt(new Vector3( 0.42f, 0f, 12.0f));
            Physics.SyncTransforms();

            int knocked = ThrowAndSettle(world, physics, 0f, 0f, 12.0f);
            bool ok = !world.Ball.EnteredGutter && knocked == 0 && world.ContactBuffer.TotalBallPinContacts == 0 && world.CountStandingPins() == 2;
            return (ok, $"gap=0.598m vs ball=0.432m, knocked={knocked}, ballPinContacts={world.ContactBuffer.TotalBallPinContacts}, standing={world.CountStandingPins()}/2");
        }

        private static (bool, string) Test09_WeakBallContact(BowlingWorld world, BowlingPhysics physics, out float weakImpulse)
        {
            // Isolate Pin 1; deliver a slow grazing brush (offset x = 0.315m vs contact radius 0.337m -> ~2.2cm brush at 2.8 m/s)
            world.RackPins();
            world.ApplyPinSubset(new[] { 0 });
            int knocked = ThrowAndSettle(world, physics, 0.315f, 0.315f, 2.8f);
            BowlingPinBody head = world.Pins[0];
            weakImpulse = head.MaxImpulseThisShot;
            float disp = Vector3.Distance(head.transform.position, head.HomePosition);

            // Must make real physical contact with low impulse, and if it recovers upright it MUST NOT be falsely counted as fallen
            bool contacted = head.TouchedByBallThisShot && weakImpulse > 0.05f && weakImpulse < 4.0f;
            bool countMatchesReality = knocked == (head.IsPhysicallyFallen() ? 1 : 0);
            bool ok = contacted && countMatchesReality;
            return (ok, $"touched={head.TouchedByBallThisShot}, weakJ={weakImpulse:F2} N*s, knocked={knocked}, finalState={head.State}, tilt={head.CurrentTiltDegrees:F1}deg, disp={disp:F3}m");
        }

        private static (bool, string) Test10_StrongBallContact(BowlingWorld world, BowlingPhysics physics, float weakImpulseRef)
        {
            world.RackPins();
            world.ApplyPinSubset(new[] { 0 });
            int knocked = ThrowAndSettle(world, physics, 0f, 0f, 15.0f);
            BowlingPinBody head = world.Pins[0];
            float strongImpulse = head.MaxImpulseThisShot;

            bool muchStronger = strongImpulse > Mathf.Max(8.0f, weakImpulseRef * 3.0f);
            bool ok = head.TouchedByBallThisShot && knocked == 1 && head.State == PinLifecycleState.Fallen && muchStronger;
            return (ok, $"touched={head.TouchedByBallThisShot}, strongJ={strongImpulse:F2} N*s (vs weakJ={weakImpulseRef:F2} N*s), knocked={knocked}, pos={head.transform.position}");
        }

        private static (bool, string) Test11_PinToPinChainReaction(BowlingWorld world, BowlingPhysics physics)
        {
            // Pin 1 (0, 11.00), Pin 3 (+0.30, 11.52), plus distant spectator Pin 7 (-0.90, 12.56)
            world.RackPins();
            world.ApplyPinSubset(new[] { 0, 2, 6 });

            // Ball hits left side of Pin 1 (x = -0.17), staying well left of Pin 3 (+0.30) and well right of Pin 7 (-0.90)
            int knocked = ThrowAndSettle(world, physics, -0.17f, -0.17f, 13.0f);

            BowlingPinBody pin1 = world.Pins[0];
            BowlingPinBody pin3 = world.Pins[2];
            BowlingPinBody pin7 = world.Pins[6];

            bool pin1HitByBall = pin1.TouchedByBallThisShot && pin1.State == PinLifecycleState.Fallen;
            bool pin3OnlyByPin1 = !pin3.TouchedByBallThisShot && pin3.WasTouchedByPin(0) && pin3.State == PinLifecycleState.Fallen;
            bool pin7UntouchedStanding = !pin7.TouchedByBallThisShot && !pin7.TouchedByPinThisShot && pin7.State == PinLifecycleState.Standing;

            bool ok = knocked == 2 && pin1HitByBall && pin3OnlyByPin1 && pin7UntouchedStanding;
            return (ok, $"knocked={knocked} [{FormatFallenList(physics)}], pin1Ball={pin1.TouchedByBallThisShot}, pin3Ball={pin3.TouchedByBallThisShot}, pin3ByPin1={pin3.WasTouchedByPin(0)}, pin7State={pin7.State}");
        }

        private static (bool, string) Test12_GutterBall(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            int knocked = ThrowAndSettle(world, physics, 0.85f, 1.65f, 11.0f, 0f, false);
            bool ok = world.Ball.EnteredGutter && knocked == 0 && world.ContactBuffer.TotalBallPinContacts == 0 && world.CountStandingPins() == 10;
            return (ok, $"gutter={world.Ball.EnteredGutter}, knocked={knocked}, ballPinContacts={world.ContactBuffer.TotalBallPinContacts}, standing={world.CountStandingPins()}/10");
        }

        private static (bool, string) Test13_RestartDuringActiveShot(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            bool staleCallbackFired = false;
            physics.StartRoll(0f, 0f, 13.5f, 0f, false, _ => staleCallbackFired = true);

            // Simulate until ball is actively colliding with pins mid-shot (~1.1s = 132 steps)
            StepWorld(physics, 132);
            bool wasRollingMidShot = physics.IsRolling;

            // Restart right in the middle of the active shot
            physics.CancelRoll();
            world.RackPins();
            world.ShowBall(0f);

            // Step another 1.0s to prove stale callback never fires and rack is dead-calm
            StepWorld(physics, 120);

            bool rackValid = true;
            for (int i = 0; i < 10; i++)
            {
                BowlingPinBody p = world.Pins[i];
                if (p.State != PinLifecycleState.Standing || Vector3.Distance(p.transform.position, p.HomePosition) > 0.005f || p.CurrentTiltDegrees > 0.5f)
                {
                    rackValid = false;
                    break;
                }
            }

            bool ballReset = world.Ball.Body.isKinematic && Vector3.Distance(world.BallTransform.position, new Vector3(0f, BowlingPhysicsConfig.BallRadius, BowlingPhysicsConfig.BallStartZ)) < 0.002f;
            bool ok = wasRollingMidShot && !physics.IsRolling && !staleCallbackFired && rackValid && ballReset;
            return (ok, $"midShotActive={wasRollingMidShot}, staleCallback={staleCallbackFired}, rackClean={rackValid}, ballReset={ballReset}");
        }

        private static (bool, string) Test14_RackResetAfterCompletedShot(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            int knocked = ThrowAndSettle(world, physics, 0f, 0f, 14.0f);

            // Reset rack after completed shot and verify strict baseline invariants
            bool baselineOk = ValidateRackBaseline(world, out string err);
            bool countedCleared = true;
            for (int i = 0; i < 10; i++)
            {
                if (world.Pins[i].CountedThisFrame || world.Pins[i].State != PinLifecycleState.Standing)
                    countedCleared = false;
            }

            bool ok = knocked > 0 && baselineOk && countedCleared;
            return (ok, $"priorShotKnocked={knocked}, baselineClean={baselineOk}, countedCleared={countedCleared}" + (string.IsNullOrEmpty(err) ? "" : " | " + err));
        }

        private static (bool, string) Test15_StandingPinsRemainStanding(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();

            // Shot 1: Knock down ONLY leftmost pin (Pin 7)
            int shot1 = ThrowAndSettle(world, physics, -0.98f, -0.98f, 11.5f);

            // Record settled positions of the 9 standing pins before sweeping
            var savedPositions = new Vector3[10];
            for (int i = 0; i < 10; i++)
                savedPositions[i] = world.Pins[i].transform.position;

            // Sweep only fallen pins; standing pins keep their positions
            world.SweepFallenPins();
            bool pin7Swept = world.Pins[6].State == PinLifecycleState.Swept && !world.Pins[6].gameObject.activeSelf;
            bool positionsPreserved = true;
            for (int i = 0; i < 10; i++)
            {
                if (i == 6) continue;
                if (Vector3.Distance(world.Pins[i].transform.position, savedPositions[i]) > 0.01f)
                    positionsPreserved = false;
            }

            // Shot 2: Knock down ONLY rightmost pin (Pin 10); remaining 8 untouched pins must stay standing
            int shot2 = ThrowAndSettle(world, physics, 0.98f, 0.98f, 11.5f);
            int remainingStanding = world.CountStandingPins();

            bool ok = shot1 == 1 && pin7Swept && positionsPreserved && shot2 == 1 && remainingStanding == 8;
            return (ok, $"shot1={shot1}, pin7Swept={pin7Swept}, preserved={positionsPreserved}, shot2={shot2}, remainingStanding={remainingStanding}/10");
        }

        private static (bool, string) Test16_CurvedHookThrowBendsPhysically(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            // Clear rack so we measure pure lateral hook bend down the lane without pin deflection
            world.ApplyPinSubset(Array.Empty<int>());

            float straightEndX = MeasureBallXAtZ(world, physics, 0f, 0f, 11.5f, hook: 0f, targetZ: 10.5f);
            float hookedRightEndX = MeasureBallXAtZ(world, physics, 0f, 0f, 11.5f, hook: 0.75f, targetZ: 10.5f);
            float hookedLeftEndX = MeasureBallXAtZ(world, physics, 0f, 0f, 11.5f, hook: -0.75f, targetZ: 10.5f);

            bool ok = Mathf.Abs(straightEndX) < 0.05f && hookedRightEndX > 0.25f && hookedLeftEndX < -0.25f;
            return (ok, $"straightX={straightEndX:F3}m, hookRightX={hookedRightEndX:F3}m, hookLeftX={hookedLeftEndX:F3}m");
        }

        private static float MeasureBallXAtZ(BowlingWorld world, BowlingPhysics physics, float x0, float targetX, float speed, float hook, float targetZ)
        {
            physics.CancelRoll();
            physics.StartRoll(x0, targetX, speed, hook, false, _ => { });
            float measuredX = x0;
            for (int step = 0; step < 600; step++)
            {
                physics.StepFixed(BowlingPhysicsConfig.FixedTimestep);
                Physics.Simulate(BowlingPhysicsConfig.FixedTimestep);
                if (world.Ball != null && world.Ball.Body.position.z >= targetZ)
                {
                    measuredX = world.Ball.Body.position.x;
                    break;
                }
            }
            physics.CancelRoll();
            return measuredX;
        }

        private static (bool, string) Test17_PocketAndSkillClassification(BowlingWorld world, BowlingPhysics physics)
        {
            // 1) Gutter shot -> ThrowQuality.Gutter
            world.RackPins();
            int gutKnocked = ThrowAndSettle(world, physics, -0.75f, -1.6f, 11.0f);
            var gutFb = BowlingShotFeedback.AnalyzeShot(gutKnocked, world.GetStandingPinMask(), true, world.Ball.EnteredGutter, false, false, 0, -1.6f, 0f, world.ContactBuffer);

            // 2) Pocket shot (angled into 1-3 pocket) -> non-gutter positive pocket/good hit
            world.RackPins();
            int pocketKnocked = ThrowAndSettle(world, physics, 0.28f, 0.16f, 14.5f, hook: -0.25f);
            var pocketFb = BowlingShotFeedback.AnalyzeShot(pocketKnocked, world.GetStandingPinMask(), true, world.Ball.EnteredGutter, false, false, pocketKnocked == 10 ? 1 : 0, 0.16f, -0.25f, world.ContactBuffer);

            // 3) Near-miss on single pin (ball passes 0.35m beside head pin on wood lane)
            world.RackPins();
            world.ApplyPinSubset(new[] { 0 });
            int missKnocked = ThrowAndSettle(world, physics, 0.42f, 0.42f, 11.0f);
            var nearFb = BowlingShotFeedback.AnalyzeShot(missKnocked, world.GetStandingPinMask(), true, world.Ball.EnteredGutter, false, false, 0, 0.42f, 0f, world.ContactBuffer);

            bool ok = gutFb.Quality == ThrowQuality.Gutter
                   && pocketKnocked >= 6 && (pocketFb.Quality == ThrowQuality.PerfectPocket || pocketFb.Quality == ThrowQuality.GoodPocket || pocketFb.Quality == ThrowQuality.PoorAngle)
                   && missKnocked == 0 && nearFb.Quality == ThrowQuality.NearMiss;
            return (ok, $"gutter={gutFb.Quality}, pocket(knocked={pocketKnocked})={pocketFb.Quality}/{pocketFb.QualityTag}, nearMiss={nearFb.Quality}");
        }

        private static (bool, string) Test18_UsbcSplitDetection()
        {
            const int M7_10 = (1 << 6) | (1 << 9);
            const int M4_6_7_10 = (1 << 3) | (1 << 5) | (1 << 6) | (1 << 9);
            const int M1_7_10 = (1 << 0) | (1 << 6) | (1 << 9); // Head pin standing -> NOT a split
            const int M2_4 = (1 << 1) | (1 << 3);               // Adjacent -> NOT a split
            const int M_SINGLE = (1 << 9);                       // Single pin -> NOT a split

            bool s710 = BowlingShotFeedback.DetectSplit(M7_10, out string n710);
            bool sBig4 = BowlingShotFeedback.DetectSplit(M4_6_7_10, out string nBig4);
            bool sHeadUp = BowlingShotFeedback.DetectSplit(M1_7_10, out _);
            bool sAdj = BowlingShotFeedback.DetectSplit(M2_4, out _);
            bool sOne = BowlingShotFeedback.DetectSplit(M_SINGLE, out _);
            bool diff710 = BowlingShotFeedback.IsDifficultSpareSetup(M7_10);

            bool ok = s710 && n710 == "7-10 SPLIT!" && sBig4 && nBig4 == "BIG FOUR SPLIT!" && !sHeadUp && !sAdj && !sOne && diff710;
            return (ok, $"7-10={s710}({n710}), big4={sBig4}({nBig4}), headUp={sHeadUp}, adj={sAdj}, single={sOne}");
        }

        private static (bool, string) Test19_OfficialScoringAndFinalFrame()
        {
            // 1) Perfect 10-frame game (12 strikes) == 300
            var perfect10 = new List<int> { 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10 };
            int s300 = BowlingScorer.GetTotal(perfect10, 10);

            // 2) Perfect 5-frame game (7 strikes) == 150
            var perfect5 = new List<int> { 10, 10, 10, 10, 10, 10, 10 };
            int s150 = BowlingScorer.GetTotal(perfect5, 5);

            // 3) Gutter then 10 must symbolize as "-" and "/" (Spare), never "X"
            BowlingScorer.GetFrameSymbols(new List<int> { 0, 10 }, 10, out string sym1, out string sym2, out _, out _);

            // 4) Final frame 10-8-2 => "X", "8", "/"
            BowlingScorer.GetFrameSymbols(new List<int> { 10, 8, 2 }, 20, out string f1, out string f2, out _, out string f3);

            // 5) Mixed 5-frame worked example == 96
            var worked5 = new List<int> { 10, 7, 3, 9, 0, 10, 10, 8, 2 };
            int s96 = BowlingScorer.GetTotal(worked5, 5);

            bool ok = s300 == 300 && s150 == 150 && s96 == 96 && sym1 == "-" && sym2 == "/" && f1 == "X" && f2 == "8" && f3 == "/";
            return (ok, $"300={s300}, 150={s150}, worked5={s96}, gutterSpare=[{sym1},{sym2}], final10=[{f1},{f2},{f3}]");
        }

        private static (bool, string) Test20_ReplayRingBufferAndRestore(BowlingWorld world, BowlingPhysics physics)
        {
            world.RackPins();
            var replay = new BowlingReplayController();
            replay.BeginRecording();

            physics.StartRoll(0f, 0.12f, 13.5f, 0f, false, _ => { });
            for (int step = 0; step < 320 && physics.IsRolling; step++)
            {
                physics.StepFixed(BowlingPhysicsConfig.FixedTimestep);
                Physics.Simulate(BowlingPhysicsConfig.FixedTimestep);
                if (step % 2 == 0) replay.CaptureFrame(world);
                if (physics.HasBallHitPinsThisShot) replay.MarkImpactFrame();
            }
            // Finish settling
            for (int step = 0; step < 600 && physics.IsRolling; step++)
            {
                physics.StepFixed(BowlingPhysicsConfig.FixedTimestep);
                Physics.Simulate(BowlingPhysicsConfig.FixedTimestep);
            }

            Vector3[] settledBefore = new Vector3[10];
            for (int i = 0; i < 10; i++) settledBefore[i] = world.Pins[i].transform.position;

            bool started = replay.TryStartHighlightReplay(world);
            int ticks = 0;
            while (replay.IsPlaying && ticks < 500)
            {
                replay.TickReplay(world, 1f / 60f);
                ticks++;
            }

            bool restoredExact = true;
            for (int i = 0; i < 10; i++)
            {
                if (Vector3.Distance(world.Pins[i].transform.position, settledBefore[i]) > 0.002f || world.Pins[i].Body.isKinematic)
                    restoredExact = false;
            }

            bool ok = started && ticks >= 15 && !replay.IsPlaying && restoredExact;
            return (ok, $"recorded={replay.RecordedFrames}, started={started}, ticks={ticks}, restoredExact={restoredExact}");
        }

        private static (bool, string) Test21_ProgressionAndMissions()
        {
            // Verify backward-compatible SaveData defaults and mission/achievement progression in-memory (no PlayerPrefs write)
            var sd = JsonUtility.FromJson<SaveData>("{\"coins\":50,\"sound\":true,\"matchFrames\":10}");
            sd.EnsureValid();
            bool defaultsOk = !sd.musicMuted && !sd.ambienceMuted && !sd.trailsDisabled && !sd.replaysDisabled && !sd.hapticsMuted;

            // Simulate 3 strikes + 2 spares + 30+ pins (bypassing Save by testing core counters + formulas)
            sd.dailyPins = 30;
            sd.dailyStrikes = 2;
            sd.dailySpares = 2;
            int claimable = BowlingProgressionManager.CountClaimableMissions(sd);
            int lvStart = BowlingProgressionManager.GetLevel(0);
            int lvHigh = BowlingProgressionManager.GetLevel(1500);
            string rankHigh = BowlingProgressionManager.GetRankTitle(1500);

            bool ok = defaultsOk && claimable == 3 && lvStart == 1 && lvHigh > lvStart && rankHigh == "ALLEY PRO";
            return (ok, $"defaultsOk={defaultsOk}, claimable={claimable}, lv={lvStart}->{lvHigh}({rankHigh})");
        }

        private static (bool, string) Test22_AdaptiveBotPlanner(BowlingWorld world)
        {
            world.RackPins();
            // Leave ONLY Pin 10 (+0.90m) standing to verify smart spare aiming
            world.ApplyPinSubset(new[] { 9 });
            BowlingAdaptiveBot.PlanShot(2, 50, 50, isFreshRack: false, world.Pins, 0f, out float hardTargetX, out float hardSpd, out _);
            BowlingAdaptiveBot.PlanShot(0, 10, 60, isFreshRack: true, world.Pins, 0f, out _, out float easySpd, out _);

            bool ok = hardSpd >= 9.2f && hardSpd <= 14.8f && easySpd >= 9.2f && easySpd <= 14.8f && (Mathf.Abs(hardTargetX - 0.90f) < 0.35f || Mathf.Abs(hardTargetX) > 1.3f);
            return (ok, $"hardSpareTargetX={hardTargetX:F2}m (pin10=0.90m), hardSpd={hardSpd:F1}, easySpd={easySpd:F1}");
        }

        private static (bool, string) Test23_FullFiveFrameSoloMatchE2E(BowlingWorld world, BowlingPhysics physics)
        {
            const int nf = 5;
            var rolls = new[] { new List<int>(), new List<int>() };
            var frames = new List<int>[2][];
            for (int p = 0; p < 2; p++)
            {
                frames[p] = new List<int>[nf];
                for (int f = 0; f < nf; f++) frames[p][f] = new List<int>(3);
            }

            int totalShots = 0;
            bool invariantsOk = true;
            string invariantErr = "";

            for (int f = 0; f < nf; f++)
            {
                bool isLast = f == nf - 1;
                for (int p = 0; p < 2; p++)
                {
                    world.RackPins();
                    bool fresh = true;
                    List<int> curFr = frames[p][f];

                    while (true)
                    {
                        int standingBefore = world.CountStandingPins();
                        float x0, x1, spd, hook;

                        if (p == 0)
                        {
                            // Player: mix pocket hook shots, spare attempts & straight shots across frames
                            x0 = fresh ? ((f % 2 == 0) ? 0.24f : -0.18f) : 0f;
                            x1 = fresh ? ((f % 2 == 0) ? 0.14f : -0.08f) : FindFirstStandingPinX(world);
                            spd = 13.8f - (f * 0.4f);
                            hook = fresh ? ((f % 2 == 0) ? -0.25f : 0.22f) : 0f;
                        }
                        else
                        {
                            x0 = fresh ? 0.20f : 0f;
                            int pScore = BowlingScorer.GetTotal(rolls[0], nf);
                            int oScore = BowlingScorer.GetTotal(rolls[1], nf);
                            BowlingAdaptiveBot.PlanShot(1, pScore, oScore, fresh, world.Pins, x0, out x1, out spd, out hook);
                        }

                        int knocked = ThrowAndSettle(world, physics, x0, x1, spd, hook, false);
                        totalShots++;
                        int standingAfter = world.CountStandingPins();

                        // Strict physical conservation: knocked == standingBefore - standingAfter, and in [0, standingBefore]
                        if (knocked < 0 || knocked > standingBefore || standingAfter != standingBefore - knocked)
                        {
                            invariantsOk = false;
                            invariantErr = $"F{f + 1}P{p}S{curFr.Count + 1}: before={standingBefore}, knocked={knocked}, after={standingAfter}";
                            break;
                        }

                        curFr.Add(knocked);
                        rolls[p].Add(knocked);

                        bool cleared = standingAfter == 0;
                        bool frameDone = isLast
                            ? (curFr.Count == 3 || (curFr.Count == 2 && curFr[0] < 10 && curFr[0] + curFr[1] < 10))
                            : (curFr[0] == 10 || curFr.Count == 2);

                        if (frameDone) break;

                        if (cleared)
                        {
                            world.RackPins();
                            fresh = true;
                        }
                        else
                        {
                            world.SweepFallenPins();
                            fresh = false;
                        }
                    }

                    if (!invariantsOk) break;
                }
                if (!invariantsOk) break;
            }

            int?[] t0 = BowlingScorer.ComputeFrameTotals(rolls[0], nf);
            int?[] t1 = BowlingScorer.ComputeFrameTotals(rolls[1], nf);
            int s0 = BowlingScorer.GetTotal(rolls[0], nf);
            int s1 = BowlingScorer.GetTotal(rolls[1], nf);
            bool allFramesFinalized = t0[nf - 1].HasValue && t1[nf - 1].HasValue;
            bool scoresBounded = s0 >= 0 && s0 <= 150 && s1 >= 0 && s1 <= 150;

            bool ok = invariantsOk && allFramesFinalized && scoresBounded && totalShots >= 10;
            return (ok, $"shots={totalShots}, player={s0}, opp={s1}, finalized={allFramesFinalized}" + (string.IsNullOrEmpty(invariantErr) ? "" : " | " + invariantErr));
        }

        private static float FindFirstStandingPinX(BowlingWorld world)
        {
            for (int i = 0; i < world.Pins.Length; i++)
                if (world.Pins[i] != null && world.Pins[i].State == PinLifecycleState.Standing && world.Pins[i].gameObject.activeSelf)
                    return world.Pins[i].transform.position.x;
            return 0f;
        }
    }
}
