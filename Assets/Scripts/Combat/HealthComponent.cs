using System;
using ClashRoyale.Grid;
using UnityEngine;
using UnityEngine.UI;

namespace ClashRoyale.Combat
{
    /// <summary>
    /// Shared health & team ownership component with a lightweight world-space HP bar.
    /// </summary>
    public class HealthComponent : MonoBehaviour
    {
        [SerializeField] private TeamSide team = TeamSide.Player;
        [SerializeField] private float maxHealth = 100f;
        [SerializeField] private float barHeightOffset = 1.65f;
        private float _barOffsetX;
        private float _barOffsetZ;
        [SerializeField] private float barWidth = 1.1f;

        private Transform _barRoot;
        private Transform _barBg;
        private Transform _barFill;
        private Renderer _fillRenderer;
        private Text _nameLabel;
        private Text _hpLabel;
        private bool _showHpNumber;
        private Camera _mainCamera;
        private static Material _sharedUnlitMaterial;
        private static Font _pixelFont;

        private static Font PixelFont => _pixelFont != null
            ? _pixelFont
            : (_pixelFont = Resources.Load<Font>("Fonts/PressStart2P-Regular"));

        private bool _networkPuppet;

        public TeamSide Team => team;
        public float MaxHealth => maxHealth;
        public float CurrentHealth { get; private set; }
        public bool IsAlive => CurrentHealth > 0f;
        public bool IsNetworkPuppet => _networkPuppet;

        /// <summary>Client presentation mode: local damage is ignored, HP is driven by host snapshots.</summary>
        public void SetNetworkPuppet(bool puppet)
        {
            _networkPuppet = puppet;
        }

        /// <summary>Applies an authoritative host HP value on a network puppet and raises the usual events.</summary>
        public void ApplyNetworkHealth(float value)
        {
            if (!_networkPuppet) return;

            value = Mathf.Clamp(value, 0f, maxHealth);
            if (Mathf.Abs(value - CurrentHealth) < 0.001f) return;

            bool wasAlive = CurrentHealth > 0f;
            CurrentHealth = value;
            RefreshHealthBar();
            OnHealthChanged?.Invoke(CurrentHealth, maxHealth);

            if (wasAlive && CurrentHealth <= 0f)
            {
                OnDied?.Invoke(this);
            }
        }

        public event Action<float, float> OnHealthChanged;
        public event Action<HealthComponent> OnDied;

        private void Awake()
        {
            CurrentHealth = maxHealth;
            _mainCamera = Camera.main;
            CreateHealthBar();
            RefreshHealthBar();
        }

        public void Initialize(TeamSide ownerTeam, float maxHp)
        {
            team = ownerTeam;
            maxHealth = Mathf.Max(1f, maxHp);
            CurrentHealth = maxHealth;
            UpdateFillColor();
            RefreshHealthBar();
            OnHealthChanged?.Invoke(CurrentHealth, maxHealth);
        }

        public void SetLabel(string label)
        {
            if (_barRoot == null) CreateHealthBar();
            if (_nameLabel == null && _barRoot != null)
            {
                GameObject lblGo = new GameObject("NameLabel");
                lblGo.transform.SetParent(_barRoot, false);
                lblGo.transform.localPosition = new Vector3(0f, 0.24f, 0f);
                lblGo.transform.localScale = Vector3.one * 0.015f;

                Canvas c = lblGo.AddComponent<Canvas>();
                c.renderMode = RenderMode.WorldSpace;
                c.sortingOrder = 5;
                RectTransform rt = lblGo.GetComponent<RectTransform>();
                rt.sizeDelta = new Vector2(180f, 30f);

                _nameLabel = lblGo.AddComponent<Text>();
                _nameLabel.font = PixelFont ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _nameLabel.fontSize = 11;
                _nameLabel.fontStyle = FontStyle.Normal;
                _nameLabel.alignment = TextAnchor.MiddleCenter;
                _nameLabel.color = Color.white;
            }

            if (_nameLabel != null)
            {
                _nameLabel.text = label;
                _nameLabel.gameObject.SetActive(!string.IsNullOrEmpty(label));
            }
        }

        /// <summary>Opt-in numeric HP readout above the bar (towers only; troops keep plain bars).</summary>
        // Taller bar when the HP number sits inside it (towers), plain bar otherwise.
        private float BgHeight => _showHpNumber ? 0.32f : 0.18f;
        private float FillHeight => _showHpNumber ? 0.24f : 0.12f;

        public void SetShowHpNumber(bool show)
        {
            _showHpNumber = show;
            if (show) EnsureHpLabel();
            if (_barBg != null)
            {
                Vector3 s = _barBg.localScale;
                s.y = BgHeight;
                _barBg.localScale = s;
            }
            RefreshHealthBar();
        }

