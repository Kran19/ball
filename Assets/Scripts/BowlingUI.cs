using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PlayzoBowling
{
    public enum ScreenId
    {
        None,
        Home,
        Shop,
        Settings
    }

    public class BowlingUI : MonoBehaviour
    {
        public static readonly string[] ReactionLabels = { "Clap!", "Haha!", "Whoa!", "Fire!" };

        // Events wired to BowlingGameManager
        public event Action OnPlayClicked;
        public event Action OnOnlineClicked;
        public event Action<string, string> OnOnlineCreate;
        public event Action<string, string, string> OnOnlineJoin;
        public event Action OnOnlineCancel;
        public event Action<ScreenId> OnNavigate;
        public event Action OnDailyGiftClicked;
        public event Action<int> OnBallClicked;
        public event Action<string> OnToggleSetting;
        public event Action<string> OnCycleSetting;
        public event Action OnConfirmResetProgress;
        public event Action OnPauseClicked;
        public event Action OnFullScoreClicked;
        public event Action OnItemsClicked;
        public event Action OnResumeClicked;
        public event Action OnRestartClicked;
        public event Action OnQuitToMenuClicked;
        public event Action<string> OnToggleItemInSheet;
        public event Action<string> OnSendChat;
        public event Action<int> OnSendReaction;
        public event Action OnProfileClicked;
        public event Action<int> OnClaimMissionClicked;
        public event Action OnSkipReplayClicked;
        public event Action<string> OnOnlineTestServer;
        public event Action OnAnyButtonClick;

        public RectTransform SafeWrap { get; private set; }
        public bool IsSheetOpen => sheetRoot != null && sheetRoot.activeSelf;
        public ScreenId CurrentScreen { get; private set; } = ScreenId.Home;
        public bool IsChatFocused => chatInput != null && chatInput.isFocused;

        private Canvas canvas;
        private CanvasScaler scaler;
        private Font uiFont;

        // HUD references
        private GameObject hudRoot;
        private Text playerScoreText;
        private Text botScoreText;
        private RectTransform playerScoreBubbleRect;
        private RectTransform opponentScoreBubbleRect;
        private Text playerAvatarLetterText;
        private Text playerNameHudText;
        private Text playerLevelHudText;
        private Text opponentAvatarText;
        private Text opponentNameHudText;
        private Text opponentLevelHudText;
        private Text matchLeadText;
        private Image matchLeadBg;
        private Text homeProfileNameText;
        private Text homeProfileLetterText;
        private Text homeProfileRankText;
        private GameObject homeMissionBadgeObj;
        private string opponentName = "Opponent";
        private GameObject botIdRoot;
        private GameObject turnBadgeObj;
        private Image turnBadgeBg;
        private Text turnBadgeText;
        private Transform miniLeftRoot;
        private Transform miniRightRoot;
        private int lastHudScore0 = -1;
        private int lastHudScore1 = -1;
        private int lastHudRolls0 = -1;
        private int lastHudRolls1 = -1;
        private float scorePulse0;
        private float scorePulse1;
        private float miniPulse0;
        private float miniPulse1;
        private Text frameCounterText;
        private GameObject emojiPickerObj;
        private GameObject powerBarObj;
        private RectTransform powerFillRect;
        private GameObject powerInfoObj;
        private Text powerInfoText;
        private GameObject readyHintObj;
        private GameObject replayOverlayObj;
        private InputField chatInput;

        // Online lobby & in-match network status references
        private bool isOnlineLobbyOpen;
        private Image onlineStatusDot;
        private Text onlineStatusText;
        private Text onlineDetailText;
        private GameObject onlineRoomBannerObj;
        private Text onlineRoomCodeText;
        private GameObject onlineLobbyControlsObj;
        private Text onlineBackBtnText;
        private GameObject onlineNetBannerObj;
        private Text onlineNetBannerText;
        private Image onlineNetBannerBg;

        // Banner & Toast
        private GameObject bannerObj;
        private CanvasGroup bannerGroup;
        private RectTransform bannerRect;
        private Transform bannerContent;
        private float bannerTimer;
        private float bannerAnimT;

        private GameObject toastObj;
        private CanvasGroup toastGroup;
        private Text toastText;
        private float toastTimer;

        // Modal sheet
        private GameObject sheetRoot;
        private Transform sheetBoxContent;
        private bool sheetBackdropClosable = true;

        // Screens
        private GameObject homeScreen;
        private GameObject shopScreen;
        private GameObject settingsScreen;

        private RectTransform playButtonRect;
        private readonly List<Text> coinTexts = new List<Text>();
        private Transform shopGridContent;
        private Transform settingsGridContent;
        private Text resetBtnText;
        private bool resetArmed;
        private float resetArmTimer;

        public void Initialize()
        {
            uiFont = BowlingGraphics.GetUIFont();

            // Ensure EventSystem exists
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }

            // Root Canvas
            var canvasObj = new GameObject("PlayzoCanvas");
            canvasObj.transform.SetParent(transform, false);
            canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(430f, 900f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            canvasObj.AddComponent<GraphicRaycaster>();

            // SafeWrap matching the portrait 3D viewport column (#wrap)
            var wrapObj = new GameObject("SafeWrap", typeof(RectTransform));
            wrapObj.transform.SetParent(canvasObj.transform, false);
            SafeWrap = wrapObj.GetComponent<RectTransform>();
            SafeWrap.anchorMin = Vector2.zero;
            SafeWrap.anchorMax = Vector2.one;
            SafeWrap.offsetMin = Vector2.zero;
            SafeWrap.offsetMax = Vector2.zero;
            wrapObj.AddComponent<RectMask2D>();

            BuildHud();
            BuildHomeScreen();
            BuildShopScreen();
            BuildSettingsScreen();
            BuildModalSheet();
            BuildBannerAndToast();

            ShowScreen(ScreenId.Home);
        }

        public void SyncViewport(Rect viewportRect)
        {
            if (SafeWrap == null || scaler == null) return;

            float screenAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            scaler.matchWidthOrHeight = screenAspect > 0.56f ? 1f : 0f;

            SafeWrap.anchorMin = new Vector2(viewportRect.x, viewportRect.y);
            SafeWrap.anchorMax = new Vector2(viewportRect.xMax, viewportRect.yMax);
            SafeWrap.offsetMin = Vector2.zero;
            SafeWrap.offsetMax = Vector2.zero;
        }

        public void Tick(float dt)
        {
            // Subtle breathing pulse on primary PLAY SOLO card on Home screen
            if (homeScreen != null && homeScreen.activeSelf && playButtonRect != null)
            {
                float s = 1f + 0.020f * (0.5f - 0.5f * Mathf.Cos(Time.time * Mathf.PI * 2f / 2.0f));
                playButtonRect.localScale = new Vector3(s, s, 1f);
            }

            // Smooth score-bubble & scorecard update animations during gameplay
            TickPopScale(ref scorePulse0, playerScoreBubbleRect, 0.24f, dt);
            TickPopScale(ref scorePulse1, opponentScoreBubbleRect, 0.24f, dt);
            TickPopScale(ref miniPulse0, miniLeftRoot as RectTransform, 0.08f, dt);
            TickPopScale(ref miniPulse1, miniRightRoot as RectTransform, 0.08f, dt);

            // Banner pop & auto-hide
            if (bannerObj != null && bannerObj.activeSelf)
            {
                bannerAnimT = Mathf.Min(1f, bannerAnimT + dt / 0.22f);
                float ease = 1f - (1f - bannerAnimT) * (1f - bannerAnimT);
                bannerGroup.alpha = ease;
                float sc = Mathf.Lerp(0.95f, 1f, ease);
                bannerRect.localScale = new Vector3(sc, sc, 1f);

                bannerTimer -= dt;
                if (bannerTimer <= 0f)
                    bannerObj.SetActive(false);
            }

            // Toast fade
            if (toastObj != null && toastObj.activeSelf)
            {
                toastTimer -= dt;
                if (toastTimer <= 0f)
                {
                    toastGroup.alpha = Mathf.Max(0f, toastGroup.alpha - dt * 5f);
                    if (toastGroup.alpha <= 0.01f)
                        toastObj.SetActive(false);
                }
                else
                {
                    toastGroup.alpha = Mathf.Min(1f, toastGroup.alpha + dt * 8f);
                }
            }

            // Reset progress 2-tap timeout
            if (resetArmed)
            {
                resetArmTimer -= dt;
                if (resetArmTimer <= 0f)
                {
                    resetArmed = false;
                    if (resetBtnText != null) resetBtnText.text = "Reset progress";
                }
            }
        }

        // ==================== BUILD HUD ====================

        private void BuildHud()
        {
            hudRoot = CreatePanel("HUD", SafeWrap, Color.clear, false);
            StretchFull(hudRoot.GetComponent<RectTransform>());

            // Top Pin-Display Machine Header (132px high)
            var machine = CreateImageObj("MachineHeader", hudRoot.transform, BowlingGraphics.GetMachineHeaderSprite(), Color.white, false);
            SetTopStretch(machine.rectTransform, 0f, 132f);

            // 3 Diagonal Gold Striped Bays
            Sprite baySprite = BowlingGraphics.GetGoldBaySprite();
            CreateBay("BayLeft", machine.transform, baySprite, -268f);
            CreateBay("BayRight", machine.transform, baySprite, 268f);
            Image centerBay = CreateBay("BayCenter", machine.transform, baySprite, 0f);

            // Center Blue Triangle Emblem with Pins & Red Ball (compact to frame clean 1v1 player/opponent plates)
            var tri = CreateImageObj("CenterEmblem", centerBay.transform, BowlingGraphics.GetCenterTriangleEmblemSprite(), Color.white, false);
            tri.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            tri.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            tri.rectTransform.sizeDelta = new Vector2(102f, 52f);
            tri.rectTransform.anchoredPosition = new Vector2(0f, 3f);

            // Top-Left Back Button (Pause)
            var backBtn = CreateIconButton("BackBtn", hudRoot.transform, BowlingGraphics.GetBackArrowIcon(), new Vector2(32f, 32f), new Vector2(24f, 24f), () => OnPauseClicked?.Invoke());
            SetTopLeft(backBtn.GetComponent<RectTransform>(), 3f, 28f, 32f, 32f);

            // Top-Right Dots Button (Pause)
            var dotsBtn = CreateIconButton("DotsBtn", hudRoot.transform, BowlingGraphics.GetDotsMenuIcon(), new Vector2(32f, 32f), new Vector2(20f, 20f), () => OnPauseClicked?.Invoke());
            SetTopRight(dotsBtn.GetComponent<RectTransform>(), 3f, 28f, 32f, 32f);

            // Player Identity Plate (Left: Frosted broadcast plate + Avatar + Blue score bubble + Name + Level)
            var mePlate = CreateImageObj("PlayerId", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(10, 1, BowlingGraphics.Hex("#061322", 0.84f), BowlingGraphics.Hex("#38e8ff", 0.42f), 48), Color.white, false);
            mePlate.type = Image.Type.Sliced;
            SetTopLeft(mePlate.rectTransform, 36f, 26f, 122f, 74f);

            var avMe = CreateImageObj("AvatarMe", mePlate.transform,
                BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#1bd6e8"), BowlingGraphics.Hex("#ffd059"), 4, 72), Color.white, false);
            SetTopLeft(avMe.rectTransform, 6f, 5f, 32f, 32f);
            playerAvatarLetterText = CreateText("AvMeTxt", avMe.transform, "S", 15, BowlingGraphics.Hex("#041c29"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(playerAvatarLetterText.rectTransform);

            var s0Bg = CreateImageObj("ScoreBubbleMe", mePlate.transform,
                BowlingGraphics.GetRoundedBorderSprite(12, 2, BowlingGraphics.Hex("#1f73d6"), new Color(1f, 1f, 1f, 0.34f), 48), Color.white, false);
            s0Bg.type = Image.Type.Sliced;
            playerScoreBubbleRect = s0Bg.rectTransform;
            SetTopRight(playerScoreBubbleRect, 6f, 8f, 46f, 26f);
            playerScoreText = CreateText("S0", s0Bg.transform, "0", 14, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(playerScoreText.rectTransform);

            playerNameHudText = CreateText("PlayerName", mePlate.transform, "Sam", 12, Color.white, TextAnchor.UpperLeft, FontStyle.Bold, true);
            playerNameHudText.horizontalOverflow = HorizontalWrapMode.Overflow;
            SetTopLeft(playerNameHudText.rectTransform, 7f, 40f, 108f, 16f);

            playerLevelHudText = CreateText("PlayerLevel", mePlate.transform, "LV 1", 10, BowlingGraphics.Hex("#6eefff"), TextAnchor.UpperLeft, FontStyle.Bold, true);
            SetTopLeft(playerLevelHudText.rectTransform, 7f, 55f, 90f, 14f);

            // Opponent Identity Plate (Right: Frosted broadcast plate + Red score bubble + Opponent avatar + Name + Level/Online tag)
            var oppPlate = CreateImageObj("OpponentId", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(10, 1, BowlingGraphics.Hex("#1b0e24", 0.84f), BowlingGraphics.Hex("#ff6b8b", 0.44f), 48), Color.white, false);
            oppPlate.type = Image.Type.Sliced;
            botIdRoot = oppPlate.gameObject;
            SetTopRight(oppPlate.rectTransform, 36f, 26f, 122f, 74f);

            var avOpp = CreateImageObj("AvatarOpponent", oppPlate.transform,
                BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#20142c"), BowlingGraphics.Hex("#ff6b8b"), 4, 72), Color.white, false);
            SetTopRight(avOpp.rectTransform, 6f, 5f, 32f, 32f);
            opponentAvatarText = CreateText("AvOppTxt", avOpp.transform, "O", 15, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(opponentAvatarText.rectTransform);

            var s1Bg = CreateImageObj("ScoreBubbleOpponent", oppPlate.transform,
                BowlingGraphics.GetRoundedBorderSprite(12, 2, BowlingGraphics.Hex("#e0262f"), new Color(1f, 1f, 1f, 0.34f), 48), Color.white, false);
            s1Bg.type = Image.Type.Sliced;
            opponentScoreBubbleRect = s1Bg.rectTransform;
            SetTopLeft(opponentScoreBubbleRect, 6f, 8f, 46f, 26f);
            botScoreText = CreateText("S1", s1Bg.transform, "0", 14, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(botScoreText.rectTransform);

            opponentNameHudText = CreateText("OpponentName", oppPlate.transform, "Opponent", 12, Color.white, TextAnchor.UpperRight, FontStyle.Bold, true);
            opponentNameHudText.horizontalOverflow = HorizontalWrapMode.Overflow;
            SetTopRight(opponentNameHudText.rectTransform, 7f, 40f, 108f, 16f);

            opponentLevelHudText = CreateText("OpponentLevel", oppPlate.transform, "LV 5", 10, BowlingGraphics.Hex("#ffd059"), TextAnchor.UpperRight, FontStyle.Bold, true);
            SetTopRight(opponentLevelHudText.rectTransform, 7f, 55f, 90f, 14f);

            // Centered Broadcast Turn Indicator Badge (YOUR TURN / OPPONENT'S TURN)
            turnBadgeBg = CreateImageObj("TurnBadge", hudRoot.transform, BowlingGraphics.GetRoundedRectSprite(12, 48), BowlingGraphics.Hex("#1f73d6"), false);
            turnBadgeBg.type = Image.Type.Sliced;
            turnBadgeObj = turnBadgeBg.gameObject;
            var tbRt = turnBadgeBg.rectTransform;
            tbRt.anchorMin = new Vector2(0.5f, 1f);
            tbRt.anchorMax = new Vector2(0.5f, 1f);
            tbRt.pivot = new Vector2(0.5f, 1f);
            tbRt.anchoredPosition = new Vector2(0f, -104f);
            tbRt.sizeDelta = new Vector2(150f, 24f);
            turnBadgeText = CreateText("TurnTxt", turnBadgeBg.transform, "YOUR TURN", 11, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(turnBadgeText.rectTransform);

            // Subtle 1v1 Competitive Match Lead Pill (between left & right mini scorecards)
            matchLeadBg = CreateImageObj("MatchLeadPill", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(12, 1, BowlingGraphics.Hex("#071a29", 0.78f), BowlingGraphics.Hex("#38d8f0", 0.30f), 48), Color.white, false);
            matchLeadBg.type = Image.Type.Sliced;
            var mlRt = matchLeadBg.rectTransform;
            mlRt.anchorMin = new Vector2(0.5f, 1f);
            mlRt.anchorMax = new Vector2(0.5f, 1f);
            mlRt.pivot = new Vector2(0.5f, 1f);
            mlRt.anchoredPosition = new Vector2(0f, -142f);
            mlRt.sizeDelta = new Vector2(148f, 24f);
            matchLeadText = CreateText("MatchLeadTxt", matchLeadBg.transform, "1v1 MATCH", 10, BowlingGraphics.Hex("#c8f4ff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(matchLeadText.rectTransform);

            // Mini Score Containers (Left = Player, Right = Opponent)
            var m0Obj = new GameObject("MiniLeft", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            m0Obj.transform.SetParent(hudRoot.transform, false);
            SetTopLeft(m0Obj.GetComponent<RectTransform>(), 8f, 140f, 96f, 52f);
            var m0Hlg = m0Obj.GetComponent<HorizontalLayoutGroup>();
            m0Hlg.spacing = 6f;
            m0Hlg.childForceExpandWidth = false;
            m0Hlg.childForceExpandHeight = false;
            m0Hlg.childControlWidth = false;
            m0Hlg.childControlHeight = false;
            miniLeftRoot = m0Obj.transform;

            var m1Obj = new GameObject("MiniRight", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            m1Obj.transform.SetParent(hudRoot.transform, false);
            SetTopRight(m1Obj.GetComponent<RectTransform>(), 8f, 140f, 96f, 52f);
            var m1Hlg = m1Obj.GetComponent<HorizontalLayoutGroup>();
            m1Hlg.spacing = 6f;
            m1Hlg.childAlignment = TextAnchor.UpperRight;
            m1Hlg.childForceExpandWidth = false;
            m1Hlg.childForceExpandHeight = false;
            m1Hlg.childControlWidth = false;
            m1Hlg.childControlHeight = false;
            miniRightRoot = m1Obj.transform;

            // Right-Side Tabs: SEE FULL SCORE & ★ ITEMS
            var fullBtn = CreateTransparentButton("FullScoreTab", hudRoot.transform, "SEE FULL SCORE", 12, Color.white, () => OnFullScoreClicked?.Invoke());
            SetTopRight(fullBtn.GetComponent<RectTransform>(), 8f, 194f, 122f, 28f);
            var fullTxt = fullBtn.GetComponentInChildren<Text>();
            fullTxt.alignment = TextAnchor.MiddleRight;
            AddShadow(fullTxt.gameObject);

            var itemsTabBg = CreateImageObj("ItemsTab", hudRoot.transform, BowlingGraphics.GetRoundedRectSprite(6, 32), new Color(8f / 255f, 8f / 255f, 16f / 255f, 0.65f), true);
            itemsTabBg.type = Image.Type.Sliced;
            SetTopRight(itemsTabBg.rectTransform, 0f, 226f, 94f, 34f);
            var itemsBtn = itemsTabBg.gameObject.AddComponent<Button>();
            itemsBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnItemsClicked?.Invoke(); });

            var starImg = CreateImageObj("ItemsStar", itemsTabBg.transform, BowlingGraphics.GetStarIcon(true), Color.white, false);
            SetTopLeft(starImg.rectTransform, 10f, 7f, 20f, 20f);
            var itemsTxt = CreateText("ItemsTxt", itemsTabBg.transform, "ITEMS", 13, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            SetTopLeft(itemsTxt.rectTransform, 36f, 0f, 54f, 34f);

            // Emoji Reaction FAB + Picker
            var emoBg = CreateImageObj("EmojiFab", hudRoot.transform, BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#2a2a30"), BowlingGraphics.Hex("#e8c25a"), 6, 96), Color.white, true);
            var emoRt = emoBg.rectTransform;
            emoRt.anchorMin = new Vector2(1f, 0.42f);
            emoRt.anchorMax = new Vector2(1f, 0.42f);
            emoRt.pivot = new Vector2(1f, 0.5f);
            emoRt.anchoredPosition = new Vector2(-6f, 0f);
            emoRt.sizeDelta = new Vector2(48f, 48f);
            var emoFace = CreateImageObj("EmoFace", emoBg.transform, BowlingGraphics.GetSmileyIcon(0), Color.white, false);
            emoFace.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            emoFace.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            emoFace.rectTransform.sizeDelta = new Vector2(34f, 34f);
            var emoBtn = emoBg.gameObject.AddComponent<Button>();
            emoBtn.onClick.AddListener(() =>
            {
                OnAnyButtonClick?.Invoke();
                emojiPickerObj.SetActive(!emojiPickerObj.activeSelf);
            });

            var pickBg = CreateImageObj("EmojiPicker", hudRoot.transform, BowlingGraphics.GetRoundedRectSprite(22, 64), new Color(8f / 255f, 8f / 255f, 16f / 255f, 0.78f), true);
            pickBg.type = Image.Type.Sliced;
            emojiPickerObj = pickBg.gameObject;
            var pickRt = pickBg.rectTransform;
            pickRt.anchorMin = new Vector2(1f, 0.42f);
            pickRt.anchorMax = new Vector2(1f, 0.42f);
            pickRt.pivot = new Vector2(1f, 0.5f);
            pickRt.anchoredPosition = new Vector2(-62f, 0f);
            pickRt.sizeDelta = new Vector2(168f, 44f);
            var pickHlg = pickBg.gameObject.AddComponent<HorizontalLayoutGroup>();
            pickHlg.padding = new RectOffset(8, 8, 5, 5);
            pickHlg.spacing = 6f;
            pickHlg.childAlignment = TextAnchor.MiddleCenter;
            pickHlg.childForceExpandWidth = true;
            pickHlg.childForceExpandHeight = true;

            for (int i = 0; i < ReactionLabels.Length; i++)
            {
                int idx = i;
                int variant = i + 1;
                var rb = CreateIconButton($"React_{i}", pickBg.transform, BowlingGraphics.GetSmileyIcon(variant), new Vector2(34f, 34f), new Vector2(30f, 30f), () =>
                {
                    emojiPickerObj.SetActive(false);
                    OnSendReaction?.Invoke(idx);
                });
                rb.GetComponent<RectTransform>().sizeDelta = new Vector2(34f, 34f);
            }
            emojiPickerObj.SetActive(false);

            // Power Meter Bar (Bottom-Left)
            var pwBg = CreateImageObj("PowerBar", hudRoot.transform, BowlingGraphics.GetRoundedBorderSprite(7, 2, new Color(8f / 255f, 8f / 255f, 16f / 255f, 0.65f), new Color(1f, 1f, 1f, 0.25f), 48), Color.white, false);
            pwBg.type = Image.Type.Sliced;
            powerBarObj = pwBg.gameObject;
            var pwRt = pwBg.rectTransform;
            pwRt.anchorMin = new Vector2(0f, 0f);
            pwRt.anchorMax = new Vector2(0f, 0f);
            pwRt.pivot = new Vector2(0f, 0f);
            pwRt.anchoredPosition = new Vector2(12f, 70f);
            pwRt.sizeDelta = new Vector2(14f, 170f);

            var pwMask = new GameObject("FillMask", typeof(RectTransform), typeof(RectMask2D));
            pwMask.transform.SetParent(pwBg.transform, false);
            powerFillRect = pwMask.GetComponent<RectTransform>();
            powerFillRect.anchorMin = new Vector2(0f, 0f);
            powerFillRect.anchorMax = new Vector2(1f, 0f);
            powerFillRect.pivot = new Vector2(0.5f, 0f);
            powerFillRect.offsetMin = new Vector2(2f, 2f);
            powerFillRect.offsetMax = new Vector2(-2f, 2f);

            var pwGrad = CreateImageObj("PowerGradient", pwMask.transform, BowlingGraphics.GetPowerBarGradientSprite(), Color.white, false);
            pwGrad.rectTransform.anchorMin = new Vector2(0f, 0f);
            pwGrad.rectTransform.anchorMax = new Vector2(1f, 0f);
            pwGrad.rectTransform.pivot = new Vector2(0.5f, 0f);
            pwGrad.rectTransform.sizeDelta = new Vector2(0f, 166f);
            pwGrad.rectTransform.anchoredPosition = Vector2.zero;

            // Zone divider ticks on the vertical Power Bar: LOW (<45%), GOOD (45-75%), PERFECT (75-95%)
            CreatePowerZoneTick(pwBg.transform, 0.45f, "LOW");
            CreatePowerZoneTick(pwBg.transform, 0.75f, "GOOD");
            CreatePowerZoneTick(pwBg.transform, 0.94f, "PERF");
            powerBarObj.SetActive(false);

            // Power Zone & Spin Info Pill
            var piBg = CreateImageObj("PowerInfo", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(12, 2, new Color(7f / 255f, 20f / 255f, 34f / 255f, 0.84f), BowlingGraphics.Hex("#2ee6ff", 0.35f), 48), Color.white, false);
            piBg.type = Image.Type.Sliced;
            powerInfoObj = piBg.gameObject;
            var piRt = piBg.rectTransform;
            piRt.anchorMin = new Vector2(0f, 0f);
            piRt.anchorMax = new Vector2(0f, 0f);
            piRt.pivot = new Vector2(0f, 0f);
            piRt.anchoredPosition = new Vector2(46f, 70f);
            piRt.sizeDelta = new Vector2(214f, 30f);
            powerInfoText = CreateText("PowerInfoTxt", piBg.transform, "GOOD 60%  ·  STRAIGHT", 12, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(powerInfoText.rectTransform);
            powerInfoObj.SetActive(false);

            // Subtle Unobtrusive Ready Positioning Hint (bottom-center above chat bar; auto-hides on drag/throw)
            var hintBg = CreateImageObj("ReadyHintPill", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(13, 1, new Color(6f / 255f, 18f / 255f, 30f / 255f, 0.72f), BowlingGraphics.Hex("#38e8ff", 0.32f), 48), Color.white, false);
            hintBg.type = Image.Type.Sliced;
            readyHintObj = hintBg.gameObject;
            var hRt = hintBg.rectTransform;
            hRt.anchorMin = new Vector2(0.5f, 0f);
            hRt.anchorMax = new Vector2(0.5f, 0f);
            hRt.pivot = new Vector2(0.5f, 0f);
            hRt.anchoredPosition = new Vector2(0f, 54f);
            hRt.sizeDelta = new Vector2(236f, 24f);
            var hintTxt = CreateText("HintTxt", hintBg.transform, "SLIDE BALL  ·  SWIPE UP TO THROW", 10, BowlingGraphics.Hex("#c8f4ff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(hintTxt.rectTransform);
            readyHintObj.SetActive(false);

            // Highlight Replay Overlay Pill (top-center during special highlight replays; tap to skip)
            var repBg = CreateImageObj("ReplayOverlay", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(16, 2, BowlingGraphics.Hex("#071c2b", 0.88f), BowlingGraphics.Hex("#ffe169", 0.75f), 48), Color.white, true);
            repBg.type = Image.Type.Sliced;
            replayOverlayObj = repBg.gameObject;
            var repRt = repBg.rectTransform;
            repRt.anchorMin = new Vector2(0.5f, 1f);
            repRt.anchorMax = new Vector2(0.5f, 1f);
            repRt.pivot = new Vector2(0.5f, 1f);
            repRt.anchoredPosition = new Vector2(0f, -148f);
            repRt.sizeDelta = new Vector2(240f, 32f);
            var repBtn = repBg.gameObject.AddComponent<Button>();
            repBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnSkipReplayClicked?.Invoke(); });
            var repTxt = CreateText("ReplayTxt", repBg.transform, "HIGHLIGHT REPLAY  ·  TAP SKIP", 11, BowlingGraphics.Hex("#ffe169"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(repTxt.rectTransform);
            replayOverlayObj.SetActive(false);

            // In-Match Network Status Banner (Reconnecting / Opponent disconnected)
            onlineNetBannerBg = CreateImageObj("OnlineNetBanner", hudRoot.transform,
                BowlingGraphics.GetRoundedBorderSprite(14, 2, BowlingGraphics.Hex("#26130b", 0.92f), BowlingGraphics.Hex("#ff9f43", 0.85f), 48), Color.white, false);
            onlineNetBannerBg.type = Image.Type.Sliced;
            onlineNetBannerObj = onlineNetBannerBg.gameObject;
            var nbRt = onlineNetBannerBg.rectTransform;
            nbRt.anchorMin = new Vector2(0.5f, 1f);
            nbRt.anchorMax = new Vector2(0.5f, 1f);
            nbRt.pivot = new Vector2(0.5f, 1f);
            nbRt.anchoredPosition = new Vector2(0f, -172f);
            nbRt.sizeDelta = new Vector2(320f, 44f);
            onlineNetBannerText = CreateText("NetBannerTxt", onlineNetBannerBg.transform, "", 12, BowlingGraphics.Hex("#ffe169"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(onlineNetBannerText.rectTransform);
            onlineNetBannerObj.SetActive(false);

            // Frame / Shot Counter (Bottom-Right)
            frameCounterText = CreateText("FrameCounter", hudRoot.transform, "FRAME 1/10", 12, Color.white, TextAnchor.LowerRight, FontStyle.Bold, true);
            var frRt = frameCounterText.rectTransform;
            frRt.anchorMin = new Vector2(1f, 0f);
            frRt.anchorMax = new Vector2(1f, 0f);
            frRt.pivot = new Vector2(1f, 0f);
            frRt.anchoredPosition = new Vector2(-10f, 56f);
            frRt.sizeDelta = new Vector2(140f, 20f);

            // Bottom Chat Bar (46px high, #0b0b0f)
            var chatBar = CreatePanel("ChatBar", hudRoot.transform, BowlingGraphics.Hex("#0b0b0f"), true);
            var chatRt = chatBar.GetComponent<RectTransform>();
            chatRt.anchorMin = new Vector2(0f, 0f);
            chatRt.anchorMax = new Vector2(1f, 0f);
            chatRt.pivot = new Vector2(0.5f, 0f);
            chatRt.anchoredPosition = Vector2.zero;
            chatRt.sizeDelta = new Vector2(0f, 46f);

            var chatIcon = CreateImageObj("ChatBubbleIcon", chatBar.transform, BowlingGraphics.GetChatBubbleIcon(), Color.white, false);
            SetMiddleLeft(chatIcon.rectTransform, 12f, 24f, 24f);

            var noteIcon = CreateImageObj("NoteIcon", chatBar.transform, BowlingGraphics.GetNoteIcon(), Color.white, false);
            SetMiddleRight(noteIcon.rectTransform, 12f, 22f, 22f);

            var inputObj = new GameObject("ChatInput", typeof(RectTransform), typeof(Image), typeof(InputField));
            inputObj.transform.SetParent(chatBar.transform, false);
            var inRt = inputObj.GetComponent<RectTransform>();
            inRt.anchorMin = new Vector2(0f, 0f);
            inRt.anchorMax = new Vector2(1f, 1f);
            inRt.offsetMin = new Vector2(46f, 6f);
            inRt.offsetMax = new Vector2(-44f, -6f);
            inputObj.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f);

            var ph = CreateText("Placeholder", inputObj.transform, "Say hello...", 15, BowlingGraphics.Hex("#9a9aa6"), TextAnchor.MiddleLeft, FontStyle.Normal);
            StretchFull(ph.rectTransform);
            var txt = CreateText("Text", inputObj.transform, "", 15, Color.white, TextAnchor.MiddleLeft, FontStyle.Normal);
            StretchFull(txt.rectTransform);
            txt.supportRichText = false;

            chatInput = inputObj.GetComponent<InputField>();
            chatInput.textComponent = txt;
            chatInput.placeholder = ph;
            chatInput.lineType = InputField.LineType.SingleLine;
            chatInput.onSubmit.AddListener(val =>
            {
                if (!string.IsNullOrWhiteSpace(val))
                {
                    OnSendChat?.Invoke(val.Trim());
                    chatInput.text = "";
                }
            });
        }

        private Image CreateBay(string name, Transform parent, Sprite sprite, float xOffset)
        {
            var img = CreateImageObj(name, parent, sprite, Color.white, false);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(xOffset, -26f);
            rt.sizeDelta = new Vector2(266f, 84f);
            return img;
        }

        // ==================== BUILD OVERLAY SCREENS ====================

        // Home screen live references (refreshed by SetHomeInfo)
        private Text homeModeChipText;
        private Text homeFramesChipText;
        private Text homeBallChipText;
        private Text homeDailySubText;
        private Image homeBallDot;
        private GameObject dailyBadgeObj;

        private void BuildHomeScreen()
        {
            // Clean midnight-petrol radial vignette framing the live 3D maple pro-alley stage
            var bg = CreateImageObj("HomeScreen", SafeWrap, BowlingGraphics.GetRadialOverlaySprite(
                new Color(0f, 0f, 0f, 0f), BowlingGraphics.Hex("#030a11", 0.50f), 0.56f, false), Color.white, true);
            homeScreen = bg.gameObject;
            StretchFull(bg.rectTransform);

            // Top gradient scrim keeps header + brand wordmark crisp over 3D particles
            var topScrim = CreateImageObj("TopScrim", homeScreen.transform, BowlingGraphics.GetVerticalGradientSprite(
                BowlingGraphics.Hex("#040d15", 0.84f), BowlingGraphics.Hex("#040d15", 0f), 0, 8, 128), Color.white, false);
            SetTopStretch(topScrim.rectTransform, 0f, 198f);

            // Bottom gradient scrim grounds the frosted-glass command dock
            var botScrim = CreateImageObj("BottomScrim", homeScreen.transform, BowlingGraphics.GetVerticalGradientSprite(
                BowlingGraphics.Hex("#040d15", 0f), BowlingGraphics.Hex("#040d15", 0.92f), 0, 8, 128), Color.white, false);
            SetBottomStretch(botScrim.rectTransform, 0f, 330f);

            // ---------- 1. Top Header Bar: Player Pill (left) + Coin Pill & Settings Gear (right) ----------
            var hbar = new GameObject("HomeBar", typeof(RectTransform));
            hbar.transform.SetParent(homeScreen.transform, false);
            SetTopStretch(hbar.GetComponent<RectTransform>(), 16f, 46f, 16f, 16f);

            var card = CreateImageObj("ProfileCard", hbar.transform,
                BowlingGraphics.GetRoundedBorderSprite(23, 2, BowlingGraphics.Hex("#0b2233", 0.82f), BowlingGraphics.Hex("#2ce6ff", 0.34f), 64), Color.white, true);
            card.type = Image.Type.Sliced;
            SetTopLeft(card.rectTransform, 0f, 0f, 198f, 46f);
            var cardBtn = card.gameObject.AddComponent<Button>();
            cardBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnProfileClicked?.Invoke(); });

            var pa = CreateImageObj("ProfileAvatar", card.transform,
                BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#1bd6e8"), BowlingGraphics.Hex("#ffd059", 0.90f), 4, 80), Color.white, false);
            SetMiddleLeft(pa.rectTransform, 5f, 36f, 36f);
            homeProfileLetterText = CreateText("PaLetter", pa.transform, "S", 18, BowlingGraphics.Hex("#041c29"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(homeProfileLetterText.rectTransform);

            homeProfileNameText = CreateText("ProfileName", card.transform, "Sam", 15, Color.white, TextAnchor.UpperLeft, FontStyle.Bold);
            SetTopLeft(homeProfileNameText.rectTransform, 49f, 6f, 136f, 19f);

            var rankStar = CreateImageObj("RankStar", card.transform, BowlingGraphics.GetStarIcon(true), BowlingGraphics.Hex("#ffd059"), false);
            SetTopLeft(rankStar.rectTransform, 49f, 25f, 13f, 13f);
            homeProfileRankText = CreateText("ProfileSub", card.transform, "LV 1 · ROOKIE", 10, BowlingGraphics.Hex("#6eefff"), TextAnchor.UpperLeft, FontStyle.Bold);
            homeProfileRankText.horizontalOverflow = HorizontalWrapMode.Overflow;
            SetTopLeft(homeProfileRankText.rectTransform, 65f, 25f, 126f, 14f);

            var mBadge = CreateImageObj("MissionBadge", card.transform, BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#ff4757"), Color.white, 2, 36), Color.white, false);
            mBadge.rectTransform.anchorMin = new Vector2(1f, 1f);
            mBadge.rectTransform.anchorMax = new Vector2(1f, 1f);
            mBadge.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            mBadge.rectTransform.anchoredPosition = new Vector2(-4f, -4f);
            mBadge.rectTransform.sizeDelta = new Vector2(16f, 16f);
            var mbTxt = CreateText("MbTxt", mBadge.transform, "!", 10, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(mbTxt.rectTransform);
            homeMissionBadgeObj = mBadge.gameObject;
            homeMissionBadgeObj.SetActive(false);

            // Top-right Settings gear button
            var gearBg = CreateImageObj("TopSettingsBtn", hbar.transform,
                BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#0b2233", 0.88f), BowlingGraphics.Hex("#2ce6ff", 0.42f), 4, 80), Color.white, true);
            SetMiddleRight(gearBg.rectTransform, 0f, 40f, 40f);
            var gearBtn = gearBg.gameObject.AddComponent<Button>();
            gearBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnNavigate?.Invoke(ScreenId.Settings); });
            var gearIc = CreateImageObj("GearIcon", gearBg.transform, BowlingGraphics.GetHomeTileIcon(1), Color.white, false);
            gearIc.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            gearIc.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            gearIc.rectTransform.sizeDelta = new Vector2(22f, 22f);

            // Coin pill neatly positioned left of the Settings button
            var coinPill = CreateImageObj("HomeCoinPill", hbar.transform,
                BowlingGraphics.GetRoundedBorderSprite(19, 2, BowlingGraphics.Hex("#0b2233", 0.86f), BowlingGraphics.Hex("#ffb830", 0.55f), 48), Color.white, false);
            coinPill.type = Image.Type.Sliced;
            SetMiddleRight(coinPill.rectTransform, 48f, 94f, 38f);
            var coinIc = CreateImageObj("CoinIcon", coinPill.transform, BowlingGraphics.GetCoinIcon(), Color.white, false);
            SetMiddleLeft(coinIc.rectTransform, 9f, 19f, 19f);
            var coinTxt = CreateText("CoinVal", coinPill.transform, "0", 15, BowlingGraphics.Hex("#ffe48a"), TextAnchor.MiddleRight, FontStyle.Bold);
            coinTxt.rectTransform.anchorMin = Vector2.zero;
            coinTxt.rectTransform.anchorMax = Vector2.one;
            coinTxt.rectTransform.offsetMin = new Vector2(32f, 0f);
            coinTxt.rectTransform.offsetMax = new Vector2(-11f, 0f);
            coinTexts.Add(coinTxt);

            // ---------- 2. Brand Emblem: Cyan PLAYZO Club Pill + Bold Ivory/Amber BOWLING + Dual Accent Bar ----------
            var clubPill = CreateImageObj("ClubBadge", homeScreen.transform,
                BowlingGraphics.GetRoundedBorderSprite(11, 2, BowlingGraphics.Hex("#082538", 0.85f), BowlingGraphics.Hex("#2be6ff", 0.65f), 48), Color.white, false);
            clubPill.type = Image.Type.Sliced;
            clubPill.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            clubPill.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            clubPill.rectTransform.pivot = new Vector2(0.5f, 1f);
            clubPill.rectTransform.anchoredPosition = new Vector2(0f, -74f);
            clubPill.rectTransform.sizeDelta = new Vector2(142f, 22f);
            var clubTxt = CreateText("ClubTxt", clubPill.transform, "P L A Y Z O   C L U B", 10, BowlingGraphics.Hex("#58f2ff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(clubTxt.rectTransform);

            var logoMain = CreateText("LogoMain", homeScreen.transform, "BOWLING", 58, BowlingGraphics.Hex("#fbfdff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            SetTopStretch(logoMain.rectTransform, 96f, 66f);
            var sh1 = logoMain.gameObject.AddComponent<Shadow>();
            sh1.effectColor = BowlingGraphics.Hex("#c96b08");
            sh1.effectDistance = new Vector2(0f, -4.5f);
            var sh2 = logoMain.gameObject.AddComponent<Shadow>();
            sh2.effectColor = new Color(0f, 0f, 0f, 0.85f);
            sh2.effectDistance = new Vector2(0f, -9.5f);
            var ol = logoMain.gameObject.AddComponent<Outline>();
            ol.effectColor = BowlingGraphics.Hex("#ffcf5c", 0.85f);
            ol.effectDistance = new Vector2(1.4f, -1.4f);

            // Dual-tone cyan & amber accent bar cleanly spaced beneath the logo drop shadow
            var accentLeft = CreateImageObj("AccentCyan", homeScreen.transform,
                BowlingGraphics.GetRoundedRectSprite(2, 16), BowlingGraphics.Hex("#28e5ff"), false);
            accentLeft.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            accentLeft.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            accentLeft.rectTransform.pivot = new Vector2(1f, 0.5f);
            accentLeft.rectTransform.anchoredPosition = new Vector2(-8f, -177f);
            accentLeft.rectTransform.sizeDelta = new Vector2(62f, 3f);

            var accentDot = CreateImageObj("AccentDot", homeScreen.transform,
                BowlingGraphics.GetCircleSprite(Color.white, Color.clear, 0, 16), BowlingGraphics.Hex("#ffe17d"), false);
            accentDot.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            accentDot.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            accentDot.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            accentDot.rectTransform.anchoredPosition = new Vector2(0f, -177f);
            accentDot.rectTransform.sizeDelta = new Vector2(6f, 6f);

            var accentRight = CreateImageObj("AccentAmber", homeScreen.transform,
                BowlingGraphics.GetRoundedRectSprite(2, 16), BowlingGraphics.Hex("#ffb42b"), false);
            accentRight.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            accentRight.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            accentRight.rectTransform.pivot = new Vector2(0f, 0.5f);
            accentRight.rectTransform.anchoredPosition = new Vector2(8f, -177f);
            accentRight.rectTransform.sizeDelta = new Vector2(62f, 3f);

            // ---------- 3. Floating Equipped-Ball Quick Switcher Pill (bottom-right of 3D stage window) ----------
            var ballPill = CreateImageObj("EquippedBallPill", homeScreen.transform,
                BowlingGraphics.GetRoundedBorderSprite(16, 2, BowlingGraphics.Hex("#071c2b", 0.86f), BowlingGraphics.Hex("#ffd059", 0.48f), 48), Color.white, true);
            ballPill.type = Image.Type.Sliced;
            var bpRt = ballPill.rectTransform;
            bpRt.anchorMin = new Vector2(1f, 0f);
            bpRt.anchorMax = new Vector2(1f, 0f);
            bpRt.pivot = new Vector2(1f, 0f);
            bpRt.anchoredPosition = new Vector2(-18f, 284f);
            bpRt.sizeDelta = new Vector2(140f, 32f);
            var bpBtn = ballPill.gameObject.AddComponent<Button>();
            bpBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnNavigate?.Invoke(ScreenId.Shop); });

            homeBallDot = CreateImageObj("BallDot", ballPill.transform, BowlingGraphics.GetCircleSprite(Color.white, new Color(1f, 1f, 1f, 0.6f), 3, 40), BowlingGraphics.Hex("#d4172a"), false);
            SetMiddleLeft(homeBallDot.rectTransform, 9f, 16f, 16f);
            homeBallChipText = CreateText("BallName", ballPill.transform, "Classic", 12, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            homeBallChipText.rectTransform.anchorMin = Vector2.zero;
            homeBallChipText.rectTransform.anchorMax = Vector2.one;
            homeBallChipText.rectTransform.offsetMin = new Vector2(30f, 0f);
            homeBallChipText.rectTransform.offsetMax = new Vector2(-24f, 0f);
            var bpChevron = CreateText("BallArrow", ballPill.transform, ">", 13, BowlingGraphics.Hex("#ffd059"), TextAnchor.MiddleRight, FontStyle.Bold);
            bpChevron.rectTransform.anchorMin = Vector2.zero;
            bpChevron.rectTransform.anchorMax = Vector2.one;
            bpChevron.rectTransform.offsetMin = Vector2.zero;
            bpChevron.rectTransform.offsetMax = new Vector2(-10f, 0f);

            // ---------- 4. Frosted Midnight-Glass Command Dock (Bottom Action Architecture) ----------
            var dock = CreateImageObj("HomeCommandDock", homeScreen.transform,
                BowlingGraphics.GetRoundedBorderSprite(24, 2, BowlingGraphics.Hex("#071724", 0.90f), BowlingGraphics.Hex("#2fe3ff", 0.30f), 64), Color.white, true);
            dock.type = Image.Type.Sliced;
            SetBottomStretch(dock.rectTransform, 16f, 258f, 16f, 16f);

            // Subtle glowing top-edge specular accent line on the command dock
            var dockRim = CreateImageObj("DockTopGlow", dock.transform,
                BowlingGraphics.GetRoundedRectSprite(2, 16), BowlingGraphics.Hex("#4ef0ff", 0.45f), false);
            SetTopStretch(dockRim.rectTransform, 1f, 2f, 60f, 60f);

            // Row A: Compact Live Match Config Strip (2 tappable pills -> Settings)
            var chipRow = new GameObject("MatchConfigStrip", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            chipRow.transform.SetParent(dock.transform, false);
            SetTopStretch(chipRow.GetComponent<RectTransform>(), 14f, 30f, 14f, 14f);
            var chipHlg = chipRow.GetComponent<HorizontalLayoutGroup>();
            chipHlg.spacing = 8f;
            chipHlg.childAlignment = TextAnchor.MiddleCenter;
            chipHlg.childControlWidth = true;
            chipHlg.childControlHeight = true;
            chipHlg.childForceExpandWidth = true;
            chipHlg.childForceExpandHeight = true;

            homeModeChipText = CreateDockConfigPill(chipRow.transform, "1v1 · CLUB", () => OnNavigate?.Invoke(ScreenId.Settings));
            homeFramesChipText = CreateDockConfigPill(chipRow.transform, "10 FRAMES", () => OnNavigate?.Invoke(ScreenId.Settings));

            // Row B: Asymmetric Split Hero CTA Cards (Left: PLAY SOLO Amber-Gold | Right: ONLINE Cyan-Teal)
            var ctaRow = new GameObject("HeroCtaRow", typeof(RectTransform));
            ctaRow.transform.SetParent(dock.transform, false);
            SetTopStretch(ctaRow.GetComponent<RectTransform>(), 54f, 114f, 14f, 14f);

            // Left Primary Card: PLAY SOLO (57% width, fiery sunset amber-gold 3D card)
            var soloSpr = BowlingGraphics.GetGradientButtonSprite(
                BowlingGraphics.Hex("#ffd859"), BowlingGraphics.Hex("#ff9614"), BowlingGraphics.Hex("#b35200"), 18, 128, 6);
            var soloImg = CreateImageObj("PlaySoloCard", ctaRow.transform, soloSpr, Color.white, true);
            soloImg.type = Image.Type.Sliced;
            playButtonRect = soloImg.rectTransform;
            playButtonRect.anchorMin = new Vector2(0f, 0f);
            playButtonRect.anchorMax = new Vector2(0.575f, 1f);
            playButtonRect.offsetMin = Vector2.zero;
            playButtonRect.offsetMax = new Vector2(-5f, 0f);
            var soloBtn = soloImg.gameObject.AddComponent<Button>();
            soloBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnPlayClicked?.Invoke(); });

            var soloBadge = CreateImageObj("SoloIconBg", soloImg.transform,
                BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#3a1b00", 0.22f), BowlingGraphics.Hex("#fff2b2", 0.40f), 3, 72), Color.white, false);
            soloBadge.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            soloBadge.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            soloBadge.rectTransform.pivot = new Vector2(0.5f, 1f);
            soloBadge.rectTransform.anchoredPosition = new Vector2(0f, -12f);
            soloBadge.rectTransform.sizeDelta = new Vector2(40f, 40f);
            var soloIc = CreateImageObj("PlayIcon", soloBadge.transform, BowlingGraphics.GetPlayIcon(), BowlingGraphics.Hex("#301600"), false);
            soloIc.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            soloIc.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            soloIc.rectTransform.anchoredPosition = new Vector2(2f, 0f);
            soloIc.rectTransform.sizeDelta = new Vector2(24f, 24f);

            var soloTitle = CreateText("SoloTitle", soloImg.transform, "PLAY SOLO", 21, BowlingGraphics.Hex("#2b1400"), TextAnchor.MiddleCenter, FontStyle.Bold);
            SetBottomStretch(soloTitle.rectTransform, 28f, 26f, 6f, 6f);
            var soloSub = CreateText("SoloSub", soloImg.transform, "1v1 SOLO MATCH", 10, BowlingGraphics.Hex("#5e2e00"), TextAnchor.MiddleCenter, FontStyle.Bold);
            SetBottomStretch(soloSub.rectTransform, 13f, 16f, 6f, 6f);

            // Right Secondary Card: ONLINE (42.5% width, electric turquoise-cyan 3D card)
            var onlineSpr = BowlingGraphics.GetGradientButtonSprite(
                BowlingGraphics.Hex("#22d6e6"), BowlingGraphics.Hex("#0b84b0"), BowlingGraphics.Hex("#054a69"), 18, 128, 6);
            var onlineImg = CreateImageObj("OnlineCard", ctaRow.transform, onlineSpr, Color.white, true);
            onlineImg.type = Image.Type.Sliced;
            var onRt = onlineImg.rectTransform;
            onRt.anchorMin = new Vector2(0.575f, 0f);
            onRt.anchorMax = new Vector2(1f, 1f);
            onRt.offsetMin = new Vector2(5f, 0f);
            onRt.offsetMax = Vector2.zero;
            var onBtn = onlineImg.gameObject.AddComponent<Button>();
            onBtn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnOnlineClicked?.Invoke(); });

            var onBadge = CreateImageObj("OnlineIconBg", onlineImg.transform,
                BowlingGraphics.GetCircleSprite(new Color(0f, 0.14f, 0.22f, 0.28f), new Color(1f, 1f, 1f, 0.42f), 3, 72), Color.white, false);
            onBadge.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            onBadge.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            onBadge.rectTransform.pivot = new Vector2(0.5f, 1f);
            onBadge.rectTransform.anchoredPosition = new Vector2(0f, -12f);
            onBadge.rectTransform.sizeDelta = new Vector2(40f, 40f);
            var globeIc = CreateImageObj("GlobeIcon", onBadge.transform, BowlingGraphics.GetGlobeIcon(), Color.white, false);
            globeIc.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            globeIc.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            globeIc.rectTransform.sizeDelta = new Vector2(24f, 24f);

            var onTitle = CreateText("OnlineTitle", onlineImg.transform, "ONLINE", 20, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold, true);
            SetBottomStretch(onTitle.rectTransform, 28f, 26f, 6f, 6f);
            var onSub = CreateText("OnlineSub", onlineImg.transform, "1v1 FRIENDS", 10, BowlingGraphics.Hex("#d4fbff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            SetBottomStretch(onSub.rectTransform, 13f, 16f, 6f, 6f);

            // Row C: Wide Sleek Utility Cards (Ball Shop + Daily Gift)
            var utilRow = new GameObject("UtilityRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            utilRow.transform.SetParent(dock.transform, false);
            SetTopStretch(utilRow.GetComponent<RectTransform>(), 178f, 66f, 14f, 14f);
            var uHlg = utilRow.GetComponent<HorizontalLayoutGroup>();
            uHlg.spacing = 10f;
            uHlg.childControlWidth = true;
            uHlg.childControlHeight = true;
            uHlg.childForceExpandWidth = true;
            uHlg.childForceExpandHeight = true;

            CreateWideUtilityCard(utilRow.transform, "Ball Shop", "10 pro balls", 0, BowlingGraphics.Hex("#ffb830", 0.38f), BowlingGraphics.Hex("#ffd059"),
                () => OnNavigate?.Invoke(ScreenId.Shop), out _);

            var giftCard = CreateWideUtilityCard(utilRow.transform, "Daily Gift", "Claim +25", 2, BowlingGraphics.Hex("#2ee6ff", 0.38f), BowlingGraphics.Hex("#6eefff"),
                () => OnDailyGiftClicked?.Invoke(), out homeDailySubText);

            var badge = CreateImageObj("GiftBadge", giftCard.transform, BowlingGraphics.GetCircleSprite(BowlingGraphics.Hex("#ff4757"), Color.white, 3, 48), Color.white, false);
            badge.rectTransform.anchorMin = new Vector2(1f, 1f);
            badge.rectTransform.anchorMax = new Vector2(1f, 1f);
            badge.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            badge.rectTransform.anchoredPosition = new Vector2(-8f, -8f);
            badge.rectTransform.sizeDelta = new Vector2(20f, 20f);
            var badgeTxt = CreateText("BadgeTxt", badge.transform, "!", 12, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(badgeTxt.rectTransform);
            dailyBadgeObj = badge.gameObject;
        }

        /// <summary>Refreshes the dynamic Home info (mode pills, equipped ball pill, daily-gift badge).</summary>
        public void SetHomeInfo(SaveData save)
        {
            if (save == null || homeModeChipText == null) return;

            homeModeChipText.text = $"1v1 · {BowlingCatalog.DifficultyNames[save.botDifficulty].ToUpperInvariant()}";
            homeFramesChipText.text = $"{save.matchFrames} FRAMES";

            string ballName = "Classic";
            Color ballColor = BowlingGraphics.Hex("#d4172a");
            for (int i = 0; i < BowlingCatalog.Balls.Length; i++)
            {
                if (string.Equals(BowlingCatalog.Balls[i].HexColor, save.equippedBall, StringComparison.OrdinalIgnoreCase))
                {
                    ballName = BowlingCatalog.Balls[i].Name;
                    ballColor = BowlingCatalog.Balls[i].Color;
                    break;
                }
            }
            homeBallChipText.text = ballName;
            if (homeBallDot != null) homeBallDot.color = ballColor;

            bool canClaimGift = save.dailyGiftDate != DateTime.Now.ToString("yyyy-MM-dd");
            if (dailyBadgeObj != null)
                dailyBadgeObj.SetActive(canClaimGift);
            if (homeDailySubText != null)
                homeDailySubText.text = canClaimGift ? "Claim +25" : "Claimed";

            if (homeProfileRankText != null)
            {
                int lvl = BowlingProgressionManager.GetLevel(save.xp);
                string rank = BowlingProgressionManager.GetRankTitle(save.xp);
                homeProfileRankText.text = $"LV {lvl} · {rank}";
            }
            if (homeMissionBadgeObj != null)
                homeMissionBadgeObj.SetActive(BowlingProgressionManager.CountClaimableMissions(save) > 0);
        }

        private void CreatePowerZoneTick(Transform parent, float normY, string tag)
        {
            var tick = CreatePanel($"Tick_{tag}", parent, new Color(1f, 1f, 1f, 0.72f), false);
            var rt = tick.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, normY);
            rt.anchorMax = new Vector2(1f, normY);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(0f, 1.5f);
            rt.anchoredPosition = Vector2.zero;

            var lbl = CreateText($"Lbl_{tag}", parent, tag, 8, new Color(1f, 1f, 1f, 0.78f), TextAnchor.MiddleLeft, FontStyle.Bold, true);
            var lrt = lbl.rectTransform;
            lrt.anchorMin = new Vector2(1f, normY);
            lrt.anchorMax = new Vector2(1f, normY);
            lrt.pivot = new Vector2(0f, 0.5f);
            lrt.anchoredPosition = new Vector2(4f, 0f);
            lrt.sizeDelta = new Vector2(30f, 12f);
        }

        private Text CreateDockConfigPill(Transform parent, string label, Action onClick)
        {
            var pill = CreateImageObj($"ConfigPill_{label}", parent,
                BowlingGraphics.GetRoundedBorderSprite(14, 1, BowlingGraphics.Hex("#0e293d", 0.85f), BowlingGraphics.Hex("#44e2ff", 0.25f), 48), Color.white, true);
            pill.type = Image.Type.Sliced;
            var btn = pill.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });

            var txt = CreateText("PillTxt", pill.transform, label, 11, BowlingGraphics.Hex("#d2f5ff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(txt.rectTransform);
            return txt;
        }

        private Image CreateWideUtilityCard(Transform parent, string title, string subtitle, int iconKind, Color borderCol, Color subCol, Action onClick, out Text subTextOut)
        {
            var bg = CreateImageObj($"Card_{title}", parent,
                BowlingGraphics.GetRoundedBorderSprite(16, 2, BowlingGraphics.Hex("#0d2538", 0.90f), borderCol, 64), Color.white, true);
            bg.type = Image.Type.Sliced;
            var btn = bg.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });

            var icon = CreateImageObj("Icon", bg.transform, BowlingGraphics.GetHomeTileIcon(iconKind), Color.white, false);
            SetMiddleLeft(icon.rectTransform, 12f, 36f, 36f);

            var t1 = CreateText("Title", bg.transform, title, 14, Color.white, TextAnchor.UpperLeft, FontStyle.Bold);
            t1.rectTransform.anchorMin = new Vector2(0f, 1f);
            t1.rectTransform.anchorMax = new Vector2(1f, 1f);
            t1.rectTransform.pivot = new Vector2(0f, 1f);
            t1.rectTransform.offsetMin = new Vector2(56f, -34f);
            t1.rectTransform.offsetMax = new Vector2(-10f, -13f);

            var t2 = CreateText("Sub", bg.transform, subtitle, 11, subCol, TextAnchor.UpperLeft, FontStyle.Bold);
            t2.rectTransform.anchorMin = new Vector2(0f, 0f);
            t2.rectTransform.anchorMax = new Vector2(1f, 0f);
            t2.rectTransform.pivot = new Vector2(0f, 0f);
            t2.rectTransform.offsetMin = new Vector2(56f, 13f);
            t2.rectTransform.offsetMax = new Vector2(-10f, 30f);

            subTextOut = t2;
            return bg;
        }

        private void BuildShopScreen()
        {
            shopScreen = CreateScreenShell("ShopScreen", true);

            var title = CreateText("Title", shopScreen.transform, "Ball Shop", 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            SetTopStretch(title.rectTransform, 58f, 36f);

            shopGridContent = CreateScrollGrid("ShopScroll", shopScreen.transform, 108f, 84f, 3, new Vector2(120f, 108f), new Vector2(10f, 10f));

            var backBtn = CreateGhostButton("BackBtn", shopScreen.transform, "Back", 16, 44f, () => OnNavigate?.Invoke(ScreenId.Home));
            SetBottomStretch(backBtn.GetComponent<RectTransform>(), 24f, 44f, 22f, 22f);
        }

        private void BuildSettingsScreen()
        {
            settingsScreen = CreateScreenShell("SettingsScreen", false);

            var title = CreateText("Title", settingsScreen.transform, "Settings", 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            SetTopStretch(title.rectTransform, 58f, 36f);

            settingsGridContent = CreateScrollGrid("SettingsScroll", settingsScreen.transform, 112f, 150f, 2, new Vector2(186f, 68f), new Vector2(10f, 10f));

            var resetBtn = CreateGhostButton("ResetBtn", settingsScreen.transform, "Reset progress", 16, 44f, () =>
            {
                if (!resetArmed)
                {
                    resetArmed = true;
                    resetArmTimer = 3f;
                    resetBtnText.text = "Tap again to confirm";
                }
                else
                {
                    resetArmed = false;
                    resetBtnText.text = "Reset progress";
                    OnConfirmResetProgress?.Invoke();
                }
            });
            resetBtnText = resetBtn.GetComponentInChildren<Text>();
            SetBottomStretch(resetBtn.GetComponent<RectTransform>(), 86f, 44f, 22f, 22f);

            var backBtn = CreateGoldButton("BackBtn", settingsScreen.transform, "Back", 18, 50f, () => OnNavigate?.Invoke(ScreenId.Home));
            SetBottomStretch(backBtn.GetComponent<RectTransform>(), 24f, 50f, 22f, 22f);
        }

        private GameObject CreateScreenShell(string name, bool withCoinPill)
        {
            var bg = CreateImageObj(name, SafeWrap, BowlingGraphics.GetRadialOverlaySprite(
                BowlingGraphics.Hex("#11344a"), BowlingGraphics.Hex("#05111b"), 0.72f, false), Color.white, true);
            StretchFull(bg.rectTransform);

            if (withCoinPill)
                CreateCoinPill(bg.transform, false);

            bg.gameObject.SetActive(false);
            return bg.gameObject;
        }

        private void CreateCoinPill(Transform parent, bool inlineInBar)
        {
            var pill = CreateImageObj("CoinPill", parent, BowlingGraphics.GetRoundedRectSprite(16, 48), new Color(0f, 0f, 0f, 0.55f), false);
            pill.type = Image.Type.Sliced;
            if (inlineInBar)
                SetMiddleRight(pill.rectTransform, 0f, 94f, 32f);
            else
                SetTopRight(pill.rectTransform, 14f, 14f, 94f, 32f);

            var ic = CreateImageObj("CoinIcon", pill.transform, BowlingGraphics.GetCoinIcon(), Color.white, false);
            SetMiddleLeft(ic.rectTransform, 10f, 20f, 20f);

            var txt = CreateText("CoinVal", pill.transform, "0", 15, Color.white, TextAnchor.MiddleRight, FontStyle.Bold);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(34f, 0f);
            txt.rectTransform.offsetMax = new Vector2(-12f, 0f);
            coinTexts.Add(txt);
        }

        private Transform CreateScrollGrid(string name, Transform parent, float topPad, float bottomPad, int cols, Vector2 cellSize, Vector2 spacing)
        {
            var scrollObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(RectMask2D));
            scrollObj.transform.SetParent(parent, false);
            scrollObj.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);
            var sRt = scrollObj.GetComponent<RectTransform>();
            sRt.anchorMin = Vector2.zero;
            sRt.anchorMax = Vector2.one;
            sRt.offsetMin = new Vector2(22f, bottomPad);
            sRt.offsetMax = new Vector2(-22f, -topPad);

            var contentObj = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            contentObj.transform.SetParent(scrollObj.transform, false);
            var cRt = contentObj.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = Vector2.zero;

            var grid = contentObj.GetComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = cols;
            grid.cellSize = cellSize;
            grid.spacing = spacing;
            grid.childAlignment = TextAnchor.UpperCenter;

            var csf = contentObj.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var sr = scrollObj.GetComponent<ScrollRect>();
            sr.content = cRt;
            sr.viewport = sRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 28f;

            return contentObj.transform;
        }

        // ==================== MODAL SHEET & BANNER / TOAST ====================

        private void BuildModalSheet()
        {
            sheetRoot = CreatePanel("ModalSheet", SafeWrap, Color.clear, false);
            StretchFull(sheetRoot.GetComponent<RectTransform>());

            var backdrop = CreatePanel("Backdrop", sheetRoot.transform, new Color(0f, 0f, 0f, 0.68f), true);
            StretchFull(backdrop.GetComponent<RectTransform>());
            var dimBtn = backdrop.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() =>
            {
                if (sheetBackdropClosable)
                {
                    OnAnyButtonClick?.Invoke();
                    CloseSheet();
                }
            });

            var boxImg = CreateImageObj("ModalBox", sheetRoot.transform, BowlingGraphics.GetVerticalGradientSprite(
                BowlingGraphics.Hex("#112b3e"), BowlingGraphics.Hex("#071622"), 22, 64, 160), Color.white, true);
            boxImg.type = Image.Type.Sliced;
            var boxRt = boxImg.rectTransform;
            boxRt.anchorMin = new Vector2(0.5f, 0.5f);
            boxRt.anchorMax = new Vector2(0.5f, 0.5f);
            boxRt.pivot = new Vector2(0.5f, 0.5f);
            boxRt.sizeDelta = new Vector2(396f, 100f);

            var vlg = boxImg.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(18, 18, 18, 18);
            vlg.spacing = 10f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = boxImg.gameObject.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sheetBoxContent = boxImg.transform;
            sheetRoot.SetActive(false);
        }

        private void BuildBannerAndToast()
        {
            // Center Banner
            var bImg = CreateImageObj("ActionBanner", SafeWrap, BowlingGraphics.GetVerticalGradientSprite(
                new Color(30f / 255f, 20f / 255f, 10f / 255f, 0.84f),
                new Color(20f / 255f, 14f / 255f, 8f / 255f, 0.84f), 0, 16, 64), Color.white, false);
            bannerObj = bImg.gameObject;
            bannerRect = bImg.rectTransform;
            bannerGroup = bannerObj.AddComponent<CanvasGroup>();
            bannerGroup.blocksRaycasts = false;

            bannerRect.anchorMin = new Vector2(0f, 0.60f);
            bannerRect.anchorMax = new Vector2(1f, 0.60f);
            bannerRect.pivot = new Vector2(0.5f, 0.5f);
            bannerRect.anchoredPosition = Vector2.zero;
            bannerRect.sizeDelta = new Vector2(0f, 80f);

            var bVlg = bannerObj.AddComponent<VerticalLayoutGroup>();
            bVlg.padding = new RectOffset(12, 12, 12, 14);
            bVlg.spacing = 6f;
            bVlg.childAlignment = TextAnchor.MiddleCenter;
            bVlg.childControlWidth = true;
            bVlg.childControlHeight = true;
            bVlg.childForceExpandWidth = false;
            bVlg.childForceExpandHeight = false;

            var bCsf = bannerObj.AddComponent<ContentSizeFitter>();
            bCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            bannerContent = bannerObj.transform;
            bannerObj.SetActive(false);

            // Toast Notification
            var tImg = CreateImageObj("Toast", SafeWrap, BowlingGraphics.GetRoundedRectSprite(18, 48), new Color(0f, 0f, 0f, 0.78f), false);
            tImg.type = Image.Type.Sliced;
            toastObj = tImg.gameObject;
            toastGroup = toastObj.AddComponent<CanvasGroup>();
            toastGroup.blocksRaycasts = false;
            toastGroup.alpha = 0f;

            var tRt = tImg.rectTransform;
            tRt.anchorMin = new Vector2(0.5f, 1f);
            tRt.anchorMax = new Vector2(0.5f, 1f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0f, -176f);
            tRt.sizeDelta = new Vector2(240f, 36f);

            var tHlg = toastObj.AddComponent<HorizontalLayoutGroup>();
            tHlg.padding = new RectOffset(18, 18, 8, 8);
            tHlg.childAlignment = TextAnchor.MiddleCenter;
            tHlg.childControlWidth = true;
            tHlg.childControlHeight = true;
            var tCsf = toastObj.AddComponent<ContentSizeFitter>();
            tCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            tCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            toastText = CreateText("ToastTxt", toastObj.transform, "", 14, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            toastObj.SetActive(false);
        }

        // ==================== PUBLIC UPDATE METHODS ====================

        public void ShowScreen(ScreenId id)
        {
            CurrentScreen = id;

            // Gameplay HUD (machine header, scorecards, tabs, chat bar) is only visible during a match.
            // Menu screens (Home / Shop / Settings) must never show it through their transparent overlays.
            if (hudRoot != null)
                hudRoot.SetActive(id == ScreenId.None);

            homeScreen.SetActive(id == ScreenId.Home);
            shopScreen.SetActive(id == ScreenId.Shop);
            settingsScreen.SetActive(id == ScreenId.Settings);
            if (id != ScreenId.None && emojiPickerObj != null)
                emojiPickerObj.SetActive(false);
        }

        public void SetCoins(int coins)
        {
            string txt = coins.ToString();
            for (int i = 0; i < coinTexts.Count; i++)
                if (coinTexts[i] != null) coinTexts[i].text = txt;
        }

        public void SetPlayerName(string name, int level = 1)
        {
            string clean = string.IsNullOrWhiteSpace(name) ? "Sam" : name.Trim();
            string initial = clean.Substring(0, 1).ToUpperInvariant();
            if (playerNameHudText != null) playerNameHudText.text = clean;
            if (playerAvatarLetterText != null) playerAvatarLetterText.text = initial;
            if (playerLevelHudText != null) playerLevelHudText.text = $"LV {Mathf.Max(1, level)}";
            if (homeProfileNameText != null) homeProfileNameText.text = clean;
            if (homeProfileLetterText != null) homeProfileLetterText.text = initial;
        }

        public void SetOpponentName(string name, int level = 5, bool isOnlineMatch = false)
        {
            opponentName = string.IsNullOrWhiteSpace(name) ? "Opponent" : name.Trim();
            if (opponentAvatarText != null)
                opponentAvatarText.text = opponentName.Substring(0, 1).ToUpperInvariant();
            if (opponentNameHudText != null)
                opponentNameHudText.text = opponentName;
            if (opponentLevelHudText != null)
            {
                opponentLevelHudText.text = isOnlineMatch ? "ONLINE" : $"LV {Mathf.Max(1, level)}";
                opponentLevelHudText.color = isOnlineMatch ? BowlingGraphics.Hex("#4ef0ff") : BowlingGraphics.Hex("#ffd059");
            }
        }

        public void SetTurnBadge(bool isLocalTurn, string label = null)
        {
            turnBadgeText.text = string.IsNullOrEmpty(label)
                ? (isLocalTurn ? "YOUR TURN" : "OPPONENT'S TURN")
                : label.ToUpperInvariant();
            turnBadgeBg.color = isLocalTurn ? BowlingGraphics.Hex("#1f73d6") : BowlingGraphics.Hex("#8a33cc");
        }

        public void ShowRemoteEmoji(string senderName, int idx)
        {
            string label = (idx >= 0 && idx < ReactionLabels.Length) ? ReactionLabels[idx] : "!";
            ShowToast($"{senderName} sent {label}");
        }

        public void ResetScoreAnimations()
        {
            lastHudScore0 = -1;
            lastHudScore1 = -1;
            lastHudRolls0 = -1;
            lastHudRolls1 = -1;
            scorePulse0 = 0f;
            scorePulse1 = 0f;
            miniPulse0 = 0f;
            miniPulse1 = 0f;
        }

        public void UpdateBotHud(int p0Total, int p1Total, int currentFrame, int numFrames, int currentTurn,
            List<int>[] p0Frames, List<int>[] p1Frames, int?[] p0Totals, int?[] p1Totals)
        {
            int r0 = CountFrameEntries(p0Frames);
            int r1 = CountFrameEntries(p1Frames);

            if (lastHudScore0 >= 0 && p0Total != lastHudScore0) scorePulse0 = 1f;
            if (lastHudScore1 >= 0 && p1Total != lastHudScore1) scorePulse1 = 1f;
            if (lastHudRolls0 >= 0 && r0 != lastHudRolls0) miniPulse0 = 1f;
            if (lastHudRolls1 >= 0 && r1 != lastHudRolls1) miniPulse1 = 1f;

            lastHudScore0 = p0Total;
            lastHudScore1 = p1Total;
            lastHudRolls0 = r0;
            lastHudRolls1 = r1;

            playerScoreText.text = p0Total.ToString();
            botScoreText.text = p1Total.ToString();
            frameCounterText.text = $"FRAME {Mathf.Min(currentFrame, numFrames)}/{numFrames}";

            SetTurnBadge(currentTurn == 0);
            UpdateCompetitiveLeadPill(p0Total, p1Total, r0 + r1 > 0);

            RebuildMiniCards(miniLeftRoot, p0Frames, p0Totals, currentFrame, numFrames, currentTurn == 0, 38f, false);
            RebuildMiniCards(miniRightRoot, p1Frames, p1Totals, currentFrame, numFrames, currentTurn == 1, 38f, true);
        }

        private void UpdateCompetitiveLeadPill(int s0, int s1, bool hasRolls)
        {
            if (matchLeadText == null) return;
            if (!hasRolls || (s0 == 0 && s1 == 0))
            {
                matchLeadText.text = "1v1 MATCH";
                matchLeadText.color = BowlingGraphics.Hex("#c8f4ff");
            }
            else if (s0 == s1)
            {
                matchLeadText.text = $"TIED  ·  {s0} - {s1}";
                matchLeadText.color = BowlingGraphics.Hex("#ffe169");
            }
            else if (s0 > s1)
            {
                matchLeadText.text = $"YOU LEAD  +{s0 - s1}";
                matchLeadText.color = BowlingGraphics.Hex("#7ef59a");
            }
            else
            {
                string oppTag = opponentName.Length > 8 ? opponentName.Substring(0, 8).ToUpperInvariant() : opponentName.ToUpperInvariant();
                matchLeadText.text = $"{oppTag}  +{s1 - s0}";
                matchLeadText.color = BowlingGraphics.Hex("#ff8fa3");
            }
        }

        private static int CountFrameEntries(List<int>[] frames)
        {
            if (frames == null) return 0;
            int c = 0;
            for (int i = 0; i < frames.Length; i++)
                if (frames[i] != null) c += frames[i].Count;
            return c;
        }

        private static void TickPopScale(ref float t, RectTransform rt, float extraScale, float dt)
        {
            if (rt == null) return;
            if (t <= 0f)
            {
                if (rt.localScale != Vector3.one) rt.localScale = Vector3.one;
                return;
            }
            t = Mathf.Max(0f, t - dt * 3.2f);
            float bump = Mathf.Sin(t * Mathf.PI) * extraScale;
            float sc = 1f + bump;
            rt.localScale = new Vector3(sc, sc, 1f);
        }

        public void SetReadyHintVisible(bool visible)
        {
            if (readyHintObj != null && readyHintObj.activeSelf != visible)
                readyHintObj.SetActive(visible);
        }

        public void SetReplayOverlayVisible(bool visible)
        {
            if (replayOverlayObj != null && replayOverlayObj.activeSelf != visible)
                replayOverlayObj.SetActive(visible);
        }

        public void SetAimFeedback(bool visible, float power01, float hook)
        {
            powerBarObj.SetActive(visible);
            powerInfoObj.SetActive(visible);
            if (!visible) return;

            float p = Mathf.Clamp01(power01);
            float h = p * 166f;
            powerFillRect.offsetMax = new Vector2(-2f, 2f + h);

            string zone;
            Color zoneCol;
            if (p >= 0.75f && p <= 0.95f)
            {
                zone = "PERFECT";
                zoneCol = BowlingGraphics.Hex("#ffe169");
            }
            else if (p >= 0.45f)
            {
                zone = p > 0.95f ? "MAX" : "GOOD";
                zoneCol = p > 0.95f ? BowlingGraphics.Hex("#ff7b54") : BowlingGraphics.Hex("#7ef59a");
            }
            else
            {
                zone = "LOW";
                zoneCol = BowlingGraphics.Hex("#8cdbf0");
            }

            string spinSym = hook > 0.05f ? "HOOK >>" : hook < -0.05f ? "HOOK <<" : "STRAIGHT";
            powerInfoText.color = zoneCol;
            powerInfoText.text = $"{zone} {Mathf.RoundToInt(p * 100f)}%  ·  {spinSym}";
        }

        public void ShowToast(string message, float duration = 1.5f)
        {
            toastText.text = message;
            toastObj.SetActive(true);
            toastTimer = duration;
        }

        public void HideToast()
        {
            toastTimer = 0f;
            if (toastGroup != null) toastGroup.alpha = 0f;
            if (toastObj != null) toastObj.SetActive(false);
        }

        public void HideBanner()
        {
            if (bannerObj != null) bannerObj.SetActive(false);
        }

        public void ShowBanner(string avatarLabel, bool avatarIsBot, string headline, bool headlineGold, string subtitle = null,
            List<int>[] previewFrames = null, int?[] previewTotals = null, int currentFrame = 1, int numFrames = 10, bool highlightCurrent = false, float duration = 1.6f,
            string headlineHex = null, string qualityTag = null, string qualityHex = null, string coachingTip = null)
        {
            ClearChildren(bannerContent);

            if (!string.IsNullOrEmpty(avatarLabel))
            {
                var av = CreateImageObj("BannerAv", bannerContent,
                    BowlingGraphics.GetCircleSprite(
                        avatarIsBot ? BowlingGraphics.Hex("#1e1228") : BowlingGraphics.Hex("#0d2238"),
                        avatarIsBot ? BowlingGraphics.Hex("#ff6b8b") : BowlingGraphics.Hex("#38e8ff"), 4, 64), Color.white, false);
                AddLayoutElement(av.gameObject, 38f, 38f);
                int avSize = avatarLabel.Length <= 2 ? 15 : 11;
                var avTxt = CreateText("AvTxt", av.transform, avatarLabel, avSize, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                StretchFull(avTxt.rectTransform);
            }

            if (!string.IsNullOrEmpty(qualityTag))
            {
                Color qCol = !string.IsNullOrEmpty(qualityHex) ? BowlingGraphics.Hex(qualityHex) : BowlingGraphics.Hex("#4ef0ff");
                var pill = CreateImageObj("QualityTag", bannerContent,
                    BowlingGraphics.GetRoundedBorderSprite(11, 1, new Color(0f, 0f, 0f, 0.55f), qCol, 48), Color.white, false);
                pill.type = Image.Type.Sliced;
                AddLayoutElement(pill.gameObject, 224f, 22f);
                var qt = CreateText("QTxt", pill.transform, qualityTag, 11, qCol, TextAnchor.MiddleCenter, FontStyle.Bold);
                StretchFull(qt.rectTransform);
            }

            if (!string.IsNullOrEmpty(headline))
            {
                Color headColor = !string.IsNullOrEmpty(headlineHex)
                    ? BowlingGraphics.Hex(headlineHex)
                    : (headlineGold ? BowlingGraphics.Hex("#f2c20e") : Color.white);
                bool big = headlineGold || !string.IsNullOrEmpty(headlineHex);
                var h = CreateText("Headline", bannerContent, headline, big ? 24 : 19,
                    headColor, TextAnchor.MiddleCenter, FontStyle.Bold, true);
                AddLayoutElement(h.gameObject, 390f, big ? 30f : 25f);
            }

            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = CreateText("Subtitle", bannerContent, subtitle, 16, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold, true);
                AddLayoutElement(sub.gameObject, 390f, 22f);
            }

            if (!string.IsNullOrEmpty(coachingTip))
            {
                var tip = CreateText("CoachingTip", bannerContent, coachingTip, 12, BowlingGraphics.Hex("#aeeeff"), TextAnchor.MiddleCenter, FontStyle.Bold, true);
                AddLayoutElement(tip.gameObject, 390f, 18f);
            }

            if (previewFrames != null && previewTotals != null)
            {
                var miniRow = new GameObject("BannerMini", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                miniRow.transform.SetParent(bannerContent, false);
                AddLayoutElement(miniRow, 102f, 52f);
                var hlg = miniRow.GetComponent<HorizontalLayoutGroup>();
                hlg.spacing = 4f;
                hlg.childAlignment = TextAnchor.MiddleCenter;
                hlg.childControlWidth = false;
                hlg.childControlHeight = false;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;
                RebuildMiniCards(miniRow.transform, previewFrames, previewTotals, currentFrame, numFrames, highlightCurrent, 46f, avatarIsBot);
            }

            bannerObj.SetActive(true);
            bannerAnimT = 0f;
            bannerTimer = duration;
        }

        // ==================== REFRESH OVERLAY SCREENS ====================

        public void RenderShop(SaveData save)
        {
            SetCoins(save.coins);
            ClearChildren(shopGridContent);

            for (int i = 0; i < BowlingCatalog.Balls.Length; i++)
            {
                int idx = i;
                BallDefinition ball = BowlingCatalog.Balls[i];
                bool owned = save.ownedBalls.Contains(ball.HexColor);
                bool equipped = string.Equals(save.equippedBall, ball.HexColor, StringComparison.OrdinalIgnoreCase);

                Sprite cardSpr = BowlingGraphics.GetRoundedBorderSprite(
                    16, equipped ? 3 : 2,
                    new Color(1f, 1f, 1f, 0.08f),
                    equipped ? BowlingGraphics.Hex("#ffe56e") : new Color(1f, 1f, 1f, 0.16f), 64);

                var cardImg = CreateImageObj($"BallCard_{ball.Name}", shopGridContent, cardSpr, Color.white, true);
                cardImg.type = Image.Type.Sliced;
                var btn = cardImg.gameObject.AddComponent<Button>();
                btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); OnBallClicked?.Invoke(idx); });

                var ballIcon = CreateImageObj("BallSphere", cardImg.transform, BowlingGraphics.GetGlossyBallIconSprite(ball.Color), Color.white, false);
                ballIcon.rectTransform.anchorMin = new Vector2(0.5f, 1f);
                ballIcon.rectTransform.anchorMax = new Vector2(0.5f, 1f);
                ballIcon.rectTransform.pivot = new Vector2(0.5f, 1f);
                ballIcon.rectTransform.anchoredPosition = new Vector2(0f, -10f);
                ballIcon.rectTransform.sizeDelta = new Vector2(46f, 46f);

                var nameTxt = CreateText("Name", cardImg.transform, ball.Name, 13, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                SetTopStretch(nameTxt.rectTransform, 58f, 17f);

                if (owned)
                {
                    var stTxt = CreateText("Status", cardImg.transform, equipped ? $"Equipped · {ball.Personality}" : ball.Personality, 9,
                        equipped ? BowlingGraphics.Hex("#ffe56e") : BowlingGraphics.Hex("#8cdbf0"), TextAnchor.MiddleCenter, FontStyle.Bold);
                    SetTopStretch(stTxt.rectTransform, 78f, 22f, 4f, 4f);
                }
                else
                {
                    var priceRow = new GameObject("Price", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                    priceRow.transform.SetParent(cardImg.transform, false);
                    var prRt = priceRow.GetComponent<RectTransform>();
                    prRt.anchorMin = new Vector2(0.5f, 0f);
                    prRt.anchorMax = new Vector2(0.5f, 0f);
                    prRt.pivot = new Vector2(0.5f, 0f);
                    prRt.anchoredPosition = new Vector2(0f, 10f);
                    prRt.sizeDelta = new Vector2(72f, 18f);
                    var hlg = priceRow.GetComponent<HorizontalLayoutGroup>();
                    hlg.spacing = 4f;
                    hlg.childAlignment = TextAnchor.MiddleCenter;
                    hlg.childControlWidth = true;
                    hlg.childControlHeight = true;
                    hlg.childForceExpandWidth = false;
                    hlg.childForceExpandHeight = false;

                    var ci = CreateImageObj("C", priceRow.transform, BowlingGraphics.GetCoinIcon(), Color.white, false);
                    AddLayoutElement(ci.gameObject, 14f, 14f);
                    var pt = CreateText("P", priceRow.transform, ball.Price.ToString(), 12, BowlingGraphics.Hex("#ffe56e"), TextAnchor.MiddleLeft, FontStyle.Bold);
                    AddLayoutElement(pt.gameObject, 40f, 16f);
                }
            }
        }

        public void RenderSettings(SaveData save)
        {
            ClearChildren(settingsGridContent);

            AddSettingCard("Aim guide", save.guide ? "On" : "Off", save.guide, () => OnToggleSetting?.Invoke("guide"), useToggleAudio: true);
            AddSettingCard("Bumpers", save.bumper ? "On" : "Off", save.bumper, () => OnToggleSetting?.Invoke("bumper"), useToggleAudio: true);
            AddSettingCard("Sound FX", save.sound ? "On" : "Off", save.sound, () => OnToggleSetting?.Invoke("snd"), useToggleAudio: true);
            AddSettingCard("Music", !save.musicMuted ? "On" : "Off", !save.musicMuted, () => OnToggleSetting?.Invoke("music"), useToggleAudio: true);
            AddSettingCard("Ambience", !save.ambienceMuted ? "On" : "Off", !save.ambienceMuted, () => OnToggleSetting?.Invoke("amb"), useToggleAudio: true);
            AddSettingCard("Ball trails", !save.trailsDisabled ? "On" : "Off", !save.trailsDisabled, () => OnToggleSetting?.Invoke("trail"), useToggleAudio: true);
            AddSettingCard("Replays", !save.replaysDisabled ? "On" : "Off", !save.replaysDisabled, () => OnToggleSetting?.Invoke("replay"), useToggleAudio: true);
            AddSettingCard("Haptics", !save.hapticsMuted ? "On" : "Off", !save.hapticsMuted, () => OnToggleSetting?.Invoke("haptics"), useToggleAudio: true);
            AddSettingCard("Match length", $"{save.matchFrames} frames", false, () => OnCycleSetting?.Invoke("nf"));
            AddSettingCard("Opponent tier", BowlingCatalog.DifficultyNames[save.botDifficulty], false, () => OnCycleSetting?.Invoke("diff"));
            AddSettingCard("Graphics", BowlingCatalog.GraphicsNames[save.graphics], false, () => OnCycleSetting?.Invoke("gfx"));
        }

        private void AddSettingCard(string title, string sub, bool active, Action onClick, bool useToggleAudio = false)
        {
            Sprite spr = active
                ? BowlingGraphics.GetGradientButtonSprite(BowlingGraphics.Hex("#22d0e6"), BowlingGraphics.Hex("#0c82ad"), BowlingGraphics.Hex("#064c69"), 16, 96, 4)
                : BowlingGraphics.GetRoundedBorderSprite(16, 2, BowlingGraphics.Hex("#0d2538", 0.85f), BowlingGraphics.Hex("#38d8f0", 0.24f), 64);

            var img = CreateImageObj($"Set_{title}", settingsGridContent, spr, Color.white, true);
            img.type = Image.Type.Sliced;
            var btn = img.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                if (!useToggleAudio) OnAnyButtonClick?.Invoke();
                onClick?.Invoke();
            });

            var t1 = CreateText("T", img.transform, title, 14, Color.white, TextAnchor.UpperCenter, FontStyle.Bold);
            SetTopStretch(t1.rectTransform, 14f, 20f);
            var t2 = CreateText("S", img.transform, sub, 12, new Color(1f, 1f, 1f, 0.85f), TextAnchor.UpperCenter, FontStyle.Normal);
            SetTopStretch(t2.rectTransform, 36f, 18f);
        }

        // ==================== MODAL SHEETS ====================

        public void SetOnlineMatchBanner(bool visible, string headline = "", string detail = "", bool isError = false)
        {
            if (onlineNetBannerObj == null) return;
            onlineNetBannerObj.SetActive(visible);
            if (!visible) return;

            onlineNetBannerText.text = string.IsNullOrEmpty(detail) ? headline : $"{headline}\n{detail}";
            onlineNetBannerText.color = isError ? BowlingGraphics.Hex("#ff8b8b") : BowlingGraphics.Hex("#ffe169");
        }

        public void CloseSheet()
        {
            bool wasOnlineLobby = isOnlineLobbyOpen;
            isOnlineLobbyOpen = false;
            onlineStatusDot = null;
            onlineStatusText = null;
            onlineDetailText = null;
            onlineRoomBannerObj = null;
            onlineRoomCodeText = null;
            onlineLobbyControlsObj = null;
            onlineBackBtnText = null;
            sheetRoot.SetActive(false);
            if (wasOnlineLobby)
                OnOnlineCancel?.Invoke();
        }

        public void CloseSheetSilent()
        {
            isOnlineLobbyOpen = false;
            onlineStatusDot = null;
            onlineStatusText = null;
            onlineDetailText = null;
            onlineRoomBannerObj = null;
            onlineRoomCodeText = null;
            onlineLobbyControlsObj = null;
            onlineBackBtnText = null;
            sheetRoot.SetActive(false);
        }

        public void ShowOnlineLobbySheet(string playerName, string serverUrl, string statusMsg = "Create a room or enter an opponent's code", string roomCode = "")
        {
            OpenSheet("Play Online", false);
            isOnlineLobbyOpen = true;

            // Live Connection Status Card (color-coded indicator + status + actionable detail)
            var statusCard = CreateImageObj("OnlineStatusCard", sheetBoxContent,
                BowlingGraphics.GetRoundedBorderSprite(12, 1, BowlingGraphics.Hex("#071a29", 0.92f), BowlingGraphics.Hex("#38d8f0", 0.30f), 48), Color.white, false);
            statusCard.type = Image.Type.Sliced;
            AddLayoutElement(statusCard.gameObject, 356f, 52f);

            onlineStatusDot = CreateImageObj("StatusDot", statusCard.transform,
                BowlingGraphics.GetCircleSprite(Color.white, new Color(1f, 1f, 1f, 0.30f), 2, 24), BowlingGraphics.Hex("#4ef0ff"), false);
            SetTopLeft(onlineStatusDot.rectTransform, 12f, 11f, 10f, 10f);

            onlineStatusText = CreateText("OnlineStatus", statusCard.transform, statusMsg, 13, Color.white, TextAnchor.UpperLeft, FontStyle.Bold);
            onlineStatusText.rectTransform.anchorMin = new Vector2(0f, 1f);
            onlineStatusText.rectTransform.anchorMax = new Vector2(1f, 1f);
            onlineStatusText.rectTransform.pivot = new Vector2(0.5f, 1f);
            onlineStatusText.rectTransform.anchoredPosition = new Vector2(8f, -7f);
            onlineStatusText.rectTransform.sizeDelta = new Vector2(-34f, 18f);

            onlineDetailText = CreateText("OnlineDetail", statusCard.transform,
                BowlingMultiplayerConfig.IsProductionRelease ? "Secure WSS multiplayer" : "Use LAN IP on same Wi-Fi or production WSS",
                10, BowlingGraphics.Hex("#9bdcf0"), TextAnchor.UpperLeft, FontStyle.Normal);
            onlineDetailText.rectTransform.anchorMin = new Vector2(0f, 0f);
            onlineDetailText.rectTransform.anchorMax = new Vector2(1f, 0f);
            onlineDetailText.rectTransform.pivot = new Vector2(0.5f, 0f);
            onlineDetailText.rectTransform.anchoredPosition = new Vector2(0f, 5f);
            onlineDetailText.rectTransform.sizeDelta = new Vector2(-24f, 22f);

            // Big gold Room Code waiting panel (shown ONLY once server confirms created)
            var codePill = CreateImageObj("RoomCodePill", sheetBoxContent,
                BowlingGraphics.GetRoundedBorderSprite(16, 2, BowlingGraphics.Hex("#1a1406", 0.90f), BowlingGraphics.Hex("#ffe56e"), 48), Color.white, false);
            codePill.type = Image.Type.Sliced;
            AddLayoutElement(codePill.gameObject, 356f, 76f);
            onlineRoomCodeText = CreateText("RoomCodeTxt", codePill.transform, string.IsNullOrEmpty(roomCode) ? "" : $"ROOM CODE: {roomCode}", 24, BowlingGraphics.Hex("#ffe56e"), TextAnchor.UpperCenter, FontStyle.Bold);
            SetTopStretch(onlineRoomCodeText.rectTransform, 12f, 32f);
            var waitHint = CreateText("WaitHint", codePill.transform, "Waiting for opponent to join...", 12, new Color(1f, 1f, 1f, 0.85f), TextAnchor.LowerCenter, FontStyle.Normal);
            SetBottomStretch(waitHint.rectTransform, 10f, 20f);
            onlineRoomBannerObj = codePill.gameObject;
            onlineRoomBannerObj.SetActive(!string.IsNullOrEmpty(roomCode));

            // Lobby controls container (hidden cleanly while waiting for opponent)
            var controls = new GameObject("OnlineControls", typeof(RectTransform), typeof(VerticalLayoutGroup));
            controls.transform.SetParent(sheetBoxContent, false);
            var cVlg = controls.GetComponent<VerticalLayoutGroup>();
            cVlg.spacing = 10f;
            cVlg.childAlignment = TextAnchor.UpperCenter;
            cVlg.childControlWidth = true;
            cVlg.childControlHeight = true;
            cVlg.childForceExpandWidth = true;
            cVlg.childForceExpandHeight = false;
            var cCsf = controls.AddComponent<ContentSizeFitter>();
            cCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            onlineLobbyControlsObj = controls;

            // Player Name (clearly labeled)
            var nameLbl = CreateText("NameLbl", controls.transform, "PLAYER NAME", 10, BowlingGraphics.Hex("#8cdbf0"), TextAnchor.MiddleLeft, FontStyle.Bold);
            AddLayoutElement(nameLbl.gameObject, 356f, 14f);

            InputField nameField = CreateStyledInputField(controls.transform, "Your name", playerName, 16);
            AddLayoutElement(nameField.gameObject, 356f, 40f);

            // Hidden-by-default server URL field (initialized from valid config so players never overwrite it accidentally)
            string currentUrl = string.IsNullOrWhiteSpace(serverUrl) ? BowlingMultiplayerConfig.GetDefaultUrl() : serverUrl.Trim();
            InputField urlField = null;
            Text serverSummaryTxt = null;
            GameObject serverDrawer = null;

            // Create Room (Gold Primary CTA)
            Button createBtn = CreateGoldButton("Btn_CreateRoom", controls.transform, "Create Room", 18, 46f, () =>
            {
                OnOnlineCreate?.Invoke(nameField.text, urlField != null ? urlField.text : currentUrl);
            });
            AddLayoutElement(createBtn.gameObject, 356f, 46f);

            // Join Existing Room (clearly labeled)
            var joinLbl = CreateText("JoinLbl", controls.transform, "JOIN WITH 4-LETTER ROOM CODE", 10, BowlingGraphics.Hex("#8cdbf0"), TextAnchor.MiddleLeft, FontStyle.Bold);
            AddLayoutElement(joinLbl.gameObject, 356f, 14f);

            var joinRow = new GameObject("JoinRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            joinRow.transform.SetParent(controls.transform, false);
            AddLayoutElement(joinRow, 356f, 44f);
            var jHlg = joinRow.GetComponent<HorizontalLayoutGroup>();
            jHlg.spacing = 10f;
            jHlg.childControlWidth = true;
            jHlg.childControlHeight = true;
            jHlg.childForceExpandWidth = false;
            jHlg.childForceExpandHeight = true;

            InputField codeField = CreateStyledInputField(joinRow.transform, "CODE", "", 4);
            var codeLe = codeField.gameObject.AddComponent<LayoutElement>();
            codeLe.flexibleWidth = 1f;
            codeField.textComponent.alignment = TextAnchor.MiddleCenter;
            codeField.textComponent.fontStyle = FontStyle.Bold;
            ((Text)codeField.placeholder).alignment = TextAnchor.MiddleCenter;

            Button joinBtn = CreateBlueButton("Btn_JoinRoom", joinRow.transform, "Join", 17, 44f, () =>
            {
                OnOnlineJoin?.Invoke(codeField.text, nameField.text, urlField != null ? urlField.text : currentUrl);
            });
            AddLayoutElement(joinBtn.gameObject, 128f, 44f);

            // Compact Server Bar (read-only endpoint summary + Test + collapsible Server Config toggle)
            var srvBar = new GameObject("ServerSummaryBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            srvBar.transform.SetParent(controls.transform, false);
            AddLayoutElement(srvBar, 356f, 32f);
            var sHlg = srvBar.GetComponent<HorizontalLayoutGroup>();
            sHlg.spacing = 6f;
            sHlg.childControlWidth = true;
            sHlg.childControlHeight = true;
            sHlg.childForceExpandWidth = false;
            sHlg.childForceExpandHeight = true;

            var srvBadge = CreateImageObj("SrvBadge", srvBar.transform,
                BowlingGraphics.GetRoundedBorderSprite(10, 1, BowlingGraphics.Hex("#071a29", 0.85f), BowlingGraphics.Hex("#38d8f0", 0.22f), 48), Color.white, false);
            srvBadge.type = Image.Type.Sliced;
            var sbLe = srvBadge.gameObject.AddComponent<LayoutElement>();
            sbLe.flexibleWidth = 1f;
            serverSummaryTxt = CreateText("SrvSumTxt", srvBadge.transform, FormatShortServerLabel(currentUrl), 10, BowlingGraphics.Hex("#9bdcf0"), TextAnchor.MiddleLeft, FontStyle.Normal);
            serverSummaryTxt.rectTransform.anchorMin = Vector2.zero;
            serverSummaryTxt.rectTransform.anchorMax = Vector2.one;
            serverSummaryTxt.rectTransform.offsetMin = new Vector2(10f, 0f);
            serverSummaryTxt.rectTransform.offsetMax = new Vector2(-8f, 0f);

            Button testBtn = CreateGhostButton("Btn_TestSrv", srvBar.transform, "Test", 11, 32f, () =>
            {
                OnOnlineTestServer?.Invoke(urlField != null ? urlField.text : currentUrl);
            });
            AddLayoutElement(testBtn.gameObject, 58f, 32f);

            Text editBtnTxt = null;
            Button editSrvBtn = CreateGhostButton("Btn_EditSrv", srvBar.transform, "Server", 11, 32f, () =>
            {
                if (serverDrawer != null)
                {
                    bool next = !serverDrawer.activeSelf;
                    serverDrawer.SetActive(next);
                    if (editBtnTxt != null) editBtnTxt.text = next ? "Hide" : "Server";
                }
            });
            AddLayoutElement(editSrvBtn.gameObject, 66f, 32f);
            editBtnTxt = editSrvBtn.GetComponentInChildren<Text>();

            // Collapsible Advanced Server Config Drawer (collapsed by default so normal players never touch it)
            serverDrawer = new GameObject("ServerConfigDrawer", typeof(RectTransform), typeof(VerticalLayoutGroup));
            serverDrawer.transform.SetParent(controls.transform, false);
            var dVlg = serverDrawer.GetComponent<VerticalLayoutGroup>();
            dVlg.spacing = 6f;
            dVlg.childControlWidth = true;
            dVlg.childControlHeight = true;
            dVlg.childForceExpandWidth = true;
            dVlg.childForceExpandHeight = false;
            var dCsf = serverDrawer.AddComponent<ContentSizeFitter>();
            dCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var srvLbl = CreateText("SrvLbl", serverDrawer.transform, "SERVER WEBSOCKET URL (ADVANCED)", 10, BowlingGraphics.Hex("#ffd059"), TextAnchor.MiddleLeft, FontStyle.Bold);
            AddLayoutElement(srvLbl.gameObject, 356f, 14f);

            urlField = CreateStyledInputField(serverDrawer.transform, "ws://192.168.x.x:8080/ws or wss://...", currentUrl, 120);
            AddLayoutElement(urlField.gameObject, 356f, 38f);
            urlField.onValueChanged.AddListener(v =>
            {
                currentUrl = v;
                if (serverSummaryTxt != null) serverSummaryTxt.text = FormatShortServerLabel(v);
            });

            if (!BowlingMultiplayerConfig.IsProductionRelease)
            {
                var envRow = new GameObject("EnvRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                envRow.transform.SetParent(serverDrawer.transform, false);
                AddLayoutElement(envRow, 356f, 30f);
                var eHlg = envRow.GetComponent<HorizontalLayoutGroup>();
                eHlg.spacing = 8f;
                eHlg.childControlWidth = true;
                eHlg.childControlHeight = true;
                eHlg.childForceExpandWidth = true;
                eHlg.childForceExpandHeight = true;

                CreateGhostButton("Btn_EnvLan", envRow.transform, "LAN Server", 11, 30f, () =>
                {
                    string lan = BowlingMultiplayerConfig.GetLanUrl();
                    if (!string.IsNullOrEmpty(lan)) urlField.text = lan;
                });
                CreateGhostButton("Btn_EnvProd", envRow.transform, "WSS Prod", 11, 30f, () =>
                {
                    string prod = BowlingMultiplayerConfig.GetProductionUrl();
                    if (!string.IsNullOrEmpty(prod)) urlField.text = prod;
                });
            }
            serverDrawer.SetActive(false);

            // Cancel / Back
            Button backBtn = CreateGhostButton("Btn_OnlineBack", sheetBoxContent, "Back", 16, 42f, () => CloseSheet());
            AddLayoutElement(backBtn.gameObject, 356f, 42f);
            onlineBackBtnText = backBtn.GetComponentInChildren<Text>();
        }

        public void UpdateOnlineLobbyState(OnlineConnectionState state, string statusMsg, string detail = "", string roomCode = null)
        {
            if (!isOnlineLobbyOpen) return;

            if (onlineStatusText != null && !string.IsNullOrEmpty(statusMsg))
                onlineStatusText.text = statusMsg;
            if (onlineDetailText != null && detail != null)
                onlineDetailText.text = detail;

            if (onlineStatusDot != null)
            {
                Color dotCol = state switch
                {
                    OnlineConnectionState.Connected => BowlingGraphics.Hex("#54f08c"),
                    OnlineConnectionState.OpponentJoined => BowlingGraphics.Hex("#54f08c"),
                    OnlineConnectionState.InMatch => BowlingGraphics.Hex("#54f08c"),
                    OnlineConnectionState.WaitingForOpponent => BowlingGraphics.Hex("#ffe169"),
                    OnlineConnectionState.Connecting => BowlingGraphics.Hex("#4ef0ff"),
                    OnlineConnectionState.CreatingRoom => BowlingGraphics.Hex("#4ef0ff"),
                    OnlineConnectionState.JoiningRoom => BowlingGraphics.Hex("#4ef0ff"),
                    OnlineConnectionState.Reconnecting => BowlingGraphics.Hex("#ff9f43"),
                    OnlineConnectionState.ConnectionFailed => BowlingGraphics.Hex("#ff5a5a"),
                    _ => BowlingGraphics.Hex("#8ca8ba")
                };
                onlineStatusDot.color = dotCol;
            }

            bool waiting = state == OnlineConnectionState.WaitingForOpponent || state == OnlineConnectionState.OpponentJoined;
            if (onlineLobbyControlsObj != null)
                onlineLobbyControlsObj.SetActive(!waiting);
            if (onlineBackBtnText != null)
                onlineBackBtnText.text = waiting ? "Cancel Room" : "Back";

            if (onlineRoomBannerObj != null && onlineRoomCodeText != null)
            {
                if (roomCode != null)
                {
                    bool hasCode = !string.IsNullOrEmpty(roomCode);
                    onlineRoomBannerObj.SetActive(hasCode);
                    if (hasCode) onlineRoomCodeText.text = $"ROOM CODE: {roomCode}";
                }
                else if (state == OnlineConnectionState.ConnectionFailed || state == OnlineConnectionState.Disconnected)
                {
                    onlineRoomBannerObj.SetActive(false);
                }
            }
        }

        private static string FormatShortServerLabel(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "Server: not set";
            if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri u) && !string.IsNullOrEmpty(u.Host))
            {
                string tag = u.Scheme == "wss" ? "WSS" : "LAN";
                string hostPort = u.IsDefaultPort ? u.Host : $"{u.Host}:{u.Port}";
                return $"{tag} · {hostPort}";
            }
            string s = url.Trim();
            return "Server: " + (s.Length > 24 ? s.Substring(0, 24) + "..." : s);
        }

        public void ShowPauseSheet(bool isOnline = false)
        {
            OpenSheet("Paused", true);
            AddSheetButton("Resume", true, () => { CloseSheetSilent(); OnResumeClicked?.Invoke(); });
            if (!isOnline)
                AddSheetButton("Restart", false, () => { CloseSheetSilent(); OnRestartClicked?.Invoke(); });
            AddSheetButton(isOnline ? "Leave match" : "Back to home", false, () => { CloseSheetSilent(); OnQuitToMenuClicked?.Invoke(); });
        }

        public void ShowScoreSheet(List<int>[] p0Frames, List<int>[] p1Frames, int?[] p0Totals, int?[] p1Totals, int p0Sum, int p1Sum, int numFrames)
        {
            OpenSheet("Score", true);
            BuildFullScoreTable(sheetBoxContent, p0Frames, p1Frames, p0Totals, p1Totals, p0Sum, p1Sum, numFrames);
            AddSheetButton("Continue", true, () => CloseSheet());
        }

        public void ShowItemsSheet(bool guideOn, bool bumperOn)
        {
            OpenSheet("Items", true);

            var gridObj = new GameObject("ItemsGrid", typeof(RectTransform), typeof(GridLayoutGroup));
            gridObj.transform.SetParent(sheetBoxContent, false);
            AddLayoutElement(gridObj, 360f, 146f);
            var grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            grid.cellSize = new Vector2(174f, 68f);
            grid.spacing = new Vector2(10f, 10f);
            grid.childAlignment = TextAnchor.MiddleCenter;

            AddItemCard(gridObj.transform, "Guide line", guideOn ? "On" : "Tap to use", guideOn, () => OnToggleItemInSheet?.Invoke("guide"), useToggleAudio: true);
            AddItemCard(gridObj.transform, "Bumpers", bumperOn ? "On" : "Tap to use", bumperOn, () => OnToggleItemInSheet?.Invoke("bumper"), useToggleAudio: true);
            AddItemCard(gridObj.transform, "Curve boost", "Coming soon", false, () => OnToggleItemInSheet?.Invoke("soon"), useToggleAudio: true);
            AddItemCard(gridObj.transform, "Second chance", "Coming soon", false, () => OnToggleItemInSheet?.Invoke("soon"), useToggleAudio: true);

            AddSheetButton("Done", true, () => CloseSheet());
        }

        public void ShowBotMatchEndSheet(int p0Sum, int p1Sum, int stars, int coinsEarned,
            List<int>[] p0Frames, List<int>[] p1Frames, int?[] p0Totals, int?[] p1Totals, int numFrames, bool isOnline = false,
            bool isNewPersonalBest = false, int personalBest = 0)
        {
            string title = p0Sum > p1Sum ? "You win!" : p0Sum < p1Sum ? $"{opponentName} wins" : "It's a tie";
            OpenSheet(title, false);
            AddStarsRow(sheetBoxContent, stars, 36f);
            if (isNewPersonalBest)
            {
                var pbTxt = CreateText("NewPB", sheetBoxContent, $"NEW PERSONAL BEST: {p0Sum}!", 14, BowlingGraphics.Hex("#4ef0ff"), TextAnchor.MiddleCenter, FontStyle.Bold);
                AddLayoutElement(pbTxt.gameObject, 356f, 22f);
            }
            else if (personalBest > 0)
            {
                var pbTxt = CreateText("BestInfo", sheetBoxContent, $"Best ({numFrames}f): {personalBest}", 12, new Color(1f, 1f, 1f, 0.72f), TextAnchor.MiddleCenter, FontStyle.Normal);
                AddLayoutElement(pbTxt.gameObject, 356f, 18f);
            }
            AddRewardRow(sheetBoxContent, $"+{coinsEarned}", true);
            BuildFullScoreTable(sheetBoxContent, p0Frames, p1Frames, p0Totals, p1Totals, p0Sum, p1Sum, numFrames);
            if (!isOnline)
                AddSheetButton("Play again", true, () => { CloseSheetSilent(); OnRestartClicked?.Invoke(); });
            AddSheetButton("Back to home", isOnline, () => { CloseSheetSilent(); OnQuitToMenuClicked?.Invoke(); });
        }

        public void ShowProfileAndMissionsSheet(SaveData save)
        {
            int lvl = BowlingProgressionManager.GetLevel(save.xp);
            string rank = BowlingProgressionManager.GetRankTitle(save.xp);
            OpenSheet($"{save.playerName} · LV {lvl}", true);

            var rankTxt = CreateText("ProfileRank", sheetBoxContent, $"{rank}  ·  {save.xp} XP", 13, BowlingGraphics.Hex("#58f2ff"), TextAnchor.MiddleCenter, FontStyle.Bold);
            AddLayoutElement(rankTxt.gameObject, 356f, 20f);

            // Personal Best & Lifetime Career Summary Card
            var statsBox = CreateImageObj("CareerStats", sheetBoxContent,
                BowlingGraphics.GetRoundedBorderSprite(14, 1, BowlingGraphics.Hex("#081d2c", 0.90f), BowlingGraphics.Hex("#38d8f0", 0.28f), 48), Color.white, false);
            statsBox.type = Image.Type.Sliced;
            AddLayoutElement(statsBox.gameObject, 356f, 54f);
            var stTxt = CreateText("StatsTxt", statsBox.transform,
                $"Best 10F: {save.personalBest10}   ·   Best 5F: {save.personalBest5}   ·   Streak: {save.bestStreak}\n" +
                $"Strikes: {save.totalStrikes}   ·   Spares: {save.totalSpares}   ·   Wins: {save.gamesWon}/{save.gamesPlayed}",
                11, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(stTxt.rectTransform);

            // Daily Missions Section
            var dmHead = CreateText("DailyHead", sheetBoxContent, "DAILY MISSIONS", 13, BowlingGraphics.Hex("#ffe169"), TextAnchor.MiddleLeft, FontStyle.Bold);
            AddLayoutElement(dmHead.gameObject, 356f, 20f);

            DailyMissionView[] missions = BowlingProgressionManager.GetDailyMissions(save);
            for (int i = 0; i < missions.Length; i++)
            {
                DailyMissionView m = missions[i];
                int mIdx = m.Index;
                var row = CreateImageObj($"Mission_{i}", sheetBoxContent,
                    BowlingGraphics.GetRoundedBorderSprite(12, 1, BowlingGraphics.Hex("#0c2436", 0.92f),
                        m.Completed && !m.Claimed ? BowlingGraphics.Hex("#ffe169", 0.85f) : BowlingGraphics.Hex("#38d8f0", 0.24f), 48), Color.white, false);
                row.type = Image.Type.Sliced;
                AddLayoutElement(row.gameObject, 356f, 44f);

                var mTitle = CreateText("MTitle", row.transform, $"{m.Title}  ({m.Progress}/{m.Target})", 12, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
                mTitle.rectTransform.anchorMin = Vector2.zero;
                mTitle.rectTransform.anchorMax = Vector2.one;
                mTitle.rectTransform.offsetMin = new Vector2(12f, 0f);
                mTitle.rectTransform.offsetMax = new Vector2(-92f, 0f);

                if (m.Claimed)
                {
                    var doneTxt = CreateText("Done", row.transform, "CLAIMED", 10, BowlingGraphics.Hex("#7ef59a"), TextAnchor.MiddleRight, FontStyle.Bold);
                    doneTxt.rectTransform.anchorMin = Vector2.zero;
                    doneTxt.rectTransform.anchorMax = Vector2.one;
                    doneTxt.rectTransform.offsetMin = Vector2.zero;
                    doneTxt.rectTransform.offsetMax = new Vector2(-12f, 0f);
                }
                else if (m.Completed)
                {
                    Button claimBtn = CreateGoldButton($"Claim_{i}", row.transform, $"+{m.CoinReward}", 12, 30f, () => OnClaimMissionClicked?.Invoke(mIdx));
                    SetMiddleRight(claimBtn.GetComponent<RectTransform>(), 8f, 74f, 30f);
                }
                else
                {
                    var rewTxt = CreateText("Rew", row.transform, $"+{m.CoinReward}c", 11, BowlingGraphics.Hex("#ffe169"), TextAnchor.MiddleRight, FontStyle.Bold);
                    rewTxt.rectTransform.anchorMin = Vector2.zero;
                    rewTxt.rectTransform.anchorMax = Vector2.one;
                    rewTxt.rectTransform.offsetMin = Vector2.zero;
                    rewTxt.rectTransform.offsetMax = new Vector2(-12f, 0f);
                }
            }

            // Achievements Counter Summary
            int achUnlocked = 0;
            for (int i = 0; i < BowlingProgressionManager.Achievements.Length; i++)
                if ((save.achievementsMask & BowlingProgressionManager.Achievements[i].bit) != 0) achUnlocked++;
            var achTxt = CreateText("AchSum", sheetBoxContent,
                $"Achievements unlocked: {achUnlocked}/{BowlingProgressionManager.Achievements.Length}  (Clean Games: {save.cleanGames})",
                11, BowlingGraphics.Hex("#a9e3f5"), TextAnchor.MiddleCenter, FontStyle.Bold);
            AddLayoutElement(achTxt.gameObject, 356f, 20f);

            AddSheetButton("Close", true, () => CloseSheet());
        }

        private InputField AddSheetInputField(string placeholder, string initialValue, int maxChars)
        {
            InputField field = CreateStyledInputField(sheetBoxContent, placeholder, initialValue, maxChars);
            AddLayoutElement(field.gameObject, 356f, 42f);
            return field;
        }

        private InputField CreateStyledInputField(Transform parent, string placeholder, string initialValue, int maxChars)
        {
            var img = CreateImageObj($"Input_{placeholder}", parent,
                BowlingGraphics.GetRoundedBorderSprite(12, 2, new Color(0f, 0f, 0f, 0.38f), new Color(1f, 1f, 1f, 0.22f), 48), Color.white, true);
            img.type = Image.Type.Sliced;

            var ph = CreateText("Placeholder", img.transform, placeholder, 14, new Color(1f, 1f, 1f, 0.45f), TextAnchor.MiddleLeft, FontStyle.Normal);
            ph.rectTransform.anchorMin = Vector2.zero;
            ph.rectTransform.anchorMax = Vector2.one;
            ph.rectTransform.offsetMin = new Vector2(12f, 4f);
            ph.rectTransform.offsetMax = new Vector2(-12f, -4f);

            var txt = CreateText("Text", img.transform, "", 14, Color.white, TextAnchor.MiddleLeft, FontStyle.Normal);
            txt.supportRichText = false;
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(12f, 4f);
            txt.rectTransform.offsetMax = new Vector2(-12f, -4f);

            var field = img.gameObject.AddComponent<InputField>();
            field.textComponent = txt;
            field.placeholder = ph;
            field.lineType = InputField.LineType.SingleLine;
            field.characterLimit = maxChars;
            field.text = initialValue ?? "";
            return field;
        }

        private Button CreateBlueButton(string name, Transform parent, string label, int fontSize, float height, Action onClick)
        {
            Sprite spr = BowlingGraphics.GetGradientButtonSprite(
                BowlingGraphics.Hex("#22d0e6"), BowlingGraphics.Hex("#0c82ad"), BowlingGraphics.Hex("#064c69"), 16, 96, 5);
            var img = CreateImageObj(name, parent, spr, Color.white, true);
            img.type = Image.Type.Sliced;
            img.rectTransform.sizeDelta = new Vector2(0f, height);

            var btn = img.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });

            var txt = CreateText("Label", img.transform, label, fontSize, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(0f, 3f);
            txt.rectTransform.offsetMax = Vector2.zero;
            return btn;
        }

        private void OpenSheet(string title, bool backdropClosable)
        {
            sheetBackdropClosable = backdropClosable;
            ClearChildren(sheetBoxContent);
            var h = CreateText("SheetTitle", sheetBoxContent, title, 22, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            AddLayoutElement(h.gameObject, 356f, 30f);
            sheetRoot.SetActive(true);
        }

        private void AddItemCard(Transform parent, string title, string sub, bool active, Action onClick, bool useToggleAudio = false)
        {
            Sprite spr = active
                ? BowlingGraphics.GetGradientButtonSprite(BowlingGraphics.Hex("#22d0e6"), BowlingGraphics.Hex("#0c82ad"), BowlingGraphics.Hex("#064c69"), 16, 96, 4)
                : BowlingGraphics.GetRoundedBorderSprite(16, 2, BowlingGraphics.Hex("#0d2538", 0.85f), BowlingGraphics.Hex("#38d8f0", 0.24f), 64);

            var img = CreateImageObj($"Item_{title}", parent, spr, Color.white, true);
            img.type = Image.Type.Sliced;
            var btn = img.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                if (!useToggleAudio) OnAnyButtonClick?.Invoke();
                onClick?.Invoke();
            });

            var t1 = CreateText("T", img.transform, title, 14, Color.white, TextAnchor.UpperCenter, FontStyle.Bold);
            SetTopStretch(t1.rectTransform, 14f, 20f);
            var t2 = CreateText("S", img.transform, sub, 12, new Color(1f, 1f, 1f, 0.85f), TextAnchor.UpperCenter, FontStyle.Normal);
            SetTopStretch(t2.rectTransform, 36f, 18f);
        }

        private void AddSheetButton(string label, bool primaryGold, Action onClick)
        {
            Button b = primaryGold
                ? CreateGoldButton($"Btn_{label}", sheetBoxContent, label, 18, 50f, onClick)
                : CreateGhostButton($"Btn_{label}", sheetBoxContent, label, 16, 44f, onClick);
            AddLayoutElement(b.gameObject, 356f, primaryGold ? 50f : 44f);
        }

        private void AddStarsRow(Transform parent, int count, float size)
        {
            var row = new GameObject("StarsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(parent, false);
            AddLayoutElement(row, 180f, size + 4f);
            var hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            for (int i = 0; i < count; i++)
            {
                var st = CreateImageObj($"Star_{i}", row.transform, BowlingGraphics.GetStarIcon(true), Color.white, false);
                AddLayoutElement(st.gameObject, size, size);
            }
        }

        private void AddRewardRow(Transform parent, string text, bool showCoinIcon)
        {
            var row = new GameObject("RewardRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(parent, false);
            AddLayoutElement(row, 340f, 24f);
            var hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            var txt = CreateText("RewardTxt", row.transform, text, 15, BowlingGraphics.Hex("#ffe56e"), TextAnchor.MiddleCenter, FontStyle.Bold);
            AddLayoutElement(txt.gameObject, -1f, 22f);

            if (showCoinIcon)
            {
                var ci = CreateImageObj("Coin", row.transform, BowlingGraphics.GetCoinIcon(), Color.white, false);
                AddLayoutElement(ci.gameObject, 18f, 18f);
            }
        }

        private void BuildFullScoreTable(Transform parent, List<int>[] p0Frames, List<int>[] p1Frames,
            int?[] p0Totals, int?[] p1Totals, int p0Sum, int p1Sum, int numFrames)
        {
            var tbl = new GameObject("ScoreTable", typeof(RectTransform), typeof(VerticalLayoutGroup));
            tbl.transform.SetParent(parent, false);
            AddLayoutElement(tbl, 358f, 108f);
            var vlg = tbl.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 1f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            int fontSize = numFrames > 5 ? 9 : 12;

            // Header Row
            var hdr = CreateTableRow("HeaderRow", tbl.transform, 24f);
            AddTableCell(hdr, "", 52f, BowlingGraphics.Hex("#f2c20e"), BowlingGraphics.Hex("#222222"), fontSize, FontStyle.Bold);
            for (int i = 0; i < numFrames; i++)
                AddTableCell(hdr, (i + 1).ToString(), 0f, BowlingGraphics.Hex("#f2c20e"), BowlingGraphics.Hex("#222222"), fontSize, FontStyle.Bold, true);
            AddTableCell(hdr, "Tot", 32f, BowlingGraphics.Hex("#f2c20e"), BowlingGraphics.Hex("#222222"), fontSize, FontStyle.Bold);

            // Player Row
            string meLabel = playerNameHudText != null && !string.IsNullOrEmpty(playerNameHudText.text)
                ? (playerNameHudText.text.Length > 8 ? playerNameHudText.text.Substring(0, 8) : playerNameHudText.text)
                : "You";
            AddScorePlayerRow(tbl.transform, meLabel, p0Frames, p0Totals, p0Sum, numFrames, fontSize, false);
            // Opponent Row
            string oppShort = opponentName.Length > 8 ? opponentName.Substring(0, 8) : opponentName;
            AddScorePlayerRow(tbl.transform, oppShort, p1Frames, p1Totals, p1Sum, numFrames, fontSize, true);
        }

        private void AddScorePlayerRow(Transform tblParent, string playerName, List<int>[] frames, int?[] totals, int sum, int numFrames, int fontSize, bool isOpponent)
        {
            var row = CreateTableRow($"Row_{playerName}", tblParent, 40f);
            Color cellBg = new Color(1f, 1f, 1f, 0.08f);
            Color nameBg = isOpponent ? BowlingGraphics.Hex("#8a33cc", 0.24f) : BowlingGraphics.Hex("#1f73d6", 0.24f);

            AddTableCell(row, playerName, 52f, nameBg, Color.white, Mathf.Min(fontSize, 10), FontStyle.Bold);
            for (int i = 0; i < numFrames; i++)
            {
                BowlingScorer.GetFrameSymbols(frames[i], totals[i], out string a, out string b, out string tot, out string c);
                string topLine = string.IsNullOrEmpty(c) ? $"{a} {b}".Trim() : $"{a} {b} {c}".Trim();
                string content = string.IsNullOrEmpty(tot) ? topLine : $"{topLine}\n{tot}";
                AddTableCell(row, content, 0f, cellBg, Color.white, fontSize, FontStyle.Bold, true);
            }
            AddTableCell(row, sum.ToString(), 32f, new Color(1f, 1f, 1f, 0.14f), BowlingGraphics.Hex("#ffe56e"), fontSize + 1, FontStyle.Bold);
        }

        private Transform CreateTableRow(string name, Transform parent, float height)
        {
            var row = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(parent, false);
            AddLayoutElement(row, 358f, height);
            var hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 1f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            return row.transform;
        }

        private void AddTableCell(Transform row, string text, float fixedWidth, Color bg, Color ink, int fontSize, FontStyle style, bool flex = false)
        {
            var cell = CreatePanel("Cell", row, bg, false);
            var le = cell.AddComponent<LayoutElement>();
            if (flex) le.flexibleWidth = 1f;
            else le.preferredWidth = fixedWidth;

            var t = CreateText("Txt", cell.transform, text, fontSize, ink, TextAnchor.MiddleCenter, style);
            StretchFull(t.rectTransform);
        }

        // ==================== MINI SCORE CARDS ====================

        private void RebuildMiniCards(Transform container, List<int>[] frames, int?[] totals, int currentFrame, int numFrames, bool isActivePlayer, float cardWidth, bool isOpponent = false)
        {
            ClearChildren(container);

            int startIdx = Mathf.Clamp(currentFrame - 1, 0, Mathf.Max(0, numFrames - 2));
            for (int k = 0; k < 2; k++)
            {
                int frameIdx = Mathf.Min(numFrames - 1, startIdx + k);

                BowlingScorer.GetFrameSymbols(frames[frameIdx], totals[frameIdx], out string a, out string b, out string tot, out string c);
                bool curHighlight = (frameIdx == currentFrame - 1) && isActivePlayer;

                var card = CreatePanel($"MC_{k}", container, Color.white, false);
                var cardRt = card.GetComponent<RectTransform>();
                cardRt.sizeDelta = new Vector2(cardWidth, 49f);

                // Header (17px)
                Color activeHdrColor = isOpponent ? BowlingGraphics.Hex("#8a33cc") : BowlingGraphics.Hex("#1f73d6");
                var hdr = CreatePanel("Hdr", card.transform, curHighlight ? activeHdrColor : BowlingGraphics.Hex("#f2c20e"), false);
                SetTopStretch(hdr.GetComponent<RectTransform>(), 0f, 17f);
                var hdrTxt = CreateText("Num", hdr.transform, (frameIdx + 1).ToString(), 11, curHighlight ? Color.white : BowlingGraphics.Hex("#222222"), TextAnchor.MiddleCenter, FontStyle.Bold);
                StretchFull(hdrTxt.rectTransform);

                // Shots Row (15px)
                var shots = new GameObject("Shots", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                shots.transform.SetParent(card.transform, false);
                SetTopStretch(shots.GetComponent<RectTransform>(), 17f, 15f);
                var shHlg = shots.GetComponent<HorizontalLayoutGroup>();
                shHlg.spacing = 1f;
                shHlg.childControlWidth = true;
                shHlg.childControlHeight = true;
                shHlg.childForceExpandWidth = true;
                shHlg.childForceExpandHeight = true;

                AddMiniCell(shots.transform, a, Color.white);
                AddMiniCell(shots.transform, b, Color.white);
                if (!string.IsNullOrEmpty(c))
                    AddMiniCell(shots.transform, c, Color.white);

                // Total Row (17px, cream #fffbe6)
                var em = CreatePanel("Tot", card.transform, BowlingGraphics.Hex("#fffbe6"), false);
                SetTopStretch(em.GetComponent<RectTransform>(), 32f, 17f);
                var emTxt = CreateText("Val", em.transform, tot, 11, BowlingGraphics.Hex("#222222"), TextAnchor.MiddleCenter, FontStyle.Bold);
                StretchFull(emTxt.rectTransform);
            }
        }

        private void AddMiniCell(Transform parent, string label, Color bg)
        {
            var border = CreatePanel("B", parent, BowlingGraphics.Hex("#bbbbbb"), false);
            var inner = CreatePanel("I", border.transform, bg, false);
            var rt = inner.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(0.5f, 0.5f);
            rt.offsetMax = new Vector2(-0.5f, -0.5f);
            var txt = CreateText("T", inner.transform, label, 10, BowlingGraphics.Hex("#222222"), TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(txt.rectTransform);
        }

        // ==================== UI PRIMITIVE FACTORIES ====================

        private GameObject CreatePanel(string name, Transform parent, Color color, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = raycast;
            return go;
        }

        private Image CreateImageObj(string name, Transform parent, Sprite sprite, Color color, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        private Text CreateText(string name, Transform parent, string text, int fontSize, Color color, TextAnchor align, FontStyle style, bool shadow = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = uiFont;
            t.text = text;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.fontStyle = style;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            if (shadow) AddShadow(go);
            return t;
        }

        private static void AddShadow(GameObject go)
        {
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
            sh.effectDistance = new Vector2(0f, -1.5f);
        }

        private Button CreateGoldButton(string name, Transform parent, string label, int fontSize, float height, Action onClick)
        {
            Sprite spr = BowlingGraphics.GetGradientButtonSprite(
                BowlingGraphics.Hex("#ffe56e"), BowlingGraphics.Hex("#ffc21a"), BowlingGraphics.Hex("#c48a00"), 16, 96, 6);
            var img = CreateImageObj(name, parent, spr, Color.white, true);
            img.type = Image.Type.Sliced;
            img.rectTransform.sizeDelta = new Vector2(0f, height);

            var btn = img.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });

            var txt = CreateText("Label", img.transform, label, fontSize, BowlingGraphics.Hex("#3a2600"), TextAnchor.MiddleCenter, FontStyle.Bold);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(0f, 4f);
            txt.rectTransform.offsetMax = Vector2.zero;
            return btn;
        }

        private Button CreateGhostButton(string name, Transform parent, string label, int fontSize, float height, Action onClick)
        {
            var img = CreateImageObj(name, parent, BowlingGraphics.GetRoundedRectSprite(16, 48), new Color(1f, 1f, 1f, 0.14f), true);
            img.type = Image.Type.Sliced;
            img.rectTransform.sizeDelta = new Vector2(0f, height);

            var btn = img.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });

            var txt = CreateText("Label", img.transform, label, fontSize, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private Button CreateTransparentButton(string name, Transform parent, string label, int fontSize, Color color, Action onClick)
        {
            var go = CreatePanel(name, parent, new Color(0f, 0f, 0f, 0.001f), true);
            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });
            var txt = CreateText("Label", go.transform, label, fontSize, color, TextAnchor.MiddleCenter, FontStyle.Bold);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private Button CreateIconButton(string name, Transform parent, Sprite icon, Vector2 btnSize, Vector2 iconSize, Action onClick)
        {
            var go = CreatePanel(name, parent, new Color(0f, 0f, 0f, 0.001f), true);
            go.GetComponent<RectTransform>().sizeDelta = btnSize;
            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(() => { OnAnyButtonClick?.Invoke(); onClick?.Invoke(); });

            var ic = CreateImageObj("Icon", go.transform, icon, Color.white, false);
            ic.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            ic.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            ic.rectTransform.sizeDelta = iconSize;
            AddShadow(ic.gameObject);
            return btn;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                GameObject child = t.GetChild(i).gameObject;
                // Deactivate first: Destroy() is deferred to end of frame, and a still-active child would keep
                // taking part in layout / rendering (duplicate cards) until then.
                child.SetActive(false);
                child.transform.SetParent(null, false);
                BowlingGraphics.SafeDestroy(child);
            }
        }

        private static void AddLayoutElement(GameObject go, float width, float height)
        {
            var le = go.AddComponent<LayoutElement>();
            if (width >= 0f) le.preferredWidth = width;
            if (height >= 0f) le.preferredHeight = height;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void SetTopStretch(RectTransform rt, float top, float height, float leftPad = 0f, float rightPad = 0f)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2((leftPad - rightPad) * 0.5f, -top);
            rt.sizeDelta = new Vector2(-(leftPad + rightPad), height);
        }

        private static void SetBottomStretch(RectTransform rt, float bottom, float height, float leftPad = 0f, float rightPad = 0f)
        {
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2((leftPad - rightPad) * 0.5f, bottom);
            rt.sizeDelta = new Vector2(-(leftPad + rightPad), height);
        }

        private static void SetTopLeft(RectTransform rt, float left, float top, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void SetTopRight(RectTransform rt, float right, float top, float w, float h)
        {
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-right, -top);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void SetMiddleLeft(RectTransform rt, float left, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(left, 0f);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void SetMiddleRight(RectTransform rt, float right, float w, float h)
        {
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-right, 0f);
            rt.sizeDelta = new Vector2(w, h);
        }
    }
}
