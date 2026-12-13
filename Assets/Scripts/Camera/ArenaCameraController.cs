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
        [SerializeField] private Vector3 overviewEulerAngles = new Vector3(63.5f, 0f, 0f);
        [SerializeField] private float overviewReturnSmoothTime = 0.22f;

        [Header("First-Person Possession Camera")]
        [SerializeField] private Vector3 firstPersonEyeOffset = new Vector3(0f, 1.38f, 0.12f);
        [SerializeField] private float firstPersonFov = 70f;
        [SerializeField] private float overviewFov = 50f;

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
        }

        public void EnterFirstPerson(Transform target, float initialPitch = 8f, float eyeHeightBonus = 0f)
        {
            _firstPersonTarget = target;
            _fpPitch = initialPitch;
            _fpEyeHeightBonus = eyeHeightBonus;
            _fpPunchPitch = 0f;
            _fpPunchYaw = 0f;
            _fpPunchRoll = 0f;
            if (_camera != null) _camera.fieldOfView = firstPersonFov;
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
            if (_camera != null) _camera.fieldOfView = overviewFov;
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
            // called first; make sure the overview FOV comes back in that case too.
            if (_camera != null && !Mathf.Approximately(_camera.fieldOfView, overviewFov))
            {
                _camera.fieldOfView = overviewFov;
            }

            Quaternion desiredRotation = Quaternion.Euler(overviewEulerAngles);
            transform.position = Vector3.SmoothDamp(transform.position, overviewPosition, ref _velocity, overviewReturnSmoothTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, Time.deltaTime * 10f);
        }
    }
}
