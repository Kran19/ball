using System;
using UnityEngine;

namespace PlayzoBowling
{
    public enum BowlingSurfaceKind
    {
        LaneFloor,
        Bumper,
        GutterFloor,
        GutterWall,
        Kickback,
        BackCushion,
        Obstacle
    }

    public enum AudioContextMode
    {
        Silent,
        Menu,
        Alley
    }

    /// <summary>
    /// Self-contained procedural 44.1 kHz audio engine for Playzo Bowling.
    /// Features:
    /// - Polyphonic stereo-panned voice pools for realistic maple-wood pin acoustics
    /// - Impulse-scaled pocket impact & multi-pin chain-reaction clacks
    /// - Ball loft-thud throw, speed/pitch-tracked oiled wood lane roll, gutter drop & gutter rattle
    /// - Distinct bumper bounce, kickback slap, back-cushion thump, and pinsetter rack/sweep cues
    /// - Warm musical fanfares layered with synthesized stadium crowd cheers/applause/sighs
    /// - Seamless bowling-alley ambience bed and chill bowling-lounge menu music loop
    /// </summary>
    public class BowlingAudio : MonoBehaviour
    {
        private const int SampleRate = 44100;
        private const int PinVoiceCount = 8;
        private const int ImpactVoiceCount = 4;
        private const int SinTableSize = 4096;
        private const int SinTableMask = SinTableSize - 1;
        private const float TwoPi = Mathf.PI * 2f;
        private const float RadToTable = SinTableSize / TwoPi;
        private static readonly float[] SinTable = BuildSinTable();

        private static float[] BuildSinTable()
        {
            float[] tbl = new float[SinTableSize + 1];
            for (int i = 0; i <= SinTableSize; i++)
                tbl[i] = Mathf.Sin((float)i / SinTableSize * TwoPi);
            return tbl;
        }

        private static float FastSin(float rad)
        {
            float scaled = rad * RadToTable;
            int idx = (int)Math.Floor(scaled);
            float frac = scaled - idx;
            int i0 = idx & SinTableMask;
            return SinTable[i0] + (SinTable[i0 + 1] - SinTable[i0]) * frac;
        }

        private bool soundEnabled = true;
        private bool musicEnabled = true;
        private bool ambienceEnabled = true;

        public bool SoundEnabled
        {
            get => soundEnabled;
            set
            {
                soundEnabled = value;
                if (!soundEnabled)
                    SilenceTransientLoops();
            }
        }

        public bool MusicEnabled
        {
            get => musicEnabled;
            set => musicEnabled = value;
        }

        public bool AmbienceEnabled
        {
            get => ambienceEnabled;
            set => ambienceEnabled = value;
        }

        // Audio bus sources
        private AudioSource uiSource;
        private AudioSource stingerSource;
        private AudioSource crowdSource;
        private AudioSource voiceSource;
        private AudioSource[] pinVoices;
        private AudioSource[] impactVoices;
        private AudioSource woodRollSource;
        private AudioSource gutterRollSource;
        private AudioSource alleyAmbienceSource;
        private AudioSource menuMusicSource;

        private int nextPinVoice;
        private int nextImpactVoice;

        // Synthesized & Real Recorded (CC0 + PA Voice) clip bank
        private AudioClip clipClick;
        private AudioClip clipToggleOn;
        private AudioClip clipToggleOff;
        private AudioClip clipAimLock;
        private AudioClip clipSlideTick;
        private AudioClip clipChatPop;
        private AudioClip clipEmojiPop;
        private AudioClip clipCoin;

        private AudioClip[] clipThrows;
        private AudioClip[] clipPocketImpacts;
        private AudioClip[] clipPinClacks;
        private AudioClip[] clipPinFloorBounces;
        private AudioClip clipGutterDrop;
        private AudioClip clipBumperBounce;
        private AudioClip clipKickbackHit;
        private AudioClip clipBackCushion;
        private AudioClip clipObstacleHit;
        private AudioClip clipPinSweep;
        private AudioClip clipRackReset;

        private AudioClip clipStrikeFanfare;
        private AudioClip clipSpareFanfare;
        private AudioClip clipMissSlide;
        private AudioClip clipPartialDing;
        private AudioClip clipWinFanfare;
        private AudioClip clipLoseCadence;

        private AudioClip clipCrowdStrike;
        private AudioClip clipCrowdSpare;
        private AudioClip clipCrowdApplause;
        private AudioClip clipCrowdAww;

        // Real Bowling PA Announcer Voice Callouts
        private AudioClip clipVoiceStrike;
        private AudioClip clipVoiceDouble;
        private AudioClip clipVoiceTurkey;
        private AudioClip clipVoiceFourBagger;
        private AudioClip clipVoiceSpare;
        private AudioClip clipVoiceSplitSpare;
        private AudioClip clipVoicePerfect;
        private AudioClip clipVoiceGutter;
        private AudioClip clipVoiceMiss;
        private AudioClip clipVoiceNiceShot;
        private AudioClip clipVoiceYouWin;
        private AudioClip clipVoiceGameOver;
        private AudioClip clipVoiceTie;

        private AudioClip clipWoodRoll;
        private AudioClip clipGutterRoll;
        private AudioClip clipAlleyAmbience;
        private AudioClip clipMenuMusic;

        public bool UsingRealBowlingAudio { get; private set; }

        // Anti-machine-gun gating & loop smoothing state
        private float lastGlobalClackTime;
        private readonly float[] lastPinClackTime = new float[12];
        private float lastSurfaceTime;
        private float lastSlideTickTime;

        private float woodRollVol;
        private float woodRollPitch = 1f;
        private float gutterRollVol;
        private float gutterRollPitch = 1f;
        private float rollPan;

        private AudioContextMode contextMode = AudioContextMode.Silent;
        private float alleyAmbVol;
        private float menuMusicVol;
        private bool initialized;

        public void Initialize(bool soundOn, bool musicOn = true, bool ambienceOn = true)
        {
            soundEnabled = soundOn;
            musicEnabled = musicOn;
            ambienceEnabled = ambienceOn;

            uiSource = CreateSource("UISource", false);
            stingerSource = CreateSource("StingerSource", false);
            crowdSource = CreateSource("CrowdSource", false);
            voiceSource = CreateSource("AnnouncerVoiceSource", false);
            voiceSource.priority = 64;

            pinVoices = new AudioSource[PinVoiceCount];
            for (int i = 0; i < PinVoiceCount; i++)
                pinVoices[i] = CreateSource($"PinVoice_{i}", false);

            impactVoices = new AudioSource[ImpactVoiceCount];
            for (int i = 0; i < ImpactVoiceCount; i++)
                impactVoices[i] = CreateSource($"ImpactVoice_{i}", false);

            // Crisp tactile UI clips
            clipClick = BuildUiClickClip();
            clipToggleOn = BuildToggleClip(true);
            clipToggleOff = BuildToggleClip(false);
            clipAimLock = BuildAimLockClip();
            clipSlideTick = BuildSlideTickClip();
            clipChatPop = BuildChatPopClip();
            clipEmojiPop = BuildEmojiPopClip();
            clipCoin = BuildCoinClip();

            // Load REAL mastered CC0 bowling alley recordings & stadium PA voices from Resources/Audio/
            // with seamless procedural fallback if any file is absent.
            var realThrow1 = LoadReal("real_ball_drop_throw");
            var realThrow2 = LoadReal("real_ball_loft_alt");
            if (realThrow1 != null && realThrow2 != null)
                clipThrows = new[] { realThrow1, realThrow2 };
            else if (realThrow1 != null)
                clipThrows = new[] { realThrow1 };
            else
                clipThrows = new[] { BuildThrowClip(101, 1.00f), BuildThrowClip(202, 0.94f), BuildThrowClip(303, 1.07f) };

            var realStrike1 = LoadReal("real_strike_crash_1");
            var realStrike2 = LoadReal("real_strike_crash_2");
            var realStrike3 = LoadReal("real_strike_crash_3");
            var realPinsBurst = LoadReal("real_pins_burst");
            var impactList = new System.Collections.Generic.List<AudioClip>(4);
            if (realStrike1 != null) impactList.Add(realStrike1);
            if (realStrike2 != null) impactList.Add(realStrike2);
            if (realStrike3 != null) impactList.Add(realStrike3);
            if (realPinsBurst != null) impactList.Add(realPinsBurst);
            UsingRealBowlingAudio = impactList.Count > 0;
            clipPocketImpacts = impactList.Count > 0
                ? impactList.ToArray()
                : new[] { BuildPocketImpactClip(9001, 1.00f), BuildPocketImpactClip(9017, 0.94f), BuildPocketImpactClip(9043, 1.06f) };

            var realPin1 = LoadReal("real_pin_knock_1");
            var realPin2 = LoadReal("real_pin_knock_2");
            var realPin3 = LoadReal("real_pin_knock_3");
            var clackList = new System.Collections.Generic.List<AudioClip>(4);
            if (realPin1 != null) { clackList.Add(realPin1); clackList.Add(realPin1); }
            if (realPin2 != null) clackList.Add(realPin2);
            if (realPin3 != null) clackList.Add(realPin3);
            if (clackList.Count > 0)
            {
                clipPinClacks = clackList.ToArray();
            }
            else
            {
                clipPinClacks = new AudioClip[10];
                for (int i = 0; i < clipPinClacks.Length; i++)
                    clipPinClacks[i] = BuildMaplePinClackClip(4100 + i * 73, 0.91f + i * 0.022f);
            }

            clipPinFloorBounces = realPin2 != null && realPin3 != null
                ? new[] { realPin2, realPin3 }
                : new[] { BuildPinFloorBounceClip(6101, 0.95f), BuildPinFloorBounceClip(6123, 1.03f), BuildPinFloorBounceClip(6159, 1.11f) };

            clipGutterDrop = BuildGutterDropClip();
            clipBumperBounce = BuildBumperBounceClip();
            clipKickbackHit = realPin3 != null ? realPin3 : BuildKickbackHitClip();
            clipBackCushion = BuildBackCushionClip();
            clipObstacleHit = BuildObstacleHitClip();
            clipPinSweep = BuildPinSweepClip();
            clipRackReset = BuildRackResetClip();

            clipStrikeFanfare = BuildStrikeFanfareClip();
            clipSpareFanfare = BuildSpareFanfareClip();
            clipMissSlide = BuildMissSlideClip();
            clipPartialDing = BuildPartialScoreClip();
            clipWinFanfare = LoadReal("real_fanfare_win") ?? BuildWinFanfareClip();
            clipLoseCadence = BuildLoseCadenceClip();

            clipCrowdStrike = LoadReal("real_crowd_strike") ?? BuildCrowdCheerClip(2.15f, 7701, bigRoar: true);
            clipCrowdSpare = LoadReal("real_crowd_spare") ?? BuildCrowdCheerClip(1.25f, 7733, bigRoar: false);
            clipCrowdApplause = LoadReal("real_crowd_applause") ?? clipCrowdSpare;
            clipCrowdAww = LoadReal("real_crowd_aww") ?? BuildCrowdAwwClip();

            // Real studio-mastered stadium PA bowling announcer voices
            clipVoiceStrike = LoadReal("voice_strike");
            clipVoiceDouble = LoadReal("voice_double");
            clipVoiceTurkey = LoadReal("voice_turkey");
            clipVoiceFourBagger = LoadReal("voice_four_bagger");
            clipVoiceSpare = LoadReal("voice_spare");
            clipVoiceSplitSpare = LoadReal("voice_split_spare");
            clipVoicePerfect = LoadReal("voice_perfect");
            clipVoiceGutter = LoadReal("voice_gutter");
            clipVoiceMiss = LoadReal("voice_miss");
            clipVoiceNiceShot = LoadReal("voice_nice_shot");
            clipVoiceYouWin = LoadReal("voice_you_win");
            clipVoiceGameOver = LoadReal("voice_game_over");
            clipVoiceTie = LoadReal("voice_tie");

            clipWoodRoll = LoadReal("real_ball_roll_loop") ?? BuildWoodRollLoopClip();
            clipGutterRoll = LoadReal("real_gutter_roll_loop") ?? BuildGutterRollLoopClip();
            clipAlleyAmbience = LoadReal("real_alley_ambience_loop") ?? BuildAlleyAmbienceLoopClip();
            clipMenuMusic = BuildMenuLoungeLoopClip();

            woodRollSource = CreateLoopSource("WoodRollSource", clipWoodRoll);
            gutterRollSource = CreateLoopSource("GutterRollSource", clipGutterRoll);
            alleyAmbienceSource = CreateLoopSource("AlleyAmbienceSource", clipAlleyAmbience);
            menuMusicSource = CreateLoopSource("MenuMusicSource", clipMenuMusic);

            initialized = true;
        }

