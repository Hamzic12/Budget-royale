using UnityEngine;
using GInput = ClashRoyale.InputSystem.GameInput;

namespace ClashRoyale.CameraSystem
{
    /// <summary>
    /// Handles the top-down arena overview camera and First-Person eye camera during unit possession.
    /// </summary>
    public class ArenaCameraController : MonoBehaviour
    {
        [Header("Overview Camera")]
        [SerializeField] private Vector3 overviewPosition = new Vector3(0f, 34.2f, -22.0f);
        [SerializeField] private Vector3 overviewEulerAngles = new Vector3(55f, 0f, 0f);
        [SerializeField] private float overviewReturnSmoothTime = 0.22f;
        // Fraction of the screen height occupied by the bottom HUD (deck/elixir bar).
        // The overview framing keeps the whole arena above this line.
        [SerializeField, Range(0f, 0.3f)] private float hudBottomFraction = 0.14f;
        // Original oblique view: pitched 63.5 degrees, but framed closer than before so
        // the whole green playfield stays visible above the HUD (grey outer edges may
        // slide underneath it).
        private const float OverviewPitch = 63.5f;
        private const float OverviewFov = 60f;
        private ClashRoyale.Grid.ArenaGrid _arenaGrid;

        [Header("First-Person Possession Camera")]
        [SerializeField] private Vector3 firstPersonEyeOffset = new Vector3(0f, 1.38f, 0.12f);
        [SerializeField] private float firstPersonFov = 70f;
        [SerializeField] private float overviewFov = 50f;
        // Short troops (Skeletons, Goblins) have eye anchors very close to their feet; never
        // let the FP camera drop below this height above the arena floor.
        [SerializeField] private float firstPersonMinEyeHeight = 0.65f;

        // Mouse-wheel zoom, three stepped levels used in the overview camera only:
        // 0 = none (normal), 1 = medium, 2 = max zoom-in (FOV-based, see GetZoomFov).
        // In the overview the zoom is centred on the mouse ground point (clamped so
        // the zoomed view stays inside the arena). First person has a fixed FOV and
        // ignores the wheel; entering/leaving first person resets back to 0.
        private int _zoomLevel;
        private Vector3 _zoomTarget;
        // True after a zoom-out step: the mouse anchor is abandoned and the view
        // returns to the default framing (no clamp-shift applied in LateUpdate).
        private bool _zoomAtDefaultCentre = true;
        // Last default overview view centre from LateUpdate (zoom-out returns here).
        private Vector3 _lastViewCentre;

        private bool _enemyPerspective;
        private Transform _firstPersonTarget;
        private float _fpPitch;
        private float _fpEyeHeightBonus;
        private float _fpPunchPitch;
        private float _fpPunchYaw;
        private float _fpPunchRoll;
        private Vector3 _velocity;
        private Camera _camera;

        public bool IsFirstPerson => _firstPersonTarget != null;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            _arenaGrid = FindAnyObjectByType<ClashRoyale.Grid.ArenaGrid>();
        }

        /// <summary>
        /// Network client (Enemy/red side) views the arena rotated 180 degrees around its centre,
        /// so its own towers are at the bottom of the screen like the host's.
        /// </summary>
        public void SetEnemyPerspective(bool enemyPerspective)
        {
            _enemyPerspective = enemyPerspective;
            _velocity = Vector3.zero;
            _zoomLevel = 0;
            _zoomAtDefaultCentre = true;
            ApplyZoomFov();
        }

        public void EnterFirstPerson(Transform target, float initialPitch = 8f, float eyeHeightBonus = 0f)
        {
            _firstPersonTarget = target;
            _fpPitch = initialPitch;
            _fpEyeHeightBonus = eyeHeightBonus;
            _fpPunchPitch = 0f;
            _fpPunchYaw = 0f;
            _fpPunchRoll = 0f;
            // First person always uses the fixed first-person FOV - drop any overview zoom.
            _zoomLevel = 0;
            ApplyZoomFov();
        }

        private void Update()
        {
            // Zoom (mouse wheel) is an overview-only feature; first person has no zoom.
            if (IsFirstPerson) return;
            float wheel = GInput.ScrollWheel;
            if (wheel > 0.01f) StepZoom(1);
            else if (wheel < -0.01f) StepZoom(-1);
        }

