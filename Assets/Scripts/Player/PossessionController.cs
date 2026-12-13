using System.Collections.Generic;
using ClashRoyale.CameraSystem;
using ClashRoyale.Core;
using ClashRoyale.Grid;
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
        private static readonly Dictionary<Color, Material> ViewModelMatCache = new Dictionary<Color, Material>();

        public UnitController SelectedUnit { get; private set; }
        public UnitController PossessedUnit { get; private set; }
        public bool HasSelectedUnit => SelectedUnit != null && SelectedUnit.IsAlive;
        public bool IsPossessing => _possessionActive && PossessedUnit != null && PossessedUnit.IsAlive;

        private void Awake()
        {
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
            UnlockCursor();
        }

        private void Update()
        {
            if (Time.timeScale == 0f) return;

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
        }

        private void HandleInput()
        {
            if (Input.GetKeyDown(KeyCode.E) && HasSelectedUnit)
            {
                PossessUnit(SelectedUnit);
                return;
            }

            if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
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

            if (IsPossessing && Input.GetMouseButton(0))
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

            if (Input.GetMouseButtonDown(0))
            {
                if (IsPossessing)
                {
                    return;
                }

                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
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

            _yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
            _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * mouseSensitivity, minPitch, maxPitch);

            PossessedUnit.SetYaw(_yaw);
            if (cameraController != null)
            {
                cameraController.SetFirstPersonPitch(_pitch);
            }

            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");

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
            if (unit == null || !unit.IsAlive || unit.Team != TeamSide.Player) return;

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
            if (PossessedUnit == unit) return;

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
                // Flying units (Balloon) get an eye height at their flying level, not ground-troop height.
                float eyeBonus = PossessedUnit.Stats != null && PossessedUnit.Stats.isFlying ? 1.35f : 0f;
                cameraController.EnterFirstPerson(PossessedUnit.transform, _pitch, eyeBonus);
            }

            CreateViewModel(PossessedUnit);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public void ReleasePossession()
        {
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
            if (unit == null || mainCamera == null || !unit.IsMeleeUnit) return;

            // The Mega Knight fights with both fists, so his viewmodel sits centred in front of
            // the camera with one iron fist on each side instead of the usual right-hand weapon.
            _viewModelTwoFists = unit.Stats != null && unit.Stats.unitName == "Mega Knight";
            _viewModelBasePos = _viewModelTwoFists ? TwoFistBasePos : ViewModelBasePos;
            _viewModelBasePitch = _viewModelTwoFists ? -10f : -18f;
            _viewModelBaseYaw = _viewModelTwoFists ? 0f : 8f;

            GameObject root = new GameObject("FPViewModel");
            root.transform.SetParent(mainCamera.transform, false);
            root.transform.localPosition = _viewModelBasePos;
            root.transform.localScale = Vector3.one * (_viewModelTwoFists ? 0.75f : 0.6f);
            root.transform.localRotation = Quaternion.Euler(_viewModelBasePitch, _viewModelBaseYaw, 0f);

            BuildViewModelWeapon(unit.Stats.unitName, root.transform);
            _viewModelRoot = root;
            _vmArmL = _viewModelTwoFists ? root.transform.Find("VmArmL") : null;
            _vmArmR = _viewModelTwoFists ? root.transform.Find("VmArmR") : null;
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
            float lookX = Input.GetAxisRaw("Mouse X");
            float lookY = Input.GetAxisRaw("Mouse Y");
            Vector2 swayTarget = new Vector2(
                Mathf.Clamp(-lookX * 0.012f, -0.032f, 0.032f),
                Mathf.Clamp(-lookY * 0.01f, -0.024f, 0.024f));
            _viewModelSway = Vector2.SmoothDamp(_viewModelSway, swayTarget, ref _viewModelSwayVelocity, 0.07f, Mathf.Infinity, dt);

            // Lean the weapon into A/D strafing.
            float strafe = Input.GetAxisRaw("Horizontal");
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
                        bool isMega = PossessedUnit.Stats != null && PossessedUnit.Stats.unitName == "Mega Knight";
                        if (isMega)
                        {
                            cameraController.PunchFirstPerson(3.4f, -2.0f, 2.4f);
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
                float spread = 0.09f * wind - 0.13f * strike;
                if (_vmArmL != null) _vmArmL.localPosition = new Vector3(-0.30f - spread, 0.05f * wind - 0.03f * strike, 0f);
                if (_vmArmR != null) _vmArmR.localPosition = new Vector3(0.30f + spread, 0.05f * wind - 0.03f * strike, 0f);
            }
            else
            {
                _viewModelRoot.transform.localPosition = new Vector3(
                    _viewModelBasePos.x + figure8X + _viewModelSway.x + 0.09f * wind - 0.13f * strike,
                    _viewModelBasePos.y + figure8Y + breathe + _viewModelSway.y + 0.05f * wind - 0.16f * strike + jumpRaise * 0.12f,
                    _viewModelBasePos.z - 0.1f * wind + 0.26f * strike);

                _viewModelRoot.transform.localRotation = Quaternion.Euler(
                    _viewModelBasePitch - 32f * wind + 92f * strike - jumpRaise * 120f,
                    _viewModelBaseYaw + 12f * wind - 16f * strike,
                    figure8Roll - _strafeTilt + 14f * wind - 22f * strike);
            }
        }

        private static void BuildViewModelWeapon(string unitName, Transform root)
        {
            Color steel = new Color(0.82f, 0.84f, 0.88f);
            Color iron = new Color(0.25f, 0.26f, 0.30f);
            Color gold = new Color(0.95f, 0.76f, 0.24f);
            Color wood = new Color(0.45f, 0.30f, 0.15f);

            switch (unitName)
            {
                case "Hog Rider":
                    VmPart(PrimitiveType.Cylinder, "VmHandle", root, Vector3.zero, new Vector3(0.06f, 0.30f, 0.06f), wood);
                    VmPart(PrimitiveType.Cube, "VmHammerHead", root, new Vector3(0f, 0.22f, 0f), new Vector3(0.34f, 0.26f, 0.26f), iron);
                    VmPart(PrimitiveType.Cylinder, "VmHammerBand", root, new Vector3(0f, 0.22f, 0f), new Vector3(0.30f, 0.08f, 0.30f), gold, Quaternion.Euler(90f, 0f, 0f));
                    break;
                case "P.E.K.K.A":
                    VmPart(PrimitiveType.Cylinder, "VmGrip", root, Vector3.zero, new Vector3(0.07f, 0.14f, 0.07f), wood);
                    VmPart(PrimitiveType.Cube, "VmGuard", root, new Vector3(0f, 0.10f, 0f), new Vector3(0.30f, 0.05f, 0.08f), gold);
                    VmPart(PrimitiveType.Cube, "VmBlade", root, new Vector3(0f, 0.55f, 0f), new Vector3(0.13f, 0.85f, 0.05f), steel);
                    break;
                case "Mega Knight":
                    // Two thick plated forearms ending in huge riveted iron-ball fists.
                    // Each arm gets its own group so the fists can spread on the windup
                    // and converge on the slam.
                    BuildViewModelMegaArm(root, -1);
                    BuildViewModelMegaArm(root, 1);
                    break;
                case "Goblin":
                case "Goblin Gang":
                    VmPart(PrimitiveType.Cylinder, "VmGrip", root, Vector3.zero, new Vector3(0.05f, 0.12f, 0.05f), wood);
                    VmPart(PrimitiveType.Cube, "VmBlade", root, new Vector3(0f, 0.22f, 0f), new Vector3(0.06f, 0.30f, 0.025f), steel);
                    break;
                case "Spear Goblin":
                    VmPart(PrimitiveType.Cylinder, "VmShaft", root, Vector3.zero, new Vector3(0.05f, 0.55f, 0.05f), wood);
                    VmPart(PrimitiveType.Sphere, "VmTip", root, new Vector3(0f, 0.62f, 0f), new Vector3(0.09f, 0.22f, 0.09f), steel);
                    break;
                case "Ice Golem":
                    VmPart(PrimitiveType.Sphere, "VmFist", root, new Vector3(0f, 0.10f, 0f), Vector3.one * 0.34f, new Color(0.85f, 0.94f, 1f));
                    VmPart(PrimitiveType.Cylinder, "VmWrist", root, new Vector3(0f, -0.10f, 0f), new Vector3(0.16f, 0.12f, 0.16f), new Color(0.55f, 0.78f, 0.95f));
                    break;
                case "Balloon":
                    VmPart(PrimitiveType.Sphere, "VmBomb", root, new Vector3(0f, 0.08f, 0f), Vector3.one * 0.30f, new Color(0.10f, 0.10f, 0.12f));
                    VmPart(PrimitiveType.Cylinder, "VmFuse", root, new Vector3(0.05f, 0.28f, 0f), new Vector3(0.04f, 0.10f, 0.04f), wood, Quaternion.Euler(0f, 0f, -35f));
                    break;
                default:
                    VmPart(PrimitiveType.Cylinder, "VmGrip", root, Vector3.zero, new Vector3(0.06f, 0.14f, 0.06f), wood);
                    VmPart(PrimitiveType.Cube, "VmGuard", root, new Vector3(0f, 0.12f, 0f), new Vector3(0.24f, 0.045f, 0.07f), gold);
                    VmPart(PrimitiveType.Cube, "VmBlade", root, new Vector3(0f, 0.42f, 0f), new Vector3(0.08f, 0.58f, 0.035f), steel);
                    break;
            }
        }

        /// <summary>
        /// One Mega Knight arm in first person: a thick plated forearm angling up from the
        /// bottom corner of the screen, ending in a huge riveted iron-ball fist. Built
        /// inside its own VmArmL / VmArmR group at the fist position.
        /// </summary>
        private static void BuildViewModelMegaArm(Transform root, int side)
        {
            Color steel = new Color(0.62f, 0.66f, 0.74f);
            Color steelDark = new Color(0.33f, 0.37f, 0.45f);
            Color iron = new Color(0.25f, 0.26f, 0.30f);
            string tag = side < 0 ? "L" : "R";

            GameObject group = new GameObject("VmArm" + tag);
            group.transform.SetParent(root, false);
            group.transform.localPosition = new Vector3(0.30f * side, 0f, 0f);
            Transform arm = group.transform;

            // Thick forearm dropping diagonally out of the bottom corner.
            VmPart(PrimitiveType.Cylinder, "VmForearm" + tag, arm, new Vector3(0.16f * side, -0.42f, -0.06f),
                new Vector3(0.30f, 0.42f, 0.30f), iron, Quaternion.Euler(0f, 0f, -24f * side));
            VmPart(PrimitiveType.Sphere, "VmElbow" + tag, arm, new Vector3(0.2f * side, -0.55f, -0.06f),
                Vector3.one * 0.28f, steelDark);
            // Steel wrist band, then the fist: a big iron ball with a knuckle plate.
            VmPart(PrimitiveType.Cylinder, "VmWrist" + tag, arm, new Vector3(0.03f * side, -0.18f, 0f),
                new Vector3(0.30f, 0.07f, 0.30f), steelDark);
            VmPart(PrimitiveType.Sphere, "VmFist" + tag, arm, Vector3.zero, Vector3.one * 0.42f, steelDark);
            VmPart(PrimitiveType.Cube, "VmKnuckle" + tag, arm, new Vector3(0f, 0.04f, 0.19f),
                new Vector3(0.26f, 0.22f, 0.06f), steel, Quaternion.Euler(-12f, 0f, 0f));
            VmPart(PrimitiveType.Cube, "VmKnuckleLow" + tag, arm, new Vector3(0f, -0.1f, 0.17f),
                new Vector3(0.22f, 0.08f, 0.05f), steel);
            VmPart(PrimitiveType.Cube, "VmRivetIn" + tag, arm, new Vector3(-0.17f * side, -0.02f, 0.12f),
                Vector3.one * 0.06f, steel);
            VmPart(PrimitiveType.Cube, "VmRivetOut" + tag, arm, new Vector3(0.17f * side, -0.02f, 0.12f),
                Vector3.one * 0.06f, steel);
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
            unit = null;
            if (mainCamera == null) return false;

            Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);
            RaycastHit[] hits = Physics.RaycastAll(ray, 150f);
            float closestDist = float.MaxValue;

            for (int i = 0; i < hits.Length; i++)
            {
                UnitController candidate = hits[i].collider.GetComponentInParent<UnitController>();
                if (candidate != null && candidate.IsPossessable && candidate.Team == TeamSide.Player)
                {
                    if (hits[i].distance < closestDist)
                    {
                        closestDist = hits[i].distance;
                        unit = candidate;
                    }
                }
            }

            return unit != null;
        }
    }
}
