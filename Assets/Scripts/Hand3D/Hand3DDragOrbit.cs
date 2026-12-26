using UnityEngine;
using UnityEngine.EventSystems;

namespace SignLanguageLearner.Hand3D
{
    /// <summary>
    /// Allows dragging directly on the 3D demo RawImage card to orbit the 3D hand animation.
    /// Double-click resets the viewing angle.
    /// </summary>
    public class Hand3DDragOrbit : MonoBehaviour, IDragHandler, IPointerClickHandler
    {
        [SerializeField] private Hand3DDemoPlayer _demoPlayer;
        [SerializeField] private float _sensitivity = 0.45f;

        public void Initialize(Hand3DDemoPlayer demoPlayer)
        {
            _demoPlayer = demoPlayer;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_demoPlayer == null || _demoPlayer.IsFrontLocked)
            {
                return;
            }

            _demoPlayer.AddOrbit(-eventData.delta.x * _sensitivity, eventData.delta.y * _sensitivity);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_demoPlayer != null && !_demoPlayer.IsFrontLocked && eventData.clickCount >= 2)
            {
                _demoPlayer.ResetOrbit();
            }
        }
    }
}
