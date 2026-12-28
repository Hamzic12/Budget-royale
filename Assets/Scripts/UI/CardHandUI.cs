using System.Collections.Generic;
using ClashRoyale.Core;
using ClashRoyale.Player;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.UI;

namespace ClashRoyale.UI
{
    /// <summary>
    /// Renders the 4 playable cards in hand + the next card preview using the UI asset
    /// pack (recessed card slot, metal frame, elixir drop cost badge) and handles clicks.
    /// </summary>
    public class CardHandUI : MonoBehaviour
    {
        [System.Serializable]
        public class CardSlotElements
        {
            public Button button;
            public Image background;
            public GameObject selectedHighlight;
            public Text nameText;
            public Text costText;
            public Text statsText;
            // Created at runtime when the scene slot has none; shows the card icon sprite.
            public Image iconImage;
            // Retained only for serialized compatibility. Selection now swaps this
            // slot's background sprite between card slot and card frame instead of
            // layering a second frame/highlight image over it.
            public Image frameImage;
        }

        [Header("References")]
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private MatchManager matchManager;

        [Header("4 Hand Slots")]
        [SerializeField] private CardSlotElements[] slots = new CardSlotElements[CardDeckManager.HandSize];

        [Header("Next Card Preview")]
        [SerializeField] private Text nextCardNameText;
        [SerializeField] private Text nextCardCostText;

        private Image _nextCardIcon;
        private Image _nextCardFrame;
        private Text _nextLabel;
        private float _nextX = 149f;

        private const float CardWidth = 64f;
        private const float CardHeight = 80f;
        private const float CardTopInset = 5f;
        private const float CardGap = 10f;
        private const float TrayHeight = 114f;
        private const float NextWidth = 48f;
        private const float NextHeight = 60f;

        // Unpicked card slot: icon fills exactly the recessed interior panel
        // (x 24..232, y 22..292 in the 256x320 slot sprite), leaving the entire
        // beveled border visible. Selected card frame: icon sits inside the metal
        // frame's transparent window so the gold border stays visible.
        private static readonly Vector2 SlotIconAnchorMin = new Vector2(0.09375f, 0.0875f);
        private static readonly Vector2 SlotIconAnchorMax = new Vector2(0.90625f, 0.93125f);
        private static readonly Vector2 FrameIconAnchorMin = new Vector2(0.09f, 0.072f);
        private static readonly Vector2 FrameIconAnchorMax = new Vector2(0.91f, 0.928f);

        private static Font _pixelFont;
        private static Sprite _slotSprite;
        private static Sprite _frameSprite;
        private static Sprite _elixirSprite;
        private static Sprite _roundedMaskSprite;

        private static readonly Color LabelOutlineColor = new Color(0.02f, 0.03f, 0.10f, 0.98f);
        private static readonly Color BadgeOutlineColor = new Color(0.16f, 0.03f, 0.24f, 0.98f);

        private static Font PixelFont => _pixelFont != null
            ? _pixelFont
            : (_pixelFont = Resources.Load<Font>("Fonts/PressStart2P-Regular"));

        private static Sprite LoadSprite(ref Sprite cache, string name)
        {
            if (cache == null) cache = Resources.Load<Sprite>("UI/" + name);
            return cache;
        }

        private static Sprite LoadCardIcon(UnitStats card) => FbxModels.LoadCardIcon(card);

        private static void AddOutline(Text text, Color color, float distance)
        {
            if (text == null) return;
            Outline outline = text.GetComponent<Outline>();
            if (outline == null) outline = text.gameObject.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(distance, -distance);
            outline.useGraphicAlpha = true;
        }

        private static void ConfigureOutlinedText(Text text, int fontSize, Color color, Color outlineColor, float outlineDistance)
        {
            if (text == null) return;
            Font pixel = PixelFont;
            if (pixel != null) text.font = pixel;
            text.fontStyle = FontStyle.Normal;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.resizeTextForBestFit = false;
            text.raycastTarget = false;
            AddOutline(text, outlineColor, outlineDistance);
        }