        private static AudioClip LoadReal(string resourceName)
        {
            return Resources.Load<AudioClip>("Audio/" + resourceName);
        }

        private AudioSource CreateSource(string label, bool loop)
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f;
            src.dopplerLevel = 0f;
            src.priority = 128;
            return src;
        }

        private AudioSource CreateLoopSource(string label, AudioClip clip)
        {
            var src = CreateSource(label, true);
            src.clip = clip;
            src.volume = 0f;
            if (clip != null)
                src.Play();
            return src;
        }

        private void SilenceTransientLoops()
        {
            woodRollVol = 0f;
            gutterRollVol = 0f;
            if (woodRollSource != null) woodRollSource.volume = 0f;
            if (gutterRollSource != null) gutterRollSource.volume = 0f;
        }

        private void Update()
        {
            if (!initialized) return;

            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            float targetMenu = (musicEnabled && contextMode == AudioContextMode.Menu) ? 0.14f : 0f;
            float targetAlley = (ambienceEnabled && contextMode == AudioContextMode.Alley) ? 0.16f : 0f;

            menuMusicVol = Mathf.Lerp(menuMusicVol, targetMenu, Mathf.Clamp01(dt * 3.8f));
            alleyAmbVol = Mathf.Lerp(alleyAmbVol, targetAlley, Mathf.Clamp01(dt * 3.8f));

            if (menuMusicSource != null)
            {
                menuMusicSource.volume = menuMusicVol;
                if (menuMusicVol > 0.001f && !menuMusicSource.isPlaying) menuMusicSource.Play();
            }

            if (alleyAmbienceSource != null)
            {
                alleyAmbienceSource.volume = alleyAmbVol;
                if (alleyAmbVol > 0.001f && !alleyAmbienceSource.isPlaying) alleyAmbienceSource.Play();
            }
        }

        public void SetContextMode(AudioContextMode mode)
        {
            contextMode = mode;
        }

        // ==================== PUBLIC GAMEPLAY & UI TRIGGERS ====================

        public void PlayClick() => PlayUi(clipClick, 0.72f, UnityEngine.Random.Range(0.97f, 1.04f));

        public void PlayToggle(bool isOn) => PlayUi(isOn ? clipToggleOn : clipToggleOff, 0.78f, 1f);

        public void PlayAimLock() => PlayUi(clipAimLock, 0.65f, 1f);

        public void PlaySlideTick(float worldX = 0f)
        {
            if (!soundEnabled || clipSlideTick == null) return;
            float now = Time.unscaledTime;
            if (now - lastSlideTickTime < 0.095f) return;
            lastSlideTickTime = now;
            PlayOnPool(impactVoices, ref nextImpactVoice, clipSlideTick, 0.24f, UnityEngine.Random.Range(0.94f, 1.08f), WorldXToPan(worldX));
        }

        public void PlayChat() => PlayUi(clipChatPop, 0.72f, UnityEngine.Random.Range(0.96f, 1.05f));

        public void PlayEmoji() => PlayUi(clipEmojiPop, 0.76f, UnityEngine.Random.Range(0.96f, 1.06f));

        public void PlayCoin() => PlayUi(clipCoin, 0.85f, UnityEngine.Random.Range(0.98f, 1.03f));

        public void PlayThrow(float power01 = 0.7f, float worldX = 0f)
        {
            if (!soundEnabled || clipThrows == null || clipThrows.Length == 0) return;
            AudioClip clip = clipThrows[UnityEngine.Random.Range(0, clipThrows.Length)];
            float p = Mathf.Clamp01(power01);
            float vol = Mathf.Lerp(0.68f, 0.96f, p);
            float pitch = Mathf.Lerp(0.92f, 1.08f, p) * UnityEngine.Random.Range(0.97f, 1.03f);
            PlayOnPool(impactVoices, ref nextImpactVoice, clip, vol, pitch, WorldXToPan(worldX));
        }

        public void PlayImpact(float impulse = 8f, float worldX = 0f)
        {
            if (!soundEnabled || clipPocketImpacts == null || clipPocketImpacts.Length == 0) return;
            AudioClip clip = clipPocketImpacts[UnityEngine.Random.Range(0, clipPocketImpacts.Length)];
            float intensity = Mathf.Clamp01(Mathf.InverseLerp(0.5f, 14f, impulse));
            float vol = Mathf.Lerp(0.58f, 1.00f, Mathf.Sqrt(intensity));
            float pitch = Mathf.Lerp(0.94f, 1.06f, intensity) * UnityEngine.Random.Range(0.96f, 1.04f);
            PlayOnPool(impactVoices, ref nextImpactVoice, clip, vol, pitch, WorldXToPan(worldX));
        }

        public void PlayClack(float impulse = 3f, float worldX = 0f, int pinIndex = -1)
        {
            if (!soundEnabled || clipPinClacks == null || clipPinClacks.Length == 0) return;
            float now = Time.unscaledTime;
            if (now - lastGlobalClackTime < 0.018f) return;

            int slot = (pinIndex >= 0 && pinIndex < 10) ? pinIndex : 10;
            if (now - lastPinClackTime[slot] < 0.048f) return;

            lastGlobalClackTime = now;
            lastPinClackTime[slot] = now;

            float intensity = Mathf.Clamp01(Mathf.InverseLerp(0.25f, 9.0f, impulse));
            float vol = Mathf.Lerp(0.24f, 0.88f, Mathf.Pow(intensity, 0.65f));
            int clipIdx = pinIndex >= 0
                ? (pinIndex + UnityEngine.Random.Range(0, clipPinClacks.Length)) % clipPinClacks.Length
                : UnityEngine.Random.Range(0, clipPinClacks.Length);
            // Slight per-pin natural maple pitch spread
            float pinSpread = pinIndex >= 0 ? Mathf.Lerp(-0.07f, 0.08f, pinIndex / 9f) : 0f;
            float pitch = Mathf.Clamp(1f + pinSpread + UnityEngine.Random.Range(-0.06f, 0.07f), 0.84f, 1.18f);

            PlayOnPool(pinVoices, ref nextPinVoice, clipPinClacks[clipIdx], vol, pitch, WorldXToPan(worldX));
        }

        public void PlayPinFloorBounce(float impulse, float worldX)
        {
            if (!soundEnabled || clipPinFloorBounces == null || clipPinFloorBounces.Length == 0) return;
            float now = Time.unscaledTime;
            if (now - lastPinClackTime[11] < 0.032f) return;
            lastPinClackTime[11] = now;

            float intensity = Mathf.Clamp01(Mathf.InverseLerp(0.35f, 5.0f, impulse));
            float vol = Mathf.Lerp(0.14f, 0.52f, intensity);
            AudioClip clip = clipPinFloorBounces[UnityEngine.Random.Range(0, clipPinFloorBounces.Length)];
            PlayOnPool(pinVoices, ref nextPinVoice, clip, vol, UnityEngine.Random.Range(0.92f, 1.12f), WorldXToPan(worldX));
        }

        public void PlayGutterDrop(float worldX = 0f)
        {
            if (!soundEnabled || clipGutterDrop == null) return;
            PlayOnPool(impactVoices, ref nextImpactVoice, clipGutterDrop, 0.78f, UnityEngine.Random.Range(0.95f, 1.05f), WorldXToPan(worldX));
        }

        public void PlaySurfaceHit(BowlingSurfaceKind surface, float impulse, float worldX)
        {
            if (!soundEnabled) return;
            float now = Time.unscaledTime;
            if (now - lastSurfaceTime < 0.045f) return;
            lastSurfaceTime = now;

            float pan = WorldXToPan(worldX);
            switch (surface)
            {
                case BowlingSurfaceKind.Bumper:
                {
                    float t = Mathf.Clamp01(Mathf.InverseLerp(0.8f, 12f, impulse));
                    PlayOnPool(impactVoices, ref nextImpactVoice, clipBumperBounce, Mathf.Lerp(0.40f, 0.85f, t), Mathf.Lerp(0.92f, 1.12f, t), pan);
                    break;
                }
                case BowlingSurfaceKind.BackCushion:
                {
                    float t = Mathf.Clamp01(Mathf.InverseLerp(1.0f, 18f, impulse));
                    PlayOnPool(impactVoices, ref nextImpactVoice, clipBackCushion, Mathf.Lerp(0.35f, 0.82f, t), UnityEngine.Random.Range(0.92f, 1.04f), pan);
                    break;
                }
                case BowlingSurfaceKind.Obstacle:
                {
                    float t = Mathf.Clamp01(Mathf.InverseLerp(0.8f, 14f, impulse));
                    PlayOnPool(impactVoices, ref nextImpactVoice, clipObstacleHit, Mathf.Lerp(0.38f, 0.82f, t), UnityEngine.Random.Range(0.94f, 1.08f), pan);
                    break;
                }
                case BowlingSurfaceKind.GutterFloor:
                case BowlingSurfaceKind.GutterWall:
                {
                    float t = Mathf.Clamp01(Mathf.InverseLerp(0.8f, 12f, impulse));
                    PlayOnPool(impactVoices, ref nextImpactVoice, clipGutterDrop, Mathf.Lerp(0.28f, 0.65f, t), UnityEngine.Random.Range(0.93f, 1.08f), pan);
                    break;
                }
                case BowlingSurfaceKind.Kickback:
                {
                    float t = Mathf.Clamp01(Mathf.InverseLerp(0.5f, 10f, impulse));
                    PlayOnPool(impactVoices, ref nextImpactVoice, clipKickbackHit, Mathf.Lerp(0.24f, 0.68f, t), UnityEngine.Random.Range(0.92f, 1.08f), pan);
                    break;
                }
                default:
                    PlayPinFloorBounce(impulse, worldX);
                    break;
            }
        }

