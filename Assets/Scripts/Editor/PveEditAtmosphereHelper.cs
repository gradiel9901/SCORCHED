#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Scorched.EditorTools
{
    /// <summary>
    /// Keeps the Solar Drought full-screen orange dust pass suppressed when editing or viewing
    /// non-desert scenes (such as PVE Map and MainMenu) and provides a one-click Edit Mode fog toggle
    /// without permanently disabling fog in Play Mode.
    /// </summary>
    [InitializeOnLoad]
    public static class PveEditAtmosphereHelper
    {
        private const string SuppressGlobalProp = "_ScorchedSuppressDroughtPass";
        private static readonly int IdSuppressDroughtPass = Shader.PropertyToID(SuppressGlobalProp);
        private static bool _editFogHidden;

        static PveEditAtmosphereHelper()
        {
            EditorSceneManager.activeSceneChangedInEditMode += (_, __) => SyncDroughtPassSuppression();
            EditorSceneManager.sceneOpened += (_, __) => SyncDroughtPassSuppression();
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.delayCall += SyncDroughtPassSuppression;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode && _editFogHidden)
            {
                // Always restore volumetric & distance fog before entering Play Mode so gameplay fog works normally.
                SetPveEditFogHidden(false, saveScene: false);
            }
            SyncDroughtPassSuppression();
        }

        public static void SyncDroughtPassSuppression()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            Scene active = SceneManager.GetActiveScene();
            bool suppress = !string.Equals(active.name, "Level 0 - Test Environment", System.StringComparison.OrdinalIgnoreCase);
            Shader.SetGlobalFloat(IdSuppressDroughtPass, suppress ? 1f : 0f);
            SceneView.RepaintAll();
        }

        [MenuItem("Tools/SCORCHED/Toggle PVE Map Fog (Edit Mode)")]
        public static void TogglePveEditFogMenu()
        {
            SetPveEditFogHidden(!_editFogHidden, saveScene: false);
        }

        [MenuItem("Tools/SCORCHED/Toggle PVE Map Fog (Edit Mode)", true)]
        private static bool TogglePveEditFogValidate()
        {
            Menu.SetChecked("Tools/SCORCHED/Toggle PVE Map Fog (Edit Mode)", _editFogHidden);
            return !EditorApplication.isPlaying;
        }

        public static void SetPveEditFogHidden(bool hidden, bool saveScene = false)
        {
            _editFogHidden = hidden;

            var volFog = Object.FindAnyObjectByType<BKPureNature.PureVolumetricFog>(FindObjectsInactive.Include);
            if (volFog != null)
            {
                volFog.gameObject.SetActive(!hidden);
            }

            if (string.Equals(SceneManager.GetActiveScene().name, "PVE Map", System.StringComparison.OrdinalIgnoreCase))
            {
                RenderSettings.fog = !hidden;
            }

            foreach (SceneView sv in SceneView.sceneViews)
            {
                if (sv != null && sv.sceneViewState != null)
                {
                    sv.sceneViewState.showFog = !hidden;
                    sv.Repaint();
                }
            }

            SyncDroughtPassSuppression();
            if (saveScene)
            {
                EditorSceneManager.SaveOpenScenes();
            }
        }
    }
}
#endif
