using System;
using System.Collections.Generic;
using ClashRoyale.CameraSystem;
using ClashRoyale.Combat;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using ClashRoyale.Player;
using ClashRoyale.UI;
using ClashRoyale.Units;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace ClashRoyale.Multiplayer
{
    /// <summary>
    /// Networked match coordinator for SampleScene (Phase 2 + 3 + 4).
    /// Host: authoritative simulation (own team = Player, guest = Enemy); owns guest elixir,
    /// hand/draw queue, deploy validation, spawns guest units and broadcasts snapshots/events.
    /// Client: presentation-only (local team = Enemy, camera flipped 180, AI disabled);
    /// sends deploy/possession input requests, renders puppets/towers/spells/projectiles from host data.
    /// Phase 3: simultaneous first-person possession - host drives guest-possessed units from guest input.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkMatchController : MonoBehaviour
    {
        public static NetworkMatchController Instance { get; private set; }

        public const string ReadyMessage = "BR_MatchReady";
        public const string DeployRequestMessage = "BR_MatchDeploy";
        public const string HandMessage = "BR_MatchHand";
        public const string SnapshotMessage = "BR_MatchSnapshot";
        public const string UnitSpawnMessage = "BR_UnitSpawn";
        public const string UnitDespawnMessage = "BR_UnitDespawn";
        public const string SpellCastMessage = "BR_SpellCast";
        public const string SimpleProjectileMessage = "BR_Projectile";
        public const string WeaponProjectileMessage = "BR_WeaponProjectile";
        public const string SplashProjectileMessage = "BR_SplashProjectile";
        public const string MatchEndMessage = "BR_MatchEnd";
        public const string PossessRequestMessage = "BR_PossessRequest";
        public const string PossessInputMessage = "BR_PossessInput";
        public const string PossessStateMessage = "BR_PossessState";

        private const float SnapshotInterval = 0.05f;
        private const float PossessionSnapshotInterval = 1f / 30f;
        private const float PossessionInputTimeout = 1.0f;
        private const float PossessionAttackStartThreshold = 0.02f;
        private const float PuppetMissingGraceSeconds = 0.5f;
        private const int MaxSnapshotUnits = 120;
        private const int SnapshotBufferSize = 8192;

        public static bool IsNetworkMatch
        {
            get
            {
                if (Instance != null) return true;
                NetworkSessionManager session = NetworkSessionManager.Instance;
                return session != null && session.State == SessionState.InMatch;
            }
        }

        public static bool IsHost
        {
            get
            {
                NetworkSessionManager session = NetworkSessionManager.Instance;
                return session != null && session.State == SessionState.InMatch && session.IsHost;
            }
        }

        public static bool IsClient
        {
            get
            {
                NetworkSessionManager session = NetworkSessionManager.Instance;
                return session != null && session.State == SessionState.InMatch && !session.IsHost;
            }
        }

        /// <summary>Client renders host-authoritative state; its local gameplay simulation is off.</summary>
        public static bool PresentationOnly => IsClient;

        /// <summary>Local player's team in the current networked match (host = Player/blue, guest = Enemy/red).</summary>
        public static TeamSide LocalTeam
        {
            get
            {
                NetworkSessionManager session = NetworkSessionManager.Instance;
                if (session != null && !session.IsHost
                    && (session.State == SessionState.InMatch || session.State == SessionState.Reconnecting))
                {
                    return TeamSide.Enemy;
                }
                return IsClient ? TeamSide.Enemy : TeamSide.Player;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallSceneHook()
        {
            SceneManager.sceneLoaded -= HandleSceneLoadedStatic;
            SceneManager.sceneLoaded += HandleSceneLoadedStatic;
        }

        private static void HandleSceneLoadedStatic(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "MainMenu") return;
            NetworkSessionManager session = NetworkSessionManager.Instance;
            if (session == null || session.State != SessionState.InMatch) return;
            if (Instance != null) return;

            GameObject go = new GameObject("NetworkMatchController");
            go.AddComponent<NetworkMatchController>();
        }

        private NetworkSessionManager _session;
        private MatchManager _matchManager;
        private ArenaGrid _arenaGrid;
        private UnitSpawner _unitSpawner;
        private CardDeckManager _deckManager;
        private CardDatabase _database;
        private Dictionary<string, UnitStats> _catalog;
        private UnitController _prefab;
        private PossessionController _possessionController;
        private MatchHUD _hud;

        private bool _isHost;
        private bool _started;
        private bool _handlersRegistered;
        private bool _matchFinished;
        private bool _abandonHandled;
        private bool _hostLeftModalShown;
        private string _lastNetworkStatus;

        private TowerController[] _towers;

        // Host-side state.
        private readonly UnitStats[] _guestHand = new UnitStats[CardDeckManager.HandSize];
        private readonly Queue<UnitStats> _guestDrawQueue = new Queue<UnitStats>();
        private float _guestElixir;
        private int _handRevision;
        private int _nextUnitId;
        private float _nextSnapshotTime;
        private readonly Dictionary<int, UnitController> _hostUnits = new Dictionary<int, UnitController>();
        private UnitController _guestPossessed;
        private int _guestPossessedId;
        private float _guestPossessYaw;
        private Vector3 _guestPossessMove;
        private bool _guestPossessAttack;
        private float _guestPossessInputTime;

        // Client-side state.
        private readonly Dictionary<int, UnitController> _puppets = new Dictionary<int, UnitController>();
        private readonly Dictionary<int, float> _puppetLastSeen = new Dictionary<int, float>();
        private readonly List<int> _pillowKeys = new List<int>();
        private readonly HashSet<int> _seenUnits = new HashSet<int>();
        private int _appliedHandRevision = -1;
        private int _networkPossessedId;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // Resolve host/client role early: units spawned before Start() still register on the host.
            NetworkSessionManager session = NetworkSessionManager.Instance;
            if (session != null && session.State == SessionState.InMatch)
            {
                _session = session;
                _isHost = session.IsHost;
            }
        }

        private void Start()
        {
            NetworkSessionManager session = NetworkSessionManager.Instance;
            if (session == null || session.State != SessionState.InMatch)
            {
                Destroy(gameObject);
                return;
            }

            _session = session;
            _isHost = session.IsHost;
            _matchManager = FindAnyObjectByType<MatchManager>();
            _arenaGrid = FindAnyObjectByType<ArenaGrid>();
            _unitSpawner = FindAnyObjectByType<UnitSpawner>();
            _deckManager = FindAnyObjectByType<CardDeckManager>();
            _possessionController = FindAnyObjectByType<PossessionController>();
            _hud = FindAnyObjectByType<MatchHUD>();
            _prefab = _unitSpawner != null ? _unitSpawner.UnitPrefab : null;
            _database = session.GetCardDatabase();
            if (_database == null) _database = GameSession.Database;
            _catalog = NetworkDeckValidator.BuildCatalogMap(_database);

            CacheTowers();
            RegisterMessageHandlers();

            if (_matchManager != null)
            {
                _matchManager.OnMatchEnded += HandleLocalMatchEnded;
            }
            if (_session != null)
            {
                _session.GuestReconnectStarted += HandleGuestReconnectStarted;
                _session.GuestReconnected += HandleGuestReconnected;
                _session.GuestAbandoned += HandleGuestAbandoned;
                _session.HostLeft += HandleHostLeft;
            }

            if (_isHost)
            {
                InitializeGuestMatchState();
                SendHand();
            }
            else
            {
                SetupClientPresentation();
                SendToHost(ReadyMessage);
            }

            _started = true;
        }

        private void OnDestroy()
        {
            if (_matchManager != null)
            {
                _matchManager.OnMatchEnded -= HandleLocalMatchEnded;
            }
            if (_session != null)
            {
                _session.GuestReconnectStarted -= HandleGuestReconnectStarted;
                _session.GuestReconnected -= HandleGuestReconnected;
                _session.GuestAbandoned -= HandleGuestAbandoned;
                _session.HostLeft -= HandleHostLeft;
            }
            UnregisterMessageHandlers();
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!_started) return;

            if (_isHost)
            {
                if (!_matchFinished && _matchManager != null && _matchManager.IsMatchActive)
                {
                    float dt = Time.deltaTime;
                    if (dt > 0f && _guestElixir < _matchManager.MaxElixir)
                    {
                        float interval = Mathf.Max(0.01f, _matchManager.ElixirRegenInterval);
                        _guestElixir = Mathf.Min(_matchManager.MaxElixir, _guestElixir + dt / interval);
                    }

                    UpdateGuestPossession();

                    if (Time.time >= _nextSnapshotTime)
                    {
                        float interval = _guestPossessed != null && _guestPossessed.IsRemotePossessed
                            ? PossessionSnapshotInterval
                            : SnapshotInterval;
                        _nextSnapshotTime = Time.time + interval;
                        SendSnapshot();
                    }
                }
                else
                {
                    UpdateGuestPossession();
                }

                if (!_matchFinished && _session != null && _session.IsGuestAbandoned)
                {
                    HandleGuestAbandoned();
                }

                if (!_matchFinished && _session != null && _session.IsWaitingForGuestReconnect)
                {
                    int seconds = Mathf.Max(0, Mathf.CeilToInt(_session.GuestReconnectSecondsRemaining));
                    SetNetworkStatus("OPPONENT DISCONNECTED - RECONNECTING IN " + seconds + "S");
                }
                else
                {
                    SetNetworkStatus(null);
                }
            }
            else
            {
                if (!_matchFinished && _session != null && _session.State == SessionState.Reconnecting)
                {
                    SetNetworkStatus("CONNECTION LOST - RECONNECTING...");
                }
                else
                {
                    SetNetworkStatus(null);
                }

                bool hostLeft = !_matchFinished && _session != null
                    && (_session.IsHostLeft || _session.State == SessionState.Offline);
                if (hostLeft && !_hostLeftModalShown)
                {
                    ShowHostLeftOnce();
                }
            }
        }

        private void SetNetworkStatus(string message)
        {
            if (_hud == null) return;
            if (_lastNetworkStatus == message) return;
            _lastNetworkStatus = message;
            if (string.IsNullOrEmpty(message)) _hud.HideNetworkStatus();
            else _hud.ShowNetworkStatus(message);
        }

        private void HandleGuestReconnectStarted()
        {
            if (!_isHost) return;
            ReleaseGuestPossession(true);
        }

        private void HandleGuestReconnected()
        {
            if (!_isHost) return;
            SetNetworkStatus(null);
        }

        private void HandleGuestAbandoned()
        {
            if (!_isHost) return;
            if (_abandonHandled || _matchFinished) return;
            _abandonHandled = true;
            ReleaseGuestPossession(true);
            _matchFinished = true;
            if (_matchManager != null)
            {
                _matchManager.ForceEnd(TeamSide.Player);
            }
            _session?.NotifyHostMatchEnded();
            SetNetworkStatus(null);
            if (_hud == null) _hud = FindAnyObjectByType<MatchHUD>();
            if (_hud != null) _hud.ShowGuestAbandonedWin();
        }

        private void HandleHostLeft()
        {
            if (_isHost) return;
            ShowHostLeftOnce();
        }

        private void ShowHostLeftOnce()
        {
            if (_hostLeftModalShown) return;
            _hostLeftModalShown = true;
            ClearClientPossession(true);
            SetNetworkStatus(null);
            if (_hud == null) _hud = FindAnyObjectByType<MatchHUD>();
            if (_hud != null) _hud.ShowHostLeftModal();
        }

        #region Setup

        private void CacheTowers()
        {
            TowerController[] found = FindObjectsByType<TowerController>(FindObjectsInactive.Include);
            List<TowerController> list = new List<TowerController>(found.Length);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null) list.Add(found[i]);
            }
            list.Sort((a, b) => TowerSortKey(a).CompareTo(TowerSortKey(b)));
            _towers = list.ToArray();
        }

        private static int TowerSortKey(TowerController t)
        {
            return (int)t.Team * 100 + (t.IsKingTower ? 10 : 0) + (int)t.Lane;
        }

        private void SetupClientPresentation()
        {
            if (_matchManager != null) _matchManager.EnableNetworkPresentation();

            for (int i = 0; i < _towers.Length; i++)
            {
                TowerController tower = _towers[i];
                if (tower != null && tower.Health != null) tower.Health.SetNetworkPuppet(true);
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                ArenaCameraController cameraController = cam.GetComponent<ArenaCameraController>();
                if (cameraController != null) cameraController.SetEnemyPerspective(true);
            }

            ArenaGridCursor cursor = FindAnyObjectByType<ArenaGridCursor>();
            if (cursor != null) cursor.SetActiveTeam(TeamSide.Enemy);
        }

        private void InitializeGuestMatchState()
        {
            List<UnitStats> deck = null;
            if (_session.TryGetGuestData(out NetworkPlayerData guestData))
            {
                NetworkDeckValidator.TryResolveDeck(guestData.deckCardIds, _database, out deck, out string error);
                if (deck == null) Debug.LogWarning("[Multiplayer] Guest deck resolve failed: " + error);
            }

            if (deck == null || deck.Count != NetworkDeckValidator.DeckSize)
            {
                if (_database != null && _database.presets != null && _database.presets.Count > 0
                    && _database.presets[0] != null && _database.presets[0].cards != null
                    && _database.presets[0].cards.Count == NetworkDeckValidator.DeckSize)
                {
                    deck = new List<UnitStats>(_database.presets[0].cards);
                }
                else if (GameSession.ActiveDeck != null && GameSession.ActiveDeck.Count == NetworkDeckValidator.DeckSize)
                {
                    deck = new List<UnitStats>(GameSession.ActiveDeck);
                }
            }

            _guestHand[0] = _guestHand[1] = _guestHand[2] = _guestHand[3] = null;
            _guestDrawQueue.Clear();

            if (deck != null && deck.Count == NetworkDeckValidator.DeckSize)
            {
                System.Random rng = new System.Random(_session.MatchSeed ^ 0x2F6E2B1);
                for (int i = deck.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (deck[i], deck[j]) = (deck[j], deck[i]);
                }
                for (int i = 0; i < CardDeckManager.HandSize; i++) _guestHand[i] = deck[i];
                for (int i = CardDeckManager.HandSize; i < deck.Count; i++) _guestDrawQueue.Enqueue(deck[i]);
            }

            _guestElixir = _matchManager != null ? _matchManager.StartingElixir : 5f;
            _nextSnapshotTime = 0f;
        }

        #endregion

        #region Labels / Messaging

        private void RegisterMessageHandlers()
        {
            if (_handlersRegistered) return;
            CustomMessagingManager messenger = NetworkManager.Singleton != null ? NetworkManager.Singleton.CustomMessagingManager : null;
            if (messenger == null) return;

            try
            {
                messenger.RegisterNamedMessageHandler(ReadyMessage, HandleReadyMessage);
                messenger.RegisterNamedMessageHandler(DeployRequestMessage, HandleDeployRequestMessage);
                messenger.RegisterNamedMessageHandler(HandMessage, HandleHandMessage);
                messenger.RegisterNamedMessageHandler(SnapshotMessage, HandleSnapshotMessage);
                messenger.RegisterNamedMessageHandler(UnitSpawnMessage, HandleUnitSpawnMessage);
                messenger.RegisterNamedMessageHandler(UnitDespawnMessage, HandleUnitDespawnMessage);
                messenger.RegisterNamedMessageHandler(SpellCastMessage, HandleSpellCastMessage);
                messenger.RegisterNamedMessageHandler(SimpleProjectileMessage, HandleSimpleProjectileMessage);
                messenger.RegisterNamedMessageHandler(WeaponProjectileMessage, HandleWeaponProjectileMessage);
                messenger.RegisterNamedMessageHandler(SplashProjectileMessage, HandleSplashProjectileMessage);
                messenger.RegisterNamedMessageHandler(MatchEndMessage, HandleMatchEndMessage);
                messenger.RegisterNamedMessageHandler(PossessRequestMessage, HandlePossessRequestMessage);
                messenger.RegisterNamedMessageHandler(PossessInputMessage, HandlePossessInputMessage);
                messenger.RegisterNamedMessageHandler(PossessStateMessage, HandlePossessStateMessage);
                _handlersRegistered = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Match message registration failed: " + ex.Message);
            }
        }

        private void UnregisterMessageHandlers()
        {
            if (!_handlersRegistered) return;
            _handlersRegistered = false;

            CustomMessagingManager messenger = NetworkManager.Singleton != null ? NetworkManager.Singleton.CustomMessagingManager : null;
            if (messenger == null) return;

            TryUnregister(messenger, ReadyMessage);
            TryUnregister(messenger, DeployRequestMessage);
            TryUnregister(messenger, HandMessage);
            TryUnregister(messenger, SnapshotMessage);
            TryUnregister(messenger, UnitSpawnMessage);
            TryUnregister(messenger, UnitDespawnMessage);
            TryUnregister(messenger, SpellCastMessage);
            TryUnregister(messenger, SimpleProjectileMessage);
            TryUnregister(messenger, WeaponProjectileMessage);
            TryUnregister(messenger, SplashProjectileMessage);
            TryUnregister(messenger, MatchEndMessage);
            TryUnregister(messenger, PossessRequestMessage);
            TryUnregister(messenger, PossessInputMessage);
            TryUnregister(messenger, PossessStateMessage);
        }

        private static void TryUnregister(CustomMessagingManager messenger, string name)
        {
            try
            {
                messenger.UnregisterNamedMessageHandler(name);
            }
            catch
            {
                // Manager already shut down / handler gone.
            }
        }

        private void SendToGuest(string messageName, FastBufferWriter writer)
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            IReadOnlyList<ulong> ids = nm.ConnectedClientsIds;
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] == nm.LocalClientId) continue;
                nm.CustomMessagingManager.SendNamedMessage(messageName, ids[i], writer);
            }
        }

        private void SendToHost(string messageName)
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;
            try
            {
                using (var writer = new FastBufferWriter(8, Allocator.Temp))
                {
                    writer.WriteValueSafe((byte)1);
                    nm.CustomMessagingManager.SendNamedMessage(messageName, NetworkManager.ServerClientId, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send " + messageName + ": " + ex.Message);
            }
        }

        private UnitStats ResolveCard(string id)
        {
            if (string.IsNullOrEmpty(id) || _catalog == null) return null;
            return _catalog.TryGetValue(id, out UnitStats card) ? card : null;
        }

        #endregion

        #region Host: hand + snapshot

        private void SendHand()
        {
            if (!_isHost) return;

            _handRevision++;
            try
            {
                using (var writer = new FastBufferWriter(512, Allocator.Temp))
                {
                    writer.WriteValueSafe(_handRevision);
                    for (int i = 0; i < CardDeckManager.HandSize; i++)
                    {
                        writer.WriteValueSafe(_guestHand[i] != null ? _guestHand[i].unitName : string.Empty, true);
                    }
                    string nextId = _guestDrawQueue.Count > 0 && _guestDrawQueue.Peek() != null
                        ? _guestDrawQueue.Peek().unitName
                        : string.Empty;
                    writer.WriteValueSafe(nextId, true);
                    SendToGuest(HandMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send hand: " + ex.Message);
            }
        }

        private void SendSnapshot()
        {
            if (!_isHost || _matchManager == null) return;

            try
            {
                using (var writer = new FastBufferWriter(SnapshotBufferSize, Allocator.Temp))
                {
                    writer.WriteValueSafe((byte)_matchManager.Phase);
                    writer.WriteValueSafe(_matchManager.RemainingTime);
                    writer.WriteValueSafe((byte)Mathf.Clamp(_matchManager.PlayerScore, 0, 255));
                    writer.WriteValueSafe((byte)Mathf.Clamp(_matchManager.EnemyScore, 0, 255));
                    writer.WriteValueSafe(_guestElixir);

                    int towerCount = _towers != null ? _towers.Length : 0;
                    writer.WriteValueSafe((byte)towerCount);
                    for (int i = 0; i < towerCount; i++)
                    {
                        TowerController t = _towers[i];
                        float hp = t != null && t.Health != null ? t.Health.CurrentHealth : 0f;
                        byte active = t != null && t.IsWeaponActive ? (byte)1 : (byte)0;
                        byte alive = t != null && t.IsAlive ? (byte)1 : (byte)0;
                        writer.WriteValueSafe(hp);
                        writer.WriteValueSafe(active);
                        writer.WriteValueSafe(alive);
                    }

                    // Collect alive host units.
                    _pillowKeys.Clear();
                    List<UnitController> units = new List<UnitController>(_hostUnits.Count);
                    foreach (KeyValuePair<int, UnitController> kv in _hostUnits)
                    {
                        if (kv.Value == null) continue;
                        _pillowKeys.Add(kv.Key);
                        if (units.Count < MaxSnapshotUnits) units.Add(kv.Value);
                    }
                    for (int i = 0; i < _pillowKeys.Count; i++)
                    {
                        if (_hostUnits.TryGetValue(_pillowKeys[i], out UnitController u) && u == null) _hostUnits.Remove(_pillowKeys[i]);
                    }

                    writer.WriteValueSafe((ushort)units.Count);
                    for (int i = 0; i < units.Count; i++)
                    {
                        UnitController u = units[i];
                        Vector3 pos = u.transform.position;
                        writer.WriteValueSafe(u.NetworkId);
                        writer.WriteValueSafe(pos.x);
                        writer.WriteValueSafe(pos.y);
                        writer.WriteValueSafe(pos.z);
                        writer.WriteValueSafe(u.transform.eulerAngles.y);
                        writer.WriteValueSafe(u.CurrentHealth);
                        writer.WriteValueSafe(u.AttackAnimationRemaining);
                        writer.WriteValueSafe(u.AttackAnimationDuration);
                        byte flags = 0;
                        if (u.IsPuppetMovingHint) flags |= 1;
                        if (u.IsJumping) flags |= 2;
                        writer.WriteValueSafe(flags);
                        writer.WriteValueSafe(u.AttackCycle01);
                        writer.WriteValueSafe(u.JumpProgress);
                    }

                    SendToGuest(SnapshotMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send snapshot: " + ex.Message);
            }
        }

        #endregion

        #region Host: unit registry

        /// <summary>Called by UnitController.Initialize on the host after every unit spawn.</summary>
        public void RegisterHostUnit(UnitController unit)
        {
            if (!_isHost || unit == null || unit.NetworkId != 0) return;

            int id = ++_nextUnitId;
            unit.AssignNetworkId(id);
            _hostUnits[id] = unit;
            SendUnitSpawn(id, unit);
        }

        private void SendUnitSpawn(int id, UnitController unit)
        {
            if (unit == null) return;
            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    Vector3 pos = unit.transform.position;
                    writer.WriteValueSafe(id);
                    writer.WriteValueSafe(unit.Stats != null ? unit.Stats.unitName : string.Empty, true);
                    writer.WriteValueSafe((byte)unit.Team);
                    writer.WriteValueSafe(pos.x);
                    writer.WriteValueSafe(pos.y);
                    writer.WriteValueSafe(pos.z);
                    writer.WriteValueSafe(unit.transform.eulerAngles.y);
                    SendToGuest(UnitSpawnMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send unit spawn: " + ex.Message);
            }
        }

        private void ResendHostUnitSpawns()
        {
            if (!_isHost) return;
            _pillowKeys.Clear();
            foreach (KeyValuePair<int, UnitController> kv in _hostUnits) _pillowKeys.Add(kv.Key);
            for (int i = 0; i < _pillowKeys.Count; i++)
            {
                int id = _pillowKeys[i];
                if (_hostUnits.TryGetValue(id, out UnitController unit) && unit != null && unit.IsAlive)
                {
                    SendUnitSpawn(id, unit);
                }
            }
        }

        public void NotifyHostUnitDied(UnitController unit)
        {
            if (!_isHost || unit == null || unit.NetworkId == 0) return;
            int id = unit.NetworkId;
            if (_guestPossessed == unit || _guestPossessedId == id) ReleaseGuestPossession(false);
            _hostUnits.Remove(id);
            SendUnitDespawn(id, false);
        }

        public void NotifyHostUnitRemoved(UnitController unit)
        {
            if (!_isHost || unit == null || unit.NetworkId == 0) return;
            int id = unit.NetworkId;
            if (_guestPossessed == unit || _guestPossessedId == id) ReleaseGuestPossession(false);
            _hostUnits.Remove(id);
            SendUnitDespawn(id, true);
        }

        private void SendUnitDespawn(int id, bool instant)
        {
            try
            {
                using (var writer = new FastBufferWriter(32, Allocator.Temp))
                {
                    writer.WriteValueSafe(id);
                    writer.WriteValueSafe(instant ? (byte)1 : (byte)0);
                    SendToGuest(UnitDespawnMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send unit despawn: " + ex.Message);
            }
        }

        #endregion

        #region Host: guest deploy validation + spawning

        private void HandleReadyMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!_isHost) return;
            SendHand();
            ResendHostUnitSpawns();
            SendSnapshot();
        }

        #region Host: guest possession

        private void HandlePossessRequestMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!_isHost) return;
            try
            {
                reader.ReadValueSafe(out byte action);
                reader.ReadValueSafe(out int unitNetworkId);
                if (action == 1) TryBeginGuestPossession(unitNetworkId);
                else ReleaseGuestPossession(true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read possess request: " + ex.Message);
            }
        }

        private void HandlePossessInputMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!_isHost) return;
            try
            {
                reader.ReadValueSafe(out float yaw);
                reader.ReadValueSafe(out float moveX);
                reader.ReadValueSafe(out float moveZ);
                reader.ReadValueSafe(out byte attack);
                if (_guestPossessed == null || !_guestPossessed.IsRemotePossessed) return;

                _guestPossessYaw = yaw;
                _guestPossessMove = new Vector3(moveX, 0f, moveZ);
                _guestPossessAttack = attack != 0;
                _guestPossessInputTime = Time.time;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read possess input: " + ex.Message);
            }
        }

        private void TryBeginGuestPossession(int unitNetworkId)
        {
            if (_matchFinished || _matchManager == null || !_matchManager.IsMatchActive)
            {
                SendPossessState(0, 0f);
                return;
            }

            if (!_hostUnits.TryGetValue(unitNetworkId, out UnitController unit)
                || unit == null || !unit.IsAlive || !unit.IsPossessable
                || unit.Team != TeamSide.Enemy || unit.IsNetworkPuppet
                || unit.IsPossessed || unit.IsRemotePossessed)
            {
                SendPossessState(0, 0f);
                return;
            }

            if (_guestPossessed != null)
            {
                if (_guestPossessedId == unitNetworkId && _guestPossessed.IsRemotePossessed) return;
                ReleaseGuestPossession(true);
            }

            _guestPossessed = unit;
            _guestPossessedId = unitNetworkId;
            _guestPossessYaw = unit.transform.eulerAngles.y;
            _guestPossessMove = Vector3.zero;
            _guestPossessAttack = false;
            _guestPossessInputTime = Time.time;
            unit.SetPossessed(true, false);
            _nextSnapshotTime = Mathf.Min(_nextSnapshotTime <= 0f ? Time.time : _nextSnapshotTime, Time.time + PossessionSnapshotInterval);
            SendPossessState(unitNetworkId, _guestPossessYaw);
        }

        public bool ReleaseGuestPossession(bool restoreUnit)
        {
            if (!_isHost) return false;
            UnitController unit = _guestPossessed;
            int id = _guestPossessedId;
            if (unit == null && id == 0) return false;

            _guestPossessed = null;
            _guestPossessedId = 0;
            _guestPossessMove = Vector3.zero;
            _guestPossessAttack = false;

            if (unit != null && restoreUnit && unit.IsRemotePossessed && unit.IsAlive)
            {
                unit.SetPossessed(false);
            }
            if (id != 0) SendPossessState(-id, 0f);
            return true;
        }

        private void UpdateGuestPossession()
        {
            if (_guestPossessed == null)
            {
                if (_guestPossessedId != 0) _guestPossessedId = 0;
                return;
            }

            if (_matchFinished || _matchManager == null || !_matchManager.IsMatchActive
                || !_guestPossessed.IsAlive
                || !_hostUnits.TryGetValue(_guestPossessedId, out UnitController current)
                || current != _guestPossessed)
            {
                ReleaseGuestPossession(false);
                return;
            }

            if (!_guestPossessed.IsRemotePossessed) return;

            bool timedOut = Time.time - _guestPossessInputTime > PossessionInputTimeout;
            Vector3 move = timedOut ? Vector3.zero : _guestPossessMove;
            _guestPossessed.SetYaw(_guestPossessYaw);
            _guestPossessed.SetManualMoveInput(move);

            if (!timedOut && _guestPossessAttack)
            {
                float range = _guestPossessed.Stats != null ? _guestPossessed.Stats.attackRange : 1f;
                Vector3 aimPoint = _guestPossessed.transform.position
                    + _guestPossessed.transform.forward * Mathf.Max(2f, range);
                _guestPossessed.TryManualAttack(aimPoint);
            }
        }

        private void SendPossessState(int unitNetworkId, float yaw)
        {
            try
            {
                using (var writer = new FastBufferWriter(32, Allocator.Temp))
                {
                    writer.WriteValueSafe(unitNetworkId);
                    writer.WriteValueSafe(yaw);
                    SendToGuest(PossessStateMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send possess state: " + ex.Message);
            }
        }

        #endregion

        private void HandleDeployRequestMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (!_isHost) return;

            try
            {
                reader.ReadValueSafe(out int slot);
                reader.ReadValueSafe(out string cardName, true);
                reader.ReadValueSafe(out int gx);
                reader.ReadValueSafe(out int gy);
                TryExecuteGuestDeploy(slot, cardName, new Vector2Int(gx, gy));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read deploy request: " + ex.Message);
            }
        }

        private void TryExecuteGuestDeploy(int slot, string cardName, Vector2Int coords)
        {
            if (_matchManager == null || _arenaGrid == null || _prefab == null) return;
            if (!_matchManager.IsMatchActive) return;
            if (slot < 0 || slot >= CardDeckManager.HandSize) return;

            UnitStats card = _guestHand[slot];
            if (card == null) return;
            if (!string.Equals(card.unitName, cardName, StringComparison.Ordinal)) return;
            if (Mathf.FloorToInt(_guestElixir) < card.elixirCost) return;
            if (!_arenaGrid.IsInBounds(coords)) return;

            // Client sends final coords: footprint origin (already clamped) for troops/buildings/Log,
            // raw target tile for free-cast spells. Validate as-is, never re-shift.
            Vector2Int deployCoords = coords;
            if (!_arenaGrid.IsInBounds(deployCoords)) return;

            bool validPlacement;
            if (card.canDeployAnywhere)
            {
                validPlacement = true;
            }
            else if (card.category == CardCategory.Spell)
            {
                validPlacement = card.isLineKnockbackSpell
                    ? _arenaGrid.CanDeployAt(deployCoords, TeamSide.Enemy)
                    : _arenaGrid.CanCastOwnSideSpell(deployCoords, TeamSide.Enemy);
            }
            else if (card.category == CardCategory.Building)
            {
                validPlacement = _arenaGrid.CanDeployFootprint(deployCoords, TeamSide.Enemy, card.footprintTiles);
            }
            else
            {
                validPlacement = _arenaGrid.CanDeployAt(deployCoords, TeamSide.Enemy);
            }
            if (!validPlacement) return;

            Vector3 centerWorld = card.category == CardCategory.Building
                ? _arenaGrid.GetFootprintCenter(deployCoords, card.footprintTiles, 0.04f)
                : _arenaGrid.GridToWorld(deployCoords, 0.04f);

            if (card.category == CardCategory.Spell)
            {
                _guestElixir = Mathf.Max(0f, _guestElixir - card.elixirCost);
                SpellEffect.Cast(card, centerWorld, TeamSide.Enemy, _prefab);
                CycleGuestHand(slot);
                return;
            }

            if (!card.isFlying &&
                !NavMesh.SamplePosition(centerWorld, out NavMeshHit navHit, 1.0f, NavMesh.AllAreas) &&
                !NavMesh.SamplePosition(centerWorld, out navHit, 3.0f, NavMesh.AllAreas))
            {
                return;
            }

            _guestElixir = Mathf.Max(0f, _guestElixir - card.elixirCost);

            if (card.unitName == "Goblin Gang" && card.secondarySpawnUnit != null && card.secondarySpawnCount > 0)
            {
                SpawnGoblinGang(card, centerWorld, TeamSide.Enemy);
                CycleGuestHand(slot);
                return;
            }

            List<UnitController> primary = SpawnGroup(card, card.spawnCount, centerWorld, TeamSide.Enemy, 0f);
            if (card.secondarySpawnUnit != null && card.secondarySpawnCount > 0 && card.periodicSpawnInterval <= 0f)
            {
                Vector3 behind = centerWorld + Vector3.forward * 0.85f;
                List<UnitController> secondary = SpawnGroup(card.secondarySpawnUnit, card.secondarySpawnCount, behind, TeamSide.Enemy, 0.25f);
                if (primary.Count > 0)
                {
                    for (int i = 0; i < secondary.Count; i++) secondary[i].SetSpawnParent(primary[0]);
                }
            }

            CycleGuestHand(slot);
        }

        private void CycleGuestHand(int slot)
        {
            if (slot < 0 || slot >= CardDeckManager.HandSize) return;
            UnitStats played = _guestHand[slot];
            if (_guestDrawQueue.Count > 0)
            {
                _guestHand[slot] = _guestDrawQueue.Dequeue();
                _guestDrawQueue.Enqueue(played);
            }
            SendHand();
        }

        private List<UnitController> SpawnGoblinGang(UnitStats card, Vector3 center, TeamSide team)
        {
            List<Vector3> frontOffsets = new List<Vector3>();
            List<Vector3> backOffsets = new List<Vector3>();
            for (int i = 0; i < card.spawnCount; i++) frontOffsets.Add(UnitSpawner.GetGoblinGangOffset(i, true, team));
            for (int i = 0; i < card.secondarySpawnCount; i++) backOffsets.Add(UnitSpawner.GetGoblinGangOffset(i, false, team));

            List<UnitController> primary = SpawnGroupWithOffsets(card, frontOffsets, center, team, true);
            List<UnitController> secondary = SpawnGroupWithOffsets(card.secondarySpawnUnit, backOffsets, center, team, false);
            if (primary.Count > 0)
            {
                for (int i = 0; i < secondary.Count; i++) secondary[i].SetSpawnParent(primary[0]);
            }
            return primary;
        }

        private List<UnitController> SpawnGroupWithOffsets(UnitStats stats, IReadOnlyList<Vector3> offsets, Vector3 center, TeamSide team, bool triggerSpawnEffectsOnFirst)
        {
            List<UnitController> spawnedList = new List<UnitController>();
            for (int i = 0; i < offsets.Count; i++)
            {
                Vector3 pos = center + offsets[i];
                if (!stats.isFlying && stats.category != CardCategory.Building &&
                    (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas) ||
                     NavMesh.SamplePosition(pos, out hit, 3.0f, NavMesh.AllAreas)))
                {
                    pos = hit.position;
                }

                UnitController spawned = Instantiate(_prefab, pos, TeamSpawnRotation(team));
                spawned.name = $"{team}_{stats.unitName}";
                spawned.Initialize(team, stats, triggerSpawnEffectsOnFirst && i == 0);
                spawnedList.Add(spawned);
            }
            return spawnedList;
        }

        private List<UnitController> SpawnGroup(UnitStats stats, int count, Vector3 center, TeamSide team, float ringOffset)
        {
            List<UnitController> spawnedList = new List<UnitController>();
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = UnitSpawner.GetFormationOffset(stats, i, count, team);
                Vector3 pos = center + offset;
                if (!stats.isFlying && stats.category != CardCategory.Building &&
                    (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.5f, NavMesh.AllAreas) ||
                     NavMesh.SamplePosition(pos, out hit, 3.0f, NavMesh.AllAreas)))
                {
                    pos = hit.position;
                }

                UnitController spawned = Instantiate(_prefab, pos, TeamSpawnRotation(team));
                spawned.name = $"{team}_{stats.unitName}";
                spawned.Initialize(team, stats, i == 0);
                spawnedList.Add(spawned);
            }
            return spawnedList;
        }

        private static Quaternion TeamSpawnRotation(TeamSide team)
        {
            // Enemy units face the Player side (-Z), matching the single-player AI spawners.
            return team == TeamSide.Enemy ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
        }

        #endregion

        #region Host broadcasts (spells / projectiles / match end)

        public void BroadcastSpellCast(UnitStats stats, Vector3 targetWorldPos, TeamSide team)
        {
            if (!_isHost || stats == null) return;

            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(stats.unitName, true);
                    writer.WriteValueSafe((byte)team);
                    writer.WriteValueSafe(targetWorldPos.x);
                    writer.WriteValueSafe(targetWorldPos.y);
                    writer.WriteValueSafe(targetWorldPos.z);
                    SendToGuest(SpellCastMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to broadcast spell: " + ex.Message);
            }
        }

        public void BroadcastSimpleProjectile(Vector3 origin, Vector3 destination, float speed, ProjectileVisualType visualType, TeamSide team, float visualScale)
        {
            if (!_isHost) return;

            try
            {
                using (var writer = new FastBufferWriter(128, Allocator.Temp))
                {
                    writer.WriteValueSafe(origin.x);
                    writer.WriteValueSafe(origin.y);
                    writer.WriteValueSafe(origin.z);
                    writer.WriteValueSafe(destination.x);
                    writer.WriteValueSafe(destination.y);
                    writer.WriteValueSafe(destination.z);
                    writer.WriteValueSafe(speed);
                    writer.WriteValueSafe((byte)visualType);
                    writer.WriteValueSafe((byte)team);
                    writer.WriteValueSafe(visualScale);
                    SendToGuest(SimpleProjectileMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to broadcast projectile: " + ex.Message);
            }
        }

        public void BroadcastWeaponProjectile(byte kind, UnitStats stats, Vector3 origin, Vector3 targetPoint, TeamSide team)
        {
            if (!_isHost || stats == null) return;

            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(kind);
                    writer.WriteValueSafe(stats.unitName, true);
                    writer.WriteValueSafe((byte)team);
                    writer.WriteValueSafe(origin.x);
                    writer.WriteValueSafe(origin.y);
                    writer.WriteValueSafe(origin.z);
                    writer.WriteValueSafe(targetPoint.x);
                    writer.WriteValueSafe(targetPoint.y);
                    writer.WriteValueSafe(targetPoint.z);
                    SendToGuest(WeaponProjectileMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to broadcast weapon projectile: " + ex.Message);
            }
        }

        public void BroadcastSplashProjectile(UnitStats stats, Vector3 origin, Vector3 targetPoint, TeamSide team)
        {
            if (!_isHost || stats == null) return;

            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(stats.unitName, true);
                    writer.WriteValueSafe((byte)team);
                    writer.WriteValueSafe(origin.x);
                    writer.WriteValueSafe(origin.y);
                    writer.WriteValueSafe(origin.z);
                    writer.WriteValueSafe(targetPoint.x);
                    writer.WriteValueSafe(targetPoint.y);
                    writer.WriteValueSafe(targetPoint.z);
                    SendToGuest(SplashProjectileMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to broadcast splash projectile: " + ex.Message);
            }
        }

        private void HandleLocalMatchEnded(TeamSide? winner, int playerScore, int enemyScore)
        {
            if (!_isHost) return;
            _matchFinished = true;
            ReleaseGuestPossession(true);
            _session?.NotifyHostMatchEnded();
            SetNetworkStatus(null);

            try
            {
                using (var writer = new FastBufferWriter(32, Allocator.Temp))
                {
                    sbyte winnerCode = !winner.HasValue ? (sbyte)-1 : (sbyte)(winner.Value == TeamSide.Player ? 0 : 1);
                    writer.WriteValueSafe(winnerCode);
                    writer.WriteValueSafe((byte)Mathf.Clamp(playerScore, 0, 255));
                    writer.WriteValueSafe((byte)Mathf.Clamp(enemyScore, 0, 255));
                    SendToGuest(MatchEndMessage, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send match end: " + ex.Message);
            }
        }

        #endregion

        #region Client handlers

        private void HandleHandMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out int revision);
                if (revision == _appliedHandRevision) return;

                UnitStats[] hand = new UnitStats[CardDeckManager.HandSize];
                for (int i = 0; i < hand.Length; i++)
                {
                    reader.ReadValueSafe(out string id, true);
                    hand[i] = ResolveCard(id);
                }
                reader.ReadValueSafe(out string nextId, true);
                UnitStats next = ResolveCard(nextId);

                _appliedHandRevision = revision;
                if (_deckManager == null) _deckManager = FindAnyObjectByType<CardDeckManager>();
                if (_deckManager != null) _deckManager.ApplyNetworkHand(hand, next);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read hand update: " + ex.Message);
            }
        }

        private void HandleSnapshotMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out byte phaseByte);
                reader.ReadValueSafe(out float remaining);
                reader.ReadValueSafe(out byte hostScore);
                reader.ReadValueSafe(out byte guestScore);
                reader.ReadValueSafe(out float guestElixir);

                if (_matchManager != null)
                {
                    // HUD shows the local player's perspective: guest score / elixir on the left.
                    _matchManager.ApplyNetworkState((MatchPhase)phaseByte, remaining, guestScore, hostScore, guestElixir);
                }

                reader.ReadValueSafe(out byte towerCount);
                for (int i = 0; i < towerCount; i++)
                {
                    reader.ReadValueSafe(out float hp);
                    reader.ReadValueSafe(out byte weaponActive);
                    reader.ReadValueSafe(out byte alive);
                    if (_towers == null || i >= _towers.Length) continue;
                    TowerController tower = _towers[i];
                    if (tower == null || tower.Health == null) continue;

                    tower.Health.ApplyNetworkHealth(hp);
                    if (weaponActive != 0 && !tower.IsWeaponActive && tower.IsAlive)
                    {
                        tower.ActivateKingCannon();
                    }
                }

                reader.ReadValueSafe(out ushort unitCount);
                _seenUnits.Clear();
                float now = Time.time;
                for (int i = 0; i < unitCount; i++)
                {
                    reader.ReadValueSafe(out int id);
                    reader.ReadValueSafe(out float x);
                    reader.ReadValueSafe(out float y);
                    reader.ReadValueSafe(out float z);
                    reader.ReadValueSafe(out float yaw);
                    reader.ReadValueSafe(out float hp);
                    reader.ReadValueSafe(out float attackRemaining);
                    reader.ReadValueSafe(out float attackDuration);
                    reader.ReadValueSafe(out byte flags);
                    reader.ReadValueSafe(out float attackCycle);
                    reader.ReadValueSafe(out float jumpProgress);

                    if (!_puppets.TryGetValue(id, out UnitController unit)) continue;
                    if (unit == null)
                    {
                        _puppets.Remove(id);
                        continue;
                    }

                    bool possessedLocal = _networkPossessedId != 0 && id == _networkPossessedId;
                    float previousAttackRemaining = possessedLocal ? unit.AttackAnimationRemaining : 0f;
                    unit.ApplyNetworkState(new Vector3(x, y, z), yaw, hp, attackRemaining, attackDuration, (flags & 1) != 0,
                        attackCycle, jumpProgress, (flags & 2) != 0);
                    if (possessedLocal && attackRemaining > previousAttackRemaining + PossessionAttackStartThreshold)
                    {
                        if (_possessionController == null) _possessionController = FindAnyObjectByType<PossessionController>();
                        if (_possessionController != null) _possessionController.NotifyNetworkAttackStarted(attackDuration);
                    }
                    _seenUnits.Add(id);
                    _puppetLastSeen[id] = now;
                }

                // Despawn puppets that disappeared from the authoritative snapshot.
                _pillowKeys.Clear();
                foreach (KeyValuePair<int, UnitController> kv in _puppets)
                {
                    if (kv.Value == null || !_seenUnits.Contains(kv.Key)) _pillowKeys.Add(kv.Key);
                }
                for (int i = 0; i < _pillowKeys.Count; i++)
                {
                    int id = _pillowKeys[i];
                    if (_puppets.TryGetValue(id, out UnitController u) && u != null)
                    {
                        float lastSeen = _puppetLastSeen.TryGetValue(id, out float t) ? t : 0f;
                        if (now - lastSeen < PuppetMissingGraceSeconds) continue;
                        _puppets.Remove(id);
                        _puppetLastSeen.Remove(id);
                        if (_networkPossessedId == id)
                        {
                            _networkPossessedId = 0;
                            if (_possessionController != null) _possessionController.HandleNetworkPossessRevoked(id);
                        }
                        u.Health.ApplyNetworkHealth(0f);
                    }
                    else
                    {
                        _puppets.Remove(id);
                        _puppetLastSeen.Remove(id);
                        if (_networkPossessedId == id)
                        {
                            _networkPossessedId = 0;
                            if (_possessionController != null) _possessionController.HandleNetworkPossessRevoked(id);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read snapshot: " + ex.Message);
            }
        }

        private void HandleUnitSpawnMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out int id);
                reader.ReadValueSafe(out string unitName, true);
                reader.ReadValueSafe(out byte teamByte);
                reader.ReadValueSafe(out float x);
                reader.ReadValueSafe(out float y);
                reader.ReadValueSafe(out float z);
                reader.ReadValueSafe(out float yaw);

                UnitStats stats = ResolveCard(unitName);
                if (stats == null || _prefab == null) return;
                if (_puppets.ContainsKey(id)) return;

                TeamSide team = (TeamSide)teamByte;
                UnitController unit = Instantiate(_prefab, new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f));
                unit.name = $"{team}_{stats.unitName}";
                unit.SetNetworkPuppet(true);
                unit.AssignNetworkId(id);
                unit.Initialize(team, stats, false);
                _puppets[id] = unit;
                _puppetLastSeen[id] = Time.time;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read unit spawn: " + ex.Message);
            }
        }

        private void HandleUnitDespawnMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out int id);
                reader.ReadValueSafe(out byte instant);
                _puppets.Remove(id);
                _puppetLastSeen.Remove(id);
                if (_networkPossessedId == id)
                {
                    _networkPossessedId = 0;
                    if (_possessionController == null) _possessionController = FindAnyObjectByType<PossessionController>();
                    if (_possessionController != null) _possessionController.HandleNetworkPossessRevoked(id);
                }
                // The unit may still be referenced through its component lookup if the dictionary entry was already pruned.
                UnitController[] active = UnitController.ActiveUnits.ToArray();
                for (int i = 0; i < active.Length; i++)
                {
                    UnitController u = active[i];
                    if (u == null || u.NetworkId != id) continue;
                    if (instant != 0) u.RemoveForTiebreaker();
                    else if (u.Health != null) u.Health.ApplyNetworkHealth(0f);
                    break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read unit despawn: " + ex.Message);
            }
        }

        private void HandleSpellCastMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out string unitName, true);
                reader.ReadValueSafe(out byte teamByte);
                reader.ReadValueSafe(out float x);
                reader.ReadValueSafe(out float y);
                reader.ReadValueSafe(out float z);
                UnitStats stats = ResolveCard(unitName);
                if (stats == null) return;
                SpellEffect.CastPresentation(stats, new Vector3(x, y, z), (TeamSide)teamByte);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read spell cast: " + ex.Message);
            }
        }

        private void HandleSimpleProjectileMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out float ox);
                reader.ReadValueSafe(out float oy);
                reader.ReadValueSafe(out float oz);
                reader.ReadValueSafe(out float dx);
                reader.ReadValueSafe(out float dy);
                reader.ReadValueSafe(out float dz);
                reader.ReadValueSafe(out float speed);
                reader.ReadValueSafe(out byte visualType);
                reader.ReadValueSafe(out byte team);
                reader.ReadValueSafe(out float scale);
                SimpleProjectile.SpawnPresentation(
                    new Vector3(ox, oy, oz),
                    new Vector3(dx, dy, dz),
                    speed,
                    (ProjectileVisualType)visualType,
                    (TeamSide)team,
                    scale);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read projectile: " + ex.Message);
            }
        }

        private void HandleWeaponProjectileMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out byte kind);
                reader.ReadValueSafe(out string unitName, true);
                reader.ReadValueSafe(out byte teamByte);
                reader.ReadValueSafe(out float ox);
                reader.ReadValueSafe(out float oy);
                reader.ReadValueSafe(out float oz);
                reader.ReadValueSafe(out float tx);
                reader.ReadValueSafe(out float ty);
                reader.ReadValueSafe(out float tz);
                UnitStats stats = ResolveCard(unitName);
                if (stats == null) return;
                WeaponProjectile.CreatePresentation(kind, stats, new Vector3(ox, oy, oz), new Vector3(tx, ty, tz), (TeamSide)teamByte);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read weapon projectile: " + ex.Message);
            }
        }

        private void HandleSplashProjectileMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out string unitName, true);
                reader.ReadValueSafe(out byte teamByte);
                reader.ReadValueSafe(out float ox);
                reader.ReadValueSafe(out float oy);
                reader.ReadValueSafe(out float oz);
                reader.ReadValueSafe(out float tx);
                reader.ReadValueSafe(out float ty);
                reader.ReadValueSafe(out float tz);
                UnitStats stats = ResolveCard(unitName);
                if (stats == null) return;
                SplashProjectile.SpawnPresentation(stats, new Vector3(ox, oy, oz), new Vector3(tx, ty, tz), (TeamSide)teamByte);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read splash projectile: " + ex.Message);
            }
        }

        private void HandleMatchEndMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out sbyte winnerCode);
                reader.ReadValueSafe(out byte hostScore);
                reader.ReadValueSafe(out byte guestScore);
                _matchFinished = true;
                ClearClientPossession(true);
                SetNetworkStatus(null);

                TeamSide? localWinner = null;
                if (winnerCode == 0) localWinner = TeamSide.Enemy; // host won -> local guest lost
                else if (winnerCode == 1) localWinner = TeamSide.Player; // guest won -> local guest won
                if (_matchManager != null)
                {
                    _matchManager.ApplyNetworkEnded(localWinner, guestScore, hostScore);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read match end: " + ex.Message);
            }
        }

        private void HandlePossessStateMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (_isHost) return;

            try
            {
                reader.ReadValueSafe(out int unitId);
                reader.ReadValueSafe(out float yaw);
                if (_possessionController == null) _possessionController = FindAnyObjectByType<PossessionController>();

                if (unitId == 0)
                {
                    if (_possessionController != null) _possessionController.HandleNetworkPossessRejected();
                    return;
                }

                if (unitId < 0)
                {
                    int releasedId = -unitId;
                    if (_networkPossessedId == releasedId)
                    {
                        _networkPossessedId = 0;
                        if (_possessionController != null) _possessionController.HandleNetworkPossessRevoked(releasedId);
                    }
                    return;
                }

                if (!_puppets.TryGetValue(unitId, out UnitController puppet) || puppet == null)
                {
                    SendPossessRequest(false, unitId);
                    return;
                }

                // Set the authoritative client-side id only after the controller entered the
                // FP view: entering may release a previous network view, which resets the id.
                _networkPossessedId = 0;
                if (_possessionController != null) _possessionController.EnterNetworkPossession(puppet, yaw);
                if (_possessionController != null && _possessionController.IsNetworkPossessionView
                    && _possessionController.PossessedUnit == puppet)
                {
                    _networkPossessedId = unitId;
                }
                else
                {
                    SendPossessRequest(false, unitId);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to read possess state: " + ex.Message);
            }
        }

        /// <summary>Clears the client-side possessed puppet id (called by PossessionController on local release).</summary>
        public void NotifyClientPossessionExited()
        {
            _networkPossessedId = 0;
        }

        private void ClearClientPossession(bool notifyRevoked)
        {
            int id = _networkPossessedId;
            _networkPossessedId = 0;
            if (notifyRevoked && id != 0)
            {
                if (_possessionController == null) _possessionController = FindAnyObjectByType<PossessionController>();
                if (_possessionController != null) _possessionController.HandleNetworkPossessRevoked(id);
            }
        }

        #endregion

        #region Client: possession + deploy requests

        /// <summary>Client-sent deploy request; host validates slot/cost/placement and spawns the card.</summary>
        public void SendDeployRequest(int slotIndex, UnitStats card, Vector2Int coords)
        {
            if (_isHost || card == null) return;

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            try
            {
                using (var writer = new FastBufferWriter(256, Allocator.Temp))
                {
                    writer.WriteValueSafe(slotIndex);
                    writer.WriteValueSafe(card.unitName, true);
                    writer.WriteValueSafe(coords.x);
                    writer.WriteValueSafe(coords.y);
                    nm.CustomMessagingManager.SendNamedMessage(DeployRequestMessage, NetworkManager.ServerClientId, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send deploy request: " + ex.Message);
            }
        }

        /// <summary>Client-sent possession request (enter = true / exit = false) for a puppet id.</summary>
        public void SendPossessRequest(bool enter, int unitNetworkId)
        {
            if (_isHost) return;

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            try
            {
                using (var writer = new FastBufferWriter(32, Allocator.Temp))
                {
                    writer.WriteValueSafe((byte)(enter ? 1 : 0));
                    writer.WriteValueSafe(unitNetworkId);
                    nm.CustomMessagingManager.SendNamedMessage(PossessRequestMessage, NetworkManager.ServerClientId, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send possess request: " + ex.Message);
            }
        }

        /// <summary>Client-sent per-frame FP input for the host-possessed unit (~30 Hz while possessing).</summary>
        public void SendPossessInput(float yaw, float moveX, float moveZ, bool attackHeld)
        {
            if (_isHost) return;

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            try
            {
                using (var writer = new FastBufferWriter(48, Allocator.Temp))
                {
                    writer.WriteValueSafe(yaw);
                    writer.WriteValueSafe(moveX);
                    writer.WriteValueSafe(moveZ);
                    writer.WriteValueSafe((byte)(attackHeld ? 1 : 0));
                    nm.CustomMessagingManager.SendNamedMessage(PossessInputMessage, NetworkManager.ServerClientId, writer);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Multiplayer] Failed to send possess input: " + ex.Message);
            }
        }

        #endregion
    }
}