        public void PlayPinSweep()
        {
            if (!soundEnabled || clipPinSweep == null) return;
            PlayOnPool(impactVoices, ref nextImpactVoice, clipPinSweep, 0.42f, UnityEngine.Random.Range(0.97f, 1.03f), 0f);
        }

        public void PlayRackReset()
        {
            if (!soundEnabled || clipRackReset == null) return;
            PlayOnPool(impactVoices, ref nextImpactVoice, clipRackReset, 0.48f, UnityEngine.Random.Range(0.97f, 1.04f), 0f);
        }

        public void PlayStrike(int streak = 1, bool perfectPocket = false)
        {
            if (ambienceEnabled) PlayCrowd(clipCrowdStrike, streak >= 2 ? 0.92f : 0.85f);
            if (soundEnabled)
            {
                AudioClip voice = streak >= 4 && clipVoiceFourBagger != null ? clipVoiceFourBagger
                    : streak == 3 ? clipVoiceTurkey
                    : streak == 2 ? clipVoiceDouble
                    : (perfectPocket && clipVoicePerfect != null ? clipVoicePerfect : clipVoiceStrike);

                if (voice != null)
                {
                    PlayStinger(clipStrikeFanfare, streak >= 2 ? 0.42f : 0.34f);
                    PlayVoice(voice, 0.96f, 0.16f);
                }
                else
                {
                    PlayStinger(clipStrikeFanfare, 0.82f);
                }
            }
        }

        public void PlaySpare(bool difficultSplit = false)
        {
            if (ambienceEnabled) PlayCrowd(difficultSplit ? clipCrowdStrike : clipCrowdSpare, difficultSplit ? 0.88f : 0.82f);
            if (soundEnabled)
            {
                AudioClip voice = (difficultSplit && clipVoiceSplitSpare != null) ? clipVoiceSplitSpare : clipVoiceSpare;
                if (voice != null)
                {
                    PlayStinger(clipSpareFanfare, difficultSplit ? 0.42f : 0.30f);
                    PlayVoice(voice, 0.96f, 0.16f);
                }
                else
                {
                    PlayStinger(clipSpareFanfare, 0.78f);
                }
            }
        }

        public void PlayGutter() => PlayMiss(true);

        public void PlayMiss(bool wasGutter)
        {
            if (ambienceEnabled) PlayCrowd(clipCrowdAww, 0.78f);
            if (soundEnabled)
            {
                AudioClip voice = wasGutter ? clipVoiceGutter : clipVoiceMiss;
                if (voice != null)
                {
                    PlayVoice(voice, 0.94f, 0.14f);
                }
                else
                {
                    PlayStinger(clipMissSlide, wasGutter ? 0.68f : 0.58f, wasGutter ? 0.96f : 1.04f);
                }
            }
        }

        public void PlayPartialScore(int knocked, bool playNiceShotVoice = false)
        {
            if (knocked <= 0) return;
            if (ambienceEnabled && knocked >= 7)
                PlayCrowd(clipCrowdApplause, knocked >= 9 ? 0.65f : 0.48f);

            if (soundEnabled)
            {
                if (playNiceShotVoice && knocked >= 8 && clipVoiceNiceShot != null)
                {
                    PlayVoice(clipVoiceNiceShot, 0.88f, 0.16f);
                }
                else if (clipPartialDing != null)
                {
                    float pitch = Mathf.Lerp(0.94f, 1.18f, Mathf.Clamp01((knocked - 1) / 8f));
                    PlayStinger(clipPartialDing, 0.45f, pitch);
                }
            }
        }

        public void PlayWin()
        {
            if (ambienceEnabled) PlayCrowd(clipCrowdStrike, 0.82f);
            if (soundEnabled)
            {
                PlayStinger(clipWinFanfare, 0.80f);
                if (clipVoiceYouWin != null)
                    PlayVoice(clipVoiceYouWin, 0.96f, 0.36f);
            }
        }

        public void PlayTie()
        {
            if (ambienceEnabled) PlayCrowd(clipCrowdApplause, 0.72f);
            if (soundEnabled)
            {
                PlayStinger(clipSpareFanfare, 0.42f);
                if (clipVoiceTie != null)
                    PlayVoice(clipVoiceTie, 0.94f, 0.24f);
            }
        }

        public void PlayLose()
        {
            if (soundEnabled)
            {
                PlayStinger(clipLoseCadence, 0.46f);
                if (clipVoiceGameOver != null)
                    PlayVoice(clipVoiceGameOver, 0.92f, 0.28f);
            }
        }

        /// <summary>
        /// Legacy single-volume signature retained for backward compatibility.
        /// </summary>
        public void UpdateRumble(float targetVolume, float dt)
        {
            float speedNorm = Mathf.Clamp01(targetVolume / 0.22f);
            UpdateRolling(speedNorm, targetVolume > 0.001f, false, 0f, dt);
        }

        /// <summary>
        /// Continuously updates dual-surface (real wooden lane roll vs. gutter trough roll) audio
        /// with speed-tracked pitch, volume, and stereo pan.
        /// </summary>
        public void UpdateRolling(float speedNorm, bool active, bool inGutter, float worldX, float dt)
        {
            if (woodRollSource == null || gutterRollSource == null) return;

            float s = (soundEnabled && active) ? Mathf.Clamp01(speedNorm) : 0f;
            float targetWoodVol = (!inGutter && s > 0.01f) ? Mathf.Lerp(0.18f, 0.76f, Mathf.Pow(s, 0.72f)) : 0f;
            float targetGutterVol = (inGutter && s > 0.01f) ? Mathf.Lerp(0.20f, 0.68f, Mathf.Pow(s, 0.78f)) : 0f;

            float targetWoodPitch = Mathf.Lerp(0.82f, 1.18f, s);
            float targetGutterPitch = Mathf.Lerp(0.88f, 1.15f, s);
            float targetPan = WorldXToPan(worldX) * 0.65f;

            float k = Mathf.Clamp01(dt * 14f);
            woodRollVol = Mathf.Lerp(woodRollVol, targetWoodVol, k);
            gutterRollVol = Mathf.Lerp(gutterRollVol, targetGutterVol, k);
            woodRollPitch = Mathf.Lerp(woodRollPitch, targetWoodPitch, Mathf.Clamp01(dt * 10f));
            gutterRollPitch = Mathf.Lerp(gutterRollPitch, targetGutterPitch, Mathf.Clamp01(dt * 10f));
            rollPan = Mathf.Lerp(rollPan, targetPan, Mathf.Clamp01(dt * 12f));

            woodRollSource.volume = woodRollVol;
            woodRollSource.pitch = woodRollPitch;
            woodRollSource.panStereo = rollPan;
            if (woodRollVol > 0.001f && !woodRollSource.isPlaying) woodRollSource.Play();

            gutterRollSource.volume = gutterRollVol;
            gutterRollSource.pitch = gutterRollPitch;
            gutterRollSource.panStereo = rollPan;
            if (gutterRollVol > 0.001f && !gutterRollSource.isPlaying) gutterRollSource.Play();
        }

        // ==================== VOICE POOL ROUTING ====================

        private static float WorldXToPan(float worldX) => Mathf.Clamp(worldX / 1.35f, -0.78f, 0.78f);

        private void PlayUi(AudioClip clip, float vol, float pitch)
        {
            if (!soundEnabled || clip == null || uiSource == null) return;
            uiSource.pitch = pitch;
            uiSource.PlayOneShot(clip, vol);
        }

        private void PlayStinger(AudioClip clip, float vol, float pitch = 1f)
        {
            if (!soundEnabled || clip == null || stingerSource == null) return;
            stingerSource.pitch = pitch;
            stingerSource.PlayOneShot(clip, vol);
        }

        private void PlayCrowd(AudioClip clip, float vol)
        {
            if (!ambienceEnabled || clip == null || crowdSource == null) return;
            crowdSource.pitch = UnityEngine.Random.Range(0.97f, 1.03f);
            crowdSource.PlayOneShot(clip, vol);
        }

        private void PlayVoice(AudioClip clip, float vol, float delaySec = 0f)
        {
            if (!soundEnabled || clip == null || voiceSource == null) return;
            voiceSource.Stop();
            voiceSource.clip = clip;
            voiceSource.volume = vol;
            voiceSource.pitch = 1f;
            if (delaySec > 0.001f) voiceSource.PlayDelayed(delaySec);
            else voiceSource.Play();
        }

        private void PlayOnPool(AudioSource[] pool, ref int cursor, AudioClip clip, float vol, float pitch, float pan)
        {
            if (!soundEnabled || clip == null || pool == null || pool.Length == 0) return;

            AudioSource chosen = null;
            for (int i = 0; i < pool.Length; i++)
            {
                int idx = (cursor + i) % pool.Length;
                if (pool[idx] != null && !pool[idx].isPlaying)
                {
                    chosen = pool[idx];
                    cursor = (idx + 1) % pool.Length;
                    break;
                }
            }

            if (chosen == null)
            {
                chosen = pool[cursor % pool.Length];
                cursor = (cursor + 1) % pool.Length;
            }

            if (chosen == null) return;
            chosen.panStereo = pan;
            chosen.pitch = pitch;
            chosen.volume = vol;
            chosen.clip = clip;
            chosen.Play();
        }

        // ==================== DSP BUILDING BLOCKS ====================

        private struct Biquad
        {
            private float b0, b1, b2, a1, a2;
            private float x1, x2, y1, y2;

