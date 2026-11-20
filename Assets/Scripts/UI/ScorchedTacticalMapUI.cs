using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Scorched.AI;
using Scorched.Combat;
using Scorched.Inventory;
using Scorched.Player;
using Scorched.Settings;
using Scorched.Survival;

namespace Scorched.UI
{
    /// <summary>
    /// Real-time Google Maps-style Satellite Radar Minimap (always visible top-left) and [M]-toggleable Full Airfield Tactical Map.
    /// Renders high-resolution overhead satellite imagery with live Hangar status borders, Extraction Pad markers,
    /// all Survivors, and all active Zombies updated in real time.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedTacticalMapUI : MonoBehaviour
    {
        public static ScorchedTacticalMapUI Instance { get; private set; }

        private const float MinimapSizePx = 208f;
        private const float MinimapRangeMeters = 120f;
        private const float FullMapSizePx = 540f;

        private static readonly Color ColPanelBg = new Color(0.035f, 0.048f, 0.068f, 0.92f);
        private static readonly Color ColFullBg = new Color(0.025f, 0.036f, 0.052f, 0.96f);
        private static readonly Color ColBorder = new Color(0.32f, 0.64f, 0.78f, 0.85f);
        private static readonly Color ColGridLine = new Color(1.0f, 1.0f, 1.0f, 0.08f);
        private static readonly Color ColHangarIntact = new Color(0.22f, 0.88f, 0.98f, 0.90f);
        private static readonly Color ColHangarDamaged = new Color(1.00f, 0.68f, 0.14f, 0.95f);
        private static readonly Color ColHangarDestroyed = new Color(0.88f, 0.16f, 0.16f, 0.85f);
        private static readonly Color ColLocalPlayer = new Color(1.00f, 0.94f, 0.35f, 1.00f);
        private static readonly Color ColTeammateAlive = new Color(0.22f, 0.96f, 0.48f, 1.00f);
        private static readonly Color ColTeammateDown = new Color(1.00f, 0.62f, 0.15f, 1.00f);
        private static readonly Color ColTeammateDead = new Color(0.55f, 0.58f, 0.62f, 0.80f);
        private static readonly Color ColZombiePatrol = new Color(1.00f, 0.48f, 0.14f, 0.95f);
        private static readonly Color ColZombieAlert = new Color(1.00f, 0.14f, 0.22f, 1.00f);
        private static readonly Color ColExtractionGold = new Color(1.00f, 0.82f, 0.20f, 1.00f);

        private sealed class MarkerSlot
        {
            public RectTransform Rect;
            public Image Bg;
            public Outline Border;
            public Text Label;
        }

        private sealed class MapLayerView
        {
            public GameObject Root;
            public RectTransform PlotArea;
            public RawImage SatelliteImage;
            public RectTransform LocalArrow;
            public Text HeaderText;
            public Text FooterText;
            public readonly List<MarkerSlot> HangarMarkers = new List<MarkerSlot>(16);
            public readonly List<MarkerSlot> PadMarkers = new List<MarkerSlot>(4);
            public readonly List<MarkerSlot> PlayerMarkers = new List<MarkerSlot>(8);
            public readonly List<MarkerSlot> ZombieMarkers = new List<MarkerSlot>(64);
        }

        private Font _font;
        private NetworkObject _boundPlayer;
        private PlayerMovement _localPlayer;

        private Texture2D _satelliteTex;
        private Vector3 _satWorldCenter = new Vector3(-20f, 0f, -65f);
        private float _satWorldHalfExtent = 285f;
        private bool _hasSatelliteBounds;
        private string _loadedMapKey = string.Empty;

        private MapLayerView _minimap;
        private MapLayerView _fullMap;
        private bool _isExpanded;
        private float _refreshTimer;

        private static Sprite s_whiteSquareSprite;
        private static Sprite s_circleSprite;
        private static Sprite s_arrowSprite;

        public bool IsMapExpanded => _isExpanded;
        public bool HasSatelliteTexture => _satelliteTex != null;
        public int RenderedHangarCount { get; private set; }
        public int RenderedPlayerCount { get; private set; }
        public int RenderedZombieCount { get; private set; }

        public void Initialize(Font uiFont)
        {
            Instance = this;
            _font = uiFont != null ? uiFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            LoadSatelliteAssets();
            EnsureProceduralSprites();
            BuildViews();
            SetExpanded(false);
        }

        private string DetermineDesiredMapKey()
        {
            string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name ?? string.Empty;
            bool isPveScene = HeatwaveHazardManager.IsPveNoFloodMode ||
                              activeScene.IndexOf("PVE", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (isPveScene)
            {
                return "PVE";
            }

            bool isMonsoon = HeatwaveHazardManager.Instance != null && HeatwaveHazardManager.Instance.IsMonsoonMode;
            return isMonsoon ? "LEVEL0_MONSOON" : "LEVEL0_DROUGHT";
        }

        public void LoadSatelliteAssets()
        {
            string key = DetermineDesiredMapKey();
            _loadedMapKey = key;

            string texPath;
            string boundsPath;
            if (key == "PVE")
            {
                texPath = "Maps/PVE_SatelliteMap";
                boundsPath = "Maps/PVE_SatelliteBounds";
            }
            else
            {
                texPath = key == "LEVEL0_MONSOON"
                    ? "Maps/Level0_Monsoon_SatelliteMap"
                    : "Maps/Level0_Drought_SatelliteMap";
                boundsPath = "Maps/Level0_SatelliteBounds";
            }

            _satelliteTex = Resources.Load<Texture2D>(texPath);
            var boundsTxt = Resources.Load<TextAsset>(boundsPath);
            _hasSatelliteBounds = false;
            if (boundsTxt != null && !string.IsNullOrEmpty(boundsTxt.text))
            {
                string[] parts = boundsTxt.text.Trim().Split(',');
                if (parts.Length >= 3 &&
                    float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cx) &&
                    float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cz) &&
                    float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float half))
                {
                    _satWorldCenter = new Vector3(cx, 0f, cz);
                    _satWorldHalfExtent = Mathf.Max(50f, half);
                    _hasSatelliteBounds = true;
                }
            }
            if (_minimap?.SatelliteImage != null)
            {
                _minimap.SatelliteImage.texture = _satelliteTex;
                _minimap.SatelliteImage.enabled = _satelliteTex != null;
            }
            if (_fullMap?.SatelliteImage != null)
            {
                _fullMap.SatelliteImage.texture = _satelliteTex;
                _fullMap.SatelliteImage.enabled = _satelliteTex != null;
            }
        }

        public void BindToLocalPlayer(NetworkObject playerObj)
        {
            _boundPlayer = playerObj;
            _localPlayer = playerObj != null ? playerObj.GetComponent<PlayerMovement>() : null;
        }

        public void SetExpanded(bool expanded)
        {
            _isExpanded = expanded;
            if (_fullMap != null && _fullMap.Root != null)
            {
                _fullMap.Root.SetActive(expanded);
            }
            if (expanded)
            {
                RefreshMapMarkers();
            }
        }

        public void ToggleExpandedMap()
        {
            SetExpanded(!_isExpanded);
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (_minimap == null || _fullMap == null) return;

            if (_boundPlayer == null && NetworkManager.Singleton?.LocalClient?.PlayerObject != null)
            {
                BindToLocalPlayer(NetworkManager.Singleton.LocalClient.PlayerObject);
            }
            else if (_localPlayer == null)
            {
                ResolveLocalPlayerFallback();
            }

            bool menuOrEnd = MainMenuUIManager.IsMainMenuOpen
                || MainMenuUIManager.IsMenuOpen
                || ScorchedInputGates.IsGameplayBlocked
                || (FactionManager.Instance != null && FactionManager.Instance.IsMatchEnded);

            if (_minimap.Root.activeSelf != !menuOrEnd)
            {
                _minimap.Root.SetActive(!menuOrEnd);
            }

            if (menuOrEnd)
            {
                if (_isExpanded) SetExpanded(false);
                return;
            }

            var kb = Keyboard.current;
            if (kb != null && !IsTypingInInputField())
            {
                if (ScorchedSettingsManager.WasActionPressedThisFrame(kb, ScorchedKeyAction.TacticalMap))
                {
                    ToggleExpandedMap();
                }
                else if (_isExpanded && kb.escapeKey.wasPressedThisFrame)
                {
                    SetExpanded(false);
                }
            }

            _refreshTimer -= Time.unscaledDeltaTime;
            if (_refreshTimer <= 0f)
            {
                _refreshTimer = 0.04f; // 25 Hz smooth live map refresh
                RefreshMapMarkers();
            }
        }

        private static bool IsTypingInInputField()
        {
            if (UnityEngine.EventSystems.EventSystem.current == null) return false;
            var go = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
            return go != null && (go.GetComponent<InputField>() != null || go.GetComponent<TMPro.TMP_InputField>() != null);
        }

        private void ResolveLocalPlayerFallback()
        {
            var players = PlayerHealthController.ActiveInstances;
            bool netActive = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p != null && ((!netActive && !p.IsSpawned) || p.IsOwner))
                {
                    _localPlayer = p.GetComponent<PlayerMovement>();
                    return;
                }
            }
        }

        private void BuildViews()
        {
            if (_minimap != null) return;

            // 1. Always-On Compact Top-Left Satellite Radar Minimap
            _minimap = CreateMapFrame(
                "TacticalMinimap",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(24f, -20f),
                new Vector2(MinimapSizePx, MinimapSizePx + 38f),
                MinimapSizePx - 8f, MinimapSizePx - 8f,
                ColPanelBg,
                isFull: false);

            // 2. [M]-Toggleable Full Google-Maps Satellite Tactical View (square aspect matching ortho bake)
            _fullMap = CreateMapFrame(
                "TacticalFullMapOverlay",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero,
                new Vector2(FullMapSizePx + 42f, FullMapSizePx + 66f),
                FullMapSizePx, FullMapSizePx,
                ColFullBg,
                isFull: true);
        }

        private MapLayerView CreateMapFrame(
            string rootName,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 anchoredPos, Vector2 frameSize,
            float plotW, float plotH,
            Color bgCol, bool isFull)
        {
            var view = new MapLayerView();

            var rootGo = new GameObject(rootName, typeof(RectTransform), typeof(Image), typeof(Outline));
            rootGo.transform.SetParent(transform, false);
            var rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = anchorMin;
            rootRect.anchorMax = anchorMax;
            rootRect.pivot = pivot;
            rootRect.anchoredPosition = anchoredPos;
            rootRect.sizeDelta = frameSize;

            var bgImg = rootGo.GetComponent<Image>();
            bgImg.sprite = s_whiteSquareSprite;
            bgImg.color = bgCol;
            bgImg.raycastTarget = false;

            var outline = rootGo.GetComponent<Outline>();
            outline.effectColor = ColBorder;
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            view.HeaderText = CreateLabel(
                "Header", rootGo.transform,
                isFull ? "SATELLITE MAP // LIVE FEED" : "SAT RADAR // N↑",
                isFull ? 14 : 11, FontStyle.Bold, TextAnchor.MiddleLeft,
                new Color(0.90f, 0.96f, 1f, 0.96f),
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(12f, isFull ? -26f : -17f), new Vector2(-12f, isFull ? -4f : -2f));

            // Clipped Plot Canvas with RawImage Satellite Backdrop
            var plotGo = new GameObject("PlotArea", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            plotGo.transform.SetParent(rootGo.transform, false);
            var plotRect = plotGo.GetComponent<RectTransform>();
            plotRect.anchorMin = new Vector2(0.5f, 0.5f);
            plotRect.anchorMax = new Vector2(0.5f, 0.5f);
            plotRect.pivot = new Vector2(0.5f, 0.5f);
            plotRect.anchoredPosition = new Vector2(0f, isFull ? -2f : 0f);
            plotRect.sizeDelta = new Vector2(plotW, plotH);

            var plotBg = plotGo.GetComponent<Image>();
            plotBg.sprite = s_whiteSquareSprite;
            plotBg.color = new Color(0.05f, 0.08f, 0.11f, 1f);
            plotBg.raycastTarget = false;

            var satGo = new GameObject("SatelliteBackdrop", typeof(RectTransform), typeof(RawImage));
            satGo.transform.SetParent(plotRect, false);
            var satRect = satGo.GetComponent<RectTransform>();
            satRect.anchorMin = Vector2.zero;
            satRect.anchorMax = Vector2.one;
            satRect.offsetMin = Vector2.zero;
            satRect.offsetMax = Vector2.zero;
            var satImg = satGo.GetComponent<RawImage>();
            satImg.texture = _satelliteTex;
            satImg.color = Color.white;
            satImg.raycastTarget = false;
            satImg.enabled = _satelliteTex != null;
            view.SatelliteImage = satImg;

            AddGridLines(plotRect, plotW, plotH, isFull ? 6 : 4);
            view.PlotArea = plotRect;

            // Local Player Directional Arrow
            var arrowGo = new GameObject("LocalPlayerArrow", typeof(RectTransform), typeof(Image));
            arrowGo.transform.SetParent(plotRect, false);
            var arrowRect = arrowGo.GetComponent<RectTransform>();
            arrowRect.sizeDelta = isFull ? new Vector2(18f, 18f) : new Vector2(15f, 15f);
            var arrowImg = arrowGo.GetComponent<Image>();
            arrowImg.sprite = s_arrowSprite;
            arrowImg.color = ColLocalPlayer;
            arrowImg.raycastTarget = false;
            view.LocalArrow = arrowRect;

            view.FooterText = CreateLabel(
                "Footer", rootGo.transform,
                isFull
                    ? "YOU (YELLOW) • SQUAD (GREEN) • ZOMBIE (RED) • EXT (E)   [M / ESC] CLOSE"
                    : "[M] SATELLITE MAP",
                isFull ? 11 : 10, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.84f, 0.90f, 0.96f, 0.95f),
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(8f, 3f), new Vector2(-8f, isFull ? 25f : 18f));

            view.Root = rootGo;
            return view;
        }

        private static void AddGridLines(RectTransform parent, float w, float h, int divisions)
        {
            for (int i = 1; i < divisions; i++)
            {
                float nx = -0.5f + (float)i / divisions;
                CreateLine(parent, new Vector2(nx * w, 0f), new Vector2(1f, h));
                float ny = -0.5f + (float)i / divisions;
                CreateLine(parent, new Vector2(0f, ny * h), new Vector2(w, 1f));
            }
        }

        private static void CreateLine(RectTransform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject("Grid", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.sprite = s_whiteSquareSprite;
            img.color = ColGridLine;
            img.raycastTarget = false;
        }

        private void RefreshMapMarkers()
        {
            if (DetermineDesiredMapKey() != _loadedMapKey)
            {
                LoadSatelliteAssets();
            }

            Vector3 playerPos = _localPlayer != null ? _localPlayer.transform.position : _satWorldCenter;
            float localYaw = _localPlayer != null ? _localPlayer.transform.eulerAngles.y : 0f;
            var matchMgr = NetworkMatchManager.Instance;
            bool isPve = (matchMgr != null && matchMgr.IsPvEMode) || HeatwaveHazardManager.IsPveNoFloodMode;
            bool isTeamMatch = !isPve && matchMgr != null && matchMgr.IsTeamMatch;

            // 1. Update Minimap (player-centered cropping of real-time satellite imagery)
            if (_minimap != null && _minimap.Root.activeSelf)
            {
                if (_minimap.SatelliteImage != null && _satelliteTex != null)
                {
                    float satFullSpan = _satWorldHalfExtent * 2f;
                    float miniSpan = MinimapRangeMeters * 2f;
                    float uvSize = Mathf.Clamp(miniSpan / satFullSpan, 0.05f, 1.0f);
                    float normX = (playerPos.x - (_satWorldCenter.x - _satWorldHalfExtent)) / satFullSpan;
                    float normZ = (playerPos.z - (_satWorldCenter.z - _satWorldHalfExtent)) / satFullSpan;
                    _minimap.SatelliteImage.uvRect = new Rect(
                        normX - uvSize * 0.5f,
                        normZ - uvSize * 0.5f,
                        uvSize,
                        uvSize);
                }

                UpdateViewContents(_minimap, playerPos, MinimapRangeMeters, MinimapRangeMeters, playerPos, localYaw, isFull: false);
                if (_minimap.FooterText != null)
                {
                    _minimap.FooterText.text = isPve
                        ? $"[M] PVE MAP • H:{CountIntactHangars()}/{ShadeZoneBuilding.AllShades.Count} Z:{CountAliveZombies()}"
                        : (HeatwaveHazardManager.Instance != null && HeatwaveHazardManager.Instance.IsMonsoonMode
                            ? $"[M] MONSOON • SHADE:{CountIntactHangars()}/{ShadeZoneBuilding.AllShades.Count}"
                            : $"[M] DROUGHT • SHADE:{CountIntactHangars()}/{ShadeZoneBuilding.AllShades.Count}");
                }
            }

            // 2. Update Full Satellite Airfield Map when expanded
            if (_isExpanded && _fullMap != null && _fullMap.Root.activeSelf)
            {
                Vector3 worldCenter;
                float halfW, halfH;
                if (_hasSatelliteBounds || _satelliteTex != null)
                {
                    worldCenter = _satWorldCenter;
                    halfW = _satWorldHalfExtent;
                    halfH = _satWorldHalfExtent;
                    if (_fullMap.SatelliteImage != null)
                    {
                        _fullMap.SatelliteImage.uvRect = new Rect(0f, 0f, 1f, 1f);
                    }
                }
                else
                {
                    ComputeFallbackAirfieldBounds(playerPos, out worldCenter, out halfW, out halfH);
                }

                UpdateViewContents(_fullMap, worldCenter, halfW, halfH, playerPos, localYaw, isFull: true);
                if (_fullMap.HeaderText != null)
                {
                    if (isPve)
                    {
                        _fullMap.HeaderText.text = $"PVE SATELLITE MAP // HANGARS {CountIntactHangars()}/{ShadeZoneBuilding.AllShades.Count} • SQUAD {PlayerHealthController.ActiveInstances.Count} • ZOMBIES {CountAliveZombies()}";
                    }
                    else if (isTeamMatch)
                    {
                        string climate = HeatwaveHazardManager.Instance != null && HeatwaveHazardManager.Instance.IsMonsoonMode ? "MONSOON" : "DROUGHT";
                        _fullMap.HeaderText.text = $"{climate} TDM MAP // SHELTERS {CountIntactHangars()}/{ShadeZoneBuilding.AllShades.Count} • TEAMMATES VISIBLE";
                    }
                    else
                    {
                        string climate = HeatwaveHazardManager.Instance != null && HeatwaveHazardManager.Instance.IsMonsoonMode ? "MONSOON" : "DROUGHT";
                        _fullMap.HeaderText.text = $"{climate} FFA MAP // SHELTERS {CountIntactHangars()}/{ShadeZoneBuilding.AllShades.Count} • RADAR SILENT (FFA)";
                    }
                }
            }
        }

        private void UpdateViewContents(
            MapLayerView view,
            Vector3 mapWorldCenter, float worldHalfW, float worldHalfH,
            Vector3 localPlayerPos, float localPlayerYaw,
            bool isFull)
        {
            float uiHalfW = view.PlotArea.sizeDelta.x * 0.5f;
            float uiHalfH = view.PlotArea.sizeDelta.y * 0.5f;

            // 1) Hangars: translucent tinted overlay + glowing border so satellite hangar roofs remain clearly visible!
            var shades = ShadeZoneBuilding.AllShades;
            int hangarUsed = 0;
            bool hasSat = _satelliteTex != null;
            for (int i = 0; i < shades.Count; i++)
            {
                var s = shades[i];
                if (s == null) continue;

                Bounds b = s.TriggerVolume != null ? s.TriggerVolume.bounds : new Bounds(s.transform.position, Vector3.one * 24f);
                Vector2 uiPos = WorldToPlot(b.center, mapWorldCenter, worldHalfW, worldHalfH, uiHalfW, uiHalfH);
                float uiW = Mathf.Max(isFull ? 20f : 12f, (b.size.x / (worldHalfW * 2f)) * (uiHalfW * 2f));
                float uiH = Mathf.Max(isFull ? 16f : 10f, (b.size.z / (worldHalfH * 2f)) * (uiHalfH * 2f));

                MarkerSlot slot = GetOrCreateSlot(view.HangarMarkers, hangarUsed++, view.PlotArea, s_whiteSquareSprite, isFull ? 9 : 7, withOutline: true);
                slot.Rect.anchoredPosition = uiPos;
                slot.Rect.sizeDelta = new Vector2(uiW, uiH);
                slot.Rect.localRotation = Quaternion.identity;

                Color borderCol = s.IsDestroyed
                    ? ColHangarDestroyed
                    : (s.DurabilityNormalized < 0.5f ? ColHangarDamaged : ColHangarIntact);
                Color fillCol = borderCol;
                fillCol.a = hasSat ? (s.IsDestroyed ? 0.36f : 0.14f) : 0.65f;
                slot.Bg.color = fillCol;
                if (slot.Border != null) slot.Border.effectColor = borderCol;

                slot.Label.color = s.IsDestroyed ? new Color(1f, 0.55f, 0.55f, 1f) : Color.white;
                slot.Label.text = isFull ? ShortHangarTag(s.BuildingDisplayName) : "";
            }
            HideUnused(view.HangarMarkers, hangarUsed);

            // 2) Extraction Pads
            var pads = ExtractionPadInteractable.AllPads;
            int padUsed = 0;
            for (int i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null) continue;

                Vector2 uiPos = WorldToPlot(pad.transform.position, mapWorldCenter, worldHalfW, worldHalfH, uiHalfW, uiHalfH);
                if (!isFull)
                {
                    uiPos.x = Mathf.Clamp(uiPos.x, -uiHalfW + 10f, uiHalfW - 10f);
                    uiPos.y = Mathf.Clamp(uiPos.y, -uiHalfH + 10f, uiHalfH - 10f);
                }

                MarkerSlot slot = GetOrCreateSlot(view.PadMarkers, padUsed++, view.PlotArea, s_circleSprite, isFull ? 11 : 9, withOutline: false);
                slot.Rect.anchoredPosition = uiPos;
                slot.Rect.sizeDelta = isFull ? new Vector2(20f, 20f) : new Vector2(16f, 16f);
                slot.Bg.color = ColExtractionGold;
                slot.Label.color = Color.black;
                slot.Label.text = "E";
            }
            HideUnused(view.PadMarkers, padUsed);

            // 3) Live Zombies
            var zombies = PveZombieController.ActiveZombies;
            int zombieUsed = 0;
            float pulse = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * 8f);
            for (int i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (z == null || z.IsDead) continue;

                Vector2 uiPos = WorldToPlot(z.transform.position, mapWorldCenter, worldHalfW, worldHalfH, uiHalfW, uiHalfH);
                bool alerted = z.CurrentState == ZombieBehaviorState.ScreamAlert
                    || z.CurrentState == ZombieBehaviorState.ChaseRun
                    || z.CurrentState == ZombieBehaviorState.GrabbingPlayer
                    || z.CurrentState == ZombieBehaviorState.Climbing
                    || z.CurrentState == ZombieBehaviorState.Vaulting;

                MarkerSlot slot = GetOrCreateSlot(view.ZombieMarkers, zombieUsed++, view.PlotArea, s_circleSprite, 8, withOutline: false);
                slot.Rect.anchoredPosition = uiPos;
                float dotSize = isFull ? (alerted ? 9f : 7f) : (alerted ? 8f : 6f);
                slot.Rect.sizeDelta = new Vector2(dotSize, dotSize);
                slot.Bg.color = alerted ? ColZombieAlert * pulse : ColZombiePatrol;
                slot.Label.text = "";
            }
            HideUnused(view.ZombieMarkers, zombieUsed);

            // 4) Other Survivors:
            //    - PVE: Always show all allied survivors on the map.
            //    - Team Deathmatch: Show teammates only (hide enemies).
            //    - FFA / Ranked FFA: Hide all other players (everyone is an enemy).
            var players = PlayerHealthController.ActiveInstances;
            var matchMgr = NetworkMatchManager.Instance;
            bool isPve = (matchMgr != null && matchMgr.IsPvEMode) || HeatwaveHazardManager.IsPveNoFloodMode;
            bool isTeamMatch = !isPve && matchMgr != null && matchMgr.IsTeamMatch;
            ulong localCid = _boundPlayer != null
                ? _boundPlayer.OwnerClientId
                : (NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue);
            int localTeam = (matchMgr != null && localCid != ulong.MaxValue) ? matchMgr.GetPlayerTeam(localCid) : -1;

            int playerUsed = 0;
            int totalPlayersRendered = 0;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                totalPlayersRendered++;

                bool isLocal = _localPlayer != null && p.gameObject == _localPlayer.gameObject;
                if (isLocal) continue;

                bool showMarker = isPve || (isTeamMatch && localTeam >= 0 && matchMgr.GetPlayerTeam(p.OwnerClientId) == localTeam);
                if (!showMarker) continue;

                Vector2 uiPos = WorldToPlot(p.transform.position, mapWorldCenter, worldHalfW, worldHalfH, uiHalfW, uiHalfH);
                MarkerSlot slot = GetOrCreateSlot(view.PlayerMarkers, playerUsed++, view.PlotArea, s_circleSprite, isFull ? 10 : 8, withOutline: false);
                slot.Rect.anchoredPosition = uiPos;
                slot.Rect.sizeDelta = isFull ? new Vector2(12f, 12f) : new Vector2(10f, 10f);
                slot.Bg.color = p.IsDead ? ColTeammateDead : (p.IsDowned ? ColTeammateDown : ColTeammateAlive);
                if (isFull && isPve)
                {
                    var idSync = p.GetComponent<Scorched.Backend.PlayerCloudIdentitySync>();
                    string n = idSync != null ? idSync.SyncedDisplayName.Value.ToString() : string.Empty;
                    slot.Label.color = Color.white;
                    slot.Label.rectTransform.anchoredPosition = new Vector2(0f, 13f);
                    slot.Label.text = string.IsNullOrWhiteSpace(n) ? $"P{p.OwnerClientId + 1}" : n;
                }
                else
                {
                    slot.Label.rectTransform.anchoredPosition = Vector2.zero;
                    slot.Label.text = "";
                }
            }
            HideUnused(view.PlayerMarkers, playerUsed);

            // 5) Local Player Directional Arrow
            if (view.LocalArrow != null)
            {
                view.LocalArrow.gameObject.SetActive(_localPlayer != null);
                if (_localPlayer != null)
                {
                    view.LocalArrow.anchoredPosition = isFull
                        ? WorldToPlot(localPlayerPos, mapWorldCenter, worldHalfW, worldHalfH, uiHalfW, uiHalfH)
                        : Vector2.zero;
                    view.LocalArrow.localRotation = Quaternion.Euler(0f, 0f, -localPlayerYaw);
                    view.LocalArrow.SetAsLastSibling();
                }
            }

            if (!isFull)
            {
                RenderedHangarCount = hangarUsed;
                RenderedPlayerCount = totalPlayersRendered;
                RenderedZombieCount = zombieUsed;
            }
        }

        private static Vector2 WorldToPlot(
            Vector3 worldPos, Vector3 worldCenter,
            float worldHalfW, float worldHalfH,
            float uiHalfW, float uiHalfH)
        {
            float nx = (worldPos.x - worldCenter.x) / Mathf.Max(1f, worldHalfW);
            float nz = (worldPos.z - worldCenter.z) / Mathf.Max(1f, worldHalfH);
            return new Vector2(nx * uiHalfW, nz * uiHalfH);
        }

        private static void ComputeFallbackAirfieldBounds(Vector3 fallbackCenter, out Vector3 center, out float halfW, out float halfH)
        {
            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            bool any = false;
            var shades = ShadeZoneBuilding.AllShades;
            for (int i = 0; i < shades.Count; i++)
            {
                if (shades[i] == null) continue;
                any = true;
                Vector3 p = shades[i].transform.position;
                minX = Mathf.Min(minX, p.x - 45f);
                maxX = Mathf.Max(maxX, p.x + 45f);
                minZ = Mathf.Min(minZ, p.z - 45f);
                maxZ = Mathf.Max(maxZ, p.z + 45f);
            }
            if (!any)
            {
                center = fallbackCenter;
                halfW = 240f;
                halfH = 240f;
                return;
            }
            center = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
            float half = Mathf.Max(maxX - minX, maxZ - minZ) * 0.5f;
            halfW = half;
            halfH = half;
        }

        private static int CountIntactHangars()
        {
            int intact = 0;
            var shades = ShadeZoneBuilding.AllShades;
            for (int i = 0; i < shades.Count; i++)
            {
                if (shades[i] != null && !shades[i].IsDestroyed) intact++;
            }
            return intact;
        }

        private static int CountAliveZombies()
        {
            int alive = 0;
            var zombies = PveZombieController.ActiveZombies;
            for (int i = 0; i < zombies.Count; i++)
            {
                if (zombies[i] != null && !zombies[i].IsDead) alive++;
            }
            return alive;
        }

        private static string ShortHangarTag(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return "H";
            if (displayName.Contains("WEAPONRY")) return "WEAP";
            if (displayName.Contains("MEDICINE")) return "MED";
            if (displayName.Contains("FOOD")) return "FOOD";
            if (displayName.Contains("WATER")) return "H2O";
            return displayName.Length > 5 ? displayName.Substring(0, 5) : displayName;
        }

        private MarkerSlot GetOrCreateSlot(List<MarkerSlot> pool, int index, RectTransform parent, Sprite sprite, int fontSize, bool withOutline)
        {
            while (pool.Count <= index)
            {
                var go = new GameObject($"Marker_{pool.Count}", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                var rect = go.GetComponent<RectTransform>();
                var img = go.GetComponent<Image>();
                img.sprite = sprite;
                img.raycastTarget = false;

                Outline border = null;
                if (withOutline)
                {
                    border = go.AddComponent<Outline>();
                    border.effectColor = ColHangarIntact;
                    border.effectDistance = new Vector2(1.5f, -1.5f);
                }

                var lblGo = new GameObject("Lbl", typeof(RectTransform), typeof(Text), typeof(Shadow));
                lblGo.transform.SetParent(rect, false);
                var lr = lblGo.GetComponent<RectTransform>();
                lr.anchorMin = Vector2.zero;
                lr.anchorMax = Vector2.one;
                lr.offsetMin = Vector2.zero;
                lr.offsetMax = Vector2.zero;
                var txt = lblGo.GetComponent<Text>();
                txt.font = _font;
                txt.fontSize = fontSize;
                txt.fontStyle = FontStyle.Bold;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.color = Color.white;
                txt.raycastTarget = false;
                var lsh = lblGo.GetComponent<Shadow>();
                lsh.effectColor = new Color(0f, 0f, 0f, 0.95f);
                lsh.effectDistance = new Vector2(1f, -1f);

                pool.Add(new MarkerSlot { Rect = rect, Bg = img, Border = border, Label = txt });
            }

            MarkerSlot slot = pool[index];
            if (!slot.Rect.gameObject.activeSelf) slot.Rect.gameObject.SetActive(true);
            return slot;
        }

        private static void HideUnused(List<MarkerSlot> pool, int startIndex)
        {
            for (int i = startIndex; i < pool.Count; i++)
            {
                if (pool[i].Rect.gameObject.activeSelf)
                {
                    pool[i].Rect.gameObject.SetActive(false);
                }
            }
        }

        private Text CreateLabel(
            string name, Transform parent, string text, int fontSize, FontStyle style,
            TextAnchor align, Color col, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            r.anchorMin = anchorMin;
            r.anchorMax = anchorMax;
            r.offsetMin = offsetMin;
            r.offsetMax = offsetMax;
            var t = go.GetComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = align;
            t.color = col;
            t.raycastTarget = false;
            var sh = go.GetComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
            sh.effectDistance = new Vector2(1f, -1f);
            return t;
        }

        private static void EnsureProceduralSprites()
        {
            if (s_whiteSquareSprite == null)
            {
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                var cols = new Color[16];
                for (int i = 0; i < 16; i++) cols[i] = Color.white;
                tex.SetPixels(cols);
                tex.Apply();
                s_whiteSquareSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            }

            if (s_circleSprite == null)
            {
                const int sz = 32;
                var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
                var cols = new Color[sz * sz];
                Vector2 c = new Vector2((sz - 1) * 0.5f, (sz - 1) * 0.5f);
                float rMax = sz * 0.45f;
                for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), c);
                    float a = Mathf.Clamp01((rMax - d) * 1.3f);
                    cols[y * sz + x] = new Color(1f, 1f, 1f, a);
                }
                tex.SetPixels(cols);
                tex.Apply();
                s_circleSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f));
            }

            if (s_arrowSprite == null)
            {
                const int sz = 32;
                var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
                var cols = new Color[sz * sz];
                for (int y = 0; y < sz; y++)
                {
                    float ny = (float)y / (sz - 1);
                    float halfWidth = Mathf.Lerp(0.42f, 0.0f, ny);
                    if (ny < 0.20f) halfWidth *= Mathf.Lerp(0.35f, 1.0f, ny / 0.20f);
                    for (int x = 0; x < sz; x++)
                    {
                        float nx = Mathf.Abs((float)x / (sz - 1) - 0.5f);
                        bool inside = nx <= halfWidth && ny >= 0.08f && ny <= 0.94f;
                        cols[y * sz + x] = inside ? Color.white : new Color(1f, 1f, 1f, 0f);
                    }
                }
                tex.SetPixels(cols);
                tex.Apply();
                s_arrowSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f));
            }
        }
    }
}
