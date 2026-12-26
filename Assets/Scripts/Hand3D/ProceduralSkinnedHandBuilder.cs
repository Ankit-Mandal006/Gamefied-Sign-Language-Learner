using System.Collections.Generic;
using UnityEngine;

namespace SignLanguageLearner.Hand3D
{
    /// <summary>
    /// Generated continuous skinned human hand rig driven by real hierarchical Transform bones
    /// and a Unity SkinnedMeshRenderer (3 submeshes: smooth skin, glossy nails, forearm sleeve).
    /// Zero disconnected spheres/cylinders—skin bends smoothly over every knuckle.
    /// </summary>
    public sealed class SkinnedHandRig
    {
        public GameObject root;
        public SkinnedMeshRenderer smr;
        public Mesh mesh;
        public Transform[] bones = new Transform[21];          // 0 = Wrist, 1..20 = exact MediaPipe finger joints
        public Vector3[] bindWorldPositions = new Vector3[21];
        public Vector3[] bindLocalDirs = new Vector3[21];      // Unit vector in parent-local space
        public Quaternion[] prevLocalRots = new Quaternion[21];
        public Quaternion prevWristRot = Quaternion.identity;
        public Vector3 prevWristPos;
        public Vector3 prevDorsal = Vector3.forward;
        public bool hasPrevPose;
        public bool isMirroredHand;
        public Transform shadowDisk;
        public TrailRenderer indexTrail;
        public TrailRenderer thumbTrail;

        public void SetActive(bool active)
        {
            if (root != null && root.activeSelf != active) root.SetActive(active);
            if (shadowDisk != null && shadowDisk.gameObject.activeSelf != active) shadowDisk.gameObject.SetActive(active);
        }

        public void ClearTrails()
        {
            if (indexTrail != null) indexTrail.Clear();
            if (thumbTrail != null) thumbTrail.Clear();
        }
    }

    /// <summary>
    /// Builds a single seamless, smooth-skinned 3D human hand mesh with real 21-bone hierarchy,
    /// smooth BoneWeight blending across knuckles, palmar concavity, dorsal curvature,
    /// embedded glossy fingernails (submesh 1), and a wrist forearm sleeve (submesh 2).
    /// </summary>
    public static class ProceduralSkinnedHandBuilder
    {
        // Parent mapping matching MediaPipe's exact 21-landmark skeleton
        public static readonly int[] ParentIndex =
        {
            -1, // 0: Wrist
            0, 1, 2, 3,   // 1-4: Thumb
            0, 5, 6, 7,   // 5-8: Index
            0, 9, 10, 11, // 9-12: Middle
            0, 13, 14, 15,// 13-16: Ring
            0, 17, 18, 19 // 17-20: Pinky
        };

        // Canonical right-hand bind pose (+Y = fingers up, +Z = back of hand/dorsal, -Z = palm, +X = thumb side)
        private static readonly Vector3[] CanonicalBindPos =
        {
            new Vector3(0.00f,  0.00f,  0.00f), // 0: Wrist

            // Thumb sits out on the palm side so it never starts inside the palm
            new Vector3(0.30f,  0.10f, -0.04f), // 1: CMC
            new Vector3(0.58f,  0.28f, -0.08f), // 2: MCP
            new Vector3(0.76f,  0.50f, -0.07f), // 3: IP
            new Vector3(0.90f,  0.70f, -0.05f), // 4: TIP

            // Index
            new Vector3(0.36f,  0.90f,  0.02f), // 5: MCP
            new Vector3(0.37f,  1.32f,  0.02f), // 6: PIP
            new Vector3(0.37f,  1.58f,  0.02f), // 7: DIP
            new Vector3(0.37f,  1.80f,  0.02f), // 8: TIP

            // Middle
            new Vector3(0.11f,  0.96f,  0.025f), // 9: MCP
            new Vector3(0.11f,  1.44f,  0.025f), // 10: PIP
            new Vector3(0.11f,  1.74f,  0.025f), // 11: DIP
            new Vector3(0.11f,  1.98f,  0.025f), // 12: TIP

            // Ring
            new Vector3(-0.15f, 0.92f,  0.02f), // 13: MCP
            new Vector3(-0.16f, 1.36f,  0.02f), // 14: PIP
            new Vector3(-0.16f, 1.62f,  0.02f), // 15: DIP
            new Vector3(-0.16f, 1.84f,  0.02f), // 16: TIP

            // Pinky
            new Vector3(-0.40f, 0.82f,  0.00f), // 17: MCP
            new Vector3(-0.42f, 1.14f,  0.00f), // 18: PIP
            new Vector3(-0.43f, 1.36f,  0.00f), // 19: DIP
            new Vector3(-0.43f, 1.54f,  0.00f), // 20: TIP
        };

