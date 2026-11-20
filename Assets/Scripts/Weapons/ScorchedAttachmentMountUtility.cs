using Scorched.Inventory;
using UnityEngine;

namespace Scorched.Weapons
{
    /// <summary>
    /// Shared attachment socket builder & mesh/material swapper for both
    /// 1st-person AK-47 viewmodel and 3rd-person world rifle hierarchies.
    /// </summary>
    public static class ScorchedAttachmentMountUtility
    {
        public const string ScopeSocketName = "Socket_TopRail_Scope";
        public const string StabilizerSocketName = "Socket_Muzzle_Stabilizer";
        public const string MagazineSocketName = "Socket_MagWell_Magazine";

        private static MaterialPropertyBlock s_ExcludeGrdBlock;

        private static void ExcludeFromGpuResidentDrawer(Renderer r)
        {
            if (r == null) return;
            r.allowOcclusionWhenDynamic = false;
            if (s_ExcludeGrdBlock == null)
            {
                s_ExcludeGrdBlock = new MaterialPropertyBlock();
                s_ExcludeGrdBlock.SetFloat("_ScorchedNoGRD", 1f);
            }
            if (!r.HasPropertyBlock())
                r.SetPropertyBlock(s_ExcludeGrdBlock);
        }

        private static readonly Vector3 ScopeLocalPos = new Vector3(0.0f, 0.073f, 0.035f);
        private static readonly Vector3 StabilizerLocalPos = new Vector3(0.0f, 0.0367f, 0.524f);
        private static readonly Vector3 MagazineLocalPos = new Vector3(0.0f, -0.044f, 0.095f);
        private static readonly Vector3 MagazineLocalEuler = new Vector3(11.5f, 0.0f, 0.0f);

        public static void EnsureAttachmentSockets(Transform weaponRoot)
        {
            if (weaponRoot == null) return;
            EnsureSocket(weaponRoot, ScopeSocketName, ScopeLocalPos, Quaternion.identity);
            EnsureSocket(weaponRoot, StabilizerSocketName, StabilizerLocalPos, Quaternion.identity);
            EnsureSocket(weaponRoot, MagazineSocketName, MagazineLocalPos, Quaternion.Euler(MagazineLocalEuler));
        }

        public static void RefreshAttachments(
            Transform weaponRoot,
            ItemGrade scopeTier,
            ItemGrade stabilizerTier,
            ItemGrade magazineTier,
            bool isViewmodel)
        {
            if (weaponRoot == null) return;
            EnsureAttachmentSockets(weaponRoot);

            ApplySlotVisual(
                weaponRoot.Find(ScopeSocketName),
                ItemCategory.Scope,
                scopeTier,
                isViewmodel);

            ApplySlotVisual(
                weaponRoot.Find(StabilizerSocketName),
                ItemCategory.Stabilizer,
                stabilizerTier,
                isViewmodel);

            ApplySlotVisual(
                weaponRoot.Find(MagazineSocketName),
                ItemCategory.Magazine,
                magazineTier,
                isViewmodel);
        }

        private static Transform EnsureSocket(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            Transform socket = parent.Find(name);
            if (socket == null)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                socket = go.transform;
            }

            socket.localPosition = localPos;
            socket.localRotation = localRot;
            socket.localScale = Vector3.one;
            return socket;
        }

