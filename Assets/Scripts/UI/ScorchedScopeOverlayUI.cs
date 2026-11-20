using UnityEngine;
using UnityEngine.UI;
using Scorched.Inventory;

namespace Scorched.UI
{
    /// <summary>
    /// Full-screen procedural tactical optical scope overlay activated when holding ADS (Right-Click)
    /// with an attached Scope (Poor 1x / Good 2x / Great 4x).
    /// Features beveled circular housing vignette, subtle lens glass tint, mil-dot + stadiametric
    /// reticle arcs, live green raycast distance readout, and "Hold Shift to steady" breath prompt.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedScopeOverlayUI : MonoBehaviour
    {
        public static ScorchedScopeOverlayUI Instance { get; private set; }
        public static bool IsScopeActive => Instance != null && Instance.IsOverlayVisible;

        public bool IsOverlayVisible { get; private set; }

        private Canvas _canvas;
        private GameObject _rootPanel;
        private CanvasGroup _canvasGroup;
        private RectTransform _scopeViewportRect;
        private RectTransform _leftMatte;
        private RectTransform _rightMatte;
        private RectTransform _topMatte;
        private RectTransform _bottomMatte;
        private RectTransform _reticleRect;

        private RawImage _lensTintImage;
        private RawImage _reticleImage;
        private RawImage _bezelImage;
        private Text _rangeText;
        private Text _steadyPromptText;

        private Texture2D _bezelTex;
        private Texture2D _lensTex;
        private Texture2D _reticleTex1x;
        private Texture2D _reticleTexStadia;
        private Font _uiFont;

        private ItemGrade _currentGrade = ItemGrade.None;
        private float _lastScreenW;
        private float _lastScreenH;

        public static ScorchedScopeOverlayUI EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<ScorchedScopeOverlayUI>();
            if (existing != null)
            {
                Instance = existing;
                return Instance;
            }

            var go = new GameObject("ScorchedScopeOverlayUI");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ScorchedScopeOverlayUI>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (transform.parent == null)
            {
                DontDestroyOnLoad(gameObject);
            }

            BuildUI();
            SetVisibleImmediate(false);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            SafeDestroyTex(ref _bezelTex);
            SafeDestroyTex(ref _lensTex);
            SafeDestroyTex(ref _reticleTex1x);
            SafeDestroyTex(ref _reticleTexStadia);
        }

        private static void SafeDestroyTex(ref Texture2D tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
        }

        /// <summary>
        /// Updates overlay visibility, reticle variant, opacity fade, breath-steady prompt,
        /// rangefinder meters readout, and lens micro-sway offset.
        /// </summary>
        public void UpdateScopeOverlay(
            bool visible,
            ItemGrade scopeGrade,
            float aimBlendWeight,
            float raycastDistanceMeters,
            bool isSteadying,
            Vector2 swayOffsetPixels)
        {
            if (_rootPanel == null)
            {
                BuildUI();
            }

            if (!visible || scopeGrade == ItemGrade.None)
            {
                if (IsOverlayVisible || (_rootPanel != null && _rootPanel.activeSelf))
                {
                    SetVisibleImmediate(false);
                }
                return;
            }

            IsOverlayVisible = true;
            if (!_rootPanel.activeSelf)
            {
                _rootPanel.SetActive(true);
            }

            UpdateSquareApertureLayout();

            if (_canvasGroup != null)
            {
                float alpha = Mathf.Clamp01((aimBlendWeight - 0.50f) / 0.35f);
                _canvasGroup.alpha = alpha;
            }

            if (scopeGrade != _currentGrade)
            {
                _currentGrade = scopeGrade;
                if (_reticleImage != null)
                {
                    _reticleImage.texture = scopeGrade == ItemGrade.Poor ? _reticleTex1x : _reticleTexStadia;
                }
            }

            if (_reticleRect != null)
            {
                _reticleRect.anchoredPosition = swayOffsetPixels;
            }

            if (_rangeText != null)
            {
                _rangeText.text = raycastDistanceMeters > 0.5f && raycastDistanceMeters < 2000f
                    ? Mathf.RoundToInt(raycastDistanceMeters).ToString()
                    : "--";
            }

            if (_steadyPromptText != null)
            {
                if (isSteadying)
                {
                    _steadyPromptText.text = "<color=#66F08A>STEADY</color>";
                    _steadyPromptText.color = new Color(1f, 1f, 1f, 0.38f);
                }
                else
                {
                    _steadyPromptText.text = "Hold <color=#F0C432>Shift</color> to steady";
                    _steadyPromptText.color = new Color(0.95f, 0.96f, 0.98f, 0.92f);
                }
            }
        }

        public void HideScopeOverlay()
        {
            SetVisibleImmediate(false);
        }

