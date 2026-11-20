using System.Collections.Generic;
using UnityEngine;

namespace Scorched.EditorTools
{
    /// <summary>
    /// High-resolution 3D Signed-Distance-Field (SDF) Marching Cubes anatomical skull sculptor.
    /// Tuned to authentic human osteology proportions (craniofacial ratio, closed bony orbital walls,
    /// sleek zygomatic arches, fluted alveolar maxilla, sharp angular mandible, 28 sculpted teeth,
    /// and charred cervical vertebrae seating cleanly inside the operator collar).
    /// </summary>
    public static class GhostRiderSkullSdfSculptor
    {
        private static readonly Vector3 MinBound = new Vector3(-0.105f, -0.048f, -0.135f);
        private static readonly Vector3 MaxBound = new Vector3(0.105f, 0.255f, 0.125f);
        private const int Nx = 96;
        private const int Ny = 128;
        private const int Nz = 108;

        public static Mesh BuildHyperRealisticSkullMesh()
        {
            float[,,] sdf = SampleSkullSdfGrid();
            ExtractMarchingCubes(sdf, out List<Vector3> verts, out List<int> tris);

            // Smooth voxel stepping while preserving sharp anatomical ridges
            TaubinSmooth(verts, tris, iterations: 4, lambda: 0.44f, mu: -0.46f);
            EnsureOutwardWindingAgainstSdf(verts, tris);

            int skullVertCount = verts.Count;
            var uvs = new List<Vector2>(skullVertCount + 4096);
            var cols = new List<Color>(skullVertCount + 4096);

            for (int i = 0; i < skullVertCount; i++)
            {
                Vector3 p = verts[i];
                uvs.Add(new Vector2(p.x * 5f + 0.5f, p.y * 5f));
                ComputeVertexSdfShading(p, out float ao, out float heat);
                cols.Add(new Color(ao, heat, 0f, 1f)); // B=0 -> Bone/Char
            }

            // 28 individually sculpted anatomical teeth (upper maxilla + lower mandible)
            AddAnatomicalTeeth(verts, uvs, cols, tris, isUpper: true);
            AddAnatomicalTeeth(verts, uvs, cols, tris, isUpper: false);

            var mesh = new Mesh
            {
                name = "GhostRider_HyperSkullMesh",
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32
            };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float[,,] SampleSkullSdfGrid()
        {
            float[,,] grid = new float[Nx + 1, Ny + 1, Nz + 1];
            Vector3 size = MaxBound - MinBound;
            for (int iz = 0; iz <= Nz; iz++)
            {
                float z = MinBound.z + (iz / (float)Nz) * size.z;
                for (int iy = 0; iy <= Ny; iy++)
                {
                    float y = MinBound.y + (iy / (float)Ny) * size.y;
                    for (int ix = 0; ix <= Nx; ix++)
                    {
                        float x = MinBound.x + (ix / (float)Nx) * size.x;
                        grid[ix, iy, iz] = EvaluateSkullSdf(new Vector3(x, y, z));
                    }
                }
            }
            return grid;
        }

        private static float EvaluateSkullSdf(Vector3 p)
        {
            float ax = Mathf.Abs(p.x);
            Vector3 sym = new Vector3(ax, p.y, p.z);

            // 1. Cranium Vault (realistic human parietal/frontal/occipital proportions: ~14.4cm wide, 18.6cm deep)
            float cranium = SdEllipsoid(p - new Vector3(0f, 0.168f, -0.018f), new Vector3(0.072f, 0.068f, 0.092f));
            float forehead = SdEllipsoid(p - new Vector3(0f, 0.175f, 0.022f), new Vector3(0.058f, 0.052f, 0.056f));
            float occiput = SdEllipsoid(p - new Vector3(0f, 0.132f, -0.050f), new Vector3(0.058f, 0.048f, 0.056f));
            float d = Smin(Smin(cranium, forehead, 0.020f), occiput, 0.022f);

            // Flatten base at occipital condyles / foramen magnum
            float baseCut = 0.088f - p.y + Mathf.Clamp01((-p.z + 0.01f) * 3f) * 0.012f;
            d = Smax(d, baseCut * 0.50f, 0.015f);

            // 2. Crisp Supraorbital Brow Ridge & Glabella (sharp fierce Ghost Rider brow)
            Vector3 browInner = new Vector3(0.005f, 0.163f - ax * 0.10f, 0.066f);
            Vector3 browOuter = new Vector3(0.046f, 0.168f, 0.052f);
            float brow = SdCapsule(sym, browInner, browOuter, 0.0085f);
            d = Smin(d, brow, 0.009f);

            // 3. Sleek Facial Skeleton (solid orbital backing wall so sockets are 100% enclosed, zero temple holes)
            float faceBlock = SdEllipsoid(p - new Vector3(0f, 0.130f, 0.032f), new Vector3(0.060f, 0.046f, 0.054f));
            d = Smin(d, faceBlock, 0.012f);

            // Refined Zygomatic Cheekbones (flush with face profile — NO cartoon lateral knobs!)
            float malar = SdCapsule(sym,
                new Vector3(0.038f, 0.122f, 0.062f),
                new Vector3(0.056f, 0.124f, 0.034f),
                0.0095f);
            d = Smin(d, malar, 0.008f);

            // Thin Zygomatic Arch connecting cheek to temporal bone
            float arch = SdCapsule(sym,
                new Vector3(0.056f, 0.124f, 0.034f),
                new Vector3(0.061f, 0.129f, -0.016f),
                0.0052f);
            d = Smin(d, arch, 0.005f);

            // 4. Maxilla Upper Jaw Arch (slim sculpted alveolar bone, NOT puffy tube!)
            Vector3 muzzleP = new Vector3(p.x, p.y - 0.095f, p.z - 0.040f);
            float muzzleArch = SdSlimAlveolarArch(muzzleP, rWidth: 0.033f, rDepth: 0.044f, thickness: 0.0075f, heightScale: 1.55f);
            // Subtle vertical tooth-root flutes (jugae alveolaria) on anterior maxilla
            if (p.z > 0.050f && p.y > 0.078f && p.y < 0.105f)
            {
                float ang = Mathf.Atan2(p.x, Mathf.Max(0.001f, p.z - 0.040f));
                muzzleArch -= Mathf.Cos(ang * 22f) * 0.0007f;
            }
            d = Smin(d, muzzleArch, 0.008f);

            // Sharp Nasal Bone Bridge & Anterior Nasal Spine
            float nasalBridge = SdCapsule(p, new Vector3(0f, 0.158f, 0.072f), new Vector3(0f, 0.132f, 0.085f), 0.0058f);
            d = Smin(d, nasalBridge, 0.006f);

            // 5. TRUE ANATOMICAL SUBTRACTIONS
            // 5a. Deep Enclosed Orbital Sockets (slightly tilted square-oval anatomy)
            Vector3 orbitCenter = new Vector3(0.029f, 0.144f, 0.056f);
            Vector3 op = new Vector3(ax - orbitCenter.x, (p.y - orbitCenter.y) + (ax - orbitCenter.x) * 0.10f, p.z - orbitCenter.z);
            float orbitBox = SdRoundedBox(op, new Vector3(0.0165f, 0.0145f, 0.028f), 0.0075f);
            d = Smax(d, -orbitBox, 0.0045f);

            // Infraorbital cheek concavity below eye rim
            float canineFossa = SdEllipsoid(sym - new Vector3(0.025f, 0.114f, 0.068f), new Vector3(0.011f, 0.010f, 0.010f));
            d = Smax(d, -canineFossa, 0.005f);

            // 5b. Inverted-Pear Piriform Nasal Aperture + Internal Septum
            float nasalUpper = SdCapsule(p, new Vector3(0f, 0.130f, 0.084f), new Vector3(0f, 0.112f, 0.052f), 0.0065f);
            float nasalLower = SdEllipsoid(p - new Vector3(0f, 0.111f, 0.072f), new Vector3(0.011f, 0.0115f, 0.024f));
            float nasalCavity = Smin(nasalUpper, nasalLower, 0.003f);
            d = Smax(d, -nasalCavity, 0.003f);

            float septum = Mathf.Max(ax - 0.0018f, SdEllipsoid(p - new Vector3(0f, 0.115f, 0.064f), new Vector3(0.008f, 0.012f, 0.016f)));
            d = Mathf.Min(d, septum);

            // 5c. Temporal Fossa Hollows (sunken sides behind brow — stays outside orbital wall!)
            float temple = SdEllipsoid(sym - new Vector3(0.076f, 0.158f, 0.012f), new Vector3(0.014f, 0.025f, 0.026f));
            d = Smax(d, -temple, 0.008f);

            // 5d. Sub-Zygomatic Cheek Hollow & Narrow Tunnel Gap under arch
            float cheekHollow = SdEllipsoid(sym - new Vector3(0.048f, 0.100f, 0.032f), new Vector3(0.015f, 0.018f, 0.024f));
            d = Smax(d, -cheekHollow, 0.006f);

            float zygomaticTunnel = SdCapsule(sym, new Vector3(0.048f, 0.132f, 0.014f), new Vector3(0.048f, 0.100f, 0.005f), 0.0085f);
            d = Smax(d, -zygomaticTunnel, 0.0035f);

            // 5e. Deep Oral Interior Shadow Pocket behind teeth
            float mouthHollow = SdEllipsoid(p - new Vector3(0f, 0.074f, 0.042f), new Vector3(0.027f, 0.022f, 0.038f));
            d = Smax(d, -mouthHollow, 0.004f);

            // 6. Chiseled Angular Mandible (sleek menacing jaw, slightly snarling ~4 deg open)
            float jaw = SdMandible(p);
            d = Smin(d, jaw, 0.005f);

            // 7. Charred Cervical Spine Column (C1-C4 Vertebrae descending cleanly behind collar placket)
            float spineCol = SdCapsule(p, new Vector3(0f, 0.105f, -0.024f), new Vector3(0f, -0.018f, -0.026f), 0.019f);
            float vertebraeRidges = Mathf.Sin(p.y * 230f) * 0.0026f;
            float spinous = SdCapsule(p, new Vector3(0f, 0.095f, -0.042f), new Vector3(0f, -0.012f, -0.044f), 0.0065f);
            float neckUnion = Smin(spineCol + vertebraeRidges, spinous + vertebraeRidges * 0.5f, 0.005f);
            d = Smin(d, neckUnion, 0.008f);

            // Fine anatomical cranial sutures (coronal + sagittal seams)
            if (p.y > 0.175f)
            {
                float sagittal = Mathf.Abs(p.x) - 0.0014f;
                float coronal = Mathf.Abs(p.z - 0.012f + ax * 0.25f) - 0.0014f;
                float sutureMask = Mathf.Min(sagittal, coronal);
                if (sutureMask < 0.0028f)
                {
                    d += (0.0028f - sutureMask) * 0.35f;
                }
            }

            return d;
        }

        private static float SdMandible(Vector3 p)
        {
            Vector3 pivot = new Vector3(0f, 0.118f, -0.022f);
            Vector3 lp = p - pivot;
            float angOpen = 0.075f; // Tight aggressive 4.3 degree snarl
            float sn = Mathf.Sin(angOpen);
            float cs = Mathf.Cos(angOpen);
            Vector3 rp = new Vector3(lp.x, lp.y * cs - lp.z * sn, lp.y * sn + lp.z * cs) + pivot;
            Vector3 rSym = new Vector3(Mathf.Abs(rp.x), rp.y, rp.z);

            // Slim anatomical jaw body + square mental protuberance + gonial corner + ascending ramus
            Vector3 c0 = new Vector3(0.000f, 0.048f, 0.078f); // Chin symphysis
            Vector3 c1 = new Vector3(0.019f, 0.050f, 0.072f); // Square chin corner
            Vector3 c2 = new Vector3(0.039f, 0.058f, 0.032f); // Jaw body
            Vector3 c3 = new Vector3(0.050f, 0.068f, -0.004f); // Gonial angle
            Vector3 c4 = new Vector3(0.052f, 0.116f, -0.020f); // Condyle inside zygomatic arch

            float d1 = SdCapsule(rSym, c0, c1, 0.0078f);
            float d2 = SdCapsule(rSym, c1, c2, 0.0072f);
            float d3 = SdCapsule(rSym, c2, c3, 0.0070f);
            float d4 = SdCapsule(rSym, c3, c4, 0.0062f);
            float d5 = SdCapsule(rSym, new Vector3(0.049f, 0.092f, 0.000f), new Vector3(0.048f, 0.115f, 0.014f), 0.0045f);

            float body = Smin(Smin(d1, d2, 0.005f), Smin(d3, Smin(d4, d5, 0.004f), 0.005f), 0.005f);
            float chinPoint = SdRoundedBox(rp - new Vector3(0f, 0.045f, 0.078f), new Vector3(0.012f, 0.007f, 0.006f), 0.003f);
            return Smin(body, chinPoint, 0.004f);
        }

        private static float SdSlimAlveolarArch(Vector3 p, float rWidth, float rDepth, float thickness, float heightScale)
        {
            float ang = Mathf.Atan2(p.x / rWidth, Mathf.Max(0.001f, p.z / rDepth));
            ang = Mathf.Clamp(ang, -1.28f, 1.28f);
            Vector3 closest = new Vector3(Mathf.Sin(ang) * rWidth, 0f, Mathf.Cos(ang) * rDepth);
            Vector3 d = p - closest;
            return new Vector2(new Vector2(d.x, d.z).magnitude, d.y / heightScale).magnitude - thickness;
        }

        private static float SdRoundedBox(Vector3 p, Vector3 b, float r)
        {
            Vector3 q = new Vector3(Mathf.Abs(p.x) - b.x, Mathf.Abs(p.y) - b.y, Mathf.Abs(p.z) - b.z);
            Vector3 maxQ = new Vector3(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f), Mathf.Max(q.z, 0f));
            return maxQ.magnitude + Mathf.Min(Mathf.Max(q.x, Mathf.Max(q.y, q.z)), 0f) - r;
        }

