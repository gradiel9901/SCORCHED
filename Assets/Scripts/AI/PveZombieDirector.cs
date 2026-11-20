using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Scorched.Combat;
using Scorched.Player;
using Scorched.Survival;
using Scorched.UI;

namespace Scorched.AI
{
    /// <summary>
    /// Controls progressive activation of the 5 PVE Zombie Spawners matching the defense waves:
    /// - Wave 1 Defend: 1 spawner activates
    /// - Wave 2 Defend: 2 spawners active (1 new spawner activates), scaling +1 per wave up to all 5!
    /// </summary>
    [DisallowMultipleComponent]
    public class PveZombieDirector : NetworkBehaviour
    {
        public static PveZombieDirector Instance { get; private set; }

        [Header("Spawner Setup (5 Perimeter Spawn Points)")]
        [SerializeField] private GameObject _zombiePrefab;
        [SerializeField] private List<Transform> _spawnPoints = new List<Transform>(5);
        [SerializeField] private float _spawnIntervalSeconds = 4.2f;
        [SerializeField] private int _baseMaxConcurrentSolo = 10;
        [SerializeField] private int _baseMaxConcurrentSquad = 18;

        private readonly List<int> _spawnerActivationOrder = new List<int>(5);
        private int _activeSpawnerCount = 0;
        private int _lastDefenseWaveStarted = 0;
        private int _totalKilledThisMatch = 0;
        private float _spawnTimer = 1.0f;

        public IReadOnlyList<Transform> SpawnPoints => _spawnPoints;
        public int ActiveSpawnerCount => _activeSpawnerCount;
        public int TotalKilledThisMatch => _totalKilledThisMatch;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public void Configure(GameObject zombiePrefab, List<Transform> spawnPoints)
        {
            _zombiePrefab = zombiePrefab;
            _spawnPoints = spawnPoints ?? new List<Transform>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                ResetMatchSpawnersAuthoritative();
            }
        }

        private void Start()
        {
            if (!IsSpawned)
            {
                ResetMatchSpawnersAuthoritative();
            }
        }

        public void ResetMatchSpawnersAuthoritative()
        {
            _activeSpawnerCount = 0;
            _lastDefenseWaveStarted = 0;
            _totalKilledThisMatch = 0;
            _spawnTimer = 1.5f;

            _spawnerActivationOrder.Clear();
            for (int i = 0; i < _spawnPoints.Count; i++)
            {
                _spawnerActivationOrder.Add(i);
            }

            // Shuffle activation order each match so Wave 1 opens from a fresh perimeter gate
            for (int i = _spawnerActivationOrder.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (_spawnerActivationOrder[i], _spawnerActivationOrder[j]) = (_spawnerActivationOrder[j], _spawnerActivationOrder[i]);
            }
        }

        private void Update()
        {
            if (IsSpawned && !IsServer) return;
            if (!HeatwaveHazardManager.IsPveNoFloodMode) return;
            if (FactionManager.Instance != null && FactionManager.Instance.IsMatchEnded) return;
            if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.IsPreMatchFrozen) return;
            if (Scorched.Survival.ScorchedMatchModifierManager.IsRevealFreezeActive) return;

            var hazard = HeatwaveHazardManager.Instance;
            if (hazard == null) return;

            if (hazard.CurrentMatchPhase != MatchPhase.HeatwaveActive)
            {
                return;
            }

            int wave = Mathf.Max(1, hazard.CurrentWaveNumber);
            if (wave != _lastDefenseWaveStarted)
            {
                OnDefenseWaveEnteredServer(wave);
            }

            if (_activeSpawnerCount <= 0 || _spawnPoints.Count == 0 || _zombiePrefab == null) return;

            _spawnTimer -= Time.deltaTime;
            if (_spawnTimer > 0f) return;

            int liveCap = ComputeLiveZombieCap(wave);
            if (PveZombieController.ActiveZombies.Count >= liveCap)
            {
                _spawnTimer = 1.5f;
                return;
            }

            SpawnBurstFromActiveSpawners(wave, liveCap);
            _spawnTimer = Mathf.Max(2.2f, _spawnIntervalSeconds - (wave - 1) * 0.35f);
        }

        private void OnDefenseWaveEnteredServer(int waveNumber)
        {
            _lastDefenseWaveStarted = waveNumber;
            _activeSpawnerCount = Mathf.Clamp(waveNumber, 1, Mathf.Max(1, _spawnerActivationOrder.Count));
            _spawnTimer = 0.25f;

            string newlyActivated = "";
            if (_activeSpawnerCount - 1 < _spawnerActivationOrder.Count)
            {
                Transform pt = _spawnPoints[_spawnerActivationOrder[_activeSpawnerCount - 1]];
                if (pt != null) newlyActivated = pt.name.ToUpperInvariant();
            }

            string msg = string.IsNullOrEmpty(newlyActivated)
                ? $"WAVE {waveNumber} DEFENSE // {_activeSpawnerCount} ZOMBIE BREACH(ES) ACTIVE!"
                : $"WAVE {waveNumber} DEFENSE // BREACH OPENED: {newlyActivated} ({_activeSpawnerCount}/{_spawnPoints.Count} ACTIVE)";

            if (IsSpawned) BroadcastWaveBreachClientRpc(msg);
            else ScorchedHUDController.Instance?.ShowAlertBanner(msg, 5.0f);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastWaveBreachClientRpc(string message)
        {
            ScorchedHUDController.Instance?.ShowAlertBanner(message, 5.0f);
        }

        private int ComputeLiveZombieCap(int wave)
        {
            int playerCount = Mathf.Max(1, PlayerHealthController.ActiveInstances.Count);
            int baseCap = playerCount <= 1 ? _baseMaxConcurrentSolo : _baseMaxConcurrentSquad;
            return baseCap + (wave - 1) * 3;
        }

        private void SpawnBurstFromActiveSpawners(int wave, int liveCap)
        {
            int budget = Mathf.Min(Mathf.Clamp(_activeSpawnerCount, 1, 3), liveCap - PveZombieController.ActiveZombies.Count);
            for (int b = 0; b < budget; b++)
            {
                int slot = Random.Range(0, Mathf.Min(_activeSpawnerCount, _spawnerActivationOrder.Count));
                Transform spawner = _spawnPoints[_spawnerActivationOrder[slot]];
                if (spawner == null) continue;

                Vector3 offset = new Vector3(Random.Range(-2.8f, 2.8f), 0f, Random.Range(-2.8f, 2.8f));
                Vector3 spawnPos = spawner.position + offset;
                if (NavMesh.SamplePosition(spawnPos, out NavMeshHit hit, 6.0f, NavMesh.AllAreas))
                {
                    spawnPos = hit.position;
                }

                SpawnSingleZombieServer(spawnPos, spawner.rotation);
            }
        }

        public PveZombieController SpawnSingleZombieServer(Vector3 position, Quaternion rotation)
        {
            if (_zombiePrefab == null) return null;
            GameObject go = Instantiate(_zombiePrefab, position, rotation);
            var z = go.GetComponent<PveZombieController>();
            var netObj = go.GetComponent<NetworkObject>();
            if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && !netObj.IsSpawned)
            {
                netObj.Spawn(true);
            }
            return z;
        }

        public void NotifyZombieKilledServer()
        {
            _totalKilledThisMatch++;
        }
    }
}