        private void StepZoom(int direction)
        {
            if (IsFirstPerson) return;
            if (direction > 0 && _zoomLevel < 2)
            {
                bool wasDefaultCentre = _zoomAtDefaultCentre;
                _zoomLevel++;
                // Zoom in centres on the mouse ground point. At the maximum step (old
                // full-zoom behaviour) recentre on the arena middle instead of leaving
                // the view pinned to wherever the mouse happened to be.
                if (!IsFirstPerson)
                {
                    if (_zoomLevel >= 2 || wasDefaultCentre)
                    {
                        _zoomTarget = _arenaGrid != null ? _arenaGrid.transform.position : _lastViewCentre;
                        _zoomAtDefaultCentre = false;
                    }
                    else
                    {
                        CaptureZoomTargetFromMouse();
                    }
                }
                ApplyZoomFov();
            }
            else if (direction < 0 && _zoomLevel > 0)
            {
                _zoomLevel--;
                // Plain basic zoom-out: abandon the mouse anchor entirely and go
                // back to the normal overview framing (no clamp-shift in LateUpdate,
                // and drop SmoothDamp velocity so the camera doesn't keep drifting
                // toward the old zoom point while unzooming).
                if (!IsFirstPerson)
                {
                    _zoomTarget = _lastViewCentre;
                    _zoomAtDefaultCentre = true;
                    _velocity = Vector3.zero;
                }
                ApplyZoomFov();
            }
        }

        /// <summary>Ground point under the mouse cursor - the overview zoom centres there.</summary>
        private void CaptureZoomTargetFromMouse()
        {
            if (_camera == null) return;
            if (_arenaGrid == null) _arenaGrid = FindAnyObjectByType<ClashRoyale.Grid.ArenaGrid>();
            float planeY = _arenaGrid != null ? _arenaGrid.transform.position.y : 0f;
            var plane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            Ray ray = _camera.ScreenPointToRay(GInput.MousePosition);
            if (plane.Raycast(ray, out float enter))
            {
                _zoomTarget = ray.GetPoint(enter);
                _zoomAtDefaultCentre = false;
            }
        }

        /// <summary>Current FOV for the active zoom level in the active camera mode.
        /// First person is always fixed (no zoom).</summary>
        private float GetZoomFov()
        {
            if (IsFirstPerson)
            {
                return firstPersonFov;
            }
            return _zoomLevel <= 0 ? OverviewFov
                : _zoomLevel == 1 ? 46f
                : 34f;
        }

        private void ApplyZoomFov()
        {
            if (_camera != null) _camera.fieldOfView = GetZoomFov();
        }

        /// <summary>Back to zoom level 0 (normal FOV) - called when leaving FP.</summary>
        public void ResetZoom()
        {
            _zoomLevel = 0;
            ApplyZoomFov();
        }

        public void SetFirstPersonPitch(float pitch)
        {
            _fpPitch = pitch;
        }

        /// <summary>
        /// One-shot camera kick used on melee impact (degrees). The offsets decay
        /// exponentially, so callers only fire once per hit.
        /// </summary>
        public void PunchFirstPerson(float pitchKick, float yawKick, float rollKick)
        {
            _fpPunchPitch += pitchKick;
            _fpPunchYaw += yawKick;
            _fpPunchRoll += rollKick;
        }

        public void ExitFirstPerson()
        {
            _firstPersonTarget = null;
            _fpEyeHeightBonus = 0f;
            _fpPunchPitch = 0f;
            _fpPunchYaw = 0f;
            _fpPunchRoll = 0f;
            // Returning from FP resets the wheel zoom to normal.
            _zoomLevel = 0;
            if (_camera != null) _camera.fieldOfView = OverviewFov;
        }