        private static float SdEllipsoid(Vector3 p, Vector3 r)
        {
            float k0 = new Vector3(p.x / r.x, p.y / r.y, p.z / r.z).magnitude;
            float k1 = new Vector3(p.x / (r.x * r.x), p.y / (r.y * r.y), p.z / (r.z * r.z)).magnitude;
            return k0 * (k0 - 1.0f) / Mathf.Max(k1, 1e-5f);
        }

        private static float SdCapsule(Vector3 p, Vector3 a, Vector3 b, float r)
        {
            Vector3 pa = p - a;
            Vector3 ba = b - a;
            float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Mathf.Max(Vector3.Dot(ba, ba), 1e-6f));
            return (pa - ba * h).magnitude - r;
        }

        private static float Smin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1.0f - h);
        }

        private static float Smax(float a, float b, float k)
        {
            return -Smin(-a, -b, k);
        }

        private static void ComputeVertexSdfShading(Vector3 p, out float boneAO, out float heatMask)
        {
            float ax = Mathf.Abs(p.x);

            // True cavity occlusion: sample along multiple radii — only NEGATIVE SDF nearby means a true concavity!
            float occ = 0f;
            Vector3[] dirs =
            {
                new Vector3(1,0,0), new Vector3(-1,0,0),
                new Vector3(0,1,0), new Vector3(0,-1,0),
                new Vector3(0,0,1), new Vector3(0,0,-1),
                new Vector3(0.7f,0.7f,0), new Vector3(-0.7f,0.7f,0),
                new Vector3(0,0.7f,0.7f), new Vector3(0,0.7f,-0.7f)
            };
            const float probe = 0.015f;
            for (int i = 0; i < dirs.Length; i++)
            {
                float ds = EvaluateSkullSdf(p + dirs[i] * probe);
                if (ds < 0.001f)
                {
                    occ += Mathf.Clamp01((0.001f - ds) / 0.008f);
                }
            }
            boneAO = Mathf.Clamp01(0.95f - (occ / 4.0f) * 0.85f);

            // Deep dark soot inside eye orbits, nasal hollow, oral cavity, & neck collar base
            float orbitDist = Vector2.Distance(new Vector2(ax, p.y), new Vector2(0.029f, 0.144f));
            if (orbitDist < 0.021f && p.z > 0.025f && p.z < 0.072f)
            {
                float depthT = Mathf.Clamp01((0.072f - p.z) / 0.028f);
                boneAO = Mathf.Min(boneAO, Mathf.Lerp(0.45f, 0.02f, depthT));
            }
            if (ax < 0.012f && p.y > 0.098f && p.y < 0.132f && p.z > 0.045f && p.z < 0.084f)
            {
                boneAO = Mathf.Min(boneAO, 0.05f);
            }
            if (p.z < 0.068f && p.y < 0.088f && p.y > 0.050f && ax < 0.032f)
            {
                boneAO = Mathf.Min(boneAO, 0.10f);
            }
            // Darken lower neck collar shroud smoothly into the soldier hood
            if (p.y < 0.032f)
            {
                boneAO *= Mathf.Lerp(0.08f, 0.72f, Mathf.Clamp01((p.y + 0.015f) / 0.047f));
            }

            // Ember heat focused inside deep sockets + top cranium crown
            float socketGlow = (orbitDist < 0.018f && p.z > 0.025f && p.z < 0.058f)
                ? Mathf.Clamp01((0.058f - p.z) / 0.022f) * 0.90f
                : 0f;
            float crownHeat = Mathf.Clamp01((p.y - 0.195f) / 0.048f) * 0.45f;
            heatMask = Mathf.Max(socketGlow, crownHeat);
        }

        private static void AddAnatomicalTeeth(List<Vector3> verts, List<Vector2> uvs, List<Color> cols, List<int> tris, bool isUpper)
        {
            const int teethCount = 14;
            for (int i = 0; i < teethCount; i++)
            {
                float frac = (i / (float)(teethCount - 1)) * 2f - 1f;
                float ang = frac * 1.15f;
                float rX = isUpper ? 0.030f : 0.028f;
                float rZ = isUpper ? 0.040f : 0.037f;

                Vector3 rootPos = new Vector3(
                    Mathf.Sin(ang) * rX,
                    isUpper ? 0.084f : 0.0565f,
                    0.042f + Mathf.Cos(ang) * rZ);

                float absF = Mathf.Abs(frac);
                bool isIncisor = absF < 0.26f;
                bool isCanine = absF >= 0.26f && absF < 0.44f;

                float width = isIncisor ? 0.0033f : (isCanine ? 0.0031f : 0.0039f);
                float depth = isIncisor ? 0.0026f : (isCanine ? 0.0032f : 0.0040f);
                float height = isCanine ? 0.0112f : (isIncisor ? 0.0096f : 0.0082f);
                float tipScale = isCanine ? 0.38f : (isIncisor ? 0.62f : 0.84f);

                Quaternion rot = Quaternion.Euler(isUpper ? 5f : -5f, ang * Mathf.Rad2Deg, 0f);
                AddSculptedTooth(verts, uvs, cols, tris, rootPos, rot, width, height, depth, tipScale, isUpper);
            }
        }

        private static void AddSculptedTooth(
            List<Vector3> verts, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 rootCenter, Quaternion rot, float w, float h, float d, float tipScale, bool pointDown)
        {
            const int rings = 4;
            const int segs = 10;
            int baseIdx = verts.Count;

            for (int r = 0; r <= rings; r++)
            {
                float t = (float)r / rings;
                float y = (pointDown ? -1f : 1f) * (t * h);
                float profile = Mathf.Sin(Mathf.Clamp01(t * 0.72f + 0.15f) * Mathf.PI);
                float rx = w * Mathf.Lerp(0.85f, tipScale, t * t) * (0.85f + 0.22f * profile);
                float rz = d * Mathf.Lerp(0.90f, tipScale * 0.65f, t * t);

                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    float ang = u * Mathf.PI * 2f;
                    Vector3 local = new Vector3(Mathf.Cos(ang) * rx, y, Mathf.Sin(ang) * rz);
                    verts.Add(rootCenter + rot * local);
                    uvs.Add(new Vector2(u, t));

                    float ao = Mathf.Lerp(0.32f, 0.96f, Mathf.Pow(t, 0.65f));
                    cols.Add(new Color(ao, 0.01f, 1f, 1f)); // B=1 -> Enamel
                }
            }

            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = baseIdx + r * stride + s;
                    int b = a + 1;
                    int c = a + stride;
                    int dIdx = c + 1;
                    if (pointDown)
                    {
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(dIdx);
                    }
                    else
                    {
                        tris.Add(a); tris.Add(b); tris.Add(c);
                        tris.Add(b); tris.Add(dIdx); tris.Add(c);
                    }
                }
            }

            int tipCenter = verts.Count;
            Vector3 tipOffset = new Vector3(0f, (pointDown ? -1f : 1f) * (h * 1.03f), 0f);
            verts.Add(rootCenter + rot * tipOffset);
            uvs.Add(new Vector2(0.5f, 1f));
            cols.Add(new Color(0.98f, 0.01f, 1f, 1f));
            int lastRingStart = baseIdx + rings * stride;
            for (int s = 0; s < segs; s++)
            {
                if (pointDown)
                {
                    tris.Add(lastRingStart + s); tris.Add(tipCenter); tris.Add(lastRingStart + s + 1);
                }
                else
                {
                    tris.Add(lastRingStart + s); tris.Add(lastRingStart + s + 1); tris.Add(tipCenter);
                }
            }
        }

        private static void EnsureOutwardWindingAgainstSdf(List<Vector3> verts, List<int> tris)
        {
            const float eps = 0.002f;
            for (int i = 0; i < tris.Count; i += 3)
            {
                int ia = tris[i], ib = tris[i + 1], ic = tris[i + 2];
                Vector3 va = verts[ia], vb = verts[ib], vc = verts[ic];
                Vector3 center = (va + vb + vc) * (1f / 3f);
                Vector3 triNormal = Vector3.Cross(vb - va, vc - va);

                float gx = EvaluateSkullSdf(center + new Vector3(eps, 0, 0)) - EvaluateSkullSdf(center - new Vector3(eps, 0, 0));
                float gy = EvaluateSkullSdf(center + new Vector3(0, eps, 0)) - EvaluateSkullSdf(center - new Vector3(0, eps, 0));
                float gz = EvaluateSkullSdf(center + new Vector3(0, 0, eps)) - EvaluateSkullSdf(center - new Vector3(0, 0, eps));
                Vector3 grad = new Vector3(gx, gy, gz);

                if (Vector3.Dot(triNormal, grad) < 0f)
                {
                    tris[i + 1] = ic;
                    tris[i + 2] = ib;
                }
            }
        }

        private static void TaubinSmooth(List<Vector3> verts, List<int> tris, int iterations, float lambda, float mu)
        {
            int n = verts.Count;
            var neighbors = new List<int>[n];
            for (int i = 0; i < n; i++) neighbors[i] = new List<int>(8);

            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                AddUnique(neighbors[a], b); AddUnique(neighbors[a], c);
                AddUnique(neighbors[b], a); AddUnique(neighbors[b], c);
                AddUnique(neighbors[c], a); AddUnique(neighbors[c], b);
            }

            var temp = new Vector3[n];
            for (int iter = 0; iter < iterations; iter++)
            {
                SmoothStep(verts, neighbors, temp, lambda);
                SmoothStep(verts, neighbors, temp, mu);
            }
        }

        private static void SmoothStep(List<Vector3> verts, List<int>[] neighbors, Vector3[] temp, float factor)
        {
            int n = verts.Count;
            for (int i = 0; i < n; i++)
            {
                var nb = neighbors[i];
                if (nb.Count == 0) { temp[i] = verts[i]; continue; }
                Vector3 avg = Vector3.zero;
                for (int j = 0; j < nb.Count; j++) avg += verts[nb[j]];
                avg /= nb.Count;
                temp[i] = verts[i] + (avg - verts[i]) * factor;
            }
            for (int i = 0; i < n; i++) verts[i] = temp[i];
        }

        private static void AddUnique(List<int> list, int val)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == val) return;
            list.Add(val);
        }

        private static void ExtractMarchingCubes(float[,,] sdf, out List<Vector3> verts, out List<int> tris)
        {
            verts = new List<Vector3>(32768);
            tris = new List<int>(65536);
            var edgeVertCache = new Dictionary<long, int>(65536);

            Vector3 step = new Vector3(
                (MaxBound.x - MinBound.x) / Nx,
                (MaxBound.y - MinBound.y) / Ny,
                (MaxBound.z - MinBound.z) / Nz);

            float[] val = new float[8];
            Vector3[] pos = new Vector3[8];
            int[] edgeVert = new int[12];

            for (int z = 0; z < Nz; z++)
            {
                for (int y = 0; y < Ny; y++)
                {
                    for (int x = 0; x < Nx; x++)
                    {
                        val[0] = sdf[x, y, z];
                        val[1] = sdf[x + 1, y, z];
                        val[2] = sdf[x + 1, y, z + 1];
                        val[3] = sdf[x, y, z + 1];
                        val[4] = sdf[x, y + 1, z];
                        val[5] = sdf[x + 1, y + 1, z];
                        val[6] = sdf[x + 1, y + 1, z + 1];
                        val[7] = sdf[x, y + 1, z + 1];

                        int cubeIdx = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            if (val[i] < 0f) cubeIdx |= (1 << i);
                        }
                        int edgeFlags = EdgeTable[cubeIdx];
                        if (edgeFlags == 0) continue;

                        float x0 = MinBound.x + x * step.x, x1 = x0 + step.x;
                        float y0 = MinBound.y + y * step.y, y1 = y0 + step.y;
                        float z0 = MinBound.z + z * step.z, z1 = z0 + step.z;

                        pos[0] = new Vector3(x0, y0, z0);
                        pos[1] = new Vector3(x1, y0, z0);
                        pos[2] = new Vector3(x1, y0, z1);
                        pos[3] = new Vector3(x0, y0, z1);
                        pos[4] = new Vector3(x0, y1, z0);
                        pos[5] = new Vector3(x1, y1, z0);
                        pos[6] = new Vector3(x1, y1, z1);
                        pos[7] = new Vector3(x0, y1, z1);

                        for (int e = 0; e < 12; e++)
                        {
                            if ((edgeFlags & (1 << e)) == 0) continue;
                            long key = GetEdgeKey(x, y, z, e);
                            if (!edgeVertCache.TryGetValue(key, out int vIdx))
                            {
                                int c0 = EdgeCornerA[e];
                                int c1 = EdgeCornerB[e];
                                float t = Mathf.Clamp01(-val[c0] / (val[c1] - val[c0] + 1e-12f));
                                vIdx = verts.Count;
                                verts.Add(Vector3.Lerp(pos[c0], pos[c1], t));
                                edgeVertCache[key] = vIdx;
                            }
                            edgeVert[e] = vIdx;
                        }

                        int triRow = cubeIdx * 16;
                        for (int i = 0; TriTable[triRow + i] != -1; i += 3)
                        {
                            tris.Add(edgeVert[TriTable[triRow + i]]);
                            tris.Add(edgeVert[TriTable[triRow + i + 2]]);
                            tris.Add(edgeVert[TriTable[triRow + i + 1]]);
                        }
                    }
                }
            }
        }

        private static long GetEdgeKey(int x, int y, int z, int edge)
        {
            int ex = x, ey = y, ez = z, axis = 0;
            switch (edge)
            {
                case 0: axis = 0; break;
                case 1: ex = x + 1; axis = 2; break;
                case 2: ez = z + 1; axis = 0; break;
                case 3: axis = 2; break;
                case 4: ey = y + 1; axis = 0; break;
                case 5: ex = x + 1; ey = y + 1; axis = 2; break;
                case 6: ey = y + 1; ez = z + 1; axis = 0; break;
                case 7: ey = y + 1; axis = 2; break;
                case 8: axis = 1; break;
                case 9: ex = x + 1; axis = 1; break;
                case 10: ex = x + 1; ez = z + 1; axis = 1; break;
                case 11: ez = z + 1; axis = 1; break;
            }
            return ((long)ex << 34) | ((long)ey << 20) | ((long)ez << 6) | (long)axis;
        }

        private static readonly int[] EdgeCornerA = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 1, 2, 3 };
        private static readonly int[] EdgeCornerB = { 1, 2, 3, 0, 5, 6, 7, 4, 4, 5, 6, 7 };

        private static readonly int[] EdgeTable =
        {
            0x0,0x109,0x203,0x30a,0x406,0x50f,0x605,0x70c,0x80c,0x905,0xa0f,0xb06,0xc0a,0xd03,0xe09,0xf00,
            0x190,0x99,0x393,0x29a,0x596,0x49f,0x795,0x69c,0x99c,0x895,0xb9f,0xa96,0xd9a,0xc93,0xf99,0xe90,
            0x230,0x339,0x33,0x13a,0x636,0x73f,0x435,0x53c,0xa3c,0xb35,0x83f,0x936,0xe3a,0xf33,0xc39,0xd30,
            0x3a0,0x2a9,0x1a3,0xaa,0x7a6,0x6af,0x5a5,0x4ac,0xbac,0xaa5,0x9af,0x8a6,0xfaa,0xea3,0xda9,0xca0,
            0x460,0x569,0x663,0x76a,0x66,0x16f,0x265,0x36c,0xc6c,0xd65,0xe6f,0xf66,0x86a,0x963,0xa69,0xb60,
            0x5f0,0x4f9,0x7f3,0x6fa,0x1f6,0xff,0x3f5,0x2fc,0xdfc,0xcf5,0xfff,0xef6,0x9fa,0x8f3,0xbf9,0xaf0,
            0x650,0x759,0x453,0x55a,0x256,0x35f,0x55,0x15c,0xe5c,0xf55,0xc5f,0xd56,0xa5a,0xb53,0x859,0x950,
            0x7c0,0x6c9,0x5c3,0x4ca,0x3c6,0x2cf,0x1c5,0xcc,0xfcc,0xec5,0xdcf,0xcc6,0xbca,0xac3,0x9c9,0x8c0,
            0x8c0,0x9c9,0xac3,0xbca,0xcc6,0xdcf,0xec5,0xfcc,0xcc,0x1c5,0x2cf,0x3c6,0x4ca,0x5c3,0x6c9,0x7c0,
            0x950,0x859,0xb53,0xa5a,0xd56,0xc5f,0xf55,0xe5c,0x15c,0x55,0x35f,0x256,0x55a,0x453,0x759,0x650,
            0xaf0,0xbf9,0x8f3,0x9fa,0xef6,0xfff,0xcf5,0xdfc,0x2fc,0x3f5,0xff,0x1f6,0x6fa,0x7f3,0x4f9,0x5f0,
            0xb60,0xa69,0x963,0x86a,0xf66,0xe6f,0xd65,0xc6c,0x36c,0x265,0x16f,0x66,0x76a,0x663,0x569,0x460,
            0xca0,0xda9,0xea3,0xfaa,0x8a6,0x9af,0xaa5,0xbac,0x4ac,0x5a5,0x6af,0x7a6,0xaa,0x1a3,0x2a9,0x3a0,
            0xd30,0xc39,0xf33,0xe3a,0x936,0x83f,0xb35,0xa3c,0x53c,0x435,0x73f,0x636,0x13a,0x33,0x339,0x230,
            0xe90,0xf99,0xc93,0xd9a,0xa96,0xb9f,0x895,0x99c,0x69c,0x795,0x49f,0x596,0x29a,0x393,0x99,0x190,
            0xf00,0xe09,0xd03,0xc0a,0xb06,0xa0f,0x905,0x80c,0x70c,0x605,0x50f,0x406,0x30a,0x203,0x109,0x0
        };

        private static readonly int[] TriTable =
        {
            -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,8,3,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,1,9,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,8,3,9,8,1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,2,10,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,8,3,1,2,10,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            9,2,10,0,2,9,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            2,8,3,2,10,8,10,9,8,-1,-1,-1,-1,-1,-1,-1,
            3,11,2,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,11,2,8,11,0,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,9,0,2,3,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,11,2,1,9,11,9,8,11,-1,-1,-1,-1,-1,-1,-1,
            3,10,1,11,10,3,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,10,1,0,8,10,8,11,10,-1,-1,-1,-1,-1,-1,-1,
            3,9,0,3,11,9,11,10,9,-1,-1,-1,-1,-1,-1,-1,
            9,8,10,10,8,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,7,8,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,3,0,7,3,4,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,1,9,8,4,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,1,9,4,7,1,7,3,1,-1,-1,-1,-1,-1,-1,-1,
            1,2,10,8,4,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            3,4,7,3,0,4,1,2,10,-1,-1,-1,-1,-1,-1,-1,
            9,2,10,9,0,2,8,4,7,-1,-1,-1,-1,-1,-1,-1,
            2,10,9,2,9,7,2,7,3,7,9,4,-1,-1,-1,-1,
            8,4,7,3,11,2,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            11,4,7,11,2,4,2,0,4,-1,-1,-1,-1,-1,-1,-1,
            9,0,1,8,4,7,2,3,11,-1,-1,-1,-1,-1,-1,-1,
            4,7,11,9,4,11,9,11,2,9,2,1,-1,-1,-1,-1,
            3,10,1,3,11,10,7,8,4,-1,-1,-1,-1,-1,-1,-1,
            1,11,10,1,4,11,1,0,4,7,11,4,-1,-1,-1,-1,
            4,7,8,9,0,11,9,11,10,11,0,3,-1,-1,-1,-1,
            4,7,11,4,11,9,9,11,10,-1,-1,-1,-1,-1,-1,-1,
            9,5,4,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            9,5,4,0,8,3,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,5,4,1,5,0,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            8,5,4,8,3,5,3,1,5,-1,-1,-1,-1,-1,-1,-1,
            1,2,10,9,5,4,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            3,0,8,1,2,10,4,9,5,-1,-1,-1,-1,-1,-1,-1,
            5,2,10,5,4,2,4,0,2,-1,-1,-1,-1,-1,-1,-1,
            2,10,5,3,2,5,3,5,4,3,4,8,-1,-1,-1,-1,
            9,5,4,2,3,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,11,2,0,8,11,4,9,5,-1,-1,-1,-1,-1,-1,-1,
            0,5,4,0,1,5,2,3,11,-1,-1,-1,-1,-1,-1,-1,
            2,1,5,2,5,8,2,8,11,4,8,5,-1,-1,-1,-1,
            10,3,11,10,1,3,9,5,4,-1,-1,-1,-1,-1,-1,-1,
            4,9,5,0,8,1,8,10,1,8,11,10,-1,-1,-1,-1,
            5,4,0,5,0,11,5,11,10,11,0,3,-1,-1,-1,-1,
            5,4,8,5,8,10,10,8,11,-1,-1,-1,-1,-1,-1,-1,
            9,7,8,5,7,9,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            9,3,0,9,5,3,5,7,3,-1,-1,-1,-1,-1,-1,-1,
            0,7,8,0,1,7,1,5,7,-1,-1,-1,-1,-1,-1,-1,
            1,5,3,3,5,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            9,7,8,9,5,7,10,1,2,-1,-1,-1,-1,-1,-1,-1,
            10,1,2,9,5,0,5,3,0,5,7,3,-1,-1,-1,-1,
            8,0,2,8,2,5,8,5,7,10,5,2,-1,-1,-1,-1,
            2,10,5,2,5,3,3,5,7,-1,-1,-1,-1,-1,-1,-1,
            7,9,5,7,8,9,3,11,2,-1,-1,-1,-1,-1,-1,-1,
            9,5,7,9,7,2,9,2,0,2,7,11,-1,-1,-1,-1,
            2,3,11,0,1,8,1,7,8,1,5,7,-1,-1,-1,-1,
            11,2,1,11,1,7,7,1,5,-1,-1,-1,-1,-1,-1,-1,
            9,5,8,8,5,7,10,1,3,10,3,11,-1,-1,-1,-1,
            5,7,0,5,0,9,7,11,0,1,0,10,11,10,0,-1,
            11,10,0,11,0,3,10,5,0,8,0,7,5,7,0,-1,
            11,10,5,7,11,5,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            10,6,5,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,8,3,5,10,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            9,0,1,5,10,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,8,3,1,9,8,5,10,6,-1,-1,-1,-1,-1,-1,-1,
            1,6,5,2,6,1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,6,5,1,2,6,3,0,8,-1,-1,-1,-1,-1,-1,-1,
            9,6,5,9,0,6,0,2,6,-1,-1,-1,-1,-1,-1,-1,
            5,9,8,5,8,2,5,2,6,3,2,8,-1,-1,-1,-1,
            2,3,11,10,6,5,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            11,0,8,11,2,0,10,6,5,-1,-1,-1,-1,-1,-1,-1,
            0,1,9,2,3,11,5,10,6,-1,-1,-1,-1,-1,-1,-1,
            5,10,6,1,9,2,9,11,2,9,8,11,-1,-1,-1,-1,
            6,3,11,6,5,3,5,1,3,-1,-1,-1,-1,-1,-1,-1,
            0,8,11,0,11,5,0,5,1,5,11,6,-1,-1,-1,-1,
            3,11,6,0,3,6,0,6,5,0,5,9,-1,-1,-1,-1,
            6,5,9,6,9,11,11,9,8,-1,-1,-1,-1,-1,-1,-1,
            5,10,6,4,7,8,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,3,0,4,7,3,6,5,10,-1,-1,-1,-1,-1,-1,-1,
            1,9,0,5,10,6,8,4,7,-1,-1,-1,-1,-1,-1,-1,
            10,6,5,1,9,7,1,7,3,7,9,4,-1,-1,-1,-1,
            6,1,2,6,5,1,4,7,8,-1,-1,-1,-1,-1,-1,-1,
            1,2,5,5,2,6,3,0,4,3,4,7,-1,-1,-1,-1,
            8,4,7,9,0,5,0,6,5,0,2,6,-1,-1,-1,-1,
            7,3,9,7,9,4,3,2,9,5,9,6,2,6,9,-1,
            3,11,2,7,8,4,10,6,5,-1,-1,-1,-1,-1,-1,-1,
            5,10,6,4,7,2,4,2,0,2,7,11,-1,-1,-1,-1,
            0,1,9,4,7,8,2,3,11,5,10,6,-1,-1,-1,-1,
            9,2,1,9,11,2,9,4,11,7,11,4,5,10,6,-1,
            8,4,7,3,11,5,3,5,1,5,11,6,-1,-1,-1,-1,
            5,1,11,5,11,6,1,0,11,7,11,4,0,4,11,-1,
            0,5,9,0,6,5,0,3,6,11,6,3,8,4,7,-1,
            6,5,9,6,9,11,4,7,9,7,11,9,-1,-1,-1,-1,
            10,4,9,6,4,10,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,10,6,4,9,10,0,8,3,-1,-1,-1,-1,-1,-1,-1,
            10,0,1,10,6,0,6,4,0,-1,-1,-1,-1,-1,-1,-1,
            8,3,1,8,1,6,8,6,4,6,1,10,-1,-1,-1,-1,
            1,4,9,1,2,4,2,6,4,-1,-1,-1,-1,-1,-1,-1,
            3,0,8,1,2,9,2,4,9,2,6,4,-1,-1,-1,-1,
            0,2,4,4,2,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            8,3,2,8,2,4,4,2,6,-1,-1,-1,-1,-1,-1,-1,
            10,4,9,10,6,4,11,2,3,-1,-1,-1,-1,-1,-1,-1,
            0,8,2,2,8,11,4,9,10,4,10,6,-1,-1,-1,-1,
            3,11,2,0,1,6,0,6,4,6,1,10,-1,-1,-1,-1,
            6,4,1,6,1,10,4,8,1,2,1,11,8,11,1,-1,
            9,6,4,9,3,6,9,1,3,11,6,3,-1,-1,-1,-1,
            8,11,1,8,1,0,11,6,1,9,1,4,6,4,1,-1,
            3,11,6,3,6,0,0,6,4,-1,-1,-1,-1,-1,-1,-1,
            6,4,8,11,6,8,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            7,10,6,7,8,10,8,9,10,-1,-1,-1,-1,-1,-1,-1,
            0,7,3,0,10,7,0,9,10,6,7,10,-1,-1,-1,-1,
            10,6,7,1,10,7,1,7,8,1,8,0,-1,-1,-1,-1,
            10,6,7,10,7,1,1,7,3,-1,-1,-1,-1,-1,-1,-1,
            1,2,6,1,6,8,1,8,9,8,6,7,-1,-1,-1,-1,
            2,6,9,2,9,1,6,7,9,0,9,3,7,3,9,-1,
            7,8,0,7,0,6,6,0,2,-1,-1,-1,-1,-1,-1,-1,
            7,3,2,6,7,2,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            2,3,11,10,6,8,10,8,9,8,6,7,-1,-1,-1,-1,
            2,0,7,2,7,11,0,9,7,6,7,10,9,10,7,-1,
            1,8,0,1,7,8,1,10,7,6,7,10,2,3,11,-1,
            11,2,1,11,1,7,10,6,1,6,7,1,-1,-1,-1,-1,
            8,9,6,8,6,7,9,1,6,11,6,3,1,3,6,-1,
            0,9,1,11,6,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            7,8,0,7,0,6,3,11,0,11,6,0,-1,-1,-1,-1,
            7,11,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            7,6,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            3,0,8,11,7,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,1,9,11,7,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            8,1,9,8,3,1,11,7,6,-1,-1,-1,-1,-1,-1,-1,
            10,1,2,6,11,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,2,10,3,0,8,6,11,7,-1,-1,-1,-1,-1,-1,-1,
            2,9,0,2,10,9,6,11,7,-1,-1,-1,-1,-1,-1,-1,
            6,11,7,2,10,3,10,8,3,10,9,8,-1,-1,-1,-1,
            7,2,3,6,2,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            7,0,8,7,6,0,6,2,0,-1,-1,-1,-1,-1,-1,-1,
            2,7,6,2,3,7,0,1,9,-1,-1,-1,-1,-1,-1,-1,
            1,6,2,1,8,6,1,9,8,8,7,6,-1,-1,-1,-1,
            10,7,6,10,1,7,1,3,7,-1,-1,-1,-1,-1,-1,-1,
            10,7,6,1,7,10,1,8,7,1,0,8,-1,-1,-1,-1,
            0,3,7,0,7,10,0,10,9,6,10,7,-1,-1,-1,-1,
            7,6,10,7,10,8,8,10,9,-1,-1,-1,-1,-1,-1,-1,
            6,8,4,11,8,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            3,6,11,3,0,6,0,4,6,-1,-1,-1,-1,-1,-1,-1,
            8,6,11,8,4,6,9,0,1,-1,-1,-1,-1,-1,-1,-1,
            9,4,6,9,6,3,9,3,1,11,3,6,-1,-1,-1,-1,
            6,8,4,6,11,8,2,10,1,-1,-1,-1,-1,-1,-1,-1,
            1,2,10,3,0,11,0,6,11,0,4,6,-1,-1,-1,-1,
            4,11,8,4,6,11,0,2,9,2,10,9,-1,-1,-1,-1,
            10,9,3,10,3,2,9,4,3,11,3,6,4,6,3,-1,
            8,2,3,8,4,2,4,6,2,-1,-1,-1,-1,-1,-1,-1,
            0,4,2,4,6,2,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,9,0,2,3,4,2,4,6,4,3,8,-1,-1,-1,-1,
            1,9,4,1,4,2,2,4,6,-1,-1,-1,-1,-1,-1,-1,
            8,1,3,8,6,1,8,4,6,6,10,1,-1,-1,-1,-1,
            10,1,0,10,0,6,6,0,4,-1,-1,-1,-1,-1,-1,-1,
            4,6,3,4,3,8,6,10,3,0,3,9,10,9,3,-1,
            10,9,4,6,10,4,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,9,5,7,6,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,8,3,4,9,5,11,7,6,-1,-1,-1,-1,-1,-1,-1,
            5,0,1,5,4,0,7,6,11,-1,-1,-1,-1,-1,-1,-1,
            11,7,6,8,3,4,3,5,4,3,1,5,-1,-1,-1,-1,
            9,5,4,10,1,2,7,6,11,-1,-1,-1,-1,-1,-1,-1,
            6,11,7,1,2,10,0,8,3,4,9,5,-1,-1,-1,-1,
            7,6,11,5,4,10,4,2,10,4,0,2,-1,-1,-1,-1,
            3,4,8,3,5,4,3,2,5,10,5,2,11,7,6,-1,
            7,2,3,7,6,2,5,4,9,-1,-1,-1,-1,-1,-1,-1,
            9,5,4,0,8,6,0,6,2,6,8,7,-1,-1,-1,-1,
            3,6,2,3,7,6,1,5,0,5,4,0,-1,-1,-1,-1,
            6,2,8,6,8,7,2,1,8,4,8,5,1,5,8,-1,
            9,5,4,10,1,6,1,7,6,1,3,7,-1,-1,-1,-1,
            1,6,10,1,7,6,1,0,7,8,7,0,9,5,4,-1,
            4,0,10,4,10,5,0,3,10,6,10,7,3,7,10,-1,
            7,6,10,7,10,8,5,4,10,4,8,10,-1,-1,-1,-1,
            6,9,5,6,11,9,11,8,9,-1,-1,-1,-1,-1,-1,-1,
            3,6,11,0,6,3,0,5,6,0,9,5,-1,-1,-1,-1,
            0,11,8,0,5,11,0,1,5,5,6,11,-1,-1,-1,-1,
            6,11,3,6,3,5,5,3,1,-1,-1,-1,-1,-1,-1,-1,
            1,2,10,9,5,11,9,11,8,11,5,6,-1,-1,-1,-1,
            0,11,3,0,6,11,0,9,6,5,6,9,1,2,10,-1,
            11,8,5,11,5,6,8,0,5,10,5,2,0,2,5,-1,
            6,11,3,6,3,5,2,10,3,10,5,3,-1,-1,-1,-1,
            5,8,9,5,2,8,5,6,2,3,8,2,-1,-1,-1,-1,
            9,5,6,9,6,0,0,6,2,-1,-1,-1,-1,-1,-1,-1,
            1,5,8,1,8,0,5,6,8,3,8,2,6,2,8,-1,
            1,5,6,2,1,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,3,6,1,6,10,3,8,6,5,6,9,8,9,6,-1,
            10,1,0,10,0,6,9,5,0,5,6,0,-1,-1,-1,-1,
            0,3,8,5,6,10,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            10,5,6,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            11,5,10,7,5,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            11,5,10,11,7,5,8,3,0,-1,-1,-1,-1,-1,-1,-1,
            5,11,7,5,10,11,1,9,0,-1,-1,-1,-1,-1,-1,-1,
            10,7,5,10,11,7,9,8,1,8,3,1,-1,-1,-1,-1,
            11,1,2,11,7,1,7,5,1,-1,-1,-1,-1,-1,-1,-1,
            0,8,3,1,2,7,1,7,5,7,2,11,-1,-1,-1,-1,
            9,7,5,9,2,7,9,0,2,2,11,7,-1,-1,-1,-1,
            7,5,2,7,2,11,5,9,2,3,2,8,9,8,2,-1,
            2,5,10,2,3,5,3,7,5,-1,-1,-1,-1,-1,-1,-1,
            8,2,0,8,5,2,8,7,5,10,2,5,-1,-1,-1,-1,
            9,0,1,5,10,3,5,3,7,3,10,2,-1,-1,-1,-1,
            9,8,2,9,2,1,8,7,2,10,2,5,7,5,2,-1,
            1,3,5,3,7,5,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,8,7,0,7,1,1,7,5,-1,-1,-1,-1,-1,-1,-1,
            9,0,3,9,3,5,5,3,7,-1,-1,-1,-1,-1,-1,-1,
            9,8,7,5,9,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            5,8,4,5,10,8,10,11,8,-1,-1,-1,-1,-1,-1,-1,
            5,0,4,5,11,0,5,10,11,11,3,0,-1,-1,-1,-1,
            0,1,9,8,4,10,8,10,11,10,4,5,-1,-1,-1,-1,
            10,11,4,10,4,5,11,3,4,9,4,1,3,1,4,-1,
            2,5,1,2,8,5,2,11,8,4,5,8,-1,-1,-1,-1,
            0,4,11,0,11,3,4,5,11,2,11,1,5,1,11,-1,
            0,2,5,0,5,9,2,11,5,4,5,8,11,8,5,-1,
            9,4,5,2,11,3,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            2,5,10,3,5,2,3,4,5,3,8,4,-1,-1,-1,-1,
            5,10,2,5,2,4,4,2,0,-1,-1,-1,-1,-1,-1,-1,
            3,10,2,3,5,10,3,8,5,4,5,8,0,1,9,-1,
            5,10,2,5,2,4,1,9,2,9,4,2,-1,-1,-1,-1,
            8,4,5,8,5,3,3,5,1,-1,-1,-1,-1,-1,-1,-1,
            0,4,5,1,0,5,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            8,4,5,8,5,3,9,0,5,0,3,5,-1,-1,-1,-1,
            9,4,5,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,11,7,4,9,11,9,10,11,-1,-1,-1,-1,-1,-1,-1,
            0,8,3,4,9,7,9,11,7,9,10,11,-1,-1,-1,-1,
            1,10,11,1,11,4,1,4,0,7,4,11,-1,-1,-1,-1,
            3,1,4,3,4,8,1,10,4,7,4,11,10,11,4,-1,
            4,11,7,9,11,4,9,2,11,9,1,2,-1,-1,-1,-1,
            9,7,4,9,11,7,9,1,11,2,11,1,0,8,3,-1,
            11,7,4,11,4,2,2,4,0,-1,-1,-1,-1,-1,-1,-1,
            11,7,4,11,4,2,8,3,4,3,2,4,-1,-1,-1,-1,
            2,9,10,2,7,9,2,3,7,7,4,9,-1,-1,-1,-1,
            9,10,7,9,7,4,10,2,7,8,7,0,2,0,7,-1,
            3,7,10,3,10,2,7,4,10,1,10,0,4,0,10,-1,
            1,10,2,8,7,4,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,9,1,4,1,7,7,1,3,-1,-1,-1,-1,-1,-1,-1,
            4,9,1,4,1,7,0,8,1,8,7,1,-1,-1,-1,-1,
            4,0,3,7,4,3,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            4,8,7,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            9,10,8,10,11,8,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            3,0,9,3,9,11,11,9,10,-1,-1,-1,-1,-1,-1,-1,
            0,1,10,0,10,8,8,10,11,-1,-1,-1,-1,-1,-1,-1,
            3,1,10,11,3,10,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,2,11,1,11,9,9,11,8,-1,-1,-1,-1,-1,-1,-1,
            3,0,9,3,9,11,1,2,9,2,11,9,-1,-1,-1,-1,
            0,2,11,8,0,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            3,2,11,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            2,3,8,2,8,10,10,8,9,-1,-1,-1,-1,-1,-1,-1,
            9,10,2,0,9,2,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            2,3,8,2,8,10,0,1,8,1,10,8,-1,-1,-1,-1,
            1,10,2,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            1,3,8,9,1,8,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,9,1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            0,3,8,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,
            -1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1,-1
        };
    }
}
