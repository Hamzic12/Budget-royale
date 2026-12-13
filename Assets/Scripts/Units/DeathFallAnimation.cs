using UnityEngine;

namespace ClashRoyale.Units
{
    /// <summary>
    /// Short death animation for detached unit/building models: troops topple over
    /// (and flying corpses drop to the ground), everything shrinks slightly and
    /// sinks, then the model is destroyed. Runs on the corpse object itself so it
    /// survives the dying unit GameObject being destroyed.
    /// </summary>
    public class DeathFallAnimation : MonoBehaviour
    {
        private const float Duration = 0.5f;

        private float _timer;
        private bool _topple;
        private float _dropHeight;
        private Quaternion _startRot;
        private Vector3 _startPos;
        private Vector3 _startScale;

        public static DeathFallAnimation Begin(GameObject corpse, bool topple, float dropHeight)
        {
            DeathFallAnimation anim = corpse.AddComponent<DeathFallAnimation>();
            anim._topple = topple;
            anim._dropHeight = dropHeight;
            anim._startRot = corpse.transform.rotation;
            anim._startPos = corpse.transform.position;
            anim._startScale = corpse.transform.localScale;
            return anim;
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            float t = Mathf.Clamp01(_timer / Duration);
            float ease = t * t;

            if (_topple)
            {
                Quaternion fall = _startRot * Quaternion.Euler(-90f, 0f, 0f);
                transform.rotation = Quaternion.Slerp(_startRot, fall, ease);
            }

            transform.position = new Vector3(
                _startPos.x,
                _startPos.y - _dropHeight * ease - 0.25f * ease,
                _startPos.z);
            transform.localScale = _startScale * (1f - 0.25f * ease);

            if (t >= 1f) Destroy(gameObject);
        }
    }
}
