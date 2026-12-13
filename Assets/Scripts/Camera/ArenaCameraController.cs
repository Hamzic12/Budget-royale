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
            if (_camera != null) _camera.fieldOfView = firstPersonFov;
        }

        public void SetFirstPersonPitch(float pitch)
        {
            _fpPitch = pitch;
        }

        public void ExitFirstPerson()
        {
            _firstPersonTarget = null;
            _fpEyeHeightBonus = 0f;
            if (_camera != null) _camera.fieldOfView = overviewFov;
        }

        private void LateUpdate()
        {
            if (_firstPersonTarget != null)
            {
                Vector3 eyeOffset = firstPersonEyeOffset + Vector3.up * _fpEyeHeightBonus;
                Vector3 eyePos = _firstPersonTarget.TransformPoint(eyeOffset);
                float yaw = _firstPersonTarget.eulerAngles.y;
                transform.position = eyePos;
                transform.rotation = Quaternion.Euler(_fpPitch, yaw, 0f);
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