        private static readonly int[][] FingerChains =
        {
            new[] { 1, 2, 3, 4 },
            new[] { 5, 6, 7, 8 },
            new[] { 9, 10, 11, 12 },
            new[] { 13, 14, 15, 16 },
            new[] { 17, 18, 19, 20 }
        };

        private static readonly float[][] FingerRadii =
        {
            new[] { 0.112f, 0.096f, 0.082f, 0.068f }, // Thumb
            new[] { 0.086f, 0.076f, 0.066f, 0.054f }, // Index
            new[] { 0.090f, 0.078f, 0.068f, 0.056f }, // Middle
            new[] { 0.084f, 0.074f, 0.064f, 0.052f }, // Ring
            new[] { 0.072f, 0.062f, 0.054f, 0.044f }  // Pinky
        };

        public static SkinnedHandRig Build(
            string name,
            Transform parent,
            bool mirrorHand,
            Material skinMat,
            Material nailMat,
            Material sleeveMat,
            Material shadowMat,
            Color[] trailColors,
            List<Material> createdMaterials)
        {
            var rig = new SkinnedHandRig { isMirroredHand = mirrorHand };
            rig.root = new GameObject(name);
            rig.root.transform.SetParent(parent, false);

            // 1. Create exact 21-bone hierarchy in bind pose
            float sx = mirrorHand ? -1f : 1f;
            for (int i = 0; i < 21; i++)
            {
                Vector3 wp = CanonicalBindPos[i];
                wp.x *= sx;
                rig.bindWorldPositions[i] = wp;

                var boneGo = new GameObject($"Bone_{i}");
                int pIdx = ParentIndex[i];
                boneGo.transform.SetParent(pIdx < 0 ? rig.root.transform : rig.bones[pIdx], false);
                boneGo.transform.localPosition = pIdx < 0 ? wp : (wp - rig.bindWorldPositions[pIdx]);
                boneGo.transform.localRotation = Quaternion.identity;
                rig.bones[i] = boneGo.transform;
                rig.prevLocalRots[i] = Quaternion.identity;

                rig.bindLocalDirs[i] = pIdx < 0
                    ? Vector3.up
                    : (wp - rig.bindWorldPositions[pIdx]).normalized;
            }

            // 2. Build continuous skinned mesh (Submesh 0 = Skin, Submesh 1 = Nails, Submesh 2 = Forearm Sleeve)
            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var uvs = new List<Vector2>();
            var skinTris = new List<int>();
            var nailTris = new List<int>();
            var sleeveTris = new List<int>();

            BuildPalmLoft(rig.bindWorldPositions, mirrorHand, verts, weights, uvs, skinTris);
            BuildKnuckleWebs(rig.bindWorldPositions, mirrorHand, verts, weights, uvs, skinTris);
            BuildThenarBridge(rig.bindWorldPositions, mirrorHand, verts, weights, uvs, skinTris);
            BuildForearmSleeve(rig.bindWorldPositions[0], false, verts, weights, uvs, sleeveTris);

            for (int f = 0; f < 5; f++)
            {
                BuildContinuousFinger(f, rig.bindWorldPositions, mirrorHand, verts, weights, uvs, skinTris, nailTris);
            }

            var mesh = new Mesh { name = $"{name}_SkinnedMesh" };
            mesh.subMeshCount = 3;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.boneWeights = weights.ToArray();
            mesh.SetTriangles(skinTris, 0);
            mesh.SetTriangles(nailTris, 1);
            mesh.SetTriangles(sleeveTris, 2);

            // Calculate bind poses relative to mesh root
            var meshGo = new GameObject($"{name}_Skin");
            meshGo.transform.SetParent(rig.root.transform, false);

            var bindPoses = new Matrix4x4[21];
            for (int i = 0; i < 21; i++)
            {
                bindPoses[i] = rig.bones[i].worldToLocalMatrix * meshGo.transform.localToWorldMatrix;
            }
            mesh.bindposes = bindPoses;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            rig.mesh = mesh;

            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = rig.bones;
            smr.rootBone = rig.bones[0];
            smr.sharedMaterials = new[] { skinMat, nailMat, sleeveMat };
            smr.quality = SkinQuality.Bone4;
            smr.updateWhenOffscreen = true;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smr.receiveShadows = false;
            rig.smr = smr;

            // Grounded dynamic floor shadow
            var shadowObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shadowObj.name = $"{name}_Shadow";
            Object.Destroy(shadowObj.GetComponent<Collider>());
            shadowObj.transform.SetParent(parent, false);
            var sr = shadowObj.GetComponent<Renderer>();
            sr.sharedMaterial = shadowMat;
            sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            sr.receiveShadows = false;
            rig.shadowDisk = shadowObj.transform;

            // Subtle fingertip coaching ribbons attached directly to real tip bones!
            rig.thumbTrail = AddTrail(rig.bones[4].gameObject, trailColors[0], 0.045f, 0.48f, createdMaterials);
            rig.indexTrail = AddTrail(rig.bones[8].gameObject, trailColors[1], 0.062f, 0.62f, createdMaterials);

            return rig;
        }