            public void SetLowPass(float freqHz, float q)
            {
                float w0 = 2f * Mathf.PI * Mathf.Clamp(freqHz, 20f, SampleRate * 0.45f) / SampleRate;
                float c = Mathf.Cos(w0);
                float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.1f, q));
                float a0 = 1f + alpha;
                b0 = ((1f - c) * 0.5f) / a0;
                b1 = (1f - c) / a0;
                b2 = ((1f - c) * 0.5f) / a0;
                a1 = (-2f * c) / a0;
                a2 = (1f - alpha) / a0;
            }

            public void SetHighPass(float freqHz, float q)
            {
                float w0 = 2f * Mathf.PI * Mathf.Clamp(freqHz, 20f, SampleRate * 0.45f) / SampleRate;
                float c = Mathf.Cos(w0);
                float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.1f, q));
                float a0 = 1f + alpha;
                b0 = ((1f + c) * 0.5f) / a0;
                b1 = -(1f + c) / a0;
                b2 = ((1f + c) * 0.5f) / a0;
                a1 = (-2f * c) / a0;
                a2 = (1f - alpha) / a0;
            }

            public void SetBandPass(float freqHz, float q)
            {
                float w0 = 2f * Mathf.PI * Mathf.Clamp(freqHz, 20f, SampleRate * 0.45f) / SampleRate;
                float c = Mathf.Cos(w0);
                float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.1f, q));
                float a0 = 1f + alpha;
                b0 = alpha / a0;
                b1 = 0f;
                b2 = -alpha / a0;
                a1 = (-2f * c) / a0;
                a2 = (1f - alpha) / a0;
            }

            public float Process(float x)
            {
                float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1;
                x1 = x;
                y2 = y1;
                y1 = y;
                return y;
            }
        }

        private static float NextWhite(System.Random rng) => (float)rng.NextDouble() * 2f - 1f;

        private static float SoftClip(float x) => (float)Math.Tanh(x);

        private static AudioClip FinalizeClip(string clipName, float[] data, float targetPeak = 0.90f, bool normalizeUp = false, bool isLoop = false)
        {
            int n = data.Length;
            double sum = 0.0;
            for (int i = 0; i < n; i++)
            {
                if (float.IsNaN(data[i]) || float.IsInfinity(data[i]))
                    data[i] = 0f;
                sum += data[i];
            }
            float mean = (float)(sum / Math.Max(1, n));

            float peak = 0f;
            for (int i = 0; i < n; i++)
            {
                data[i] -= mean;
                float a = Mathf.Abs(data[i]);
                if (a > peak) peak = a;
            }

            if (peak > 1e-5f)
            {
                float gain = (normalizeUp || peak > targetPeak) ? (targetPeak / peak) : 1f;
                for (int i = 0; i < n; i++)
                    data[i] = Mathf.Clamp(SoftClip(data[i] * gain * 1.05f), -0.98f, 0.98f);
            }

            if (!isLoop && n > 256)
            {
                int tail = Math.Min(160, n / 8);
                for (int i = 0; i < tail; i++)
                {
                    float w = (float)(tail - 1 - i) / tail;
                    data[n - tail + i] *= w;
                }
            }

            var clip = AudioClip.Create(clipName, n, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static void ApplyAlleyEarlyReflections(float[] data, float wet = 0.28f)
        {
            int n = data.Length;
            float[] src = new float[n];
            Array.Copy(data, src, n);

            int[] tapSamples =
            {
                Mathf.RoundToInt(0.017f * SampleRate),
                Mathf.RoundToInt(0.036f * SampleRate),
                Mathf.RoundToInt(0.062f * SampleRate),
                Mathf.RoundToInt(0.095f * SampleRate)
            };
            float[] tapGains = { 0.42f, 0.28f, 0.18f, 0.10f };

            var lp = new Biquad();
            lp.SetLowPass(2600f, 0.7f);

            for (int i = 0; i < n; i++)
            {
                float r = 0f;
                for (int t = 0; t < tapSamples.Length; t++)
                {
                    int idx = i - tapSamples[t];
                    if (idx >= 0) r += src[idx] * tapGains[t];
                }
                data[i] += lp.Process(r) * wet;
            }
        }

        /// <summary>
        /// Folds an over-length buffer (loopLen + fadeSamples) into a mathematically click-free loop
        /// of exact length loopLen using an equal-power sin/cos crossfade at the boundary.
        /// </summary>
        private static float[] FoldSeamlessLoop(float[] raw, int loopLen, int fadeSamples)
        {
            int f = Mathf.Clamp(fadeSamples, 64, Math.Min(loopLen / 4, raw.Length - loopLen));
            float[] outBuf = new float[loopLen];
            Array.Copy(raw, 0, outBuf, 0, loopLen);
            for (int i = 0; i < f; i++)
            {
                float t = (float)i / f;
                float fadeIn = Mathf.Sin(t * Mathf.PI * 0.5f);
                float fadeOut = Mathf.Cos(t * Mathf.PI * 0.5f);
                outBuf[i] = raw[i] * fadeIn + raw[loopLen + i] * fadeOut;
            }
            return outBuf;
        }

        // ==================== INSTRUMENT & VOICE SYNTH HELPERS ====================

        private static void AddMarimbaNote(float[] buf, float startSec, float freq, float durSec, float amp, bool wrap = false)
        {
            int start = Mathf.RoundToInt(startSec * SampleRate);
            int len = Mathf.RoundToInt(durSec * SampleRate);
            int n = buf.Length;

            float invSr = 1f / SampleRate;
            float d1 = Mathf.Exp(-(5.5f / Mathf.Max(0.12f, durSec)) * invSr);
            float d4 = Mathf.Exp(-36f * invSr);
            float dM = Mathf.Exp(-140f * invSr);
            float env1 = 1f, env4 = 1f, envMallet = 1f;
            float w1 = TwoPi * freq * invSr;
            float p1 = 0f, p2 = 0f, p4 = 0f, pH = 0f;
            float w2 = w1 * 2f, w4 = w1 * 3.98f, wH = w1 * 0.5f;
            float atkStep = invSr / 0.004f;
            float atk = 0f;

            for (int i = 0; i < len; i++)
            {
                int idx = start + i;
                if (wrap) idx = ((idx % n) + n) % n;
                else if (idx < 0 || idx >= n)
                {
                    p1 += w1; p2 += w2; p4 += w4; pH += wH;
                    env1 *= d1; env4 *= d4; envMallet *= dM;
                    atk = atk < 1f ? Math.Min(1f, atk + atkStep) : 1f;
                    continue;
                }

                float w = FastSin(p1) * env1
                        + 0.24f * FastSin(p4) * env4
                        + 0.09f * FastSin(p2) * env4
                        + 0.12f * FastSin(pH) * envMallet;

                buf[idx] += w * atk * amp;
                p1 += w1; p2 += w2; p4 += w4; pH += wH;
                env1 *= d1; env4 *= d4; envMallet *= dM;
                if (atk < 1f) { atk += atkStep; if (atk > 1f) atk = 1f; }
            }
        }

        private static void AddWarmBellNote(float[] buf, float startSec, float freq, float durSec, float amp, bool wrap = false)
        {
            int start = Mathf.RoundToInt(startSec * SampleRate);
            int len = Mathf.RoundToInt(durSec * SampleRate);
            int n = buf.Length;
            float invSr = 1f / SampleRate;
            float invDur = 1f / Mathf.Max(0.25f, durSec);

            float w0 = TwoPi * freq * invSr;
            float w1 = w0 * 2.0f, w2 = w0 * 2.76f, w3 = w0 * 4.07f;
            float p0 = 0f, p1 = 0f, p2 = 0f, p3 = 0f;
            float d0 = Mathf.Exp(-3.4f * invDur * invSr);
            float d1 = Mathf.Exp(-6.2f * invDur * invSr);
            float d2 = Mathf.Exp(-10.5f * invDur * invSr);
            float d3 = Mathf.Exp(-16.0f * invDur * invSr);
            float e0 = 1f, e1 = 0.42f, e2 = 0.24f, e3 = 0.14f;
            float atkStep = invSr / 0.003f;
            float atk = 0f;

            for (int i = 0; i < len; i++)
            {
                int idx = start + i;
                if (wrap) idx = ((idx % n) + n) % n;
                else if (idx < 0 || idx >= n)
                {
                    p0 += w0; p1 += w1; p2 += w2; p3 += w3;
                    e0 *= d0; e1 *= d1; e2 *= d2; e3 *= d3;
                    if (atk < 1f) { atk += atkStep; if (atk > 1f) atk = 1f; }
                    continue;
                }

                float s = e0 * FastSin(p0) + e1 * FastSin(p1) + e2 * FastSin(p2) + e3 * FastSin(p3);
                buf[idx] += s * atk * amp;
                p0 += w0; p1 += w1; p2 += w2; p3 += w3;
                e0 *= d0; e1 *= d1; e2 *= d2; e3 *= d3;
                if (atk < 1f) { atk += atkStep; if (atk > 1f) atk = 1f; }
            }
        }

        private static void AddWarmBrassNote(float[] buf, float startSec, float freq, float durSec, float amp)
        {
            int start = Mathf.RoundToInt(startSec * SampleRate);
            int len = Mathf.RoundToInt(durSec * SampleRate);
            int n = buf.Length;
            float invSr = 1f / SampleRate;
            float invLen = 1f / Math.Max(1, len);
            float wBase = TwoPi * freq * invSr;
            float wDet = wBase * 1.0035f;
            float dBright = Mathf.Exp(-1.4f * invSr);
            float brightDec = 1f;
            float p1 = 0f, p2 = 0f;

            for (int i = 0; i < len; i++)
            {
                int idx = start + i;
                if (idx >= 0 && idx < n)
                {
                    float t = i * invSr;
                    float u = i * invLen;
                    float attack = t < 0.025f ? t / 0.025f : 1f;
                    float release = u > 0.72f ? (1f - u) / 0.28f : 1f;
                    float bright = (t < 0.05f ? t / 0.05f : 1f) * brightDec;
                    float hiGain = 0.35f + 0.65f * bright;

                    float s = 0.500f * (FastSin(p1) + FastSin(p2))
                            + 0.250f * (FastSin(p1 * 2f) + FastSin(p2 * 2f))
                            + 0.167f * hiGain * (FastSin(p1 * 3f) + FastSin(p2 * 3f))
                            + 0.125f * hiGain * (FastSin(p1 * 4f) + FastSin(p2 * 4f))
                            + 0.100f * hiGain * (FastSin(p1 * 5f) + FastSin(p2 * 5f))
                            + 0.083f * hiGain * (FastSin(p1 * 6f) + FastSin(p2 * 6f));

                    buf[idx] += s * attack * release * amp * 0.52f;
                }
                p1 += wBase;
                p2 += wDet;
                brightDec *= dBright;
            }
        }

        private static void AddRhodesNote(float[] buf, float startSec, float freq, float durSec, float amp, bool wrap = true)
        {
            int start = Mathf.RoundToInt(startSec * SampleRate);
            int len = Mathf.RoundToInt(durSec * SampleRate);
            int n = buf.Length;
            float invSr = 1f / SampleRate;
            float invLen = 1f / Math.Max(1, len);

            float w1 = TwoPi * freq * invSr;
            float w2 = w1 * 2f, w3 = w1 * 3f, w7 = w1 * 7f;
            float wTrem = TwoPi * 3.2f * invSr;
            float p1 = 0f, p2 = 0f, p3 = 0f, p7 = 0f, pT = 0f;

            float d1 = Mathf.Exp(-0.85f * invSr);
            float d2 = Mathf.Exp(-2.2f * invSr);
            float d3 = Mathf.Exp(-11f * invSr);
            float d7 = Mathf.Exp(-26f * invSr);
            float e1 = 1f, e2 = 0.22f, e3 = 0.14f, e7 = 0.07f;
            float atkStep = invSr / 0.012f;
            float atk = 0f;

            for (int i = 0; i < len; i++)
            {
                int idx = start + i;
                if (wrap) idx = ((idx % n) + n) % n;
                else if (idx < 0 || idx >= n)
                {
                    p1 += w1; p2 += w2; p3 += w3; p7 += w7; pT += wTrem;
                    e1 *= d1; e2 *= d2; e3 *= d3; e7 *= d7;
                    if (atk < 1f) { atk += atkStep; if (atk > 1f) atk = 1f; }
                    continue;
                }

                float u = i * invLen;
                float release = u > 0.85f ? (1f - u) / 0.15f : 1f;
                float trem = 0.92f + 0.08f * FastSin(pT);

                float s = FastSin(p1) * e1
                        + FastSin(p2) * e2
                        + FastSin(p3) * e3
                        + FastSin(p7) * e7;

                buf[idx] += s * atk * release * trem * amp;
                p1 += w1; p2 += w2; p3 += w3; p7 += w7; pT += wTrem;
                e1 *= d1; e2 *= d2; e3 *= d3; e7 *= d7;
                if (atk < 1f) { atk += atkStep; if (atk > 1f) atk = 1f; }
            }
        }

        // ==================== BOWLING ALLEY PHYSICS CLIPS ====================

        private static AudioClip BuildMaplePinClackClip(int seed, float pitchScale)
        {
            float dur = 0.24f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(seed);

            // Real rock-maple coated bowling pin resonant frequencies (Hz)
            float[] modes =
            {
                465f * pitchScale,
                870f * pitchScale,
                1640f * pitchScale,
                2780f * pitchScale,
                4150f * pitchScale
            };
            float[] amps = { 0.22f, 0.52f, 0.48f, 0.34f, 0.18f };
            float[] decays = { 34f, 24f, 38f, 62f, 105f };
            float[] phases = new float[modes.Length];
            for (int m = 0; m < modes.Length; m++)
                phases[m] = (float)rng.NextDouble() * Mathf.PI * 2f;

            var snapBp = new Biquad();
            snapBp.SetBandPass(2900f * pitchScale, 1.4f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float attack = Mathf.Min(1f, t / 0.0009f);

                // Resonant maple wood body
                float wood = 0f;
                for (int m = 0; m < modes.Length; m++)
                    wood += amps[m] * Mathf.Sin(2f * Mathf.PI * modes[m] * t + phases[m]) * Mathf.Exp(-t * decays[m]);

                // Sharp plastic-shell impact click transient (first 12ms)
                float clickEnv = Mathf.Exp(-t * 210f);
                float click = snapBp.Process(NextWhite(rng)) * clickEnv * 1.45f;

                data[i] = (wood * 0.72f + click * 0.65f) * attack;
            }

            ApplyAlleyEarlyReflections(data, 0.22f);
            return FinalizeClip($"pin_clack_{seed}", data, 0.90f, normalizeUp: true);
        }

        private static AudioClip BuildPocketImpactClip(int seed, float pitchScale)
        {
            float dur = 0.78f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(seed);

            var crackBp = new Biquad();
            crackBp.SetBandPass(2150f * pitchScale, 0.85f);
            var woodBp = new Biquad();
            woodBp.SetBandPass(980f * pitchScale, 1.3f);
            var deckLp = new Biquad();
            deckLp.SetLowPass(220f, 0.85f);

            // Micro-staggered 5-pin burst inside initial pocket impact (0ms, 11ms, 23ms, 41ms, 66ms)
            float[] burstTimes = { 0.000f, 0.011f, 0.024f, 0.043f, 0.068f };
            float[] burstGains = { 1.00f, 0.74f, 0.62f, 0.45f, 0.34f };
            float[] burstPitch = { 1.00f, 1.12f, 0.92f, 1.19f, 0.88f };

            float subPhase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float white = NextWhite(rng);

                // Heavy 15-lb bowling ball chest thump into pin deck (125 Hz -> 52 Hz)
                float subFreq = 52f + 78f * Mathf.Exp(-t * 28f);
                subPhase += subFreq / SampleRate;
                float sub = Mathf.Sin(2f * Mathf.PI * subPhase) * Mathf.Exp(-t * 11.5f) * 0.78f;

                // Hollow wood deck rumble punch
                float deck = deckLp.Process(white) * Mathf.Exp(-t * 6.5f) * 0.85f;

                // Explosive maple crack noise
                float crack = crackBp.Process(white) * Mathf.Exp(-t * 16f) * 1.10f
                            + woodBp.Process(white) * Mathf.Exp(-t * 11f) * 0.72f;

                // Multi-pin modal bursts
                float modal = 0f;
                for (int b = 0; b < burstTimes.Length; b++)
                {
                    float dt = t - burstTimes[b];
                    if (dt < 0f || dt > 0.22f) continue;
                    float ps = pitchScale * burstPitch[b];
                    float atk = Mathf.Min(1f, dt / 0.001f);
                    float m = 0.55f * Mathf.Sin(2f * Mathf.PI * 860f * ps * dt) * Mathf.Exp(-dt * 24f)
                            + 0.45f * Mathf.Sin(2f * Mathf.PI * 1690f * ps * dt) * Mathf.Exp(-dt * 36f)
                            + 0.30f * Mathf.Sin(2f * Mathf.PI * 2920f * ps * dt) * Mathf.Exp(-dt * 65f);
                    modal += m * atk * burstGains[b];
                }

                data[i] = sub + deck * 0.65f + crack * 0.68f + modal * 0.58f;
            }

            ApplyAlleyEarlyReflections(data, 0.34f);
            return FinalizeClip($"pocket_impact_{seed}", data, 0.94f, normalizeUp: true);
        }

        private static AudioClip BuildThrowClip(int seed, float pitchScale)
        {
            // Realistic swing whoosh + delayed hollow oiled-wood lane landing loft thud at ~0.135s
            float dur = 0.52f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(seed);

            var whooshBp = new Biquad();
            whooshBp.SetBandPass(540f * pitchScale, 0.9f);
            var thudLp = new Biquad();
            thudLp.SetLowPass(195f, 1.1f);
            var slapBp = new Biquad();
            slapBp.SetBandPass(420f * pitchScale, 1.8f);

            float thudPhase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float white = NextWhite(rng);

                // Smooth arm/ball air swing (0.0 .. 0.24s)
                float wEnv = Mathf.Sin(Mathf.Clamp01(t / 0.24f) * Mathf.PI) * Mathf.Exp(-t * 4.5f);
                float whoosh = whooshBp.Process(white) * wEnv * 0.42f;

                // Heavy bowling ball loft touchdown onto maple lane at t = 0.13s
                float td = t - 0.13f;
                float loft = 0f;
                if (td >= 0f)
                {
                    float atk = Mathf.Min(1f, td / 0.003f);
                    float f = 62f + 68f * Mathf.Exp(-td * 34f);
                    thudPhase += f / SampleRate;
                    float body = Mathf.Sin(2f * Mathf.PI * thudPhase) * Mathf.Exp(-td * 13.5f) * 0.85f;
                    float woodRes = Mathf.Sin(2f * Mathf.PI * 165f * pitchScale * td) * Mathf.Exp(-td * 24f) * 0.32f;
                    float laneNoise = thudLp.Process(white) * Mathf.Exp(-td * 15f) * 0.70f;
                    float contactSlap = slapBp.Process(white) * Mathf.Exp(-td * 70f) * 0.48f;
                    loft = (body + woodRes + laneNoise + contactSlap) * atk;
                }

                data[i] = whoosh + loft;
            }

            ApplyAlleyEarlyReflections(data, 0.20f);
            return FinalizeClip($"throw_{seed}", data, 0.88f, normalizeUp: true);
        }

        private static AudioClip BuildGutterDropClip()
        {
            // Distinct hollow composite/plastic trough drop thud + resonant tube rattle
            float dur = 0.34f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5101);

            var tubeBp = new Biquad();
            tubeBp.SetBandPass(340f, 3.2f);
            var rattleBp = new Biquad();
            rattleBp.SetBandPass(880f, 2.2f);

            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float white = NextWhite(rng);
                float atk = Mathf.Min(1f, t / 0.002f);

                float f = 92f + 75f * Mathf.Exp(-t * 36f);
                phase += f / SampleRate;
                float dropThump = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * 14f) * 0.72f;
                float hollow = Mathf.Sin(2f * Mathf.PI * 265f * t) * Mathf.Exp(-t * 22f) * 0.36f
                             + tubeBp.Process(white) * Mathf.Exp(-t * 16f) * 0.85f;

                // Secondary bounce rattle at 75ms
                float tb = t - 0.075f;
                float bounce = tb > 0f
                    ? (Mathf.Sin(2f * Mathf.PI * 195f * tb) * 0.32f + rattleBp.Process(white) * 0.45f) * Mathf.Exp(-tb * 28f)
                    : 0f;

                data[i] = (dropThump + hollow + bounce) * atk;
            }

            ApplyAlleyEarlyReflections(data, 0.18f);
            return FinalizeClip("gutter_drop", data, 0.88f, normalizeUp: true);
        }

        private static AudioClip BuildBumperBounceClip()
        {
            // Elastic inflatable/rubber bumper boing-thump
            float dur = 0.28f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5202);
            var bp = new Biquad();
            bp.SetBandPass(520f, 2.0f);

            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float atk = Mathf.Min(1f, t / 0.002f);
                // Pitch dips then springs upward slightly like taut rubber
                float freq = 140f + 95f * Mathf.Sin(Mathf.Min(1f, t / 0.075f) * Mathf.PI) * Mathf.Exp(-t * 7f);
                phase += freq / SampleRate;

                float body = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * 12f) * 0.82f;
                float over = Mathf.Sin(2f * Mathf.PI * phase * 2.02f) * Mathf.Exp(-t * 26f) * 0.25f;
                float slap = bp.Process(NextWhite(rng)) * Mathf.Exp(-t * 55f) * 0.55f;
                data[i] = (body + over + slap) * atk;
            }

            return FinalizeClip("bumper_bounce", data, 0.88f, normalizeUp: true);
        }

        private static AudioClip BuildKickbackHitClip()
        {
            // Solid hardwood kickback side wall knock
            float dur = 0.22f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5303);
            var bp = new Biquad();
            bp.SetBandPass(640f, 2.4f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float atk = Mathf.Min(1f, t / 0.0015f);
                float knock = 0.65f * Mathf.Sin(2f * Mathf.PI * 220f * t) * Mathf.Exp(-t * 28f)
                            + 0.42f * Mathf.Sin(2f * Mathf.PI * 560f * t) * Mathf.Exp(-t * 44f)
                            + 0.22f * Mathf.Sin(2f * Mathf.PI * 1180f * t) * Mathf.Exp(-t * 75f);
                float snap = bp.Process(NextWhite(rng)) * Mathf.Exp(-t * 85f) * 0.70f;
                data[i] = (knock + snap) * atk;
            }

            ApplyAlleyEarlyReflections(data, 0.22f);
            return FinalizeClip("kickback_hit", data, 0.86f, normalizeUp: true);
        }

        private static AudioClip BuildBackCushionClip()
        {
            // Heavy muffled padded rubber pit curtain absorption thud
            float dur = 0.36f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5404);
            var lp = new Biquad();
            lp.SetLowPass(170f, 0.9f);

            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float atk = Mathf.Min(1f, t / 0.005f);
                float f = 48f + 54f * Mathf.Exp(-t * 24f);
                phase += f / SampleRate;
                float sub = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * 9.5f) * 0.85f;
                float puff = lp.Process(NextWhite(rng)) * Mathf.Exp(-t * 11f) * 0.95f;
                data[i] = (sub + puff) * atk;
            }

            return FinalizeClip("back_cushion", data, 0.86f, normalizeUp: true);
        }

        private static AudioClip BuildObstacleHitClip()
        {
            float dur = 0.24f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5505);
            var bp = new Biquad();
            bp.SetBandPass(780f, 2.0f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float atk = Mathf.Min(1f, t / 0.0015f);
                float w = 0.6f * Mathf.Sin(2f * Mathf.PI * 310f * t) * Mathf.Exp(-t * 24f)
                        + 0.35f * Mathf.Sin(2f * Mathf.PI * 760f * t) * Mathf.Exp(-t * 42f)
                        + bp.Process(NextWhite(rng)) * Mathf.Exp(-t * 70f) * 0.65f;
                data[i] = w * atk;
            }
            return FinalizeClip("obstacle_hit", data, 0.86f, normalizeUp: true);
        }

        private static AudioClip BuildPinFloorBounceClip(int seed, float pitchScale)
        {
            float dur = 0.16f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(seed);
            var bp = new Biquad();
            bp.SetBandPass(1350f * pitchScale, 2.1f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float atk = Mathf.Min(1f, t / 0.0012f);
                float wood = 0.55f * Mathf.Sin(2f * Mathf.PI * 410f * pitchScale * t) * Mathf.Exp(-t * 36f)
                           + 0.38f * Mathf.Sin(2f * Mathf.PI * 980f * pitchScale * t) * Mathf.Exp(-t * 54f)
                           + bp.Process(NextWhite(rng)) * Mathf.Exp(-t * 95f) * 0.55f;
                data[i] = wood * atk;
            }
            return FinalizeClip($"pin_floor_{seed}", data, 0.82f, normalizeUp: true);
        }

        private static AudioClip BuildPinSweepClip()
        {
            // Smooth mechanical pinsetter sweep bar glide + soft stop click
            float dur = 0.42f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5606);
            var bp = new Biquad();
            bp.SetBandPass(460f, 1.5f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float env = Mathf.Sin(Mathf.Clamp01(t / dur) * Mathf.PI);
                float hum = Mathf.Sin(2f * Mathf.PI * (120f + 45f * env) * t) * 0.22f * env;
                float glide = bp.Process(NextWhite(rng)) * env * 0.55f;
                data[i] = hum + glide;
            }
            return FinalizeClip("pin_sweep", data, 0.72f, normalizeUp: true);
        }

        private static AudioClip BuildRackResetClip()
        {
            // Authentic quick multi-pin wooden set-down clatter from the pinsetter
            float dur = 0.38f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(5707);

            float[] taps = { 0.01f, 0.045f, 0.075f, 0.115f, 0.145f };
            float[] freqs = { 520f, 640f, 580f, 710f, 490f };
            var bp = new Biquad();
            bp.SetBandPass(920f, 1.8f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float s = 0f;
                for (int k = 0; k < taps.Length; k++)
                {
                    float dt = t - taps[k];
                    if (dt < 0f || dt > 0.12f) continue;
                    float atk = Mathf.Min(1f, dt / 0.0015f);
                    s += (0.55f * Mathf.Sin(2f * Mathf.PI * freqs[k] * dt) * Mathf.Exp(-dt * 42f)
                        + 0.30f * Mathf.Sin(2f * Mathf.PI * freqs[k] * 1.92f * dt) * Mathf.Exp(-dt * 70f)) * atk;
                }
                float mech = bp.Process(NextWhite(rng)) * Mathf.Exp(-t * 14f) * 0.28f;
                data[i] = s * 0.55f + mech;
            }

            ApplyAlleyEarlyReflections(data, 0.22f);
            return FinalizeClip("rack_reset", data, 0.78f, normalizeUp: true);
        }

        // ==================== CONTINUOUS ROLLING & AMBIENCE LOOPS ====================

        private static AudioClip BuildWoodRollLoopClip()
        {
            // 3.0s seamless oiled-maple rolling bed with low resonant wood deck + subtle ball-roll rhythm
            float dur = 3.0f;
            int loopLen = Mathf.RoundToInt(SampleRate * dur);
            int fade = Mathf.RoundToInt(0.22f * SampleRate);
            float[] raw = new float[loopLen + fade];
            var rng = new System.Random(12345);

            var subLp = new Biquad();
            subLp.SetLowPass(135f, 0.9f);
            var woodBp = new Biquad();
            woodBp.SetBandPass(235f, 1.6f);
            var gritBp = new Biquad();
            gritBp.SetBandPass(620f, 1.2f);

            for (int i = 0; i < raw.Length; i++)
            {
                float t = (float)i / SampleRate;
                float w = NextWhite(rng);

                // Subtle cyclic modulation matching ball rotation & lane plank resonance (exact integer cycles over 3s)
                float rollMod = 0.84f + 0.16f * Mathf.Sin(2f * Mathf.PI * 5.0f * t);
                float plankHum = 0.92f + 0.08f * Mathf.Sin(2f * Mathf.PI * 2.0f * t);

                float low = subLp.Process(w) * 1.85f * rollMod;
                float midWood = woodBp.Process(w) * 0.65f * plankHum;
                float surface = gritBp.Process(w) * 0.16f * rollMod;

                raw[i] = low + midWood + surface;
            }

            float[] data = FoldSeamlessLoop(raw, loopLen, fade);
            return FinalizeClip("wood_roll_loop", data, 0.84f, normalizeUp: true, isLoop: true);
        }

        private static AudioClip BuildGutterRollLoopClip()
        {
            // 2.0s seamless hollow plastic/metal gutter trough rolling rattle
            float dur = 2.0f;
            int loopLen = Mathf.RoundToInt(SampleRate * dur);
            int fade = Mathf.RoundToInt(0.18f * SampleRate);
            float[] raw = new float[loopLen + fade];
            var rng = new System.Random(23456);

            var troughBp = new Biquad();
            troughBp.SetBandPass(295f, 2.4f);
            var scrapeBp = new Biquad();
            scrapeBp.SetBandPass(960f, 1.7f);
            var subLp = new Biquad();
            subLp.SetLowPass(120f, 0.7f);

            for (int i = 0; i < raw.Length; i++)
            {
                float t = (float)i / SampleRate;
                float w = NextWhite(rng);
                float wobble = 0.78f + 0.22f * Mathf.Sin(2f * Mathf.PI * 6.0f * t);

                float hollow = troughBp.Process(w) * 1.45f * wobble;
                float scrape = scrapeBp.Process(w) * 0.42f * wobble;
                float baseLow = subLp.Process(w) * 0.65f;

                raw[i] = hollow + scrape + baseLow;
            }

            float[] data = FoldSeamlessLoop(raw, loopLen, fade);
            return FinalizeClip("gutter_roll_loop", data, 0.80f, normalizeUp: true, isLoop: true);
        }

        private static AudioClip BuildAlleyAmbienceLoopClip()
        {
            // 6.0s warm cozy bowling-alley hall room tone (gentle pink room bed + distant hushed murmur)
            float dur = 6.0f;
            int loopLen = Mathf.RoundToInt(SampleRate * dur);
            int fade = Mathf.RoundToInt(0.50f * SampleRate);
            float[] raw = new float[loopLen + fade];
            var rng = new System.Random(34567);

            var roomLp = new Biquad();
            roomLp.SetLowPass(380f, 0.7f);
            var murmurBp1 = new Biquad();
            murmurBp1.SetBandPass(460f, 2.2f);
            var murmurBp2 = new Biquad();
            murmurBp2.SetBandPass(980f, 2.6f);
            var distantLaneLp = new Biquad();
            distantLaneLp.SetLowPass(130f, 0.9f);

            // Simple pink noise accumulator
            float b0 = 0f, b1 = 0f, b2 = 0f;

            for (int i = 0; i < raw.Length; i++)
            {
                float t = (float)i / SampleRate;
                float w = NextWhite(rng);
                b0 = 0.997f * b0 + w * 0.029f;
                b1 = 0.985f * b1 + w * 0.032f;
                b2 = 0.950f * b2 + w * 0.048f;
                float pink = (b0 + b1 + b2 + w * 0.02f) * 2.2f;

                // Gentle slow breathing room murmur
                float swell1 = 0.70f + 0.30f * Mathf.Sin(2f * Mathf.PI * (1f / 6f) * t);
                float swell2 = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * (2f / 6f) * t + 1.4f);

                // Very soft distant neighbor-lane rumble swell around t = 2.6s
                float distEnv = Mathf.Exp(-Mathf.Pow((t - 2.6f) / 0.85f, 2f));
                float distRoll = distantLaneLp.Process(w) * distEnv * 0.38f;

                float bed = roomLp.Process(pink) * 0.62f
                          + murmurBp1.Process(pink) * 0.26f * swell1
                          + murmurBp2.Process(pink) * 0.14f * swell2
                          + distRoll;

                raw[i] = bed;
            }

            float[] data = FoldSeamlessLoop(raw, loopLen, fade);
            return FinalizeClip("alley_ambience_loop", data, 0.70f, normalizeUp: true, isLoop: true);
        }

        private static AudioClip BuildMenuLoungeLoopClip()
        {
            // 10.0s (4 bars @ 96 BPM, 2.5s/bar) seamless chill electric-piano bowling-lounge groove
            const float bpm = 96f;
            const float beatSec = 60f / bpm; // 0.625s
            const float barSec = beatSec * 4f; // 2.5s
            const float totalDur = barSec * 4f; // 10.0s
            int n = Mathf.RoundToInt(SampleRate * totalDur);
            float[] data = new float[n];

            // Warm Cmaj9 -> Am9 -> Fmaj9 -> G13 progression
            float[][] chords =
            {
                new[] { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f }, // Cmaj9
                new[] { 110.00f, 164.81f, 196.00f, 246.94f, 261.63f }, // Am9
                new[] {  87.31f, 130.81f, 164.81f, 196.00f, 220.00f }, // Fmaj9
                new[] {  98.00f, 146.83f, 174.61f, 220.00f, 293.66f }  // G9sus/13
            };
            float[] bassRoots = { 65.41f, 55.00f, 43.65f, 49.00f }; // C2, A1, F1, G1
            float[] bassFifths = { 98.00f, 82.41f, 65.41f, 73.42f };

            // Gentle sparkling top-line motif (marimba/rhodes plucks)
            float[] motifNotes = { 523.25f, 587.33f, 659.25f, 493.88f, 440.00f, 523.25f, 587.33f, 392.00f };
            float[] motifBeats = { 0.5f, 2.0f, 3.5f, 5.5f, 7.0f, 9.5f, 11.5f, 14.0f };

            for (int bar = 0; bar < 4; bar++)
            {
                float tBar = bar * barSec;
                // Strummed warm Rhodes chord on beat 1 + gentle echo comp on beat 3.5
                float[] ch = chords[bar];
                for (int c = 0; c < ch.Length; c++)
                {
                    AddRhodesNote(data, tBar + c * 0.022f, ch[c], 2.25f, 0.14f, wrap: true);
                    AddRhodesNote(data, tBar + beatSec * 2.5f + c * 0.018f, ch[c], 1.15f, 0.075f, wrap: true);
                }

                // Warm round bass pulse on beats 1 and 3
                AddWarmBassNote(data, tBar, bassRoots[bar], 1.1f, 0.24f);
                AddWarmBassNote(data, tBar + beatSec * 2.0f, bassFifths[bar], 0.75f, 0.16f);
                AddWarmBassNote(data, tBar + beatSec * 3.5f, bassRoots[bar] * 1.122f, 0.35f, 0.12f);
            }

            for (int m = 0; m < motifNotes.Length; m++)
                AddMarimbaNote(data, motifBeats[m] * beatSec, motifNotes[m], 0.65f, 0.095f, wrap: true);

            // Soft brushed shaker on 8th notes & mellow low-end heartbeat kick on beats 1 & 3
            var rng = new System.Random(8842);
            var shakerBp = new Biquad();
            shakerBp.SetBandPass(3400f, 1.8f);
            float[] perc = new float[n];
            int totalEighths = 32;
            for (int e = 0; e < totalEighths; e++)
            {
                int start = Mathf.RoundToInt(e * (beatSec * 0.5f) * SampleRate);
                float accent = (e % 2 == 0) ? 0.055f : 0.032f;
                int sLen = Mathf.RoundToInt(0.055f * SampleRate);
                for (int i = 0; i < sLen; i++)
                {
                    int idx = (start + i) % n;
                    float t = (float)i / SampleRate;
                    float env = Mathf.Min(1f, t / 0.008f) * Mathf.Exp(-t * 55f);
                    perc[idx] += shakerBp.Process(NextWhite(rng)) * env * accent;
                }

                // Soft muted kick on beats 1 & 3 (e % 4 == 0)
                if (e % 4 == 0)
                {
                    int kLen = Mathf.RoundToInt(0.18f * SampleRate);
                    float kPhase = 0f;
                    for (int i = 0; i < kLen; i++)
                    {
                        int idx = (start + i) % n;
                        float t = (float)i / SampleRate;
                        float kf = 46f + 56f * Mathf.Exp(-t * 36f);
                        kPhase += kf / SampleRate;
                        perc[idx] += Mathf.Sin(2f * Mathf.PI * kPhase) * Mathf.Exp(-t * 17f) * 0.14f;
                    }
                }
            }

            var masterLp = new Biquad();
            masterLp.SetLowPass(4200f, 0.72f);
            // Warm up filter state on tail before filtering loop so sample 0 matches sample n-1 smoothly
            for (int i = n - 256; i < n; i++)
                masterLp.Process(data[i] + perc[i]);
            for (int i = 0; i < n; i++)
                data[i] = masterLp.Process(data[i] + perc[i]);

            return FinalizeClip("menu_lounge_loop", data, 0.80f, normalizeUp: true, isLoop: true);
        }

        private static void AddWarmBassNote(float[] buf, float startSec, float freq, float durSec, float amp)
        {
            int start = Mathf.RoundToInt(startSec * SampleRate);
            int len = Mathf.RoundToInt(durSec * SampleRate);
            int n = buf.Length;

            for (int i = 0; i < len; i++)
            {
                int idx = (start + i) % n;
                float t = (float)i / SampleRate;
                float u = (float)i / len;
                float atk = Mathf.Min(1f, t / 0.015f);
                float rel = u > 0.80f ? Mathf.Clamp01((1f - u) / 0.20f) : 1f;
                float dec = Mathf.Exp(-t * 1.9f);
                float s = Mathf.Sin(2f * Mathf.PI * freq * t)
                        + 0.28f * Mathf.Sin(2f * Mathf.PI * freq * 2f * t) * Mathf.Exp(-t * 4.5f);
                buf[idx] += s * atk * rel * dec * amp;
            }
        }

        // ==================== MUSICAL STINGERS & CROWD CLIPS ====================

        private static AudioClip BuildStrikeFanfareClip()
        {
            float dur = 1.65f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];

            // Warm triumphant stadium brass + sparkling bell arpeggio (C5 - E5 - G5 - B5 - C6)
            float[] notes = { 523.25f, 659.25f, 783.99f, 987.77f, 1046.50f };
            float[] times = { 0.00f, 0.085f, 0.17f, 0.255f, 0.35f };
            float[] durs = { 0.35f, 0.35f, 0.40f, 0.45f, 1.15f };

            for (int i = 0; i < notes.Length; i++)
            {
                AddWarmBrassNote(data, times[i], notes[i] * 0.5f, durs[i], i == 4 ? 0.42f : 0.28f);
                AddWarmBellNote(data, times[i], notes[i], durs[i] * 1.05f, i == 4 ? 0.34f : 0.22f);
            }
            // Final triumphant Cmaj9 brass chord swell at 0.35s
            AddWarmBrassNote(data, 0.35f, 329.63f, 1.15f, 0.28f); // E4
            AddWarmBrassNote(data, 0.35f, 392.00f, 1.15f, 0.28f); // G4
            AddWarmBellNote(data, 0.40f, 1318.51f, 1.05f, 0.18f); // E6 sparkle

            ApplyAlleyEarlyReflections(data, 0.26f);
            return FinalizeClip("strike_fanfare", data, 0.90f, normalizeUp: true);
        }

        private static AudioClip BuildSpareFanfareClip()
        {
            float dur = 1.05f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];

            // Bright crisp marimba + bell uplifting triad (G4 - B4 - D5 - G5)
            float[] notes = { 392.00f, 493.88f, 587.33f, 783.99f };
            for (int i = 0; i < notes.Length; i++)
            {
                float t0 = i * 0.085f;
                float d = i == 3 ? 0.68f : 0.30f;
                AddMarimbaNote(data, t0, notes[i], d, 0.36f);
                AddWarmBellNote(data, t0, notes[i] * 2f, d * 0.85f, i == 3 ? 0.24f : 0.14f);
            }

            ApplyAlleyEarlyReflections(data, 0.22f);
            return FinalizeClip("spare_fanfare", data, 0.88f, normalizeUp: true);
        }

        private static AudioClip BuildMissSlideClip()
        {
            // Warm gentle muted-horn downward slide (expressive, never harsh sawtooth!)
            float dur = 0.72f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];

            // Two-step gentle descending muted notes: Eb4 -> D4 -> Bb3 slide
            float phase = 0f;
            var lp = new Biquad();
            lp.SetLowPass(780f, 1.2f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float freq;
                float env;
                if (t < 0.22f)
                {
                    freq = Mathf.Lerp(293.66f, 277.18f, t / 0.22f);
                    env = Mathf.Min(1f, t / 0.02f) * Mathf.Lerp(1f, 0.7f, t / 0.22f);
                }
                else
                {
                    float u = (t - 0.22f) / (dur - 0.22f);
                    freq = Mathf.Lerp(261.63f, 185.00f, Mathf.Pow(u, 0.85f));
                    env = Mathf.Min(1f, (t - 0.22f) / 0.02f) * Mathf.Pow(1f - u, 1.35f);
                }

                phase += freq / SampleRate;
                // Warm muted horn harmonics (low-order soft harmonics only)
                float s = Mathf.Sin(2f * Mathf.PI * phase)
                        + 0.42f * Mathf.Sin(2f * Mathf.PI * phase * 2f)
                        + 0.18f * Mathf.Sin(2f * Mathf.PI * phase * 3f);

                data[i] = lp.Process(s) * env * 0.65f;
            }

            return FinalizeClip("miss_slide", data, 0.82f, normalizeUp: true);
        }

        private static AudioClip BuildPartialScoreClip()
        {
            // Pleasant warm 2-note score-tally marimba pop
            float dur = 0.34f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            AddMarimbaNote(data, 0.00f, 523.25f, 0.16f, 0.42f);
            AddMarimbaNote(data, 0.07f, 659.25f, 0.24f, 0.50f);
            AddWarmBellNote(data, 0.07f, 1318.5f, 0.22f, 0.14f);
            return FinalizeClip("partial_score", data, 0.80f, normalizeUp: true);
        }

        private static AudioClip BuildWinFanfareClip()
        {
            float dur = 2.0f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];

            float[] melody = { 523.25f, 659.25f, 783.99f, 1046.50f, 987.77f, 1046.50f, 1318.51f };
            float[] times  = { 0.00f, 0.11f, 0.22f, 0.34f, 0.52f, 0.64f, 0.78f };
            float[] durs   = { 0.28f, 0.28f, 0.32f, 0.30f, 0.22f, 0.36f, 1.15f };

            for (int i = 0; i < melody.Length; i++)
            {
                AddWarmBrassNote(data, times[i], melody[i] * 0.5f, durs[i], 0.30f);
                AddWarmBellNote(data, times[i], melody[i], durs[i], 0.24f);
            }
            // Lush final C major resolution chord
            AddWarmBrassNote(data, 0.78f, 261.63f, 1.15f, 0.34f);
            AddWarmBrassNote(data, 0.78f, 329.63f, 1.15f, 0.28f);
            AddWarmBrassNote(data, 0.78f, 392.00f, 1.15f, 0.28f);
            AddWarmBellNote(data, 0.82f, 1567.98f, 1.10f, 0.18f);

            ApplyAlleyEarlyReflections(data, 0.30f);
            return FinalizeClip("win_fanfare", data, 0.90f, normalizeUp: true);
        }

        private static AudioClip BuildLoseCadenceClip()
        {
            float dur = 1.25f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];

            // Warm sympathetic marimba + soft Rhodes descending cadence (E4 -> D4 -> C4 -> A3)
            float[] notes = { 329.63f, 293.66f, 261.63f, 220.00f };
            float[] times = { 0.00f, 0.22f, 0.44f, 0.68f };
            for (int i = 0; i < notes.Length; i++)
            {
                float d = i == 3 ? 0.54f : 0.28f;
                AddMarimbaNote(data, times[i], notes[i], d, 0.36f);
                AddRhodesNote(data, times[i], notes[i], d, 0.20f, wrap: false);
            }

            ApplyAlleyEarlyReflections(data, 0.22f);
            return FinalizeClip("lose_cadence", data, 0.84f, normalizeUp: true);
        }

        private static AudioClip BuildCrowdCheerClip(float dur, int seed, bool bigRoar)
        {
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(seed);

            // Multi-formant stadium voice cheer bed
            var f1 = new Biquad(); f1.SetBandPass(560f, 2.4f);
            var f2 = new Biquad(); f2.SetBandPass(1280f, 2.8f);
            var f3 = new Biquad(); f3.SetBandPass(2550f, 3.0f);

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float u = t / dur;
                float swell = Mathf.Min(1f, t / (bigRoar ? 0.16f : 0.10f)) * Mathf.Pow(Mathf.Max(0f, 1f - u), bigRoar ? 1.45f : 1.7f);
                float w = NextWhite(rng);

                if (bigRoar)
                {
                    float voice = f1.Process(w) * 0.55f + f2.Process(w) * 0.62f + f3.Process(w) * 0.32f;
                    data[i] = voice * swell * 0.95f;
                }
                else
                {
                    float voice = f2.Process(w) * 0.28f + f3.Process(w) * 0.18f;
                    data[i] = voice * swell * 0.45f;
                }
            }

            // Layer realistic scattered audience hand-claps
            int clapCount = bigRoar ? 135 : 75;
            var clapBp = new Biquad();
            for (int c = 0; c < clapCount; c++)
            {
                float u = (float)rng.NextDouble();
                float startSec = (0.04f + Mathf.Pow(u, 1.35f) * (dur - 0.18f));
                int start = Mathf.RoundToInt(startSec * SampleRate);
                int clapLen = Mathf.RoundToInt(0.032f * SampleRate);
                float freq = 1150f + (float)rng.NextDouble() * 1650f;
                clapBp.SetBandPass(freq, 1.8f);
                float gain = (0.22f + (float)rng.NextDouble() * 0.48f) * (1f - u * 0.65f);

                for (int i = 0; i < clapLen && start + i < n; i++)
                {
                    float t = (float)i / SampleRate;
                    // Double micro-slap contour of real palms clapping
                    float e = Mathf.Exp(-t * 145f) + 0.45f * Mathf.Exp(-Mathf.Abs(t - 0.008f) * 260f);
                    data[start + i] += clapBp.Process(NextWhite(rng)) * e * gain;
                }
            }

            ApplyAlleyEarlyReflections(data, 0.32f);
            return FinalizeClip(bigRoar ? "crowd_strike" : "crowd_spare", data, 0.86f, normalizeUp: true);
        }

        private static AudioClip BuildCrowdAwwClip()
        {
            // Subtle sympathetic crowd "aww" downward vocal formant swell
            float dur = 0.88f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(7789);

            var f1 = new Biquad();
            var f2 = new Biquad();

            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float u = t / dur;
                if (i % 64 == 0)
                {
                    f1.SetBandPass(Mathf.Lerp(640f, 430f, u), 3.6f);
                    f2.SetBandPass(Mathf.Lerp(1180f, 820f, u), 4.0f);
                }

                float env = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI) * Mathf.Pow(1f - u * 0.35f, 1.2f);
                float w = NextWhite(rng);
                data[i] = (f1.Process(w) * 0.72f + f2.Process(w) * 0.45f) * env;
            }

            ApplyAlleyEarlyReflections(data, 0.25f);
            return FinalizeClip("crowd_aww", data, 0.72f, normalizeUp: true);
        }

        // ==================== UI & FEEDBACK CLIPS ====================

        private static AudioClip BuildUiClickClip()
        {
            // Crisp warm tactile glass-wood tap
            float dur = 0.065f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            var rng = new System.Random(1010);
            var bp = new Biquad();
            bp.SetBandPass(2200f, 1.8f);

            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float f = Mathf.Lerp(780f, 520f, Mathf.Min(1f, t / 0.04f));
                phase += f / SampleRate;
                float body = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * 68f) * 0.70f;
                float click = bp.Process(NextWhite(rng)) * Mathf.Exp(-t * 240f) * 0.45f;
                data[i] = (body + click) * Mathf.Min(1f, t / 0.001f);
            }
            return FinalizeClip("ui_click", data, 0.80f, normalizeUp: true);
        }

        private static AudioClip BuildToggleClip(bool isOn)
        {
            float dur = 0.14f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            if (isOn)
            {
                AddMarimbaNote(data, 0.00f, 587.33f, 0.07f, 0.45f);
                AddMarimbaNote(data, 0.045f, 880.00f, 0.09f, 0.55f);
            }
            else
            {
                AddMarimbaNote(data, 0.00f, 740.00f, 0.07f, 0.45f);
                AddMarimbaNote(data, 0.045f, 493.88f, 0.09f, 0.50f);
            }
            return FinalizeClip(isOn ? "toggle_on" : "toggle_off", data, 0.78f, normalizeUp: true);
        }

        private static AudioClip BuildAimLockClip()
        {
            // Clean crisp mechanical detent tick when aim locks
            float dur = 0.075f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            AddMarimbaNote(data, 0.00f, 920f, 0.065f, 0.55f);
            AddWarmBellNote(data, 0.005f, 1840f, 0.06f, 0.20f);
            return FinalizeClip("aim_lock", data, 0.76f, normalizeUp: true);
        }

        private static AudioClip BuildSlideTickClip()
        {
            // Ultra-soft muted tactile wood tick when positioning the ball laterally
            float dur = 0.045f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                data[i] = Mathf.Sin(2f * Mathf.PI * 340f * t) * Mathf.Exp(-t * 110f) * Mathf.Min(1f, t / 0.002f);
            }
            return FinalizeClip("slide_tick", data, 0.72f, normalizeUp: true);
        }

        private static AudioClip BuildCoinClip()
        {
            // Realistic shimmering twin metallic coin ring (B5 -> E6 bell harmonics)
            float dur = 0.52f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            AddWarmBellNote(data, 0.00f, 987.77f, 0.24f, 0.45f);
            AddWarmBellNote(data, 0.075f, 1318.51f, 0.42f, 0.58f);
            AddWarmBellNote(data, 0.08f, 2637.02f, 0.30f, 0.16f);
            return FinalizeClip("coin_shimmer", data, 0.86f, normalizeUp: true);
        }

        private static AudioClip BuildChatPopClip()
        {
            float dur = 0.11f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float u = t / dur;
                float f = Mathf.Lerp(420f, 860f, Mathf.Pow(u, 0.55f));
                phase += f / SampleRate;
                data[i] = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Sin(u * Mathf.PI) * Mathf.Exp(-t * 22f);
            }
            return FinalizeClip("chat_pop", data, 0.78f, normalizeUp: true);
        }

        private static AudioClip BuildEmojiPopClip()
        {
            float dur = 0.22f;
            int n = Mathf.RoundToInt(SampleRate * dur);
            float[] data = new float[n];
            AddMarimbaNote(data, 0.00f, 659.25f, 0.10f, 0.42f);
            AddMarimbaNote(data, 0.055f, 987.77f, 0.15f, 0.50f);
            return FinalizeClip("emoji_pop", data, 0.80f, normalizeUp: true);
        }