        private void SetVisibleImmediate(bool visible)
        {
            IsOverlayVisible = visible;
            if (_rootPanel != null && _rootPanel.activeSelf != visible)
            {
                _rootPanel.SetActive(visible);
            }
            if (_canvasGroup != null)
            {
                _canvasGroup.alpha = visible ? 1f : 0f;
            }
        }

        private void BuildUI()
        {
            if (_rootPanel != null) return;

            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_uiFont == null)
            {
                _uiFont = Font.CreateDynamicFontFromOSFont("Arial", 20);
            }

            _canvas = gameObject.GetComponent<Canvas>();
            if (_canvas == null)
            {
                _canvas = gameObject.AddComponent<Canvas>();
            }
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 45;
            _canvas.pixelPerfect = false;

            var scaler = gameObject.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = gameObject.AddComponent<CanvasScaler>();
            }
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;

            _rootPanel = new GameObject("ScopeOverlayRoot", typeof(RectTransform), typeof(CanvasGroup));
            _rootPanel.transform.SetParent(transform, false);
            var rootRect = _rootPanel.GetComponent<RectTransform>();
            StretchFull(rootRect);
            _canvasGroup = _rootPanel.GetComponent<CanvasGroup>();
            _canvasGroup.blocksRaycasts = false;
            _canvasGroup.interactable = false;

            // 1. Matte black surround panels outside the square scope frame
            _leftMatte = CreateSolidMatte("LeftMatte", _rootPanel.transform);
            _rightMatte = CreateSolidMatte("RightMatte", _rootPanel.transform);
            _topMatte = CreateSolidMatte("TopMatte", _rootPanel.transform);
            _bottomMatte = CreateSolidMatte("BottomMatte", _rootPanel.transform);

            // 2. Centered square optical scope frame
            var vpGo = new GameObject("ScopeViewport", typeof(RectTransform));
            vpGo.transform.SetParent(_rootPanel.transform, false);
            _scopeViewportRect = vpGo.GetComponent<RectTransform>();
            _scopeViewportRect.anchorMin = new Vector2(0.5f, 0.5f);
            _scopeViewportRect.anchorMax = new Vector2(0.5f, 0.5f);
            _scopeViewportRect.pivot = new Vector2(0.5f, 0.5f);

            // 3. Optical glass tint & edge shade inside lens
            _lensTex = GenerateLensTintTexture(256);
            var lensGo = new GameObject("LensTint", typeof(RectTransform), typeof(RawImage));
            lensGo.transform.SetParent(_scopeViewportRect, false);
            StretchFull(lensGo.GetComponent<RectTransform>());
            _lensTintImage = lensGo.GetComponent<RawImage>();
            _lensTintImage.texture = _lensTex;
            _lensTintImage.raycastTarget = false;

            // 4. Stadiametric & tactical crosshair reticle layer (moves subtly with breath sway)
            _reticleTex1x = GenerateReticleTexture(1024, includeStadiaArcs: false);
            _reticleTexStadia = GenerateReticleTexture(1024, includeStadiaArcs: true);
            var retGo = new GameObject("Reticle", typeof(RectTransform), typeof(RawImage));
            retGo.transform.SetParent(_scopeViewportRect, false);
            _reticleRect = retGo.GetComponent<RectTransform>();
            StretchFull(_reticleRect);
            _reticleImage = retGo.GetComponent<RawImage>();
            _reticleImage.texture = _reticleTexStadia;
            _reticleImage.raycastTarget = false;

            // 5. Circular housing bezel + dark eye-relief vignette ring
            _bezelTex = GenerateScopeBezelTexture(512);
            var bezelGo = new GameObject("ScopeBezel", typeof(RectTransform), typeof(RawImage));
            bezelGo.transform.SetParent(_scopeViewportRect, false);
            StretchFull(bezelGo.GetComponent<RectTransform>());
            _bezelImage = bezelGo.GetComponent<RawImage>();
            _bezelImage.texture = _bezelTex;
            _bezelImage.raycastTarget = false;

            // 6. Green live rangefinder distance readout (top inside lens)
            _rangeText = CreateScopeText("RangeReadout", _scopeViewportRect, 22, FontStyle.Bold,
                new Color(0.18f, 0.98f, 0.25f, 0.96f), "--");
            var rangeRect = _rangeText.rectTransform;
            rangeRect.anchorMin = new Vector2(0.5f, 0.78f);
            rangeRect.anchorMax = new Vector2(0.5f, 0.85f);
            rangeRect.sizeDelta = new Vector2(180f, 36f);
            rangeRect.anchoredPosition = Vector2.zero;

            // 7. "Hold Shift to steady" breath prompt cleanly positioned below range readout
            _steadyPromptText = CreateScopeText("SteadyPrompt", _scopeViewportRect, 18, FontStyle.Normal,
                new Color(0.95f, 0.96f, 0.98f, 0.92f), "Hold <color=#F0C432>Shift</color> to steady");
            _steadyPromptText.supportRichText = true;
            var steadyRect = _steadyPromptText.rectTransform;
            steadyRect.anchorMin = new Vector2(0.5f, 0.69f);
            steadyRect.anchorMax = new Vector2(0.5f, 0.76f);
            steadyRect.sizeDelta = new Vector2(320f, 34f);
            steadyRect.anchoredPosition = Vector2.zero;

            UpdateSquareApertureLayout(force: true);
        }

        private void UpdateSquareApertureLayout(bool force = false)
        {
            if (_scopeViewportRect == null) return;
            float w = Screen.width;
            float h = Screen.height;
            if (!force && Mathf.Approximately(w, _lastScreenW) && Mathf.Approximately(h, _lastScreenH))
            {
                return;
            }

            _lastScreenW = w;
            _lastScreenH = h;

            float side = Mathf.Min(w, h) * 0.98f;
            _scopeViewportRect.sizeDelta = new Vector2(side, side);

            float sidePadX = Mathf.Max(0f, (w - side) * 0.5f) + 2f;
            float sidePadY = Mathf.Max(0f, (h - side) * 0.5f) + 2f;

            if (_leftMatte != null)
            {
                _leftMatte.anchorMin = new Vector2(0f, 0f);
                _leftMatte.anchorMax = new Vector2(0f, 1f);
                _leftMatte.pivot = new Vector2(0f, 0.5f);
                _leftMatte.anchoredPosition = Vector2.zero;
                _leftMatte.sizeDelta = new Vector2(sidePadX, 0f);
            }

            if (_rightMatte != null)
            {
                _rightMatte.anchorMin = new Vector2(1f, 0f);
                _rightMatte.anchorMax = new Vector2(1f, 1f);
                _rightMatte.pivot = new Vector2(1f, 0.5f);
                _rightMatte.anchoredPosition = Vector2.zero;
                _rightMatte.sizeDelta = new Vector2(sidePadX, 0f);
            }

            if (_topMatte != null)
            {
                _topMatte.anchorMin = new Vector2(0f, 1f);
                _topMatte.anchorMax = new Vector2(1f, 1f);
                _topMatte.pivot = new Vector2(0.5f, 1f);
                _topMatte.anchoredPosition = Vector2.zero;
                _topMatte.sizeDelta = new Vector2(0f, sidePadY);
            }

            if (_bottomMatte != null)
            {
                _bottomMatte.anchorMin = new Vector2(0f, 0f);
                _bottomMatte.anchorMax = new Vector2(1f, 0f);
                _bottomMatte.pivot = new Vector2(0.5f, 0f);
                _bottomMatte.anchoredPosition = Vector2.zero;
                _bottomMatte.sizeDelta = new Vector2(0f, sidePadY);
            }
        }

        private static RectTransform CreateSolidMatte(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;
            return go.GetComponent<RectTransform>();
        }

        private Text CreateScopeText(string name, Transform parent, int fontSize, FontStyle style, Color color, string initialText)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Outline));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = _uiFont;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = color;
            txt.text = initialText;
            txt.raycastTarget = false;

            var outline = go.GetComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.90f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);
            return txt;
        }

        private static void StretchFull(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static float SmoothRange(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static Texture2D GenerateLensTintTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r >= 0.85f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Subtle cool olive optical coating tint + top-left subtle glass sheen
                    float sheen = Mathf.Clamp01(0.5f - dx * 0.35f + dy * 0.35f) * 0.04f;
                    float edgeShade = SmoothRange(0.60f, 0.84f, r) * 0.24f;
                    float alpha = 0.05f + sheen + edgeShade;
                    Color c = new Color(0.56f - edgeShade * 0.8f, 0.72f - edgeShade * 0.7f, 0.68f - edgeShade * 0.6f, alpha);
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D GenerateScopeBezelTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);

                    // Clear interior lens (radius 0..0.775), soft eye-relief rim vignette (0.72..0.81),
                    // beveled gunmetal tube housing (0.81..0.955), solid matte black outside (>0.955)
                    float alpha;
                    float shade = 0f;

                    if (r < 0.72f)
                    {
                        alpha = 0f;
                    }
                    else if (r < 0.81f)
                    {
                        float t = Mathf.InverseLerp(0.72f, 0.81f, r);
                        alpha = t * t * 0.88f;
                        shade = 0.01f;
                    }
                    else if (r < 0.955f)
                    {
                        alpha = 1f;
                        // Subtle cylindrical bevel ring highlight along tube rim
                        float ringNorm = Mathf.InverseLerp(0.81f, 0.955f, r);
                        float ridge = Mathf.Sin(ringNorm * Mathf.PI);
                        float directional = 0.55f + 0.45f * Mathf.Cos(ang - 2.2f);
                        float innerRim = Mathf.Exp(-Mathf.Pow((ringNorm - 0.14f) / 0.10f, 2f)) * 0.13f;
                        float outerRim = Mathf.Exp(-Mathf.Pow((ringNorm - 0.76f) / 0.16f, 2f)) * 0.08f;
                        shade = (ridge * 0.03f + innerRim + outerRim) * directional;
                    }
                    else
                    {
                        alpha = 1f;
                        shade = 0f;
                    }

                    byte lum = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 255f), 0, 255);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(lum, (byte)Mathf.Min(255, lum + 1), (byte)Mathf.Min(255, lum + 2), a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D GenerateReticleTexture(int size, bool includeStadiaArcs)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;

            // Normalized pixel step in [-1, 1] space
            float px = 1f / half;

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                float ay = Mathf.Abs(ny);
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ax = Mathf.Abs(nx);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);

                    if (r > 0.80f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float ink = 0f;

                    // Crisp primary crosshair lines (~2.5px core + 1.5px soft edge)
                    float hThin = 1f - SmoothRange(px * 1.1f, px * 2.5f, ay);
                    float vThin = 1f - SmoothRange(px * 1.1f, px * 2.5f, ax);
                    ink = Mathf.Max(ink, hThin * 0.90f);
                    ink = Mathf.Max(ink, vThin * 0.90f);

                    // Thick outer tactical posts on Left, Right, and Bottom (top stays open for telemetry)
                    if (ax > 0.38f && ax < 0.80f)
                    {
                        float hThick = 1f - SmoothRange(px * 4.5f, px * 6.5f, ay);
                        ink = Mathf.Max(ink, hThick * 0.98f);
                    }
                    if (ny < -0.34f && ny > -0.80f)
                    {
                        float vThick = 1f - SmoothRange(px * 4.5f, px * 6.5f, ax);
                        ink = Mathf.Max(ink, vThick * 0.98f);
                    }

                    // Horizontal mil graduation hash ticks around center
                    if (ax <= 0.36f && ay <= 0.032f)
                    {
                        for (int m = 1; m <= 5; m++)
                        {
                            float tx = m * 0.065f;
                            float tickHalfLen = (m % 2 == 0) ? 0.015f : 0.009f;
                            if (ay < tickHalfLen)
                            {
                                float dxTick = Mathf.Abs(ax - tx);
                                float tAlpha = 1f - SmoothRange(px * 0.9f, px * 2.2f, dxTick);
                                ink = Mathf.Max(ink, tAlpha * 0.86f);
                            }
                        }
                    }

                    // Vertical lower BDC graduation ticks
                    if (ny < -0.02f && ny > -0.34f && ax <= 0.06f)
                    {
                        for (int m = 1; m <= 5; m++)
                        {
                            float ty = -m * 0.062f;
                            float halfWidth = (m == 2 || m == 4) ? 0.026f : 0.013f;
                            if (ax < halfWidth)
                            {
                                float dyTick = Mathf.Abs(ny - ty);
                                float tAlpha = 1f - SmoothRange(px * 0.9f, px * 2.2f, dyTick);
                                ink = Mathf.Max(ink, tAlpha * 0.86f);
                            }
                        }
                    }

                    if (includeStadiaArcs && ny < -0.14f && ny > -0.78f && ax < 0.72f)
                    {
                        // Stadiametric rangefinder reference horizontal bar at ny = -0.19
                        if (ax > 0.06f && ax < 0.64f)
                        {
                            float dBar = Mathf.Abs(ny - (-0.19f));
                            ink = Mathf.Max(ink, (1f - SmoothRange(px * 0.9f, px * 2.1f, dBar)) * 0.62f);
                        }

                        // Curved ballistic drop / stadia funnel curves opening downward from lower vertical axis
                        float depth = Mathf.Max(0f, -ny - 0.14f);
                        float expectedX = 0.045f + Mathf.Pow(depth, 1.45f) * 0.92f;
                        float dArc = Mathf.Abs(ax - expectedX);
                        ink = Mathf.Max(ink, (1f - SmoothRange(px * 1.0f, px * 2.3f, dArc)) * 0.66f);

                        // Secondary wider outer stadia curve matching sniper optic styling
                        float outerX = 0.11f + Mathf.Pow(depth, 1.38f) * 1.15f;
                        float dOuter = Mathf.Abs(ax - outerX);
                        ink = Mathf.Max(ink, (1f - SmoothRange(px * 0.9f, px * 2.1f, dOuter)) * 0.45f);
                    }

                    // Subtle center aim dot
                    if (r < 0.0065f)
                    {
                        float dot = 1f - SmoothRange(0.0032f, 0.0065f, r);
                        ink = Mathf.Max(ink, dot * 0.94f);
                    }

                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(ink * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(6, 8, 8, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }
    }
}