        /// <summary>
        /// Lofts a smooth anatomical palm from wrist to knuckle ridge with palmar concavity,
        /// dorsal convexity, flared rounded sides, and smooth knuckle-bone weight blending.
        /// </summary>
        private static void BuildPalmLoft(
            Vector3[] bp,
            bool flipWinding,
            List<Vector3> verts,
            List<BoneWeight> weights,
            List<Vector2> uvs,
            List<int> tris)
        {
            const int rows = 10;
            const int cols = 20;
            float sx = flipWinding ? -1f : 1f;
            int baseIdx = verts.Count;

            for (int r = 0; r <= rows; r++)
            {
                float v = (float)r / rows; // 0 = wrist, 1 = knuckles
                float y = Mathf.Lerp(-0.02f, 0.90f, v);

                // Width expands from a narrow wrist to a knuckle arch that clears each finger
                float wRight = Mathf.Lerp(0.24f, 0.50f, Mathf.SmoothStep(0f, 1f, v));
                float wLeft = Mathf.Lerp(0.24f, 0.52f, Mathf.SmoothStep(0f, 1f, v));

                // Thin palm: fingers curl on the -Z side without passing through the volume
                float halfDepth = Mathf.Lerp(0.090f, 0.062f, v);
                // Slight arch across knuckles (middle finger higher than pinky)
                float ySlope = Mathf.Lerp(0f, -0.10f, v);

                for (int c = 0; c <= cols; c++)
                {
                    float u = (float)c / cols;
                    float ang = u * Mathf.PI * 2f;
                    float cx = Mathf.Cos(ang); // +1 = thumb side, -1 = pinky side
                    float sz = Mathf.Sin(ang); // +1 = dorsal, -1 = palm

                    float x = (cx >= 0f ? cx * wRight : cx * wLeft) * sx;
                    // Subtle squareness so palm looks like a sculpted hand rather than a balloon
                    float sq = 1f + 0.14f * (1f - Mathf.Abs(cx * sz));
                    float z = sz * halfDepth * sq;

                    // Natural palmar hollow inside palm center (z < 0)
                    if (sz < -0.25f && v > 0.25f && v < 0.82f)
                    {
                        float hollow = Mathf.Sin((v - 0.25f) / 0.57f * Mathf.PI) * (1f - Mathf.Abs(cx));
                        z += hollow * 0.032f;
                    }
                    // Natural dorsal convex ridge
                    if (sz > 0.25f)
                    {
                        z += Mathf.Sin(v * Mathf.PI) * 0.022f;
                    }

                    // Smooth knuckle height contour matching index > middle > ring > pinky
                    float knuckleArch = v * (0.045f * (1f - cx * cx) + cx * 0.03f) + ySlope * (cx < 0f ? -cx : 0f);
                    verts.Add(new Vector3(x, y + knuckleArch, z));
                    uvs.Add(new Vector2(u, v));

                    // Smoothly blend top row into nearest MCP bone so knuckle bends deform naturally!
                    var bw = new BoneWeight();
                    if (v > 0.62f)
                    {
                        float kn = Mathf.Clamp01((v - 0.62f) / 0.38f) * 0.72f;
                        int nearMcp = cx > 0.42f ? 5 : (cx > 0.0f ? 9 : (cx > -0.42f ? 13 : 17));
                        bw.boneIndex0 = 0; bw.weight0 = 1f - kn;
                        bw.boneIndex1 = nearMcp; bw.weight1 = kn;
                    }
                    else
                    {
                        bw.boneIndex0 = 0; bw.weight0 = 1f;
                    }
                    weights.Add(bw);
                }
            }

            AddGridTriangles(tris, baseIdx, rows, cols, flipWinding);
        }