#if UNITY_EDITOR
        public AudioClip[] EditorGetAllSynthesizedClips()
        {
            var list = new System.Collections.Generic.List<AudioClip>
            {
                clipClick, clipToggleOn, clipToggleOff, clipAimLock, clipSlideTick,
                clipChatPop, clipEmojiPop, clipCoin,
                clipGutterDrop, clipBumperBounce, clipKickbackHit, clipBackCushion,
                clipObstacleHit, clipPinSweep, clipRackReset,
                clipStrikeFanfare, clipSpareFanfare, clipMissSlide, clipPartialDing,
                clipWinFanfare, clipLoseCadence,
                clipCrowdStrike, clipCrowdSpare, clipCrowdApplause, clipCrowdAww,
                clipWoodRoll, clipGutterRoll, clipAlleyAmbience, clipMenuMusic
            };
            if (clipVoiceStrike != null) list.Add(clipVoiceStrike);
            if (clipVoiceDouble != null) list.Add(clipVoiceDouble);
            if (clipVoiceTurkey != null) list.Add(clipVoiceTurkey);
            if (clipVoiceFourBagger != null) list.Add(clipVoiceFourBagger);
            if (clipVoiceSpare != null) list.Add(clipVoiceSpare);
            if (clipVoiceSplitSpare != null) list.Add(clipVoiceSplitSpare);
            if (clipVoicePerfect != null) list.Add(clipVoicePerfect);
            if (clipVoiceGutter != null) list.Add(clipVoiceGutter);
            if (clipVoiceMiss != null) list.Add(clipVoiceMiss);
            if (clipVoiceNiceShot != null) list.Add(clipVoiceNiceShot);
            if (clipVoiceYouWin != null) list.Add(clipVoiceYouWin);
            if (clipVoiceGameOver != null) list.Add(clipVoiceGameOver);
            if (clipVoiceTie != null) list.Add(clipVoiceTie);
            if (clipThrows != null) list.AddRange(clipThrows);
            if (clipPocketImpacts != null) list.AddRange(clipPocketImpacts);
            if (clipPinClacks != null) list.AddRange(clipPinClacks);
            if (clipPinFloorBounces != null) list.AddRange(clipPinFloorBounces);
            return list.ToArray();
        }
#endif
    }
}
