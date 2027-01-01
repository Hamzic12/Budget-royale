using System.Collections.Generic;
using ClashRoyale.CameraSystem;
using ClashRoyale.Combat;
using ClashRoyale.Core;
using ClashRoyale.Grid;
using GInput = ClashRoyale.InputSystem.GameInput;
using ClashRoyale.Multiplayer;
using ClashRoyale.Units;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ClashRoyale.Player
{
    /// <summary>
    /// Two-step possession flow: click a friendly (blue) unit to show the [E] prompt,
    /// press E to enter First-Person control (Mouse Look + WASD + LMB attack), and RMB / ESC to detach.
    /// </summary>
    public class PossessionController : MonoBehaviour
    {
        [SerializeField] private Camera mainCamera;
        [SerializeField] private ArenaCameraController cameraController;
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private MatchManager matchManager;

        [Header("First-Person Look")]
        [SerializeField] private float mouseSensitivity = 2.4f;
        [SerializeField] private float minPitch = -30f;
        [SerializeField] private float maxPitch = 45f;

        private float _yaw;
        private float _pitch;
        private bool _possessionActive;
        private GameObject _viewModelRoot;
        private float _viewModelSwingTimer;
        private float _viewModelSwingDuration = 0.42f;
        private float _viewModelPhase;
        private Vector2 _viewModelSway;
        private Vector2 _viewModelSwayVelocity;
        private float _strafeTilt;
        private float _strafeTiltVelocity;
        private bool _viewModelImpactFired;
        private Vector3 _viewModelBasePos = ViewModelBasePos;
        private float _viewModelBasePitch = -18f;
        private float _viewModelBaseYaw = 8f;
        private bool _viewModelTwoFists;
        private Transform _vmArmL;
        private Transform _vmArmR;
        private Transform _vmArrow;
        // FBX FP bow arrow/string parts (Princess), driven by the attack-cycle draw.
        private readonly System.Collections.Generic.List<Transform> _fpArrowParts = new System.Collections.Generic.List<Transform>();
        private readonly System.Collections.Generic.List<Vector3> _fpArrowBasePos = new System.Collections.Generic.List<Vector3>();
        private readonly System.Collections.Generic.List<(SkinnedMeshRenderer renderer, int index)> _fpDrawRenderers =
            new System.Collections.Generic.List<(SkinnedMeshRenderer, int)>();
        // FP held items that vanish on attack and return when ready (spear/bomb/orb).
        private readonly System.Collections.Generic.List<Transform> _fpHeldParts = new System.Collections.Generic.List<Transform>();
        private Transform _fpWizardOrb;
        // Musketeer FBX "Muzzle" node (or primitive VmMuzzleBand): FP shots/flash
        // originate exactly at the barrel tip instead of a camera-space offset.
        private Transform _viewModelMuzzle;
        // Blue hover ring shown under a friendly troop while the mouse is over it
        // (pre-selection highlight for taking control).
        private GameObject _hoverRing;
        private Material _hoverRingMat;
        private UnitController _hoveredUnit;
        public UnitController HoveredUnit => _hoveredUnit;
        private readonly List<Renderer> _hoverRendererBuffer = new List<Renderer>();
        private Transform _vmCastOrb;
        private float _vmCastOrbBaseScale = 1f;
        private string _viewModelUnitName;
        private static readonly Dictionary<Color, Material> ViewModelMatCache = new Dictionary<Color, Material>();

        // The one live possession controller (UnitController asks it for the FP muzzle).
        public static PossessionController Active { get; private set; }
        public Transform ViewModelMuzzle => _viewModelMuzzle;

        public UnitController SelectedUnit { get; private set; }
        public UnitController PossessedUnit { get; private set; }
        public bool HasSelectedUnit => SelectedUnit != null && SelectedUnit.IsAlive;
        public bool IsPossessing => _possessionActive && PossessedUnit != null && PossessedUnit.IsAlive;
        public bool IsNetworkPossessionView => _networkPossessionView;

        // Phase 3/4: client-side network possession (FP view over a host-authoritative puppet).
        private const float NetworkRequestTimeout = 1.0f;
        private const float NetworkInputInterval = 1f / 30f;
        private bool _networkPossessionView;
        private bool _networkRequestPending;
        private int _networkRequestedId;
        private int _networkPossessedId;
        private float _networkRequestTime;
        private float _networkNextInputTime;
        private float _networkLastSentYaw;
        private Vector3 _networkLastSentMove;
        private bool _networkLastSentAttack;
        private bool _networkInputSentOnce;

        private void Awake()
        {
            Active = this;
            if (mainCamera == null) mainCamera = Camera.main;
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();
            if (matchManager == null) matchManager = FindAnyObjectByType<MatchManager>();
            if (cameraController == null && mainCamera != null)
            {
                cameraController = mainCamera.GetComponent<ArenaCameraController>();
            }
        }

        private void OnDisable()
        {
            if (Active == this) Active = null;
            UnlockCursor();
        }

        private void Update()
        {
            if (Time.timeScale == 0f) return;

            // PvP guest: host-authoritative possession driven by input requests (Phase 3).
            // Host keeps using the normal local-possession path below for its own units.
            if (NetworkMatchController.IsNetworkMatch && !NetworkMatchController.IsHost)
            {
                UpdateNetworkClient();
                return;
            }

            if (matchManager != null && !matchManager.IsMatchActive)
            {
                if (IsPossessing) ReleasePossession();
                if (HasSelectedUnit) ClearSelection();
                return;
            }

            if (!HasSelectedUnit)
            {
                ClearSelection();
            }

            // A dead possessed unit is destroyed on death, which makes PossessedUnit a
            // "fake null" reference, so rely on the flag instead of the field itself.
            if (_possessionActive && (PossessedUnit == null || !PossessedUnit.IsAlive))
            {
                ReleasePossession();
            }

            HandleInput();
            HandleFirstPersonLookAndMovement();
            AnimateViewModel();
            UpdateHoverOutline();
        }

        /// <summary>Blue outline ring under the friendly troop currently under the
        /// mouse cursor (before clicking to select it for possession).</summary>
        private void UpdateHoverOutline()
        {
            if (IsPossessing || (deckManager != null && deckManager.HasSelection))
            {
                _hoveredUnit = null;
                if (_hoverRing != null) _hoverRing.SetActive(false);
                return;
            }

            if (!TryHitFriendlyUnit(out UnitController hovered))
            {
                _hoveredUnit = null;
                if (_hoverRing != null) _hoverRing.SetActive(false);
                return;
            }

            _hoveredUnit = hovered;
            EnsureHoverRing();
            if (_hoverRing == null) return;
            float radius = hovered.CollisionRadius + 0.35f;
            _hoverRing.transform.position = hovered.transform.position + Vector3.up * 0.18f;
            _hoverRing.transform.localScale = new Vector3(radius, 1f, radius);
            if (_hoverRingMat != null)
            {
                float a = 0.75f + 0.2f * Mathf.Sin(Time.time * 6f);
                // Same royal blue as the player's Princess tower base tiles.
                _hoverRingMat.color = new Color(0.165f, 0.431f, 0.941f, a);
            }
            _hoverRing.SetActive(true);
        }

        private void EnsureHoverRing()
        {
            if (_hoverRing != null) return;
            const int segments = 48;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                vertices.Add(new Vector3(cos * 0.60f, 0f, sin * 0.60f));
                vertices.Add(new Vector3(cos, 0f, sin));
                normals.Add(Vector3.up);
                normals.Add(Vector3.up);
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                triangles.Add(b);
                triangles.Add(b + 2);
                triangles.Add(b + 1);
                triangles.Add(b + 1);
                triangles.Add(b + 2);
                triangles.Add(b + 3);
            }
            var mesh = new Mesh { name = "HoverRingMesh" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            _hoverRing = new GameObject("HoverRing");
            _hoverRing.transform.SetParent(transform, false);
            var filter = _hoverRing.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var rend = _hoverRing.AddComponent<MeshRenderer>();
            // Transparent PreviewOverlay material (flat unlit, cull off) - same look in
            // the Editor and in builds (Standard's runtime _ALPHABLEND_ON variant is
            // stripped from players, which turned this ring into a solid opaque disc).
            _hoverRingMat = OverlayMaterial.Create(new Color(0.165f, 0.431f, 0.941f, 0.8f), 3100);
            rend.sharedMaterial = _hoverRingMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            _hoverRing.SetActive(false);
        }

        private static bool IsPointerOverUi()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private void UpdateNetworkClient()
        {
            NetworkSessionManager session = NetworkSessionManager.Instance;
            if (session != null && session.State != SessionState.InMatch)
            {
                AbortNetworkClientPossession();
                return;
            }

            if (matchManager != null && !matchManager.IsMatchActive)
            {
                _networkRequestPending = false;
                _networkRequestedId = 0;
                if (_networkPossessionView) ReleaseNetworkPossessionView(false);
                if (HasSelectedUnit) ClearSelection();
                return;
            }

            if (_networkRequestPending && Time.unscaledTime - _networkRequestTime > NetworkRequestTimeout)
            {
                _networkRequestPending = false;
                _networkRequestedId = 0;
            }

            if (!HasSelectedUnit) ClearSelection();

            if (_networkPossessionView && (PossessedUnit == null || !PossessedUnit.IsAlive))
            {
                ReleaseNetworkPossessionView(false);
            }

            HandleNetworkClientInput();
            if (IsPossessing) HandleNetworkFirstPersonLookAndMovement();
            AnimateViewModel();
            UpdateHoverOutline();
        }

        private void AbortNetworkClientPossession()
        {
            _networkRequestPending = false;
            _networkRequestedId = 0;
            if (_networkPossessionView) ReleaseNetworkPossessionView(false);
            if (HasSelectedUnit) ClearSelection();
        }

        private void HandleNetworkClientInput()
        {
            if (GInput.EDown && !IsPossessing && !_networkRequestPending)
            {
                UnitController possessTarget = null;
                if (!IsPointerOverUi() && TryHitFriendlyUnit(out UnitController hoveredUnit))
                {
                    possessTarget = hoveredUnit;
                }
                else if (HasSelectedUnit)
                {
                    possessTarget = SelectedUnit;
                }

                if (possessTarget != null)
                {
                    if (deckManager != null && deckManager.HasSelection)
                    {
                        deckManager.ClearSelection();
                    }
                    PossessUnit(possessTarget);
                    return;
                }
            }

            if (GInput.MouseButtonDown(1) || GInput.EscapeDown)
            {
                if (IsPossessing)
                {
                    ReleasePossession();
                    return;
                }
                if (_networkRequestPending)
                {
                    NetworkMatchController controller = NetworkMatchController.Instance;
                    if (controller != null) controller.SendPossessRequest(false, _networkRequestedId);
                    _networkRequestPending = false;
                    _networkRequestedId = 0;
                }
                if (HasSelectedUnit)
                {
                    ClearSelection();
                }
                return;
            }

            if (GInput.MouseButtonDown(0))
            {
                if (IsPossessing || _networkRequestPending) return;
                if (IsPointerOverUi()) return;
                if (deckManager != null && deckManager.HasSelection) return;

                if (TryHitFriendlyUnit(out UnitController clickedUnit))
                {
                    SelectUnitForPossession(clickedUnit);
                }
                else if (HasSelectedUnit)
                {
                    ClearSelection();
                }
            }
        }

        private void HandleNetworkFirstPersonLookAndMovement()
        {
            if (!IsPossessing) return;

            Vector2 lookDelta = GInput.MouseDelta;
            float lookSensitivity = mouseSensitivity * ClashRoyale.Core.GameSettings.MouseSensitivityMultiplier;
            _yaw += lookDelta.x * lookSensitivity;
            _pitch = Mathf.Clamp(_pitch - lookDelta.y * lookSensitivity, minPitch, maxPitch);

            PossessedUnit.SetPuppetYaw(_yaw);
            if (cameraController != null)
            {
                cameraController.SetFirstPersonPitch(_pitch);
            }

            float h = GInput.Horizontal;
            float v = GInput.Vertical;
            Vector3 forward = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();

            Vector3 right = Quaternion.Euler(0f, _yaw, 0f) * Vector3.right;
            right.y = 0f;
            if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
            right.Normalize();

            Vector3 moveDir = right * h + forward * v;
            bool attackHeld = GInput.MouseButton(0);

            float now = Time.unscaledTime;
            bool attackChanged = attackHeld != _networkLastSentAttack;
            if (!_networkInputSentOnce || attackChanged || now >= _networkNextInputTime)
            {
                _networkInputSentOnce = true;
                _networkNextInputTime = now + NetworkInputInterval;
                _networkLastSentAttack = attackHeld;
                _networkLastSentYaw = _yaw;
                _networkLastSentMove = moveDir;
                NetworkMatchController controller = NetworkMatchController.Instance;
                if (controller != null)
                {
                    controller.SendPossessInput(_yaw, moveDir.x, moveDir.z, attackHeld);
                }
            }
        }

        /// <summary>Host accepted the guest's possession request: show local FP view over the puppet.</summary>
        public void EnterNetworkPossession(UnitController puppet, float yaw)
        {
            if (puppet == null || !puppet.IsNetworkPuppet || !puppet.IsAlive) return;

            _networkRequestPending = false;
            _networkRequestedId = 0;
            ClearSelection();
            if (_networkPossessionView) ReleaseNetworkPossessionView(false);
            else if (_possessionActive && !_networkPossessionView) ReleasePossession();

            float eyeBonus = puppet.Stats != null && puppet.Stats.isFlying
                ? 1.35f
                : ComputeEyeHeightBonus(puppet);

            _networkPossessionView = true;
            _networkPossessedId = puppet.NetworkId;
            PossessedUnit = puppet;
            _possessionActive = true;
            puppet.SetNetworkPossessionView(true);
            _yaw = yaw;
            _pitch = 8f;
            puppet.SetPuppetYaw(_yaw);

            if (cameraController != null)
            {
                cameraController.EnterFirstPerson(puppet.transform, _pitch, eyeBonus);
            }

            CreateViewModel(puppet);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            _networkInputSentOnce = false;
            _networkNextInputTime = 0f;
            _networkLastSentYaw = _yaw;
            _networkLastSentMove = Vector3.zero;
            _networkLastSentAttack = false;
        }

        /// <summary>Host revoked possession (death/despawn/match end/forced release): drop the FP view.</summary>
        public void HandleNetworkPossessRevoked(int unitId)
        {
            if (_networkPossessionView && _networkPossessedId == unitId)
            {
                ReleaseNetworkPossessionView(false);
            }
            else if (!_networkPossessionView && _networkRequestPending && _networkRequestedId == unitId)
            {
                _networkRequestPending = false;
                _networkRequestedId = 0;
            }
        }

        /// <summary>Host rejected the pending possession request.</summary>
        public void HandleNetworkPossessRejected()
        {
            _networkRequestPending = false;
            _networkRequestedId = 0;
        }

        /// <summary>Host snapshot shows a fresh attack on the possessed puppet: play the FP viewmodel swing.</summary>
        public void NotifyNetworkAttackStarted(float duration)
        {
            if (!_networkPossessionView) return;
            _viewModelSwingDuration = Mathf.Max(0.2f, duration);
            _viewModelSwingTimer = _viewModelSwingDuration;
            _viewModelImpactFired = false;
        }

        private void ReleaseNetworkPossessionView(bool sendExit)
        {
            if (!_networkPossessionView) return;

            int releasedId = _networkPossessedId;
            DestroyViewModel();
            UnitController puppet = PossessedUnit;
            if (puppet != null) puppet.SetNetworkPossessionView(false);
            PossessedUnit = null;
            _possessionActive = false;
            _networkPossessionView = false;
            _networkPossessedId = 0;

            if (cameraController != null)
            {
                cameraController.ExitFirstPerson();
            }
            UnlockCursor();

            NetworkMatchController controller = NetworkMatchController.Instance;
            if (controller != null)
            {
                if (sendExit && releasedId != 0) controller.SendPossessRequest(false, releasedId);
                controller.NotifyClientPossessionExited();
            }
        }

        private void HandleInput()
        {
            // E is a direct shortcut into first person: it takes over the friendly
            // troop under the cursor even if it was never clicked first (the click is
            // skipped whenever a card is selected, which used to leave the player
            // stuck pressing E with nothing selected). Falls back to the previously
            // click-selected unit when the cursor is not over a troop.
            if (GInput.EDown && !IsPossessing)
            {
                UnitController possessTarget = null;
                if (!IsPointerOverUi() && TryHitFriendlyUnit(out UnitController hoveredUnit))
                {
                    possessTarget = hoveredUnit;
                }
                else if (HasSelectedUnit)
                {
                    possessTarget = SelectedUnit;
                }

                if (possessTarget != null)
                {
                    if (deckManager != null && deckManager.HasSelection)
                    {
                        deckManager.ClearSelection();
                    }
                    PossessUnit(possessTarget);
                    return;
                }
            }

            if (GInput.MouseButtonDown(1) || GInput.EscapeDown)
            {
                if (IsPossessing)
                {
                    ReleasePossession();
                }
                else if (HasSelectedUnit)
                {
                    ClearSelection();
                }
                return;
            }

            if (IsPossessing && GInput.MouseButton(0))
            {
                Vector3 aimPoint = PossessedUnit.transform.position + PossessedUnit.transform.forward * Mathf.Max(2f, PossessedUnit.Stats.attackRange);
                if (PossessedUnit.TryManualAttack(aimPoint))
                {
                    _viewModelSwingDuration = PossessedUnit.AttackAnimationDuration;
                    _viewModelSwingTimer = _viewModelSwingDuration;
                    _viewModelImpactFired = false;
                }
                return;
            }

            if (GInput.MouseButtonDown(0))
            {
                if (IsPossessing)
                {
                    return;
                }

                if (IsPointerOverUi())
                {
                    return;
                }

                // If a card is currently selected for placement, let UnitSpawner handle the click
                if (deckManager != null && deckManager.HasSelection)
                {
                    return;
                }

                if (TryHitFriendlyUnit(out UnitController clickedUnit))
                {
                    SelectUnitForPossession(clickedUnit);
                }
                else if (HasSelectedUnit)
                {
                    ClearSelection();
                }
            }
        }

        private void HandleFirstPersonLookAndMovement()
        {
            if (!IsPossessing) return;

            Vector2 lookDelta = GInput.MouseDelta;
            float lookSensitivity = mouseSensitivity * ClashRoyale.Core.GameSettings.MouseSensitivityMultiplier;
            _yaw += lookDelta.x * lookSensitivity;
            _pitch = Mathf.Clamp(_pitch - lookDelta.y * lookSensitivity, minPitch, maxPitch);

            PossessedUnit.SetYaw(_yaw);
            if (cameraController != null)
            {
                cameraController.SetFirstPersonPitch(_pitch);
            }

            float h = GInput.Horizontal;
            float v = GInput.Vertical;

            Vector3 forward = PossessedUnit.transform.forward;
            forward.y = 0f;
            forward.Normalize();

            Vector3 right = PossessedUnit.transform.right;
            right.y = 0f;
            right.Normalize();

            Vector3 moveDir = right * h + forward * v;
            PossessedUnit.SetManualMoveInput(moveDir);
        }

        public void SelectUnitForPossession(UnitController unit)
        {
            if (unit == null || !unit.IsAlive || unit.Team != NetworkMatchController.LocalTeam) return;

            if (SelectedUnit != null && SelectedUnit != unit)
            {
                SelectedUnit.SetPossessPromptVisible(false);
            }

            SelectedUnit = unit;
            SelectedUnit.SetPossessPromptVisible(true);
        }

        public void ClearSelection()
        {
            if (SelectedUnit != null)
            {
                SelectedUnit.SetPossessPromptVisible(false);
            }
            SelectedUnit = null;
        }

        public void PossessUnit(UnitController unit)
        {
            if (unit == null || !unit.IsPossessable) return;
            if (PossessedUnit == unit && !_networkRequestPending) return;

            // PvP guest: possession is host-authoritative - ask the host, never take control locally.
            if (NetworkMatchController.IsNetworkMatch && !NetworkMatchController.IsHost)
            {
                if (_networkRequestPending || _networkPossessionView) return;
                if (unit.NetworkId == 0) return;
                if (deckManager != null && deckManager.HasSelection) deckManager.ClearSelection();
                ClearSelection();

                NetworkMatchController controller = NetworkMatchController.Instance;
                if (controller == null) return;
                _networkRequestPending = true;
                _networkRequestedId = unit.NetworkId;
                _networkRequestTime = Time.unscaledTime;
                controller.SendPossessRequest(true, unit.NetworkId);
                return;
            }

            ClearSelection();

            if (PossessedUnit != null)
            {
                PossessedUnit.SetPossessed(false);
            }

            PossessedUnit = unit;
            PossessedUnit.SetPossessed(true);
            _possessionActive = true;

            _yaw = PossessedUnit.transform.eulerAngles.y;
            _pitch = 8f;

            if (cameraController != null)
            {
                // Eye point sits where this character's eyes actually are (Skeletons are far
                // lower than the Mega Knight), not at one shared height for everybody.
                // Flying units (Balloon) keep their flying-level eye height.
                float eyeBonus = PossessedUnit.Stats != null && PossessedUnit.Stats.isFlying
                    ? 1.35f
                    : ComputeEyeHeightBonus(PossessedUnit);
                cameraController.EnterFirstPerson(PossessedUnit.transform, _pitch, eyeBonus);
            }

            CreateViewModel(PossessedUnit);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        /// <summary>
        /// Bonus over the camera's base eye offset (1.38) so the FP viewpoint sits exactly at
        /// this unit's eyes: finds the EyeL anchor (or head/skull) in the built model and
        /// converts its world height into a bonus. Short troops (Skeletons, goblins) end up
        /// well below tall ones (Mega Knight, P.E.K.K.A).
        /// </summary>
        private static float ComputeEyeHeightBonus(UnitController unit)
        {
            if (unit == null) return 0f;

            Transform anchor = null;
            // The Hog Rider's viewpoint is the rider's head, not the hog's (the hog's own
            // eyes would put the camera down at hog level).
            foreach (Transform t in unit.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "RiderHead") { anchor = t; break; }
            }
            if (anchor == null)
            {
                foreach (Transform t in unit.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "EyeL" || t.name == "PilotEyeL") { anchor = t; break; }
                }
            }
            if (anchor == null)
            {
                foreach (Transform t in unit.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.Contains("EyeL") && !t.name.StartsWith("Hog")) { anchor = t; break; }
                }
            }
            if (anchor == null)
            {
                foreach (Transform t in unit.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Head" || t.name == "Skull" || t.name == "RiderHead" || t.name == "PilotHead")
                    {
                        anchor = t;
                        break;
                    }
                }
            }
            if (anchor == null) return 0f;

            float eyeHeight = anchor.position.y - unit.transform.position.y;
            // Never go lower than ~0.65 m above the unit's base (the camera controller also
            // enforces a hard floor above the arena ground).
            const float minEyeHeight = 0.65f;
            return Mathf.Clamp(eyeHeight - 1.38f, minEyeHeight - 1.38f, 1.2f);
        }

        public void ReleasePossession()
        {
            if (_networkPossessionView)
            {
                ReleaseNetworkPossessionView(true);
                return;
            }

            DestroyViewModel();

            if (PossessedUnit != null)
            {
                PossessedUnit.SetPossessed(false);
            }
            PossessedUnit = null;
            _possessionActive = false;

            if (cameraController != null)
            {
                cameraController.ExitFirstPerson();
            }

            UnlockCursor();
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        // ---------------------------------------------------------------- First-person melee viewmodel

        private void CreateViewModel(UnitController unit)
        {
            DestroyViewModel();
            if (unit == null || mainCamera == null) return;

            string unitName = unit.Stats != null ? unit.Stats.unitName : null;
            bool isRangedViewModel = unitName == "Princess" || unitName == "Wizard" || unitName == "Witch" || unitName == "Musketeer" || unitName == "Spear Goblin";
            if (!unit.IsMeleeUnit && !isRangedViewModel) return;

            _viewModelUnitName = unitName;

            // The Mega Knight fights with both fists, so his viewmodel sits centred in front of
            // the camera with one iron fist on each side instead of the usual right-hand weapon.
            _viewModelTwoFists = unitName == "Mega Knight" || unitName == "Ice Golem";
            if (_viewModelTwoFists)
            {
                _viewModelBasePos = TwoFistBasePos;
                _viewModelBasePitch = -10f;
                _viewModelBaseYaw = 0f;
            }
            else if (isRangedViewModel)
            {
                // Ranged viewmodels sit a bit more centred / higher than the melee weapon.
                _viewModelBasePos = unitName == "Princess"
                    ? new Vector3(0.38f, -0.40f, 0.92f)
                    : unitName == "Wizard"
                        ? new Vector3(0.48f, -0.46f, 0.88f)
                        : unitName == "Musketeer"
                            ? new Vector3(0.28f, -0.40f, 0.85f)
                            : new Vector3(0.42f, -0.38f, 0.85f);
                _viewModelBasePitch = unitName == "Princess" ? -6f : unitName == "Musketeer" ? -14f : -12f;
                _viewModelBaseYaw = unitName == "Princess" ? -4f : unitName == "Musketeer" ? 0f : 6f;
            }
            else
            {
                _viewModelBasePos = ViewModelBasePos;
                _viewModelBasePitch = -18f;
                _viewModelBaseYaw = 8f;
            }

            GameObject root = new GameObject("FPViewModel");
            root.transform.SetParent(mainCamera.transform, false);
            root.transform.localPosition = _viewModelBasePos;
            root.transform.localScale = Vector3.one * (_viewModelTwoFists ? 0.75f : 0.6f);
            root.transform.localRotation = Quaternion.Euler(_viewModelBasePitch, _viewModelBaseYaw, 0f);

            BuildViewModelWeapon(unitName, root.transform, unit.Stats != null ? unit.Stats.cardTint : Color.white);
            _viewModelRoot = root;
            _vmArmL = _viewModelTwoFists ? root.transform.Find("VmArmL") : null;
            _vmArmR = _viewModelTwoFists ? root.transform.Find("VmArmR") : null;
            _vmArrow = root.transform.Find("VmArrow");
            _viewModelMuzzle = null;
            if (unitName == "Musketeer")
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Muzzle") { _viewModelMuzzle = t; break; }
                }
                if (_viewModelMuzzle == null) _viewModelMuzzle = root.transform.Find("VmMuzzleBand");
            }
            else if (unitName == "Princess")
            {
                // FP bow arrow part names carry a "(Clone)" suffix in the viewmodel.
                _viewModelMuzzle = FindNamedContains(root.transform, "ArrowFlame") ?? FindNamedContains(root.transform, "ArrowShaft") ?? _vmArrow;
            }
            else if (unitName == "Wizard")
            {
                _viewModelMuzzle = root.transform.Find("WizardOrb") ?? FindNamedContains(root.transform, "Orb") ?? _vmCastOrb;
            }
            else if (unitName == "Witch")
            {
                // FBX staff has no orb node - the skull is the cast anchor (like 3P).
                _viewModelMuzzle = FindNamed(root.transform, "WandSkull") ?? FindNamedContains(root.transform, "WandJaw") ?? FindNamedContains(root.transform, "Orb") ?? _vmCastOrb;
            }
            else if (unitName == "Spear Goblin")
            {
                _viewModelMuzzle = FindNamedIn(root.transform, "Weapon_SpearGoblin_Spear", "Tip") ?? FindNamed(root.transform, "VmTip");
            }
            _fpArrowParts.Clear();
            _fpArrowBasePos.Clear();
            _fpDrawRenderers.Clear();
            _fpHeldParts.Clear();
            _fpWizardOrb = null;
            if (unitName == "Princess")
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    // Shaft, flame tip AND fletching move/hide together as one arrow.
                    if (t.name.Contains("ArrowShaft") || t.name.Contains("ArrowFlame") || t.name.Contains("Fletch"))
                    {
                        _fpArrowParts.Add(t);
                        _fpArrowBasePos.Add(t.localPosition);
                    }
                }

                Transform bowInst = root.transform.Find("Weapon_Princess_Bow");
                FbxModels.CollectDrawRenderers(bowInst != null ? bowInst.gameObject : root.gameObject, _fpDrawRenderers);
                FbxModels.SetDrawWeight(_fpDrawRenderers, 0.85f);
            }
            else if (unitName == "Spear Goblin")
            {
                // Whole FBX spear instance (its internal node names differ from the troop model).
                Transform inst = root.transform.Find("Weapon_SpearGoblin_Spear");
                if (inst != null) _fpHeldParts.Add(inst);
            }
            else if (unitName == "Balloon")
            {
                Transform inst = root.transform.Find("Weapon_Balloon_Bomb");
                if (inst != null) _fpHeldParts.Add(inst);
            }
            else if (unitName == "Wizard")
            {
                _fpWizardOrb = root.transform.Find("WizardOrb");
            }
            _vmCastOrb = root.transform.Find("VmOrb");
            _vmCastOrbBaseScale = _vmCastOrb != null ? _vmCastOrb.localScale.x : 1f;
            _viewModelSwingTimer = 0f;
            _viewModelSwingDuration = Mathf.Max(0.2f, unit.AttackAnimationDuration);
            _viewModelPhase = 0f;
            _viewModelSway = Vector2.zero;
            _viewModelSwayVelocity = Vector2.zero;
            _strafeTilt = 0f;
            _strafeTiltVelocity = 0f;
            _viewModelImpactFired = false;
        }

        private static readonly Vector3 ViewModelBasePos = new Vector3(0.55f, -0.52f, 0.95f);
        // Mega Knight's two-fist viewmodel is centred in front of the camera.
        private static readonly Vector3 TwoFistBasePos = new Vector3(0f, -0.46f, 0.85f);

        private static Transform FindNamed(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                Transform f = FindNamed(c, name);
                if (f != null) return f;
            }
            return null;
        }

        private static Transform FindNamedContains(Transform root, string part)
        {
            if (root == null) return null;
            if (root.name.Contains(part)) return root;
            foreach (Transform c in root)
            {
                Transform f = FindNamedContains(c, part);
                if (f != null) return f;
            }
            return null;
        }

        private static Transform FindNamedIn(Transform root, string subtreeName, string name)
        {
            Transform sub = FindNamed(root, subtreeName) ?? root;
            return FindNamedContains(sub, name);
        }

        private void DestroyViewModel()
        {
            if (_viewModelRoot != null)
            {
                _viewModelRoot.SetActive(false);
                Destroy(_viewModelRoot);
                _viewModelRoot = null;
            }
            _viewModelTwoFists = false;
            _vmArmL = null;
            _vmArmR = null;
            _vmArrow = null;
            _vmCastOrb = null;
            _viewModelMuzzle = null;
            _fpHeldParts.Clear();
            _fpWizardOrb = null;
            _fpDrawRenderers.Clear();
            _viewModelUnitName = null;
            _viewModelBasePos = ViewModelBasePos;
            _viewModelBasePitch = -18f;
            _viewModelBaseYaw = 8f;
            _viewModelSwingTimer = 0f;
            _viewModelImpactFired = false;
            _viewModelSway = Vector2.zero;
            _viewModelSwayVelocity = Vector2.zero;
            _strafeTilt = 0f;
            _strafeTiltVelocity = 0f;
        }

        private void AnimateViewModel()
        {
            if (_viewModelRoot == null || !IsPossessing) return;

            float dt = Time.deltaTime;
            float speed = PossessedUnit.PlanarVelocity.magnitude;
            float speedNorm = Mathf.Clamp01(speed / 2f);

            bool heavyView = PossessedUnit.Stats != null && PossessedUnit.Stats.EffectiveMass >= 12f;
            float cadence = heavyView ? Mathf.Lerp(2.2f, 5.8f, speedNorm) : Mathf.Lerp(2.2f, 9.5f, speedNorm);
            _viewModelPhase += dt * cadence;

            // Figure-8 bob: vertical double bounce + lateral single swing + subtle roll.
            float step = _viewModelPhase;
            float figure8X = Mathf.Cos(step) * 0.016f * speedNorm;
            float figure8Y = Mathf.Abs(Mathf.Sin(step)) * 0.026f * speedNorm;
            float figure8Roll = Mathf.Sin(step) * 2.4f * speedNorm;
            float breathe = Mathf.Sin(Time.time * 1.7f) * 0.003f * (1f - speedNorm);

            // Weapon sway: lags behind mouse look, then springs back to rest.
            Vector2 lookDelta = GInput.MouseDelta;
            float lookX = lookDelta.x;
            float lookY = lookDelta.y;
            Vector2 swayTarget = new Vector2(
                Mathf.Clamp(-lookX * 0.012f, -0.032f, 0.032f),
                Mathf.Clamp(-lookY * 0.01f, -0.024f, 0.024f));
            _viewModelSway = Vector2.SmoothDamp(_viewModelSway, swayTarget, ref _viewModelSwayVelocity, 0.07f, Mathf.Infinity, dt);

            // Lean the weapon into A/D strafing.
            float strafe = GInput.Horizontal;
            _strafeTilt = Mathf.SmoothDamp(_strafeTilt, strafe * 6f, ref _strafeTiltVelocity, 0.12f, Mathf.Infinity, dt);

            // Identical three-phase swing to the third-person model.
            float wind = 0f;
            float strike = 0f;
            if (_viewModelSwingTimer > 0f)
            {
                _viewModelSwingTimer = Mathf.Max(0f, _viewModelSwingTimer - dt);
                ProceduralAnim.SwingPose pose = ProceduralAnim.EvaluateSwing(
                    _viewModelSwingDuration - _viewModelSwingTimer, _viewModelSwingDuration);

                wind = pose.Windup * (1f - pose.Strike);
                strike = pose.Strike;

                // Camera punch exactly on the impact frame.
                if (!_viewModelImpactFired && pose.Impact >= 0.6f)
                {
                    _viewModelImpactFired = true;
                    if (cameraController != null)
                    {
                        bool heavySlam = PossessedUnit.Stats != null && (PossessedUnit.Stats.unitName == "Mega Knight" || PossessedUnit.Stats.unitName == "Ice Golem");
                        bool isRangedShot = _viewModelUnitName == "Princess" || _viewModelUnitName == "Wizard" || _viewModelUnitName == "Witch" || _viewModelUnitName == "Musketeer";
                        if (heavySlam)
                        {
                            cameraController.PunchFirstPerson(3.4f, -2.0f, 2.4f);
                        }
                        else if (isRangedShot)
                        {
                            cameraController.PunchFirstPerson(0.9f, -0.5f, 0.7f);
                        }
                        else
                        {
                            cameraController.PunchFirstPerson(2.0f, -1.0f, 1.5f);
                        }
                    }
                }
            }
            else
            {
                _viewModelImpactFired = false;
            }

            // Mega Knight jump attack: both iron fists raise overhead mid-air.
            float jumpRaise = 0f;
            if (PossessedUnit.Stats != null && PossessedUnit.Stats.unitName == "Mega Knight" && PossessedUnit.IsJumping)
            {
                jumpRaise = Mathf.Sin(PossessedUnit.JumpProgress * Mathf.PI);
            }

            // Held items vanish right after the attack and return when the next one is
            // coming (spear thrown / bomb dropped / wizard orb cast), same cycle as 3P.
            if (PossessedUnit != null && (_fpHeldParts.Count > 0 || _fpWizardOrb != null))
            {
                bool heldVisible = PossessedUnit.AttackCycle01 >= 0.6f;
                for (int i = 0; i < _fpHeldParts.Count; i++)
                {
                    _fpHeldParts[i].gameObject.SetActive(heldVisible);
                }
                if (_fpWizardOrb != null) _fpWizardOrb.gameObject.SetActive(heldVisible);
            }

            if (_viewModelTwoFists)
            {
                // Overhead double-fist slam: the whole rig rises and pulls back on the long
                // windup, then drives down and forward at the impact frame.
                _viewModelRoot.transform.localPosition = new Vector3(
                    _viewModelBasePos.x + figure8X + _viewModelSway.x,
                    _viewModelBasePos.y + figure8Y + breathe + _viewModelSway.y + 0.24f * wind - 0.28f * strike + jumpRaise * 0.2f,
                    _viewModelBasePos.z - 0.14f * wind + 0.32f * strike);

                _viewModelRoot.transform.localRotation = Quaternion.Euler(
                    _viewModelBasePitch - 58f * wind + 108f * strike - jumpRaise * 120f,
                    _viewModelBaseYaw,
                    figure8Roll - _strafeTilt + 5f * wind - 7f * strike);

                // Fists spread wide while raised, then converge together on the slam.
                // During the Mega Knight jump both hands stay raised overhead until landing
                // (jumpRaise fades back to 0 exactly as JumpProgress reaches 1).
                float spread = 0.09f * wind - 0.13f * strike + jumpRaise * 0.10f;
                float armY = 0.05f * wind - 0.03f * strike + jumpRaise * 0.38f;
                if (_vmArmL != null) _vmArmL.localPosition = new Vector3(-0.58f - spread, armY, 0f);
                if (_vmArmR != null) _vmArmR.localPosition = new Vector3(0.58f + spread, armY, 0f);
            }
            else if (_viewModelUnitName == "Princess" || _viewModelUnitName == "Wizard" || _viewModelUnitName == "Witch" || _viewModelUnitName == "Musketeer")
            {
                // Ranged shot, not a melee chop: a small draw-back / charge on the windup,
                // then a short forward thrust / release on the strike (musket recoils back).
                bool isPrincess = _viewModelUnitName == "Princess";
                bool isMusketeer = _viewModelUnitName == "Musketeer";
                float backZ = isPrincess ? 0.14f : isMusketeer ? 0.05f : 0.10f;
                float thrustZ = isPrincess ? 0.04f : isMusketeer ? -0.14f : 0.22f;
                float pitchWind = isPrincess || isMusketeer ? 6f : 14f;
                float pitchStrike = isPrincess ? 4f : isMusketeer ? -10f : 16f;

                _viewModelRoot.transform.localPosition = new Vector3(
                    _viewModelBasePos.x + figure8X + _viewModelSway.x,
                    _viewModelBasePos.y + figure8Y + breathe + _viewModelSway.y + 0.05f * wind - 0.04f * strike,
                    _viewModelBasePos.z - backZ * wind + thrustZ * strike);

                _viewModelRoot.transform.localRotation = Quaternion.Euler(
                    _viewModelBasePitch - pitchWind * wind + pitchStrike * strike,
                    _viewModelBaseYaw - 4f * wind + 5f * strike,
                    figure8Roll - _strafeTilt + 3f * wind - 4f * strike);

                if (isPrincess && _vmArrow != null)
                {
                    // Arrow is drawn back along the bow, then snaps forward on release.
                    _vmArrow.localPosition = new Vector3(0f, 0f, -0.16f * wind + 0.04f * strike);
                }
                if (isPrincess && PossessedUnit != null)
                {
                    float cycle = PossessedUnit.AttackCycle01;
                    const float drawStart = 0.6f;
                    float drawT = Mathf.Clamp01((cycle - drawStart) / (1f - drawStart));
                    float d = drawT * drawT * (3f - 2f * drawT);

                    bool arrowVisible = cycle >= drawStart;

                    // String bend via the "Draw" blendshape: with no arrow nocked the
                    // bow rests at weight 0 (straight string); with an arrow it sits
                    // at the authored draw (0.85, deepening to 1.0 while drawing).
                    if (_fpDrawRenderers.Count > 0)
                    {
                        float w = !arrowVisible ? 0f
                            : _viewModelSwingTimer > 0f ? Mathf.Lerp(0.85f, 1f, d) : 0.85f;
                        FbxModels.SetDrawWeight(_fpDrawRenderers, w);
                    }

                    // Arrow (shaft/flame/fletching) pulls back with the draw and
                    // vanishes right after the shot, returning for the next draw.
                    // Tail stays exactly on the string midpoint: only the excess of
                    // the draw weight over the authored 0.85 pose moves it (max +0.05).
                    float arrowPull = cycle < drawStart ? 0f : Mathf.Max(0f, Mathf.Lerp(0.85f, 1f, d) - 0.85f) * 0.34f;
                    for (int i = 0; i < _fpArrowParts.Count; i++)
                    {
                        Transform part = _fpArrowParts[i];
                        part.gameObject.SetActive(arrowVisible);
                        Vector3 bp = _fpArrowBasePos[i];
                        part.localPosition = new Vector3(bp.x, bp.y + arrowPull, bp.z);
                    }
                }
                if (!isPrincess && _vmCastOrb != null)
                {
                    // Fireball / soul orb charges up during the windup, bursts on the cast.
                    float s = _vmCastOrbBaseScale * (1f + 0.35f * wind - 0.15f * strike);
                    _vmCastOrb.localScale = Vector3.one * s;
                }
            }
            else
            {
                // Goblins stab instead of swinging: small cock-back, then a straight
                // forward thrust of the whole rig on the strike frame. Skeletons and
                // every other melee unit keep the overhead chop.
                bool goblinVm = _viewModelUnitName == "Goblin" || _viewModelUnitName == "Goblin Gang";
                _viewModelRoot.transform.localPosition = new Vector3(
                    _viewModelBasePos.x + figure8X + _viewModelSway.x + 0.09f * wind - 0.13f * strike,
                    _viewModelBasePos.y + figure8Y + breathe + _viewModelSway.y + 0.05f * wind - 0.16f * strike + jumpRaise * 0.12f,
                    _viewModelBasePos.z - (goblinVm ? 0.18f : 0.1f) * wind + (goblinVm ? 0.34f : 0.26f) * strike);

                _viewModelRoot.transform.localRotation = Quaternion.Euler(
                    _viewModelBasePitch - (goblinVm ? 8f : 32f) * wind + (goblinVm ? 18f : 92f) * strike - jumpRaise * 120f,
                    _viewModelBaseYaw + 12f * wind - 16f * strike,
                    figure8Roll - _strafeTilt + 14f * wind - 22f * strike);
            }
        }

        /// <summary>
        /// Group for FP swords twisted 90 degrees about the blade axis - the whole sword
        /// (grip, guard and blade) turns together so the sharp edge faces forward and the
        /// flat sides/guard face sideways, matching the third-person swords.
        /// </summary>
        private static Transform VmSwordGroup(Transform root)
        {
            GameObject group = new GameObject("VmWeaponGroup");
            group.transform.SetParent(root, false);
            group.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            return group.transform;
        }

        private static void BuildViewModelWeapon(string unitName, Transform root, Color accent)
        {
            Color steel = new Color(0.82f, 0.84f, 0.88f);
            Color iron = new Color(0.25f, 0.26f, 0.30f);
            Color gold = new Color(0.95f, 0.76f, 0.24f);
            Color wood = new Color(0.45f, 0.30f, 0.15f);
            Color bone = new Color(0.90f, 0.88f, 0.77f);
            Color skin = new Color(0.93f, 0.73f, 0.56f);

            switch (unitName)
            {
                case "Hog Rider":
                    if (FbxModels.Instantiate("weapons/Weapon_HogRider_Hammer", root, TeamSide.Player) != null) break;
                    VmPart(PrimitiveType.Cylinder, "VmHandle", root, Vector3.zero, new Vector3(0.06f, 0.30f, 0.06f), wood);
                    VmPart(PrimitiveType.Cube, "VmHammerHead", root, new Vector3(0f, 0.22f, 0f), new Vector3(0.34f, 0.26f, 0.26f), iron);
                    VmPart(PrimitiveType.Cylinder, "VmHammerBand", root, new Vector3(0f, 0.22f, 0f), new Vector3(0.30f, 0.08f, 0.30f), gold, Quaternion.Euler(90f, 0f, 0f));
                    break;
                case "P.E.K.K.A":
                    if (FbxModels.Instantiate("weapons/Weapon_PEKKA_Broadsword", root, TeamSide.Player) != null) break;
                    // Same huge sword as third person: dark grip, gold guard, long glowing
                    // black-pink blade - twisted as a whole so the edge faces forward.
                    Transform pekkaVm = VmSwordGroup(root);
                    VmPart(PrimitiveType.Cylinder, "VmGrip", pekkaVm, Vector3.zero, new Vector3(0.08f, 0.15f, 0.08f), new Color(0.30f, 0.19f, 0.10f));
                    VmPart(PrimitiveType.Cube, "VmGuard", pekkaVm, new Vector3(0f, 0.18f, 0f), new Vector3(0.42f, 0.08f, 0.10f), gold);
                    VmPart(PrimitiveType.Cube, "VmBlade", pekkaVm, new Vector3(0f, 0.68f, 0f), new Vector3(0.14f, 0.95f, 0.05f), new Color(0.78f, 0.28f, 0.92f));
                    break;
                case "Mega Knight":
                    // Two thick plated forearms ending in huge riveted iron-ball fists.
                    // Each arm gets its own group so the fists can spread on the windup
                    // and converge on the slam.
                    BuildViewModelMegaArm(root, -1);
                    BuildViewModelMegaArm(root, 1);
                    break;
                case "Princess":
                    // Readable FP bow in screen profile: grip bulges to the left, limbs curve
                    // right toward the straight string, arrow nocked on the grip pointing
                    // straight ahead (+Z, where the shots go).
                    GameObject fbxBow = FbxModels.Instantiate("weapons/Weapon_Princess_Bow", root, TeamSide.Player);
                    if (fbxBow != null)
                    {
                        fbxBow.transform.localPosition = new Vector3(-0.10f, 0f, 0.02f);
                        // The standalone bow ships without an arrow: transplant the
                        // nocked arrow (shaft/flame/fletching) from the troop Princess
                        // model's Weapon node so FP has an arrow to draw/hide.
                        GameObject donor = FbxModels.Load("Princess");
                        Transform donorWeapon = donor != null ? donor.transform.Find("Body/ArmL/Weapon") : null;
                        if (donorWeapon != null)
                        {
                            foreach (Transform child in donorWeapon)
                            {
                                if (child.name.Contains("ArrowShaft") || child.name.Contains("ArrowFlame") || child.name.Contains("Fletching"))
                                {
                                    Instantiate(child.gameObject, fbxBow.transform, false);
                                }
                            }
                        }
                    }
                    else
                    {
                    VmPart(PrimitiveType.Cube, "VmBowGrip", root, new Vector3(-0.10f, 0f, 0.02f), new Vector3(0.055f, 0.22f, 0.06f), wood);
                    VmPart(PrimitiveType.Cube, "VmBowWrap", root, new Vector3(-0.10f, 0f, 0.02f), new Vector3(0.07f, 0.09f, 0.075f), gold);
                    VmPart(PrimitiveType.Cube, "VmBowMidU", root, new Vector3(-0.06f, 0.20f, 0.01f), new Vector3(0.045f, 0.34f, 0.05f), wood, Quaternion.Euler(0f, 0f, -24f));
                    VmPart(PrimitiveType.Cube, "VmBowTipU", root, new Vector3(0.06f, 0.42f, 0f), new Vector3(0.04f, 0.28f, 0.04f), wood, Quaternion.Euler(0f, 0f, -52f));
                    VmPart(PrimitiveType.Cube, "VmBowMidD", root, new Vector3(-0.06f, -0.20f, 0.01f), new Vector3(0.045f, 0.34f, 0.05f), wood, Quaternion.Euler(0f, 0f, 24f));
                    VmPart(PrimitiveType.Cube, "VmBowTipD", root, new Vector3(0.06f, -0.42f, 0f), new Vector3(0.04f, 0.28f, 0.04f), wood, Quaternion.Euler(0f, 0f, 52f));
                    VmPart(PrimitiveType.Cube, "VmBowString", root, new Vector3(0.17f, 0f, -0.01f), new Vector3(0.014f, 1.02f, 0.014f), bone);
                    VmPart(PrimitiveType.Sphere, "VmBowHand", root, new Vector3(-0.10f, 0f, -0.06f), Vector3.one * 0.16f, skin);
                    }
                    // Nocked arrow (own group so it can draw back and release). Skipped when
                    // the FBX bow already carries an arrow - two arrows looked wrong.
                    if (fbxBow == null)
                    {
                    GameObject arrowGroup = new GameObject("VmArrow");
                    arrowGroup.transform.SetParent(root, false);
                    arrowGroup.transform.localPosition = new Vector3(-0.06f, 0f, 0.02f);
                    VmPart(PrimitiveType.Cylinder, "VmArrowShaft", arrowGroup.transform, new Vector3(0f, 0f, 0.18f), new Vector3(0.022f, 0.30f, 0.022f), wood, Quaternion.Euler(90f, 0f, 0f));
                    VmPart(PrimitiveType.Sphere, "VmArrowTip", arrowGroup.transform, new Vector3(0f, 0f, 0.50f), new Vector3(0.05f, 0.05f, 0.16f), steel);
                    VmPart(PrimitiveType.Cube, "VmFletchV", arrowGroup.transform, new Vector3(0f, 0f, -0.14f), new Vector3(0.02f, 0.12f, 0.10f), accent);
                    VmPart(PrimitiveType.Cube, "VmFletchH", arrowGroup.transform, new Vector3(0f, 0f, -0.14f), new Vector3(0.12f, 0.02f, 0.10f), accent);
                    }
                    break;
                case "Wizard":
                    // Sleeved hand thrust forward with an open palm facing the target - the
                    // fireball is cast straight out of the palm (no orb held in the hand).
                    VmPart(PrimitiveType.Cylinder, "VmSleeve", root, new Vector3(0.18f, -0.40f, -0.05f), new Vector3(0.26f, 0.42f, 0.26f), new Color(0.18f, 0.35f, 0.85f), Quaternion.Euler(0f, 0f, 22f));
                    VmPart(PrimitiveType.Sphere, "VmPalm", root, new Vector3(0f, 0.06f, 0.06f), new Vector3(0.34f, 0.22f, 0.36f), skin);
                    VmPart(PrimitiveType.Cylinder, "VmFinger1", root, new Vector3(-0.12f, 0.17f, 0.20f), new Vector3(0.055f, 0.16f, 0.055f), skin, Quaternion.Euler(70f, 0f, 0f));
                    VmPart(PrimitiveType.Cylinder, "VmFinger2", root, new Vector3(-0.04f, 0.18f, 0.21f), new Vector3(0.055f, 0.17f, 0.055f), skin, Quaternion.Euler(70f, 0f, 0f));
                    VmPart(PrimitiveType.Cylinder, "VmFinger3", root, new Vector3(0.04f, 0.18f, 0.21f), new Vector3(0.055f, 0.17f, 0.055f), skin, Quaternion.Euler(70f, 0f, 0f));
                    VmPart(PrimitiveType.Cylinder, "VmFinger4", root, new Vector3(0.12f, 0.17f, 0.20f), new Vector3(0.055f, 0.15f, 0.055f), skin, Quaternion.Euler(70f, 0f, 0f));
                    VmPart(PrimitiveType.Sphere, "VmThumb", root, new Vector3(-0.19f, 0.10f, 0.14f), Vector3.one * 0.10f, skin);
                    GameObject wizardOrb = FbxModels.Instantiate("WizardOrb", root, TeamSide.Player);
                    if (wizardOrb != null)
                    {
                        wizardOrb.transform.localPosition = new Vector3(0f, 0.12f, 0.32f);
                        wizardOrb.transform.localScale *= 1.6f;
                    }
                    break;
                case "Witch":
                    if (FbxModels.Instantiate("weapons/Weapon_Witch_Staff", root, TeamSide.Player) != null) break;
                    // Staff thrust forward, ram-skull on top with its face pointing ahead (+Z);
                    // the glowing orb in front of the skull is where the projectiles come from.
                    VmPart(PrimitiveType.Cylinder, "VmStaff", root, new Vector3(0.08f, -0.08f, 0.05f), new Vector3(0.055f, 0.55f, 0.055f), wood, Quaternion.Euler(18f, 0f, 0f));
                    VmPart(PrimitiveType.Cylinder, "VmStaffWrap", root, new Vector3(0.08f, -0.28f, -0.02f), new Vector3(0.075f, 0.07f, 0.075f), gold, Quaternion.Euler(18f, 0f, 0f));
                    VmPart(PrimitiveType.Sphere, "VmSkull", root, new Vector3(0.08f, 0.42f, 0.26f), new Vector3(0.30f, 0.34f, 0.32f), bone);
                    VmPart(PrimitiveType.Cube, "VmJaw", root, new Vector3(0.08f, 0.26f, 0.34f), new Vector3(0.20f, 0.08f, 0.16f), bone);
                    VmPart(PrimitiveType.Sphere, "VmEyeL", root, new Vector3(0.01f, 0.46f, 0.40f), Vector3.one * 0.07f, iron);
                    VmPart(PrimitiveType.Sphere, "VmEyeR", root, new Vector3(0.15f, 0.46f, 0.40f), Vector3.one * 0.07f, iron);
                    VmPart(PrimitiveType.Cube, "VmNose", root, new Vector3(0.08f, 0.39f, 0.42f), new Vector3(0.04f, 0.07f, 0.03f), iron);
                    VmPart(PrimitiveType.Cylinder, "VmHornL", root, new Vector3(-0.06f, 0.54f, 0.20f), new Vector3(0.05f, 0.18f, 0.05f), gold, Quaternion.Euler(0f, 0f, 55f));
                    VmPart(PrimitiveType.Cylinder, "VmHornR", root, new Vector3(0.22f, 0.54f, 0.20f), new Vector3(0.05f, 0.18f, 0.05f), gold, Quaternion.Euler(0f, 0f, -55f));
                    VmPart(PrimitiveType.Sphere, "VmOrb", root, new Vector3(0.08f, 0.30f, 0.42f), Vector3.one * 0.15f, accent);
                    break;
                case "Musketeer":
                    // Same blunderbuss as the third-person model: thick barrel tilted slightly
                    // up, short chunky stock hanging below the breech, wide gold muzzle band.
                    // Right hand on the stock grip, left hand under the barrel.
                    GameObject fbxMusket = FbxModels.Instantiate("weapons/Weapon_Musketeer_Musket", root, TeamSide.Player);
                    if (fbxMusket == null)
                    {
                    VmPart(PrimitiveType.Cylinder, "VmBarrel", root, new Vector3(0f, 0.03f, 0.28f), new Vector3(0.09f, 0.48f, 0.09f), iron, Quaternion.Euler(75f, 0f, 0f));
                    VmPart(PrimitiveType.Cylinder, "VmMuzzleBand", root, new Vector3(0f, 0.11f, 0.59f), new Vector3(0.12f, 0.06f, 0.12f), gold, Quaternion.Euler(75f, 0f, 0f));
                    VmPart(PrimitiveType.Cube, "VmStock", root, new Vector3(0f, -0.14f, -0.10f), new Vector3(0.13f, 0.30f, 0.18f), wood, Quaternion.Euler(-22f, 0f, 0f));
                    VmPart(PrimitiveType.Cube, "VmGrip", root, new Vector3(0f, -0.24f, -0.16f), new Vector3(0.07f, 0.16f, 0.09f), wood, Quaternion.Euler(25f, 0f, 0f));
                    }
                    VmPart(PrimitiveType.Sphere, "VmHandR", root, new Vector3(0.01f, -0.22f, -0.14f), Vector3.one * 0.15f, skin);
                    VmPart(PrimitiveType.Sphere, "VmHandL", root, new Vector3(0f, -0.07f, 0.34f), Vector3.one * 0.16f, skin);
                    break;
                case "Goblin":
                case "Goblin Gang":
                    if (FbxModels.Instantiate("weapons/Weapon_Goblin_Dagger", root, TeamSide.Player) != null) break;
                    VmPart(PrimitiveType.Cylinder, "VmGrip", root, Vector3.zero, new Vector3(0.05f, 0.12f, 0.05f), wood);
                    VmPart(PrimitiveType.Cube, "VmBlade", root, new Vector3(0f, 0.22f, 0f), new Vector3(0.06f, 0.30f, 0.025f), steel);
                    break;
                case "Spear Goblin":
                    if (FbxModels.Instantiate("weapons/Weapon_SpearGoblin_Spear", root, TeamSide.Player) != null) break;
                    VmPart(PrimitiveType.Cylinder, "VmShaft", root, Vector3.zero, new Vector3(0.05f, 0.55f, 0.05f), wood);
                    VmPart(PrimitiveType.Sphere, "VmTip", root, new Vector3(0f, 0.62f, 0f), new Vector3(0.09f, 0.22f, 0.09f), steel);
                    break;
                case "Ice Golem":
                    // Both ice gauntlets from the third-person model, one on each side -
                    // they rise and slam together with the same two-arm rig as the Mega Knight.
                    BuildViewModelIceGauntletArm(root, -1);
                    BuildViewModelIceGauntletArm(root, 1);
                    break;
                case "Balloon":
                    if (FbxModels.Instantiate("weapons/Weapon_Balloon_Bomb", root, TeamSide.Player) != null) break;
                    VmPart(PrimitiveType.Sphere, "VmBomb", root, new Vector3(0f, 0.08f, 0f), Vector3.one * 0.30f, new Color(0.10f, 0.10f, 0.12f));
                    VmPart(PrimitiveType.Cylinder, "VmFuse", root, new Vector3(0.05f, 0.28f, 0f), new Vector3(0.04f, 0.10f, 0.04f), wood, Quaternion.Euler(0f, 0f, -35f));
                    break;
                default:
                    // Standard sword (Knight etc.): whole weapon twisted so the edge faces forward.
                    string swordFile = unitName switch
                    {
                        "Knight" => "weapons/Weapon_Knight_Sword",
                        "Skeletons" => "weapons/Weapon_Skeleton_ShortSword",
                        "Elite Barbarians" => "weapons/Weapon_EliteBarb_Sword",
                        _ => null,
                    };
                    if (swordFile != null && FbxModels.Instantiate(swordFile, root, TeamSide.Player) != null) break;
                    Transform swordVm = VmSwordGroup(root);
                    VmPart(PrimitiveType.Cylinder, "VmGrip", swordVm, Vector3.zero, new Vector3(0.06f, 0.14f, 0.06f), wood);
                    VmPart(PrimitiveType.Cube, "VmGuard", swordVm, new Vector3(0f, 0.12f, 0f), new Vector3(0.24f, 0.045f, 0.07f), gold);
                    VmPart(PrimitiveType.Cube, "VmBlade", swordVm, new Vector3(0f, 0.42f, 0f), new Vector3(0.08f, 0.58f, 0.035f), steel);
                    break;
            }
        }

        /// <summary>
        /// One Mega Knight fist in first person: just a big riveted iron-ball fist, no
        /// forearm. Built inside its own VmArmL / VmArmR group so the two fists can
        /// spread on the windup and converge on the slam.
        /// </summary>
        private static void BuildViewModelMegaArm(Transform root, int side)
        {
            Color steel = new Color(0.62f, 0.66f, 0.74f);
            Color steelDark = new Color(0.33f, 0.37f, 0.45f);
            string tag = side < 0 ? "L" : "R";

            GameObject group = new GameObject("VmArm" + tag);
            group.transform.SetParent(root, false);
            // Fists sit well apart so the two maces read as separate weapons.
            group.transform.localPosition = new Vector3(0.58f * side, 0f, 0f);
            Transform arm = group.transform;

            if (FbxModels.Instantiate("weapons/Weapon_MegaKnight_Mace", arm, TeamSide.Player) != null) return;

            VmPart(PrimitiveType.Sphere, "VmFist" + tag, arm, Vector3.zero, Vector3.one * 0.52f, steelDark);
            VmPart(PrimitiveType.Cube, "VmKnuckle" + tag, arm, new Vector3(0f, 0.05f, 0.23f),
                new Vector3(0.32f, 0.27f, 0.06f), steel, Quaternion.Euler(-12f, 0f, 0f));
            VmPart(PrimitiveType.Cube, "VmKnuckleLow" + tag, arm, new Vector3(0f, -0.12f, 0.21f),
                new Vector3(0.27f, 0.10f, 0.05f), steel);
            VmPart(PrimitiveType.Cube, "VmRivetIn" + tag, arm, new Vector3(-0.21f * side, -0.02f, 0.14f),
                Vector3.one * 0.07f, steel);
            VmPart(PrimitiveType.Cube, "VmRivetOut" + tag, arm, new Vector3(0.21f * side, -0.02f, 0.14f),
                Vector3.one * 0.07f, steel);
        }

        /// <summary>
        /// One Ice Golem gauntlet in first person: a big boxy ice gauntlet with knuckle
        /// plates and an icy wrist band, mirroring the third-person model. Built inside
        /// its own VmArmL / VmArmR group so both gauntlets spread/converge with the
        /// two-fist slam rig.
        /// </summary>
        private static void BuildViewModelIceGauntletArm(Transform root, int side)
        {
            Color ice = new Color(0.78f, 0.92f, 1f);
            Color iceDeep = new Color(0.48f, 0.76f, 0.94f);
            string tag = side < 0 ? "L" : "R";

            GameObject group = new GameObject("VmArm" + tag);
            group.transform.SetParent(root, false);
            group.transform.localPosition = new Vector3(0.30f * side, 0f, 0f);
            Transform arm = group.transform;

            if (FbxModels.Instantiate("weapons/Weapon_IceGolem_Fist", arm, TeamSide.Player) != null) return;

            VmPart(PrimitiveType.Cylinder, "VmWrist" + tag, arm, new Vector3(0f, -0.22f, -0.02f),
                new Vector3(0.30f, 0.10f, 0.30f), iceDeep);
            VmPart(PrimitiveType.Cube, "VmGauntlet" + tag, arm, Vector3.zero, new Vector3(0.40f, 0.38f, 0.42f), ice);
            VmPart(PrimitiveType.Cube, "VmKnuckle" + tag, arm, new Vector3(0f, 0.04f, 0.22f),
                new Vector3(0.32f, 0.26f, 0.06f), iceDeep, Quaternion.Euler(-12f, 0f, 0f));
            VmPart(PrimitiveType.Cube, "VmKnuckleLow" + tag, arm, new Vector3(0f, -0.12f, 0.20f),
                new Vector3(0.27f, 0.10f, 0.05f), iceDeep);
        }

        private static GameObject VmPart(
            PrimitiveType type,
            string partName,
            Transform parent,
            Vector3 pos,
            Vector3 scale,
            Color color,
            Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;

            Collider collider = go.GetComponent<Collider>();
            if (collider != null) Destroy(collider);

            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = GetViewModelMaterial(color);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return go;
        }

        private static Material GetViewModelMaterial(Color color)
        {
            if (ViewModelMatCache.TryGetValue(color, out Material cached) && cached != null) return cached;

            Material material = new Material(Shader.Find("Standard"));
            material.color = color;
            material.SetFloat("_Glossiness", 0.25f);
            ViewModelMatCache[color] = material;
            return material;
        }

        public bool TryHitFriendlyUnit(out UnitController unit)
        {
            return TryHitFriendlyUnitAtScreenPoint(GInput.MousePosition, out unit);
        }

        public bool TryHitFriendlyUnitAtScreenPoint(Vector2 screenPoint, out UnitController unit)
        {
            unit = null;
            if (mainCamera == null) return false;

            TeamSide localTeam = NetworkMatchController.LocalTeam;
            Ray ray = mainCamera.ScreenPointToRay(screenPoint);
            RaycastHit[] hits = Physics.RaycastAll(ray, 150f);
            float closestDist = float.MaxValue;

            for (int i = 0; i < hits.Length; i++)
            {
                UnitController candidate = hits[i].collider.GetComponentInParent<UnitController>();
                if (candidate != null && candidate.IsPossessable && candidate.Team == localTeam)
                {
                    if (hits[i].distance < closestDist)
                    {
                        closestDist = hits[i].distance;
                        unit = candidate;
                    }
                }
            }

            if (unit != null) return true;

            // Fallback when the physics ray missed: flyers like the Balloon sit high above
            // their ground-root capsule (visualRoot at y=1.35), so clicking the balloon
            // itself (or hovering it) must hit the actual visual mesh bounds. Test the
            // renderer bounds of every friendly possessable unit and pick the nearest hit.
            float rendererClosest = float.MaxValue;
            List<UnitController> active = UnitController.ActiveUnits;
            for (int i = 0; i < active.Count; i++)
            {
                UnitController candidate = active[i];
                if (candidate == null || !candidate.IsPossessable || candidate.Team != NetworkMatchController.LocalTeam) continue;
                if (!candidate.gameObject.activeInHierarchy) continue;

                _hoverRendererBuffer.Clear();
                candidate.GetComponentsInChildren(false, _hoverRendererBuffer);
                for (int r = 0; r < _hoverRendererBuffer.Count; r++)
                {
                    Renderer renderer = _hoverRendererBuffer[r];
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                    if (!renderer.bounds.IntersectRay(ray, out float dist)) continue;
                    if (dist < rendererClosest)
                    {
                        rendererClosest = dist;
                        unit = candidate;
                    }
                }
            }

            return unit != null;
        }
    }
}