        private static void ApplySlotVisual(Transform socket, ItemCategory category, ItemGrade tier, bool isViewmodel)
        {
            if (socket == null) return;

            Transform visual = socket.Find("Visual");
            if (tier == ItemGrade.None)
            {
                if (visual != null) visual.gameObject.SetActive(false);
                Transform lensOff = socket.Find("OpticLens");
                if (lensOff != null) lensOff.gameObject.SetActive(false);
                return;
            }

            if (visual == null)
            {
                var visGo = new GameObject("Visual");
                visGo.transform.SetParent(socket, false);
                visGo.transform.localPosition = Vector3.zero;
                visGo.transform.localRotation = Quaternion.identity;
                visGo.transform.localScale = Vector3.one;
                visGo.AddComponent<MeshFilter>();
                visGo.AddComponent<MeshRenderer>();
                visual = visGo.transform;
            }

            visual.gameObject.SetActive(true);
            var mf = visual.GetComponent<MeshFilter>();
            var mr = visual.GetComponent<MeshRenderer>();

            string meshPath = GetMeshResourcePath(category, tier);
            string matPath = GetMaterialResourcePath(category, tier);

            Mesh m = Resources.Load<Mesh>(meshPath);
            Material mat = Resources.Load<Material>(matPath);
#if UNITY_EDITOR
            if (m == null) m = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>($"Assets/Resources/{meshPath}.asset");
            if (mat == null) mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>($"Assets/Resources/{matPath}.mat");
#endif
            if (mf != null && m != null) mf.sharedMesh = m;
            if (mr != null)
            {
                if (mat != null) mr.sharedMaterial = mat;
                ExcludeFromGpuResidentDrawer(mr);
                mr.shadowCastingMode = isViewmodel
                    ? UnityEngine.Rendering.ShadowCastingMode.Off
                    : UnityEngine.Rendering.ShadowCastingMode.On;
            }

            // Glowing optical lens disc inside mounted Scopes (1x red, 2x emerald, 4x gold)
            Transform lens = socket.Find("OpticLens");
            if (category == ItemCategory.Scope)
            {
                if (lens == null)
                {
                    var lensGo = new GameObject("OpticLens");
                    lensGo.transform.SetParent(socket, false);
                    lensGo.transform.localRotation = Quaternion.identity;
                    var lmf = lensGo.AddComponent<MeshFilter>();
                    var lmr = lensGo.AddComponent<MeshRenderer>();
                    Mesh discMesh = Resources.Load<Mesh>("Attachments/Mesh_Scope_LensDisc");
#if UNITY_EDITOR
                    if (discMesh == null) discMesh = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Resources/Attachments/Mesh_Scope_LensDisc.asset");
#endif
                    if (discMesh != null) lmf.sharedMesh = discMesh;
                    ExcludeFromGpuResidentDrawer(lmr);
                lmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lens = lensGo.transform;
                }

                lens.gameObject.SetActive(true);
                lens.localPosition = tier switch
                {
                    ItemGrade.Poor => new Vector3(0f, 0.025f, 0.008f),
                    ItemGrade.Good => new Vector3(0f, 0.026f, 0.015f),
                    _ => new Vector3(0f, 0.028f, 0.025f)
                };
                float scale = tier switch
                {
                    ItemGrade.Poor => 0.013f,
                    ItemGrade.Good => 0.015f,
                    _ => 0.018f
                };
                lens.localScale = Vector3.one * scale;

                string reticleMatPath = tier switch
                {
                    ItemGrade.Poor => "Attachments/M_Attachment_Reticle_Red",
                    ItemGrade.Good => "Attachments/M_Attachment_Reticle_Emerald",
                    _ => "Attachments/M_Attachment_Reticle_Gold"
                };
                Material rMat = Resources.Load<Material>(reticleMatPath);
#if UNITY_EDITOR
                if (rMat == null) rMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>($"Assets/Resources/{reticleMatPath}.mat");
#endif
                var lensRenderer = lens.GetComponent<MeshRenderer>();
                if (lensRenderer != null && rMat != null)
                {
                    lensRenderer.sharedMaterial = rMat;
                }
            }
            else if (lens != null)
            {
                lens.gameObject.SetActive(false);
            }
        }

        public static string GetMeshResourcePath(ItemCategory category, ItemGrade tier)
        {
            string cat = category switch
            {
                ItemCategory.Scope => "Scope",
                ItemCategory.Stabilizer => "Stabilizer",
                _ => "Magazine"
            };
            return $"Attachments/Mesh_{cat}_{tier}";
        }

        public static string GetMaterialResourcePath(ItemCategory category, ItemGrade tier)
        {
            string cat = category switch
            {
                ItemCategory.Scope => "Scope",
                ItemCategory.Stabilizer => "Stabilizer",
                _ => "Magazine"
            };
            return $"Attachments/M_Attachment_{cat}_{tier}";
        }
    }
}
