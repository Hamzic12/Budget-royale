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
                PossessedUnit.TryManualAttack(aimPoint);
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

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public void ReleasePossession()
        {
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
