using UnityEngine;

namespace Scorched.Survival
{
    /// <summary>
    /// Runtime asset manifest holding references to all Monsoon Deluge URP shaders, materials,
    /// Nano Banana textures, and organic non-voxel particle sprites so both Editor PlayMode
    /// and standalone builds can instantiate storm effects cleanly without Editor AssetDatabase.
    /// </summary>
    [CreateAssetMenu(fileName = "MonsoonResourceManifest", menuName = "SCORCHED/Monsoon Resource Manifest")]
    public class MonsoonResourceManifest : ScriptableObject
    {
        [Header("Materials")]
        public Material hyperRealisticFloodMat;
        public Material stormNightSkyboxMat;
        public Material hypothermiaFrostMat;
        public Material floodCollapseMat;

        [Header("Particle & Environment Textures")]
        public Texture2D rainStreakTex;
        public Texture2D rainSplashTex;
        public Texture2D windMistTex;
        public Texture2D eventFogSheetTex;
        public Texture2D lightningBoltTex;
        public Texture2D wallFloodWaterloggedTex;
        public Texture2D floodFoamTex;
        public Texture2D bowWakeFoamTex;
        public Texture2D rippleRingNormalTex;
        public Texture2D wadingSprayTex;
        public Texture2D collapseFractureNormalTex;
        public Texture2D muddyTorrentEruptionTex;
        public Texture2D splinteredDebrisAtlasTex;

        private static MonsoonResourceManifest _cached;

        public static MonsoonResourceManifest Load()
        {
            if (_cached == null)
            {
                _cached = Resources.Load<MonsoonResourceManifest>("MonsoonResourceManifest");
            }
            return _cached;
        }
    }
}