        /// <summary>
        /// Thin skin webs between the four fingers. The palm tube is left open at the
        /// knuckles so curling fingers are not forced through a solid cap.
        /// </summary>
        private static void BuildKnuckleWebs(
            Vector3[] bp,
            bool flipWinding,
            List<Vector3> verts,
            List<BoneWeight> weights,
            List<Vector2> uvs,
            List<int> tris)
        {
            int[] mcps = { 5, 9, 13, 17 };
            for (int i = 0; i < mcps.Length - 1; i++)
            {
                Vector3 a = bp[mcps[i]];
                Vector3 b = bp[mcps[i + 1]];
                Vector3 down = Vector3.down * 0.10f;
                int baseIdx = verts.Count;

                Vector3[] corners =
                {
                    a + Vector3.forward * 0.035f,
                    b + Vector3.forward * 0.035f,
                    a + down + Vector3.back * 0.02f,
                    b + down + Vector3.back * 0.02f
                };

                for (int c = 0; c < 4; c++)
                {
                    verts.Add(corners[c]);
                    uvs.Add(new Vector2(c & 1, c >> 1));
                    bool left = (c & 1) == 0;
                    weights.Add(new BoneWeight
                    {
                        boneIndex0 = mcps[i],
                        weight0 = left ? 0.72f : 0.28f,
                        boneIndex1 = mcps[i + 1],
                        weight1 = left ? 0.28f : 0.72f
                    });
                }

                AddTri(tris, baseIdx, baseIdx + 2, baseIdx + 1, flipWinding);
                AddTri(tris, baseIdx + 1, baseIdx + 2, baseIdx + 3, flipWinding);
            }
        }

