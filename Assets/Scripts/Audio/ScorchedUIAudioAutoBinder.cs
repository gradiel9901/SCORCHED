using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Scorched.Audio
{
    /// <summary>
    /// Automatically discovers and binds ScorchedUIButtonAudio onto every UnityEngine.UI.Button
    /// across MainMenu.unity and Level 0 - Test Environment.unity (including dynamically created runtime menus).
    /// </summary>
    [DisallowMultipleComponent]
    public class ScorchedUIAudioAutoBinder : MonoBehaviour
    {
        private const float ScanIntervalSeconds = 0.6f;

        private float _scanTimer = 0f;
        private int _lastBoundButtonCount = 0;

        private void OnEnable()
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        private void Start()
        {
            BindAllButtonsInScene();
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _scanTimer = 0f;
            BindAllButtonsInScene();
        }

        private void Update()
        {
            _scanTimer += Time.unscaledDeltaTime;
            if (_scanTimer >= ScanIntervalSeconds)
            {
                _scanTimer = 0f;
                BindAllButtonsInScene();
            }
        }

        public int BindAllButtonsInScene()
        {
            var buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
            int newlyBound = 0;

            for (int i = 0; i < buttons.Length; i++)
            {
                var btn = buttons[i];
                if (btn == null) continue;

                var uiAudio = btn.GetComponent<ScorchedUIButtonAudio>();
                if (uiAudio == null)
                {
                    uiAudio = btn.gameObject.AddComponent<ScorchedUIButtonAudio>();
                    newlyBound++;
                }

                // Suppress standard click on room-creation buttons so sfx_ui_room_creation plays cleanly
                string n = btn.gameObject.name;
                if (n == "Btn_HostDeploy" || n == "Btn_HostOnlineRelay" || n == "Btn_StartMatch")
                {
                    uiAudio.SuppressDefaultClick = true;
                }
            }

            var toggles = FindObjectsByType<Toggle>(FindObjectsInactive.Include);
            for (int i = 0; i < toggles.Length; i++)
            {
                var tog = toggles[i];
                if (tog == null) continue;
                if (tog.GetComponent<ScorchedUIButtonAudio>() == null)
                {
                    tog.gameObject.AddComponent<ScorchedUIButtonAudio>();
                    newlyBound++;
                }
            }

            _lastBoundButtonCount = buttons.Length + toggles.Length;
            return newlyBound;
        }

        public int LastBoundButtonCount => _lastBoundButtonCount;
    }
}
