using System;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PlayzoBowling.Editor
{
    public static class BowlingAudioVerifier
    {
        [MenuItem("Playzo Bowling/Verify Audio Synthesis")]
        public static void VerifyAudioMenu()
        {
            VerifyAudioInternal(exitOnFail: false);
        }

        public static void VerifyAudioCLI()
        {
            bool ok = VerifyAudioInternal(exitOnFail: true);
            if (!ok)
                EditorApplication.Exit(3);
        }

        private static bool VerifyAudioInternal(bool exitOnFail)
        {
            var go = new GameObject("AudioVerifyTemp");
            bool allOk = true;
            var sb = new StringBuilder();
            sb.AppendLine("================ PLAYZO BOWLING AUDIO VERIFICATION ================");

            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var audio = go.AddComponent<BowlingAudio>();
                audio.Initialize(true, true, true);
                sw.Stop();
                sb.AppendLine($"Initialized audio bank in {sw.ElapsedMilliseconds} ms (UsingRealBowlingAudio={audio.UsingRealBowlingAudio})");
                if (!audio.UsingRealBowlingAudio)
                {
                    allOk = false;
                    sb.AppendLine("[FAIL] Real CC0 bowling WAV clips did not load from Resources/Audio/");
                }

                AudioClip[] clips = audio.EditorGetAllSynthesizedClips();
                sb.AppendLine($"Total active audio clips (real WAV + procedural UI): {clips.Length}");

                int clipFailures = 0;
                for (int i = 0; i < clips.Length; i++)
                {
                    AudioClip c = clips[i];
                    if (c == null)
                    {
                        clipFailures++;
                        sb.AppendLine($"[FAIL] Clip #{i} is NULL");
                        continue;
                    }

                    if (c.samples <= 0 || c.frequency < 22050 || c.frequency > 96000)
                    {
                        clipFailures++;
                        sb.AppendLine($"[FAIL] {c.name}: invalid length ({c.samples}) or freq ({c.frequency})");
                        continue;
                    }

                    float[] buf = new float[c.samples * c.channels];
                    bool gotData = c.GetData(buf, 0);
                    if (!gotData)
                    {
                        // In headless Unity audio-disabled mode GetData may return false; still validate clip metadata
                        sb.AppendLine($"[INFO] {c.name}: {c.samples} samples ({c.length:F2}s) [GetData unavailable in headless audio mode]");
                        continue;
                    }

                    float peak = 0f;
                    double sumSq = 0.0;
                    int badSamples = 0;
                    for (int s = 0; s < buf.Length; s++)
                    {
                        float v = buf[s];
                        if (float.IsNaN(v) || float.IsInfinity(v)) { badSamples++; continue; }
                        float a = Mathf.Abs(v);
                        if (a > peak) peak = a;
                        sumSq += (double)v * v;
                    }

                    float rms = (float)Math.Sqrt(sumSq / Math.Max(1, buf.Length));
                    float seamJump = c.name.EndsWith("_loop", StringComparison.Ordinal)
                        ? Mathf.Abs(buf[0] - buf[buf.Length - 1])
                        : 0f;

                    bool ok = badSamples == 0 && peak > 0.01f && peak <= 0.99f && rms > 0.001f && seamJump < 0.25f;
                    if (!ok)
                    {
                        clipFailures++;
                        sb.AppendLine($"[FAIL] {c.name}: len={c.length:F2}s peak={peak:F3} rms={rms:F4} bad={badSamples} seam={seamJump:F4}");
                    }
                    else
                    {
                        string seamInfo = c.name.EndsWith("_loop", StringComparison.Ordinal) ? $" seam={seamJump:F4}" : "";
                        sb.AppendLine($"[PASS] {c.name,-22} len={c.length:F2}s peak={peak:F3} rms={rms:F4}{seamInfo}");
                    }
                }

                // Smoke-test every playback method to verify zero runtime exceptions
                audio.SetContextMode(AudioContextMode.Menu);
                audio.SetContextMode(AudioContextMode.Alley);
                audio.PlayClick();
                audio.PlayToggle(true);
                audio.PlayToggle(false);
                audio.PlayAimLock();
                audio.PlaySlideTick(0.4f);
                audio.PlayChat();
                audio.PlayEmoji();
                audio.PlayCoin();
                audio.PlayThrow(0.85f, -0.2f);
                audio.PlayImpact(11.5f, 0.1f);
                for (int p = 0; p < 10; p++)
                    audio.PlayClack(3.5f + p * 0.4f, -0.5f + p * 0.1f, p);
                audio.PlayPinFloorBounce(2.1f, 0.3f);
                audio.PlayGutterDrop(-1.2f);
                foreach (BowlingSurfaceKind kind in Enum.GetValues(typeof(BowlingSurfaceKind)))
                    audio.PlaySurfaceHit(kind, 5.0f, 0.8f);
                audio.PlayPinSweep();
                audio.PlayRackReset();
                audio.PlayStrike(1, false);
                audio.PlayStrike(1, true);
                audio.PlayStrike(2, false);
                audio.PlayStrike(3, false);
                audio.PlayStrike(4, false);
                audio.PlaySpare(false);
                audio.PlaySpare(true);
                audio.PlayMiss(true);
                audio.PlayMiss(false);
                audio.PlayPartialScore(6, false);
                audio.PlayPartialScore(9, true);
                audio.PlayWin();
                audio.PlayTie();
                audio.PlayLose();
                audio.UpdateRolling(0.8f, true, false, 0.1f, 0.016f);
                audio.UpdateRolling(0.6f, true, true, 1.25f, 0.016f);
                audio.UpdateRumble(0f, 0.016f);

                if (clipFailures > 0)
                    allOk = false;

                sb.AppendLine($"AUDIO VERIFICATION RESULT: {(allOk ? "ALL PASSED" : $"{clipFailures} FAILURES")}");
                sb.AppendLine("===================================================================");
            }
            catch (Exception ex)
            {
                allOk = false;
                sb.AppendLine("[FAIL] EXCEPTION: " + ex);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }

            if (allOk) Debug.Log(sb.ToString());
            else Debug.LogError(sb.ToString());

            return allOk;
        }
    }
}