        private void LateUpdate()
        {
            if (_firstPersonTarget != null)
            {
                // Decay the impact punch over a few frames.
                float punchDecay = Mathf.Exp(-14f * Time.deltaTime);
                _fpPunchPitch *= punchDecay;
                _fpPunchYaw *= punchDecay;
                _fpPunchRoll *= punchDecay;

                Vector3 eyeOffset = firstPersonEyeOffset + Vector3.up * _fpEyeHeightBonus;
                Vector3 eyePos = _firstPersonTarget.TransformPoint(eyeOffset);
                // Safety floor: keep the viewpoint above the arena ground even for the
                // shortest units (or odd rotations/scales), so it never dips underground.
                float groundY = _arenaGrid != null ? _arenaGrid.transform.position.y : 0f;
                float minEyeY = groundY + firstPersonMinEyeHeight;
                if (eyePos.y < minEyeY) eyePos.y = minEyeY;
                float yaw = _firstPersonTarget.eulerAngles.y;
                transform.position = eyePos;
                transform.rotation = Quaternion.Euler(
                    _fpPitch + _fpPunchPitch,
                    yaw + _fpPunchYaw,
                    _fpPunchRoll);
                return;
            }

            // The possessed unit can be destroyed on death without ExitFirstPerson being
            // called first; make sure the overview FOV (at the current zoom level)
            // comes back in that case too.
            if (_camera != null && !Mathf.Approximately(_camera.fieldOfView, GetZoomFov()))
            {
                _camera.fieldOfView = GetZoomFov();
            }

            // Oblique overview at the original 63.5 degree pitch, framed closer: the whole
            // green playfield stays above the bottom HUD (grey outer edges may hide under it).
            Quaternion desiredRotation = Quaternion.Euler(OverviewPitch, _enemyPerspective ? 180f : 0f, 0f);
            Vector3 desiredPosition = overviewPosition;
            if (TryComputeObliqueFraming(out Vector3 framed, out Vector3 viewCentre, out float groundSpan))
            {
                _lastViewCentre = viewCentre;
                desiredPosition = framed;
                if (_zoomLevel > 0 && _arenaGrid != null && !_zoomAtDefaultCentre)
                {
                    // Shift the framing so the view centres on the mouse zoom target,
                    // clamped so the zoomed visible span stays inside the arena.
                    float factor = Mathf.Tan(GetZoomFov() * 0.5f * Mathf.Deg2Rad)
                        / Mathf.Tan(OverviewFov * 0.5f * Mathf.Deg2Rad);
                    float tile = _arenaGrid.TileSize;
                    float halfArenaW = _arenaGrid.Width * tile * 0.5f;
                    float halfArenaD = _arenaGrid.Height * tile * 0.5f;
                    float halfVisDepth = groundSpan * factor * 0.5f;
                    float halfVisWidth = (_arenaGrid.Width * tile + 1.5f) * factor * 0.5f;
                    Vector3 centre = _arenaGrid.transform.position;
                    Vector3 target = _zoomTarget;
                    target.x = ClampInside(target.x,
                        centre.x - halfArenaW + halfVisWidth,
                        centre.x + halfArenaW - halfVisWidth, centre.x);
                    target.z = ClampInside(target.z,
                        centre.z - halfArenaD + halfVisDepth,
                        centre.z + halfArenaD - halfVisDepth, centre.z);
                    _zoomTarget = target;
                    Vector3 shift = target - viewCentre;
                    shift.y = 0f;
                    desiredPosition = framed + shift;
                }
            }
            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref _velocity, overviewReturnSmoothTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, Time.deltaTime * 10f);
        }

        /// <summary>
        /// Computes the near-top-down camera position. The ground span along the arena depth
        /// is converted to a perpendicular frustum span via the pitch sine, the view centre
        /// is shifted player-side so the player's King Tower stays above the HUD (the arena
        /// edges themselves may slide underneath it), and the camera is placed behind/above
        /// that centre along the view axis.
        /// </summary>
        private static float ClampInside(float value, float min, float max, float centre)
        {
            return min > max ? centre : Mathf.Clamp(value, min, max);
        }

        private bool TryComputeObliqueFraming(out Vector3 desiredPosition, out Vector3 viewCentre, out float groundSpanOut)
        {
            desiredPosition = Vector3.zero;
            viewCentre = Vector3.zero;
            groundSpanOut = 0f;
            if (_arenaGrid == null) _arenaGrid = FindAnyObjectByType<ClashRoyale.Grid.ArenaGrid>();
            if (_arenaGrid == null || _camera == null) return false;

            float tile = _arenaGrid.TileSize;
            float arenaW = _arenaGrid.Width * tile;
            float arenaD = _arenaGrid.Height * tile;
            float aspect = Mathf.Max(0.5f, _camera.aspect);
            float hud = Mathf.Clamp01(hudBottomFraction);

            // Ground-plane span (along arena depth) needed so the green playfield fits the
            // non-HUD area. The 0.94 factor accounts for perspective (the far edge compresses
            // toward the centre, so a straight linear fit would leave unused margins).
            float groundSpanForDepth = (arenaD + 0.4f) * 1.04f / Mathf.Max(0.5f, 1f - hud);
            float groundSpanForWidth = (arenaW + 1.5f) / aspect / Mathf.Sin(OverviewPitch * Mathf.Deg2Rad);
            float groundSpan = Mathf.Max(groundSpanForDepth, groundSpanForWidth);

            // Perpendicular frustum span at the centre depth, then camera distance.
            float perpSpan = groundSpan * Mathf.Sin(OverviewPitch * Mathf.Deg2Rad);
            float halfFovTan = Mathf.Tan(OverviewFov * 0.5f * Mathf.Deg2Rad);
            float dist = perpSpan / (2f * halfFovTan);

            // View centre on the ground: green playfield bottom edge lands just above the HUD.
            // The -0.08 bias compensates perspective, which stretches the near (bottom)
            // edge further down-screen than the linear estimate (centre shifts player-side).
            // Shifted 1.25 tiles south of the original centre (toward the blue/Player King).
            const float SouthShiftTiles = 1.25f;
            float centreZLocal = groundSpan * (0.49f - hud - 0.055f) - arenaD * 0.5f - SouthShiftTiles * tile;

            float pitchRad = OverviewPitch * Mathf.Deg2Rad;
            float sideSign = _enemyPerspective ? -1f : 1f;
            Vector3 centre = _arenaGrid.transform.position;
            viewCentre = new Vector3(centre.x, centre.y, centre.z + centreZLocal * sideSign);
            groundSpanOut = groundSpan;
            desiredPosition = viewCentre + new Vector3(0f, Mathf.Sin(pitchRad), -Mathf.Cos(pitchRad) * sideSign) * dist;
            return true;
        }
    }
}
