using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Scorched.Combat;

namespace Scorched.Inventory
{
    public enum ExtractionPadState : byte
    {
        Closed = 0,     // Offline at start or waiting to be randomly opened (Beam OFF)
        Open = 1,       // Active & Ready! Stays Open indefinitely until someone DELIVERS (Beam ON)
        Cooldown = 2    // Just used for delivery! Locked for 60 seconds (Beam OFF, Cooldown Timer active)
    }

    /// <summary>
    /// Interactive Faction Extraction Pad placed across the wasteland.
    /// Synchronizes Closed -> Open -> 60s Cooldown -> Closed states across Host and all Clients.
    /// Opening/closing the UI without delivering never consumes the pad or triggers cooldown.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public class ExtractionPadInteractable : NetworkBehaviour
    {
        public static readonly List<ExtractionPadInteractable> AllPads = new List<ExtractionPadInteractable>();

        [Header("Extraction Zone & Identity")]
        [SerializeField] private string _padId = "PAD-ALPHA";
        [SerializeField] private float _interactRadius = 4.5f;
        [SerializeField] private float _cooldownDurationSeconds = 60f;
        [SerializeField] private BoxCollider _zoneTrigger;

        [Header("Infinite Beacon & Pad Visuals")]
        [SerializeField] private GameObject _beaconRayRoot;
        [SerializeField] private ParticleSystem[] _beamParticleSystems;
        [SerializeField] private Renderer[] _conduitRenderers;
        [SerializeField] private Transform _beamOrigin;
        [SerializeField] private GameObject _burstVfxPrefab;

        [Header("3D Extraction Pad Audio")]
        [SerializeField] private AudioSource _padBeaconLoopSource;
        [SerializeField] private AudioSource _padOneShotSource;
        [SerializeField] private AudioClip _beaconHumLoopClip;
        [SerializeField] private AudioClip _deliverItemClip;
        [SerializeField] private AudioClip _cooldownLockClip;

        private readonly NetworkVariable<ExtractionPadState> _padState =
            new NetworkVariable<ExtractionPadState>(ExtractionPadState.Closed, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _cooldownRemaining =
            new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private static readonly int DeliveryBoostId = Shader.PropertyToID("_DeliveryBoost");
        private static readonly int StateGlowScaleId = Shader.PropertyToID("_StateGlowScale");

        private ExtractionPadState _offlineState = ExtractionPadState.Closed;
        private float _offlineCooldownRemaining = 0f;
        private float _serverCooldownTimer = 0f;
        private float _lastSyncedCooldownBucket = -1f;
        private float _deliveryPulseTimer = 0f;
        private MaterialPropertyBlock _propBlock;
        private Coroutine _cooldownLockAudioRoutine;

        public string PadId => string.IsNullOrEmpty(_padId) ? gameObject.name : _padId;
        public float InteractRadius => _interactRadius;
        public float CooldownDuration => Mathf.Max(1f, _cooldownDurationSeconds);
        public ExtractionPadState State => IsSpawned ? _padState.Value : _offlineState;
        public bool IsOpen => State == ExtractionPadState.Open;
        public bool IsCooldown => State == ExtractionPadState.Cooldown;
        public float CooldownRemaining => Mathf.Max(0f, IsSpawned ? _cooldownRemaining.Value : _offlineCooldownRemaining);

        public event Action<ExtractionPadInteractable, ExtractionPadState> OnPadStateChanged;

        private void OnEnable()
        {
            if (!AllPads.Contains(this)) AllPads.Add(this);
        }

        private void OnDisable()
        {
            AllPads.Remove(this);
        }

        private void Awake()
        {
            EnsureTriggerCollider();
            EnsureAudioSources();
            CacheRenderersIfNeeded();
            ApplyVisualState();
        }

        public void EnsureAudioSources()
        {
            if (_padBeaconLoopSource == null)
            {
                _padBeaconLoopSource = EnsureChildAudioSource("PadBeaconLoopSource", loop: true, volume: 0.50f);
            }
            else
            {
                Configure3DPadSource(_padBeaconLoopSource, loop: true, volume: 0.50f);
            }

            if (_padOneShotSource == null)
            {
                _padOneShotSource = EnsureChildAudioSource("PadOneShotSource", loop: false, volume: 0.72f);
            }
            else
            {
                Configure3DPadSource(_padOneShotSource, loop: false, volume: 0.72f);
            }

            ResolveAudioClipsFromManager();
            if (_padBeaconLoopSource != null && _beaconHumLoopClip != null)
            {
                _padBeaconLoopSource.clip = _beaconHumLoopClip;
            }
        }

        private AudioSource EnsureChildAudioSource(string childName, bool loop, float volume)
        {
            Transform existing = transform.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            }

            AudioSource src = go.GetComponent<AudioSource>();
            if (src == null) src = go.AddComponent<AudioSource>();
            Configure3DPadSource(src, loop, volume);
            return src;
        }

        private static void Configure3DPadSource(AudioSource src, bool loop, float volume)
        {
            if (src == null) return;
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 1.0f;
            src.dopplerLevel = 0.0f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 3.0f;
            src.maxDistance = 38.0f;
            src.volume = volume;
        }

        private void ResolveAudioClipsFromManager()
        {
            var mgr = Scorched.Audio.ScorchedAudioManager.Instance;
            if (_beaconHumLoopClip == null)
            {
                _beaconHumLoopClip = mgr != null
                    ? (mgr.ExtractionBeaconHumLoopClip != null ? mgr.ExtractionBeaconHumLoopClip : mgr.GetClip("sfx_extraction_beacon_hum_loop"))
                    : null;
            }
            if (_deliverItemClip == null)
            {
                _deliverItemClip = mgr != null
                    ? (mgr.ExtractionDeliverItemClip != null ? mgr.ExtractionDeliverItemClip : mgr.GetClip("sfx_extraction_deliver_item"))
                    : null;
            }
            if (_cooldownLockClip == null)
            {
                _cooldownLockClip = mgr != null
                    ? (mgr.ExtractionPadCooldownLockClip != null ? mgr.ExtractionPadCooldownLockClip : mgr.GetClip("sfx_extraction_pad_cooldown_lock"))
                    : null;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            _padState.OnValueChanged += HandleStateVarChanged;
            _cooldownRemaining.OnValueChanged += HandleCooldownVarChanged;

            if (IsServer)
            {
                _padState.Value = ExtractionPadState.Closed;
                _cooldownRemaining.Value = 0f;
                _serverCooldownTimer = 0f;
                _lastSyncedCooldownBucket = -1f;
            }

            ApplyVisualState();
        }

        public override void OnNetworkDespawn()
        {
            _padState.OnValueChanged -= HandleStateVarChanged;
            _cooldownRemaining.OnValueChanged -= HandleCooldownVarChanged;
            base.OnNetworkDespawn();
        }

        private void HandleStateVarChanged(ExtractionPadState prev, ExtractionPadState next)
        {
            ApplyVisualState();
            OnPadStateChanged?.Invoke(this, next);
        }

        private void HandleCooldownVarChanged(float prev, float next)
        {
            // Keep smooth visual interpolation if needed
        }

        private void Update()
        {
            // Server-authoritative (or standalone offline) 60-second cooldown countdown
            bool authoritative = !IsSpawned || IsServer;
            if (authoritative && State == ExtractionPadState.Cooldown)
            {
                _serverCooldownTimer = Mathf.Max(0f, _serverCooldownTimer - Time.deltaTime);
                if (!IsSpawned)
                {
                    _offlineCooldownRemaining = _serverCooldownTimer;
                }
                else
                {
                    float bucket = Mathf.Ceil(_serverCooldownTimer * 2f) * 0.5f;
                    if (!Mathf.Approximately(bucket, _lastSyncedCooldownBucket))
                    {
                        _lastSyncedCooldownBucket = bucket;
                        _cooldownRemaining.Value = _serverCooldownTimer;
                    }
                }

                if (_serverCooldownTimer <= 0f)
                {
                    SetStateAuthoritative(ExtractionPadState.Open);
                }
            }
            else if (IsSpawned && !IsServer && State == ExtractionPadState.Cooldown && _offlineCooldownRemaining > 0f)
            {
                _offlineCooldownRemaining = Mathf.Max(0f, _offlineCooldownRemaining - Time.deltaTime);
            }

            if (_deliveryPulseTimer > 0f)
            {
                _deliveryPulseTimer = Mathf.Max(0f, _deliveryPulseTimer - Time.deltaTime * 0.55f);
                ApplyMaterialPropertyOverrides();
            }
        }

        private void EnsureTriggerCollider()
        {
            if (_zoneTrigger == null) _zoneTrigger = GetComponent<BoxCollider>();
            if (_zoneTrigger == null) _zoneTrigger = gameObject.AddComponent<BoxCollider>();
            _zoneTrigger.isTrigger = true;
            if (_zoneTrigger.size.x < 4.2f || _zoneTrigger.size.z < 4.2f)
            {
                _zoneTrigger.size = new Vector3(4.5f, 3.8f, 4.5f);
                _zoneTrigger.center = new Vector3(0f, 1.5f, 0f);
            }
        }

        private void CacheRenderersIfNeeded()
        {
            if (_beaconRayRoot == null)
            {
                var foundRay = transform.Find("BeaconRay_Root");
                if (foundRay != null) _beaconRayRoot = foundRay.gameObject;
            }
            if (_beamParticleSystems == null || _beamParticleSystems.Length == 0)
            {
                _beamParticleSystems = GetComponentsInChildren<ParticleSystem>(true);
            }
            if (_conduitRenderers == null || _conduitRenderers.Length == 0)
            {
                _conduitRenderers = GetComponentsInChildren<Renderer>(true);
            }
            if (_beamOrigin == null) _beamOrigin = transform;
            if (_propBlock == null) _propBlock = new MaterialPropertyBlock();
        }

        public void SetPadId(string padId) => _padId = padId;

        public string GetPromptLabel()
        {
            return State switch
            {
                ExtractionPadState.Open => "[E] Open Faction Extraction Terminal",
                ExtractionPadState.Cooldown => $"EXTRACTION COOLDOWN // {Mathf.CeilToInt(CooldownRemaining)}s",
                _ => "EXTRACTION PAD OFFLINE // STANDBY"
            };
        }

        public bool IsPlayerWithinZone(Vector3 worldPos)
        {
            Vector3 flatDelta = worldPos - transform.position;
            flatDelta.y = 0f;
            float verticalDelta = Mathf.Abs(worldPos.y - transform.position.y);
            return flatDelta.sqrMagnitude <= _interactRadius * _interactRadius && verticalDelta <= 4.5f;
        }

        /// <summary>
        /// Server-authoritative (or standalone) state transition driver.
        /// Ensures Closed (Beam OFF), Open (Beam ON indefinitely until delivery), and Cooldown (Beam OFF, 60s lock).
        /// </summary>
        public void SetStateAuthoritative(ExtractionPadState nextState)
        {
            if (IsSpawned && !IsServer) return;

            if (nextState == ExtractionPadState.Cooldown)
            {
                _serverCooldownTimer = CooldownDuration;
                _lastSyncedCooldownBucket = CooldownDuration;
                _offlineCooldownRemaining = CooldownDuration;
                if (IsSpawned) _cooldownRemaining.Value = CooldownDuration;
            }
            else
            {
                _serverCooldownTimer = 0f;
                _lastSyncedCooldownBucket = 0f;
                _offlineCooldownRemaining = 0f;
                if (IsSpawned) _cooldownRemaining.Value = 0f;
            }

            if (!IsSpawned)
            {
                _offlineState = nextState;
                ApplyVisualState();
                OnPadStateChanged?.Invoke(this, nextState);
            }
            else
            {
                _padState.Value = nextState;
            }
        }

        public void ApplyVisualState()
        {
            CacheRenderersIfNeeded();
            bool beamOn = State == ExtractionPadState.Open;

            if (_beaconRayRoot != null && _beaconRayRoot.activeSelf != beamOn)
            {
                _beaconRayRoot.SetActive(beamOn);
            }

            if (_beamParticleSystems != null)
            {
                for (int i = 0; i < _beamParticleSystems.Length; i++)
                {
                    var ps = _beamParticleSystems[i];
                    if (ps == null) continue;
                    if (beamOn)
                    {
                        if (!ps.isPlaying) ps.Play(true);
                    }
                    else
                    {
                        if (ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    }
                }
            }

            ApplyMaterialPropertyOverrides();
            SyncBeaconLoopAudio(beamOn);
        }

        private static bool IsPreMatchOrMenuAudioSuppressed()
        {
            if (string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, "MainMenu", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (Scorched.UI.MainMenuUIManager.IsMainMenuOpen)
            {
                return true;
            }

            var matchMgr = Scorched.Combat.NetworkMatchManager.Instance;
            return matchMgr != null && matchMgr.IsPreMatchFrozen;
        }

        private void SyncBeaconLoopAudio(bool beamOn)
        {
            EnsureAudioSources();
            if (_padBeaconLoopSource == null) return;

            if (beamOn && !IsPreMatchOrMenuAudioSuppressed())
            {
                ResolveAudioClipsFromManager();
                if (_padBeaconLoopSource.clip == null && _beaconHumLoopClip != null)
                {
                    _padBeaconLoopSource.clip = _beaconHumLoopClip;
                }

                if (_padBeaconLoopSource.clip != null && gameObject.activeInHierarchy && !_padBeaconLoopSource.isPlaying)
                {
                    _padBeaconLoopSource.Play();
                }
            }
            else if (_padBeaconLoopSource.isPlaying)
            {
                _padBeaconLoopSource.Stop();
            }
        }

        private void ApplyMaterialPropertyOverrides()
        {
            if (_conduitRenderers == null || _propBlock == null) return;
            float glowScale = State switch
            {
                ExtractionPadState.Open => 1.55f,
                ExtractionPadState.Cooldown => 0.45f,
                _ => 0.14f
            };
            float boost = _deliveryPulseTimer * 3.5f;

            for (int i = 0; i < _conduitRenderers.Length; i++)
            {
                var r = _conduitRenderers[i];
                if (r == null || r is ParticleSystemRenderer) continue;
                r.GetPropertyBlock(_propBlock);
                _propBlock.SetFloat(StateGlowScaleId, glowScale);
                _propBlock.SetFloat(DeliveryBoostId, boost);
                r.SetPropertyBlock(_propBlock);
            }
        }

        /// <summary>
        /// Client-side entry point invoked ONLY when clicking [ DELIVER RESOURCES TO FACTION ].
        /// Opening and closing the UI without calling this method never triggers cooldown.
        /// </summary>
        public void RequestDeliverResources(PlayerInventoryController playerInventory, IReadOnlyList<InventoryItemInstance> stagedItems)
        {
            if (State != ExtractionPadState.Open) return;
            if (playerInventory == null || stagedItems == null || stagedItems.Count == 0) return;

            var sb = new System.Text.StringBuilder(stagedItems.Count * 20);
            for (int i = 0; i < stagedItems.Count; i++)
            {
                var it = stagedItems[i];
                if (it == null || it.Id == ItemId.None || it.StackCount <= 0) continue;
                if (sb.Length > 0) sb.Append(',');
                string g = string.IsNullOrEmpty(it.InstanceGuid) ? System.Guid.NewGuid().ToString("N").Substring(0, 10) : it.InstanceGuid;
                sb.Append(g).Append(':').Append((ushort)it.Id).Append(':').Append(it.StackCount);
            }

            string joinedPayload = sb.ToString();
            if (string.IsNullOrEmpty(joinedPayload)) return;

            if (!IsSpawned || IsServer)
            {
                DeliverResourcesAuthoritative(playerInventory, joinedPayload);
            }
            else if (playerInventory.NetworkObject != null && playerInventory.IsSpawned)
            {
                DeliverResourcesServerRpc(playerInventory.NetworkObject, joinedPayload);
            }
        }

        public void RequestDeliverResources(PlayerInventoryController playerInventory, IReadOnlyList<string> instanceGuids)
        {
            if (State != ExtractionPadState.Open) return;
            if (playerInventory == null || instanceGuids == null || instanceGuids.Count == 0) return;
            string joinedGuids = string.Join(",", instanceGuids);
            if (string.IsNullOrEmpty(joinedGuids)) return;

            if (!IsSpawned || IsServer)
            {
                DeliverResourcesAuthoritative(playerInventory, joinedGuids);
            }
            else if (playerInventory.NetworkObject != null && playerInventory.IsSpawned)
            {
                DeliverResourcesServerRpc(playerInventory.NetworkObject, joinedGuids);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void DeliverResourcesServerRpc(NetworkObjectReference playerInvRef, string joinedGuids, RpcParams rpcParams = default)
        {
            if (!playerInvRef.TryGet(out NetworkObject playerObj) || playerObj == null) return;

            if (rpcParams.Receive.SenderClientId != playerObj.OwnerClientId && rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId)
            {
                return;
            }

            var inv = playerObj.GetComponent<PlayerInventoryController>();
            if (inv == null) return;
            if (!IsPlayerWithinZone(playerObj.transform.position)) return;

            DeliverResourcesAuthoritative(inv, joinedGuids);
        }

        public void DeliverResourcesAuthoritative(PlayerInventoryController playerInventory, string joinedGuids)
        {
            if (State != ExtractionPadState.Open)
            {
                playerInventory?.RaiseNotice(State == ExtractionPadState.Cooldown
                    ? $"PAD IN COOLDOWN ({Mathf.CeilToInt(CooldownRemaining)}s)"
                    : "EXTRACTION PAD OFFLINE");
                return;
            }

            if (playerInventory == null || string.IsNullOrEmpty(joinedGuids)) return;

            string[] tokens = joinedGuids.Split(',');
            var seen = new HashSet<string>();
            var deliveredBatch = new List<(ItemId id, int count)>();
            var toRemove = new List<InventoryItemInstance>();
            bool blockedNonResource = false;

            for (int i = 0; i < tokens.Length; i++)
            {
                string rawToken = tokens[i].Trim();
                if (string.IsNullOrEmpty(rawToken)) continue;

                string guid = rawToken;
                ItemId stagedId = ItemId.None;
                int stagedCount = 0;
                bool hasStagedPayload = false;

                int firstColon = rawToken.IndexOf(':');
                if (firstColon > 0)
                {
                    string[] sub = rawToken.Split(':');
                    if (sub.Length >= 3 &&
                        ushort.TryParse(sub[1], out ushort parsedId) &&
                        int.TryParse(sub[2], out int parsedCnt) &&
                        parsedCnt > 0)
                    {
                        guid = sub[0].Trim();
                        stagedId = (ItemId)parsedId;
                        stagedCount = parsedCnt;
                        hasStagedPayload = true;
                    }
                }

                if (string.IsNullOrEmpty(guid) || !seen.Add(guid)) continue;

                var inst = playerInventory.Grid.FindByGuid(guid);
                ItemId checkId = inst != null ? inst.Id : (hasStagedPayload ? stagedId : ItemId.None);
                int checkCount = inst != null ? inst.StackCount : (hasStagedPayload ? stagedCount : 0);

                if (checkId == ItemId.None || checkCount <= 0) continue;

                if (!FactionManager.IsDeliverableExtractionResource(checkId) ||
                    !FactionManager.TryEvaluateResourceValue(checkId, checkCount, out _, out _))
                {
                    blockedNonResource = true;
                    continue;
                }

                deliveredBatch.Add((checkId, checkCount));
                if (inst != null)
                {
                    toRemove.Add(inst);
                }
            }

            // Never consume pad or trigger cooldown unless valid resources were actually delivered
            if (deliveredBatch.Count == 0)
            {
                if (blockedNonResource)
                {
                    playerInventory.RaiseNotice("GUN PARTS & ATTACHMENTS CANNOT BE EXTRACTED!");
                }
                return;
            }

            // 1. Authoritatively remove delivered items from player grid
            playerInventory.RemoveInstancesAuthoritative(toRemove);

            // 2. Credit FactionManager progression ledger
            ulong clientId = playerInventory.OwnerClientId;
            float pointsAwarded = 0f;
            for (int i = 0; i < deliveredBatch.Count; i++)
            {
                if (FactionManager.TryEvaluateResourceValue(deliveredBatch[i].id, deliveredBatch[i].count, out _, out float pts))
                {
                    pointsAwarded += pts;
                }
            }
            FactionManager.Instance?.RecordDeliveredBatchAuthoritative(clientId, deliveredBatch);

            // 3. In PVE Co-Op mode, remove cooldown completely so all players can use the pad continuously.
            // In PvP Drought/Monsoon modes, transition briefly to cooldown then relight cleanly.
            bool isPveMode = Scorched.Survival.HeatwaveHazardManager.IsPveNoFloodMode;
            SetStateAuthoritative(isPveMode ? ExtractionPadState.Open : ExtractionPadState.Cooldown);

            // 4. Trigger delivery celebration VFX burst & HUD confirmation across all clients
            if (IsSpawned)
            {
                TriggerExtractionFXClientRpc(pointsAwarded, clientId);
            }
            else
            {
                PlayExtractionBurstLocal(true);
            }

            playerInventory.RaiseNotice(isPveMode
                ? $"DELIVERED +{pointsAwarded:0.0} PTS // EXTRACTION PAD READY"
                : $"DELIVERED +{pointsAwarded:0.0} PTS // PAD COOLDOWN 60s");
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void TriggerExtractionFXClientRpc(float pointsAwarded, ulong delivererClientId)
        {
            bool isLocalDeliverer = NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClientId == delivererClientId;
            PlayExtractionBurstLocal(isLocalDeliverer);
        }

        public void PlayExtractionBurstLocal(bool isLocalDeliverer = false)
        {
            CacheRenderersIfNeeded();
            EnsureAudioSources();
            ResolveAudioClipsFromManager();

            _deliveryPulseTimer = 1.0f;
            ApplyMaterialPropertyOverrides();

            if (_padOneShotSource != null && _deliverItemClip != null)
            {
                _padOneShotSource.pitch = 1.0f;
                _padOneShotSource.PlayOneShot(_deliverItemClip, 0.95f);
            }

            if (isLocalDeliverer)
            {
                Scorched.Audio.ScorchedAudioManager.Instance?.PlayExtractionDeliverLocal2D();
            }

            if (gameObject.activeInHierarchy)
            {
                if (_cooldownLockAudioRoutine != null)
                {
                    StopCoroutine(_cooldownLockAudioRoutine);
                }
                _cooldownLockAudioRoutine = StartCoroutine(PlayDelayedCooldownLockRoutine(0.35f));
            }

            if (_burstVfxPrefab != null)
            {
                Vector3 pos = _beamOrigin != null ? _beamOrigin.position : transform.position;
                var fx = Instantiate(_burstVfxPrefab, pos + Vector3.up * 0.15f, Quaternion.identity);
                Destroy(fx, 4.5f);
            }
        }

        private System.Collections.IEnumerator PlayDelayedCooldownLockRoutine(float delaySeconds)
        {
            yield return new WaitForSeconds(delaySeconds);

            bool padOpen = State == ExtractionPadState.Open;
            SyncBeaconLoopAudio(padOpen);
            if (!padOpen)
            {
                ResolveAudioClipsFromManager();
                if (_padOneShotSource != null && _cooldownLockClip != null)
                {
                    _padOneShotSource.pitch = 1.0f;
                    _padOneShotSource.PlayOneShot(_cooldownLockClip, 0.92f);
                }
            }

            _cooldownLockAudioRoutine = null;
        }
    }
}
