using UnityEngine;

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

        // Mouse-wheel zoom, three stepped levels used in both camera modes:
        // 0 = none (normal), 1 = medium, 2 = max zoom-in (FOV-based, see GetZoomFov).
        // Leaving first person always resets back to level 0.
        private int _zoomLevel;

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

        public void EnterFirstPerson(Transform target, float initialPitch = 8f, float eyeHeightBonus = 0f)
        {
            _firstPersonTarget = target;
            _fpPitch = initialPitch;
            _fpEyeHeightBonus = eyeHeightBonus;
            _fpPunchPitch = 0f;
            _fpPunchYaw = 0f;
            _fpPunchRoll = 0f;
            ApplyZoomFov();
        }

        private void Update()
        {
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel > 0.01f && _zoomLevel < 2)
            {
                _zoomLevel++;
                ApplyZoomFov();
            }
            else if (wheel < -0.01f && _zoomLevel > 0)
            {
                _zoomLevel--;
                ApplyZoomFov();
            }
        }

        /// <summary>Current FOV for the active zoom level in the active camera mode.</summary>
        private float GetZoomFov()
        {
            if (IsFirstPerson)
            {
                return _zoomLevel <= 0 ? firstPersonFov
                    : _zoomLevel == 1 ? firstPersonFov * 0.74f
                    : firstPersonFov * 0.51f;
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
            Quaternion desiredRotation = Quaternion.Euler(OverviewPitch, 0f, 0f);
            Vector3 desiredPosition = TryComputeObliqueFraming(out Vector3 framed) ? framed : overviewPosition;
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
        private bool TryComputeObliqueFraming(out Vector3 desiredPosition)
        {
            desiredPosition = Vector3.zero;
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
            float centreZLocal = groundSpan * (0.49f - hud - 0.055f) - arenaD * 0.5f;

            float pitchRad = OverviewPitch * Mathf.Deg2Rad;
            Vector3 centre = _arenaGrid.transform.position;
            Vector3 viewCentre = new Vector3(centre.x, centre.y, centre.z + centreZLocal);
            desiredPosition = viewCentre + new Vector3(0f, Mathf.Sin(pitchRad), -Mathf.Cos(pitchRad)) * dist;
            return true;
        }
    }
}