        /// <summary>
        /// Sculpted thenar muscle cushion smoothly connecting the palm side into the thumb CMC/MCP.
        /// </summary>
        private static void BuildThenarBridge(
            Vector3[] bp,
            bool flipWinding,
            List<Vector3> verts,
            List<BoneWeight> weights,
            List<Vector2> uvs,
            List<int> tris)
        {
            const int rows = 6;
            const int cols = 14;
            int baseIdx = verts.Count;

            Vector3 thumbOut = bp[1] - bp[0];
            thumbOut.y *= 0.2f;
            if (thumbOut.sqrMagnitude < 1e-6f) thumbOut = Vector3.right;
            Vector3 start = bp[0] + thumbOut.normalized * 0.20f + Vector3.back * 0.05f;
            Vector3 end = Vector3.Lerp(bp[1], bp[2], 0.45f) + Vector3.back * 0.03f;
            Vector3 axis = (end - start).normalized;
            Vector3 orthoA = Vector3.Cross(axis, Vector3.forward).normalized;
            if (orthoA.sqrMagnitude < 0.001f) orthoA = Vector3.right;
            Vector3 orthoB = Vector3.Cross(orthoA, axis).normalized;

            for (int r = 0; r <= rows; r++)
            {
                float v = (float)r / rows;
                Vector3 center = Vector3.Lerp(start, end, v);
                float bulge = Mathf.Sin(v * Mathf.PI);
                float radA = Mathf.Lerp(0.10f, 0.08f, v) + bulge * 0.02f;
                float radB = Mathf.Lerp(0.085f, 0.065f, v) + bulge * 0.015f;

                for (int c = 0; c <= cols; c++)
                {
                    float u = (float)c / cols;
                    float ang = u * Mathf.PI * 2f;
                    Vector3 offset = orthoA * (Mathf.Cos(ang) * radA) + orthoB * (Mathf.Sin(ang) * radB);
                    verts.Add(center + offset);
                    uvs.Add(new Vector2(u, v));

                    float w1 = Mathf.SmoothStep(0.15f, 0.85f, v);
                    weights.Add(new BoneWeight
                    {
                        boneIndex0 = 0, weight0 = 1f - w1,
                        boneIndex1 = 1, weight1 = w1
                    });
                }
            }

            AddGridTriangles(tris, baseIdx, rows, cols, flipWinding);
        }

