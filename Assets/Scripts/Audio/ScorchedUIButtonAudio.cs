using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Scorched.Audio
{
    /// <summary>
    /// Attaches hover and click/press sound effects automatically to any UnityEngine.UI.Button.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedUIButtonAudio : MonoBehaviour, IPointerEnterHandler, IPointerDownHandler
    {
        [SerializeField] private bool _suppressDefaultClick;

        private Button _button;

        public bool SuppressDefaultClick
        {
            get => _suppressDefaultClick;
            set => _suppressDefaultClick = value;
        }

        private void Awake()
        {
            _button = GetComponent<Button>();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_button != null && !_button.IsInteractable()) return;
            ScorchedAudioManager.Instance?.PlayUIHover();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_button != null && !_button.IsInteractable()) return;
            if (_suppressDefaultClick) return;
            ScorchedAudioManager.Instance?.PlayUIClick();
        }
    }
}