        /// <summary>Rounded-rectangle 9-slice sprite used as an alpha mask for card icons.</summary>
        private static Sprite RoundedMaskSprite
        {
            get
            {
                if (_roundedMaskSprite != null) return _roundedMaskSprite;

                const int size = 64;
                const int radius = 20;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "CardIconRoundedMask",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                Color32[] pixels = new Color32[size * size];
                float half = size * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float px = Mathf.Abs(x + 0.5f - half) - (half - radius);
                        float py = Mathf.Abs(y + 0.5f - half) - (half - radius);
                        float outside = Mathf.Sqrt(Mathf.Max(px, 0f) * Mathf.Max(px, 0f) + Mathf.Max(py, 0f) * Mathf.Max(py, 0f));
                        float inside = Mathf.Min(Mathf.Max(px, py), 0f);
                        float distance = outside + inside - radius;
                        byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - distance) * 255f);
                        pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                    }
                }
                tex.SetPixels32(pixels);
                tex.Apply();

                _roundedMaskSprite = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, size, size),
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0,
                    SpriteMeshType.FullRect,
                    new Vector4(radius, radius, radius, radius));
                _roundedMaskSprite.name = "CardIconRoundedMask";
                _roundedMaskSprite.hideFlags = HideFlags.HideAndDontSave;
                return _roundedMaskSprite;
            }
        }

        /// <summary>
        /// Icon fills the card slot/frame window completely, clipped to rounded
        /// corners through a Mask so it matches the slot's shape instead of being
        /// shrunk down to avoid the corners.
        /// </summary>
        private static void SetIconMaskBounds(Transform parent, bool frameWindow)
        {
            if (parent == null) return;
            Transform maskTransform = parent.Find("CardIconMask");
            if (!(maskTransform is RectTransform maskRt)) return;
            maskRt.anchorMin = frameWindow ? FrameIconAnchorMin : SlotIconAnchorMin;
            maskRt.anchorMax = frameWindow ? FrameIconAnchorMax : SlotIconAnchorMax;
            maskRt.offsetMin = Vector2.zero;
            maskRt.offsetMax = Vector2.zero;
        }

        private static Image EnsureIconImage(Transform parent, Image existing, float maskCornerMultiplier)
        {
            if (parent == null) return null;

            Transform maskTransform = parent.Find("CardIconMask");
            if (maskTransform == null)
            {
                GameObject maskGo = new GameObject("CardIconMask", typeof(RectTransform), typeof(Image), typeof(Mask));
                maskGo.transform.SetParent(parent, false);
                maskTransform = maskGo.transform;
            }

            var maskRt = (RectTransform)maskTransform;
            maskRt.anchorMin = SlotIconAnchorMin;
            maskRt.anchorMax = SlotIconAnchorMax;
            maskRt.offsetMin = Vector2.zero;
            maskRt.offsetMax = Vector2.zero;
            maskRt.localScale = Vector3.one;
            maskRt.localRotation = Quaternion.identity;

            Image maskImage = maskTransform.GetComponent<Image>();
            if (maskImage == null) maskImage = maskTransform.gameObject.AddComponent<Image>();
            maskImage.sprite = RoundedMaskSprite;
            maskImage.type = Image.Type.Sliced;
            maskImage.pixelsPerUnitMultiplier = maskCornerMultiplier;
            maskImage.color = Color.white;
            maskImage.raycastTarget = false;

            Mask mask = maskTransform.GetComponent<Mask>();
            if (mask == null) mask = maskTransform.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = false;

            Image img = existing;
            if (img == null)
            {
                Transform found = maskTransform.Find("CardIcon");
                if (found != null) img = found.GetComponent<Image>();
            }
            if (img == null)
            {
                Transform legacy = parent.Find("CardIcon");
                if (legacy != null) img = legacy.GetComponent<Image>();
            }
            if (img == null)
            {
                GameObject go = new GameObject("CardIcon", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(maskTransform, false);
                img = go.GetComponent<Image>();
            }
            if (img.transform.parent != maskTransform)
            {
                img.transform.SetParent(maskTransform, false);
            }

            var rt = (RectTransform)img.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
            img.preserveAspect = false;
            img.raycastTarget = false;

            maskTransform.SetSiblingIndex(0);
            return img;
        }

        private static Image EnsureFrameImage(Transform parent, Image existing, float ppm)
        {
            if (parent == null) return null;
            Image img = existing;
            if (img == null)
            {
                Transform found = parent.Find("CardFrame");
                if (found != null) img = found.GetComponent<Image>();
            }
            if (img == null)
            {
                GameObject go = new GameObject("CardFrame", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                img = go.GetComponent<Image>();
            }
            var rt = (RectTransform)img.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            img.sprite = LoadSprite(ref _frameSprite, "UI_CardFrame_Metal");
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = ppm;
            img.preserveAspect = false;
            img.raycastTarget = false;
            img.color = Color.white;
            img.enabled = img.sprite != null;
            return img;
        }

        private void Awake()
        {
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();
            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();

            for (int i = 0; i < slots.Length; i++)
            {
                int slotIndex = i;
                if (slots[i] != null && slots[i].button != null)
                {
                    slots[i].button.onClick.AddListener(() => OnSlotClicked(slotIndex));
                }
                if (slots[i] != null) ConfigureNameText(slots[i].nameText);
            }
            ConfigureNameText(nextCardNameText);

            StyleHandLayout();

            // Cards show the framed portrait art + elixir cost badge; the old
            // coloured background, word/HP/DMG labels are retired.
            for (int i = 0; i < slots.Length; i++)
            {
                CardSlotElements view = slots[i];
                if (view == null) continue;
                if (view.nameText != null) view.nameText.gameObject.SetActive(false);
                if (view.statsText != null) view.statsText.gameObject.SetActive(false);

                Transform slotRoot = view.button != null
                    ? view.button.transform
                    : (view.background != null ? view.background.transform : null);
                Transform iconParent = view.background != null ? view.background.transform : slotRoot;
                view.iconImage = EnsureIconImage(iconParent, view.iconImage, 3f);
                StyleHandSlot(view, slotRoot);
            }

            if (nextCardNameText != null) nextCardNameText.gameObject.SetActive(false);
            StyleNextCard();
        }

        /// <summary>Portrait hand-card layout inside the BottomTray: 4 cards + next-card preview.</summary>
        private void StyleHandLayout()
        {
            Transform tray = null;
            for (int i = 0; i < slots.Length && tray == null; i++)
            {
                if (slots[i] == null || slots[i].button == null) continue;
                for (Transform t = slots[i].button.transform.parent; t != null; t = t.parent)
                {
                    if (t.name == "BottomTray") { tray = t; break; }
                }
            }
            if (tray is RectTransform trayRt)
            {
                float width = Mathf.Max(trayRt.sizeDelta.x, 470f);
                trayRt.sizeDelta = new Vector2(width, TrayHeight);
                trayRt.anchoredPosition = new Vector2(trayRt.anchoredPosition.x, TrayHeight * 0.5f);
            }

            int count = slots.Length;
            float totalWidth = count * CardWidth + Mathf.Max(0, count - 1) * CardGap + 12f + NextWidth;
            float startX = -totalWidth * 0.5f;
            float cardCenterY = -(CardTopInset + CardHeight * 0.5f);

            for (int i = 0; i < count; i++)
            {
                CardSlotElements view = slots[i];
                if (view == null || view.button == null) continue;
                float x = startX + CardWidth * 0.5f + i * (CardWidth + CardGap);
                var rt = (RectTransform)view.button.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(CardWidth, CardHeight);
                rt.anchoredPosition = new Vector2(x, cardCenterY);

                Transform highlight = tray != null ? tray.Find($"CardSlot_{i}_Highlight") : null;
                if (highlight != null) highlight.gameObject.SetActive(false);
            }
            _nextX = startX + totalWidth - NextWidth * 0.5f;
        }

        private void StyleHandSlot(CardSlotElements view, Transform slotRoot)
        {
            float ppm = Mathf.Min(256f / CardWidth, 320f / CardHeight);

            if (view.background != null)
            {
                Image bg = view.background;
                bg.sprite = LoadSprite(ref _slotSprite, "UI_CardSlot_Empty");
                bg.type = Image.Type.Sliced;
                bg.pixelsPerUnitMultiplier = ppm;
                bg.color = Color.white;
            }

            // Do not create a separate frame overlay. The background created above is
            // the one card image swapped between slot/frame sprites on selection.
            view.frameImage = null;

            if (view.costText != null)
            {
                Transform badgeT = view.costText.transform.parent;
                if (badgeT != null)
                {
                    if (badgeT is RectTransform brt)
                    {
                        brt.anchorMin = brt.anchorMax = new Vector2(0f, 1f);
                        brt.pivot = new Vector2(0.5f, 0.5f);
                        brt.anchoredPosition = new Vector2(15f, -15f);
                        brt.sizeDelta = new Vector2(24f, 24f);
                    }
                    Image badgeImg = badgeT.GetComponent<Image>();
                    Sprite elixir = LoadSprite(ref _elixirSprite, "UI_Icon_ElixirDrop");
                    if (badgeImg != null && elixir != null)
                    {
                        badgeImg.sprite = elixir;
                        badgeImg.type = Image.Type.Simple;
                        badgeImg.preserveAspect = true;
                        badgeImg.color = Color.white;
                        badgeImg.raycastTarget = false;
                    }
                    badgeT.SetAsLastSibling();
                }
                ConfigureOutlinedText(view.costText, 12, Color.white, BadgeOutlineColor, 1.5f);
                var crt = (RectTransform)view.costText.transform;
                crt.anchorMin = Vector2.zero;
                crt.anchorMax = Vector2.one;
                crt.offsetMin = Vector2.zero;
                crt.offsetMax = Vector2.zero;
                crt.anchoredPosition = new Vector2(0f, -1.5f);
            }

            Transform keyHint = slotRoot != null ? slotRoot.Find("KeyHint") : null;
            if (keyHint != null)
            {
                if (keyHint is RectTransform krt)
                {
                    krt.anchorMin = krt.anchorMax = new Vector2(1f, 1f);
                    krt.pivot = new Vector2(0.5f, 0.5f);
                    krt.anchoredPosition = new Vector2(-7f, -7f);
                    krt.sizeDelta = new Vector2(14f, 14f);
                }
                Text kh = keyHint.GetComponent<Text>();
                if (kh != null)
                {
                    ConfigureOutlinedText(kh, 9, new Color(1f, 1f, 1f, 0.92f), LabelOutlineColor, 1.4f);
                }
                keyHint.SetAsLastSibling();
            }
        }

        private void StyleNextCard()
        {
            Transform nextPanel = nextCardNameText != null ? nextCardNameText.transform.parent : null;
            if (nextPanel == null) return;

            float ppm = Mathf.Min(256f / NextWidth, 320f / NextHeight);
            if (nextPanel is RectTransform rt)
            {
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(NextWidth, NextHeight);
                rt.anchoredPosition = new Vector2(_nextX, -(CardTopInset + CardHeight * 0.5f));
            }

            Image bg = nextPanel.GetComponent<Image>();
            if (bg != null)
            {
                bg.sprite = LoadSprite(ref _slotSprite, "UI_CardSlot_Empty");
                bg.type = Image.Type.Sliced;
                bg.pixelsPerUnitMultiplier = ppm;
                bg.color = Color.white;
            }

            _nextCardIcon = EnsureIconImage(nextPanel, _nextCardIcon, 4f);
            // Next is never selected: always the empty card slot, never card frame.
            _nextCardFrame = null;
            Transform staleFrame = nextPanel.Find("CardFrame");
            if (staleFrame != null)
            {
                Image staleImg = staleFrame.GetComponent<Image>();
                if (staleImg != null) staleImg.enabled = false;
                staleFrame.gameObject.SetActive(false);
            }

            if (nextCardCostText != null)
            {
                Transform badgeT = nextCardCostText.transform.parent;
                if (badgeT != null)
                {
                    if (badgeT is RectTransform brt)
                    {
                        brt.anchorMin = brt.anchorMax = new Vector2(0f, 1f);
                        brt.pivot = new Vector2(0.5f, 0.5f);
                        brt.anchoredPosition = new Vector2(12.5f, -12.5f);
                        brt.sizeDelta = new Vector2(20f, 20f);
                    }
                    Image badgeImg = badgeT.GetComponent<Image>();
                    Sprite elixir = LoadSprite(ref _elixirSprite, "UI_Icon_ElixirDrop");
                    if (badgeImg != null && elixir != null)
                    {
                        badgeImg.sprite = elixir;
                        badgeImg.type = Image.Type.Simple;
                        badgeImg.preserveAspect = true;
                        badgeImg.color = Color.white;
                        badgeImg.raycastTarget = false;
                    }
                    badgeT.SetAsLastSibling();
                }
                ConfigureOutlinedText(nextCardCostText, 9, Color.white, BadgeOutlineColor, 1.3f);
                var crt = (RectTransform)nextCardCostText.transform;
                crt.anchorMin = Vector2.zero;
                crt.anchorMax = Vector2.one;
                crt.offsetMin = Vector2.zero;
                crt.offsetMax = Vector2.zero;
                crt.anchoredPosition = new Vector2(0f, -1.2f);
            }

            // NEXT caption sits at the bottom of the preview card so it never fights
            // the elixir cost badge in the top-left corner.
            foreach (Text t in nextPanel.GetComponentsInChildren<Text>(true))
            {
                if (t == null || t == nextCardNameText || t == nextCardCostText) continue;
                if (t.text != "NEXT") continue;
                _nextLabel = t;
                if (t.transform is RectTransform lrt)
                {
                    lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 0f);
                    lrt.pivot = new Vector2(0.5f, 0.5f);
                    lrt.anchoredPosition = new Vector2(0f, 8f);
                    lrt.sizeDelta = new Vector2(46f, 12f);
                }
                ConfigureOutlinedText(t, 7, Color.white, LabelOutlineColor, 1.2f);
                t.transform.SetAsLastSibling();
            }
        }

        private static void ConfigureNameText(Text text)
        {
            if (text == null) return;

            // Long names like "Goblin Barrel" must fully fit the card slot instead of being cut off.
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 9;
            text.resizeTextMaxSize = Mathf.Max(10, text.fontSize);
        }

        private bool _subscribed;

        private void OnEnable()
        {
            // Subscribe exactly once (guarded): repeated enable/disable cycles must not
            // stack duplicate handlers that make every hand change refresh twice.
            if (_subscribed) return;
            _subscribed = true;
            if (deckManager != null)
            {
                deckManager.OnHandChanged += RefreshAll;
                deckManager.OnSelectionChanged += HandleSelectionChanged;
            }
            if (matchManager != null)
            {
                matchManager.OnElixirChanged += HandleElixirChanged;
            }
        }

        private void OnDisable()
        {
            // Deliberately no unsubscribe: the subscription is established once for the
            // object's lifetime (scene-lifetime UI), guarded by _subscribed.
        }

        private void Start()
        {
            RefreshAll();
        }

        private void OnSlotClicked(int slotIndex)
        {
            if (deckManager != null)
            {
                deckManager.SelectSlot(slotIndex);
            }
        }

        private void HandleSelectionChanged(int _)
        {
            RefreshAll();
        }

        private void HandleElixirChanged(float _1, int _2, bool _3)
        {
            RefreshAll();
        }

        public void RefreshAll()
        {
            if (deckManager == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                CardSlotElements view = slots[i];
                if (view == null) continue;

                UnitStats card = deckManager.GetHandCard(i);
                bool hasCard = card != null;
                bool isSelected = deckManager.SelectedSlotIndex == i;
                bool affordable = hasCard && (matchManager == null || matchManager.CanAfford(card.elixirCost));

                if (view.costText != null)
                {
                    view.costText.text = hasCard ? card.elixirCost.ToString() : "";
                }

                if (view.iconImage != null)
                {
                    Sprite icon = hasCard ? LoadCardIcon(card) : null;
                    view.iconImage.sprite = icon;
                    view.iconImage.enabled = icon != null;
                    if (icon != null)
                    {
                        view.iconImage.color = affordable ? Color.white : new Color(0.45f, 0.45f, 0.48f, 0.9f);
                    }
                }

                if (view.background != null)
                {
                    // One image only: card slot when unpicked, card frame when chosen.
                    // Swap the sprite itself so the two assets never stack.
                    Sprite slotSprite = LoadSprite(ref _slotSprite, "UI_CardSlot_Empty");
                    Sprite frameSprite = LoadSprite(ref _frameSprite, "UI_CardFrame_Metal");
                    bool showFrame = isSelected && frameSprite != null;
                    view.background.sprite = showFrame ? frameSprite : slotSprite;
                    view.background.type = Image.Type.Sliced;
                    view.background.color = !hasCard
                        ? new Color(0.78f, 0.81f, 0.88f, 0.95f)
                        : (affordable ? Color.white : new Color(0.56f, 0.57f, 0.63f, 0.95f));
                    // Icon fills almost the whole slot; in frame mode it stays inside
                    // the transparent window so the gold frame border is not covered.
                    SetIconMaskBounds(view.background.transform, showFrame);
                }

                // Legacy serialized overlay/highlight objects must never be visible.
                if (view.frameImage != null) view.frameImage.enabled = false;
                if (view.selectedHighlight != null) view.selectedHighlight.SetActive(false);
            }

            UnitStats next = deckManager.NextCard;
            if (nextCardCostText != null)
            {
                nextCardCostText.text = next != null ? next.elixirCost.ToString() : "";
            }
            if (_nextCardIcon != null)
            {
                Sprite icon = next != null ? LoadCardIcon(next) : null;
                _nextCardIcon.sprite = icon;
                _nextCardIcon.enabled = icon != null;
            }

            // Next always stays on the empty card slot (never swaps to card frame).
            {
                Transform nextPanel = nextCardNameText != null ? nextCardNameText.transform.parent : null;
                Image nextBg = nextPanel != null ? nextPanel.GetComponent<Image>() : null;
                if (nextBg != null)
                {
                    nextBg.sprite = LoadSprite(ref _slotSprite, "UI_CardSlot_Empty");
                    nextBg.type = Image.Type.Sliced;
                    nextBg.pixelsPerUnitMultiplier = Mathf.Min(256f / NextWidth, 320f / NextHeight);
                    SetIconMaskBounds(nextPanel, false);
                }
                if (_nextCardFrame != null) _nextCardFrame.enabled = false;
            }
        }
    }
}