        /// <summary>
        /// Continuous lofted finger tube + hemispherical rounded tip + embedded dorsal fingernail (Submesh 1).
        /// Weighted smoothly across MCP, PIP, and DIP joints so bending never breaks or pinches.
        /// </summary>
        private static void BuildContinuousFinger(
            int f,
            Vector3[] bp,
            bool flipWinding,
            List<Vector3> verts,
            List<BoneWeight> weights,
            List<Vector2> uvs,
            List<int> skinTris,
            List<int> nailTris)
        {
            int[] chain = FingerChains[f];
            float[] radii = FingerRadii[f];
            const int cols = 14;
            const int segSteps = 4;

            // Sample continuous rings along all 3 phalanges (root -> tip)
            var ringPts = new List<Vector3>();
            var ringDirs = new List<Vector3>();
            var ringRadX = new List<float>();
            var ringRadZ = new List<float>();
            var ringWeights = new List<BoneWeight>();

            // Slightly embed base ring inside the palm/thenar so zero seam ever opens
            Vector3 rootPos = bp[chain[0]];
            Vector3 d0 = (bp[chain[1]] - bp[chain[0]]).normalized;
            ringPts.Add(rootPos - d0 * (f == 0 ? 0.04f : 0.06f));
            ringDirs.Add(d0);
            ringRadX.Add(radii[0] * 1.16f);
            ringRadZ.Add(radii[0] * 1.10f);
            ringWeights.Add(new BoneWeight
            {
                boneIndex0 = ParentIndex[chain[0]], weight0 = 0.80f,
                boneIndex1 = chain[0], weight1 = 0.20f
            });

            for (int seg = 0; seg < 3; seg++)
            {
                int bA = chain[seg];
                int bB = chain[seg + 1];
                Vector3 pA = bp[bA];
                Vector3 pB = bp[bB];
                Vector3 dir = (pB - pA).normalized;
                float rA = radii[seg];
                float rB = radii[seg + 1];

                int startStep = seg == 0 ? 0 : 1;
                for (int s = startStep; s <= segSteps; s++)
                {
                    float t = (float)s / segSteps;
                    Vector3 p = Vector3.Lerp(pA, pB, t);
                    // Subtle fleshy belly mid-phalanx + tiny knuckle prominence at t=0
                    float r = Mathf.Lerp(rA, rB, t) * (1f + 0.045f * Mathf.Sin(t * Mathf.PI));
                    if (s == 0 && seg > 0) r *= 1.03f;

                    ringPts.Add(p);
                    ringDirs.Add(dir);
                    ringRadX.Add(r * 1.02f);
                    ringRadZ.Add(r * 0.94f);

                    var bw = new BoneWeight();
                    if (t < 0.22f)
                    {
                        float blend = Mathf.Lerp(0.50f, 1.0f, t / 0.22f);
                        int prevBone = seg == 0 ? ParentIndex[bA] : chain[seg - 1];
                        bw.boneIndex0 = bA; bw.weight0 = blend;
                        bw.boneIndex1 = prevBone; bw.weight1 = 1f - blend;
                    }
                    else if (t > 0.78f && seg < 2)
                    {
                        float blend = Mathf.Lerp(1.0f, 0.50f, (t - 0.78f) / 0.22f);
                        bw.boneIndex0 = bA; bw.weight0 = blend;
                        bw.boneIndex1 = bB; bw.weight1 = 1f - blend;
                    }
                    else
                    {
                        bw.boneIndex0 = bA; bw.weight0 = 1f;
                    }
                    ringWeights.Add(bw);
                }
            }

            // Rounded fingertip dome (3 smooth closing rings)
            int tipBone = chain[2]; // distal bone drives tip dome
            Vector3 tipPos = bp[chain[3]];
            Vector3 tipDir = (bp[chain[3]] - bp[chain[2]]).normalized;
            float tipR = radii[3];
            int domeSteps = 3;
            for (int d = 1; d <= domeSteps; d++)
            {
                float frac = (float)d / domeSteps;
                float ang = frac * Mathf.PI * 0.5f;
                float rScale = Mathf.Cos(ang);
                ringPts.Add(tipPos + tipDir * (Mathf.Sin(ang) * tipR * 0.92f));
                ringDirs.Add(tipDir);
                ringRadX.Add(Mathf.Max(0.008f, tipR * 1.00f * rScale));
                ringRadZ.Add(Mathf.Max(0.008f, tipR * 0.88f * rScale));
                ringWeights.Add(new BoneWeight { boneIndex0 = tipBone, weight0 = 1f });
            }

            // Emit continuous skin tube vertices
            int baseIdx = verts.Count;
            int rows = ringPts.Count - 1;
            for (int r = 0; r <= rows; r++)
            {
                Vector3 dir = ringDirs[r];
                Vector3 dorsal = Vector3.forward - Vector3.Dot(Vector3.forward, dir) * dir;
                if (dorsal.sqrMagnitude < 0.001f) dorsal = Vector3.right;
                dorsal.Normalize();
                Vector3 side = Vector3.Cross(dir, dorsal).normalized;

                for (int c = 0; c <= cols; c++)
                {
                    float u = (float)c / cols;
                    float ang = u * Mathf.PI * 2f;
                    Vector3 offset = side * (Mathf.Cos(ang) * ringRadX[r]) + dorsal * (Mathf.Sin(ang) * ringRadZ[r]);
                    verts.Add(ringPts[r] + offset);
                    uvs.Add(new Vector2(u, (float)r / rows));
                    weights.Add(ringWeights[r]);
                }
            }
            AddGridTriangles(skinTris, baseIdx, rows, cols, flipWinding);

            // Embedded curved glossy fingernail plate (Submesh 1) welded right onto the distal dorsal tip
            Vector3 nailDorsal = Vector3.forward - Vector3.Dot(Vector3.forward, tipDir) * tipDir;
            nailDorsal.Normalize();
            Vector3 nailSide = Vector3.Cross(tipDir, nailDorsal).normalized;

            int nBase = verts.Count;
            const int nRows = 4;
            const int nCols = 6;
            Vector3 nailCenter = Vector3.Lerp(bp[chain[2]], bp[chain[3]], 0.72f) + nailDorsal * (tipR * 0.84f);
            float nWidth = tipR * 1.15f;
            float nLen = tipR * 1.48f;

            for (int r = 0; r <= nRows; r++)
            {
                float v = (float)r / nRows;
                float yOff = (v - 0.5f) * nLen;
                float endRound = Mathf.Sqrt(Mathf.Clamp01(1f - Mathf.Pow((v - 0.5f) * 1.92f, 2f)));
                for (int c = 0; c <= nCols; c++)
                {
                    float u = (float)c / nCols;
                    float xOff = (u - 0.5f) * nWidth * Mathf.Lerp(0.75f, 1.0f, endRound);
                    float arch = Mathf.Cos((u - 0.5f) * Mathf.PI) * tipR * 0.24f;
                    verts.Add(nailCenter + tipDir * yOff + nailSide * xOff + nailDorsal * arch);
                    uvs.Add(new Vector2(u, v));
                    weights.Add(new BoneWeight { boneIndex0 = tipBone, weight0 = 1f });
                }
            }
            AddGridTriangles(nailTris, nBase, nRows, nCols, flipWinding);
        }