        private void EnsureHpLabel()
        {
            if (_hpLabel != null) return;
            if (_barRoot == null) CreateHealthBar();
            if (_barRoot == null) return;

            GameObject lblGo = new GameObject("HpLabel");
            lblGo.transform.SetParent(_barRoot, false);
            // Inside the bar (slightly toward the camera so it never z-fights the fill).
            lblGo.transform.localPosition = new Vector3(0f, 0.01f, -0.05f);
            // Slightly squashed vertically so the digits sit inside the bar, but tall
            // enough to stay readable on distant (enemy) towers seen from above.
            lblGo.transform.localScale = new Vector3(0.015f, 0.008f, 0.015f);

            Canvas c = lblGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            c.sortingOrder = 6;
            RectTransform rt = lblGo.GetComponent<RectTransform>();
            // Box as wide as the bar itself so the digits span it instead of huddling in the middle.
            rt.sizeDelta = new Vector2((barWidth + 0.12f) / 0.015f, 44f);

            _hpLabel = lblGo.AddComponent<Text>();
            _hpLabel.font = PixelFont ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _hpLabel.fontSize = 20;
            _hpLabel.fontStyle = FontStyle.Normal;
            _hpLabel.alignment = TextAnchor.MiddleCenter;
            _hpLabel.color = Color.white;
            _hpLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            _hpLabel.verticalOverflow = VerticalWrapMode.Overflow;
            _hpLabel.resizeTextForBestFit = true;
            _hpLabel.resizeTextMinSize = 8;
            _hpLabel.resizeTextMaxSize = 20;

            // A thin drop shadow instead of a thick 4-way outline: the outline used to
            // cover almost the whole white glyph on the smaller enemy bars, making the
            // enemy HP number look dark/unreadable from the top-down camera.
            Shadow shadow = lblGo.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
            shadow.effectDistance = new Vector2(1.2f, -1.6f);
            shadow.useGraphicAlpha = true;
        }

        public void SetHealthBarVisible(bool visible)
        {
            if (_barRoot != null)
            {
                _barRoot.gameObject.SetActive(visible);
            }
        }

        public void SetBarHeight(float offset)
        {
            barHeightOffset = offset;
            if (_barRoot != null)
            {
                _barRoot.localPosition = new Vector3(_barOffsetX, barHeightOffset, _barOffsetZ);
            }
        }

        /// <summary>Full local offset of the bar root (e.g. in front of a tower instead of above it).</summary>
        public void SetBarOffset(Vector3 localOffset)
        {
            _barOffsetX = localOffset.x;
            _barOffsetZ = localOffset.z;
            barHeightOffset = localOffset.y;
            if (_barRoot != null)
            {
                _barRoot.localPosition = localOffset;
            }
        }

        public void SetBarScale(Vector3 localScale)
        {
            if (_barRoot == null) CreateHealthBar();
            if (_barRoot != null)
            {
                _barRoot.localScale = localScale;
            }
        }

        public void TakeDamage(float amount)
        {
            if (_networkPuppet) return;
            if (!IsAlive || amount <= 0f) return;

            CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
            RefreshHealthBar();
            OnHealthChanged?.Invoke(CurrentHealth, maxHealth);

            if (CurrentHealth <= 0f)
            {
                OnDied?.Invoke(this);
            }
        }

        private void LateUpdate()
        {
            if (_barRoot == null) return;
            if (_mainCamera == null) _mainCamera = Camera.main;
            if (_mainCamera != null)
            {
                _barRoot.rotation = _mainCamera.transform.rotation;
            }
        }

        private void CreateHealthBar()
        {
            if (_barRoot != null) return;

            GameObject root = new GameObject("HealthBar");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(_barOffsetX, barHeightOffset, _barOffsetZ);
            _barRoot = root.transform;

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "BG";
            DestroyImmediate(bg.GetComponent<Collider>());
            bg.transform.SetParent(_barRoot, false);
            bg.transform.localScale = new Vector3(barWidth + 0.08f, BgHeight, 1f);
            _barBg = bg.transform;
            SetUnlitColor(bg.GetComponent<Renderer>(), new Color(0.08f, 0.08f, 0.08f, 0.85f));

            GameObject fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.name = "Fill";
            DestroyImmediate(fill.GetComponent<Collider>());
            fill.transform.SetParent(_barRoot, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            fill.transform.localScale = new Vector3(barWidth, FillHeight, 1f);
            _barFill = fill.transform;
            _fillRenderer = fill.GetComponent<Renderer>();
            UpdateFillColor();
        }

        private void UpdateFillColor()
        {
            if (_fillRenderer == null) return;
            Color c = team == TeamSide.Player
                ? new Color(0.22f, 0.65f, 1f)
                : new Color(0.95f, 0.25f, 0.25f);
            SetUnlitColor(_fillRenderer, c);
        }

        private void RefreshHealthBar()
        {
            if (_barFill == null) return;
            float ratio = maxHealth > 0f ? Mathf.Clamp01(CurrentHealth / maxHealth) : 0f;
            _barFill.localScale = new Vector3(barWidth * ratio, FillHeight, 1f);
            _barFill.localPosition = new Vector3(-(1f - ratio) * barWidth * 0.5f, 0f, -0.01f);

            if (_showHpNumber)
            {
                EnsureHpLabel();
                if (_hpLabel != null)
                {
                    _hpLabel.gameObject.SetActive(true);
                    _hpLabel.text = Mathf.Max(0, Mathf.RoundToInt(CurrentHealth)).ToString();
                }
            }
            else if (_hpLabel != null)
            {
                _hpLabel.gameObject.SetActive(false);
            }
        }

        private static void SetUnlitColor(Renderer rend, Color color)
        {
            if (rend == null) return;
            if (_sharedUnlitMaterial == null)
            {
                Shader shader = Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                _sharedUnlitMaterial = new Material(shader);
            }

            rend.sharedMaterial = _sharedUnlitMaterial;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;

            MaterialPropertyBlock block = new MaterialPropertyBlock();
            rend.GetPropertyBlock(block);
            block.SetColor("_Color", color);
            rend.SetPropertyBlock(block);
        }
    }
}