        /// <summary>
        /// Tapered forearm sleeve welded seamlessly into the wrist bone (Submesh 2).
        /// </summary>
        private static void BuildForearmSleeve(
            Vector3 wristPos,
            bool flipWinding,
            List<Vector3> verts,
            List<BoneWeight> weights,
            List<Vector2> uvs,
            List<int> sleeveTris)
        {
            const int rows = 5;
            const int cols = 18;
            int baseIdx = verts.Count;

            for (int r = 0; r <= rows; r++)
            {
                float v = (float)r / rows; // 0 = lower cuff, 1 = wrist edge
                float y = Mathf.Lerp(-0.36f, -0.03f, v);
                float rx = Mathf.Lerp(0.26f, 0.25f, v);
                float rz = Mathf.Lerp(0.12f, 0.10f, v);
                // Slight rolled cuff lip right where sleeve meets wrist
                if (r == rows - 1)
                {
                    rx *= 1.06f;
                    rz *= 1.06f;
                }

                for (int c = 0; c <= cols; c++)
                {
                    float u = (float)c / cols;
                    float ang = u * Mathf.PI * 2f;
                    verts.Add(wristPos + new Vector3(Mathf.Cos(ang) * rx, y, Mathf.Sin(ang) * rz));
                    uvs.Add(new Vector2(u, v));
                    weights.Add(new BoneWeight { boneIndex0 = 0, weight0 = 1f });
                }
            }
            AddGridTriangles(sleeveTris, baseIdx, rows, cols, flipWinding);
        }

        private static void AddGridTriangles(List<int> tris, int baseIdx, int rows, int cols, bool flipWinding)
        {
            int stride = cols + 1;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int i0 = baseIdx + r * stride + c;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride;
                    int i3 = i2 + 1;
                    if (!flipWinding)
                    {
                        tris.Add(i0); tris.Add(i2); tris.Add(i1);
                        tris.Add(i1); tris.Add(i2); tris.Add(i3);
                    }
                    else
                    {
                        tris.Add(i0); tris.Add(i1); tris.Add(i2);
                        tris.Add(i1); tris.Add(i3); tris.Add(i2);
                    }
                }
            }
        }

        private static void AddTri(List<int> tris, int a, int b, int c, bool flip)
        {
            if (!flip)
            {
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            else
            {
                tris.Add(a); tris.Add(c); tris.Add(b);
            }
        }

        private static TrailRenderer AddTrail(GameObject target, Color color, float width, float time, List<Material> createdMaterials)
        {
            var trail = target.AddComponent<TrailRenderer>();
            trail.time = time;
            trail.startWidth = width;
            trail.endWidth = 0.005f;
            trail.minVertexDistance = 0.04f;
            trail.numCornerVertices = 4;
            trail.numCapVertices = 4;

            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            var mat = new Material(shader) { color = color };
            createdMaterials.Add(mat);
            trail.material = mat;

            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            trail.colorGradient = gradient;
            return trail;
        }
    }
}
