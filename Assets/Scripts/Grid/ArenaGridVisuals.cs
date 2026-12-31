using System.Collections.Generic;
using UnityEngine;

namespace ClashRoyale.Grid
{
    /// <summary>
    /// Builds clean procedural meshes and structural props (grid tiles, river, bridges, borders, tower bases)
    /// driven by <see cref="ArenaGrid"/>.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(ArenaGrid))]
    public class ArenaGridVisuals : MonoBehaviour
    {
        [Header("Tile Visual Settings")]
        [SerializeField, Range(0.8f, 1f)] private float tileFillRatio = 0.94f;
        [SerializeField] private float grassHeight = 0.04f;
        [SerializeField] private float riverDepth = -0.18f;
        [SerializeField] private float bridgeHeight = 0.08f;

        [Header("Materials")]
        [SerializeField] private Material grassLightMaterial;
        [SerializeField] private Material grassDarkMaterial;
        [SerializeField] private Material pathMaterial;
        [SerializeField] private Material riverMaterial;
        [SerializeField] private Material bridgeMaterial;
        [SerializeField] private Material groutMaterial;
        [SerializeField] private Material borderMaterial;
        [SerializeField] private Material playerTowerBaseMaterial;
        [SerializeField] private Material enemyTowerBaseMaterial;

        private ArenaGrid _grid;
        private bool _rebuildQueued;
        // Craters the user deleted by hand in the editor stay deleted across rebuilds.
        [SerializeField] private List<int> _deletedCraterIndices = new List<int>();
        [SerializeField] private List<int> _knownCraterIndices = new List<int>();

        private const string TilesMeshName = "ArenaTiles_Visual";
        private const string GroutName = "ArenaGrout_Base";
        private const string BordersName = "ArenaBorders";
        private const string TowersName = "ArenaTowerBases";
        private const string ColosseumName = "ColosseumSteps";
        private const string GrassName = "SurroundingGrass";

        private void OnEnable()
        {
            _grid = GetComponent<ArenaGrid>();
            _grid.OnGridRebuilt += QueueRebuild;
            RebuildVisuals();
        }

        private void OnDisable()
        {
            if (_grid != null)
            {
                _grid.OnGridRebuilt -= QueueRebuild;
            }
        }

        private void OnValidate()
        {
            _rebuildQueued = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.EditorApplication.delayCall -= HandleEditorDelayRebuild;
                UnityEditor.EditorApplication.delayCall += HandleEditorDelayRebuild;
            }
#endif
        }

#if UNITY_EDITOR
        private void HandleEditorDelayRebuild()
        {
            if (this == null) return;
            if (_rebuildQueued)
            {
                _rebuildQueued = false;
                RebuildVisuals();
            }
        }
#endif

        private void Update()
        {
            if (_rebuildQueued)
            {
                _rebuildQueued = false;
                RebuildVisuals();
            }

            if (Application.isPlaying && _clouds != null)
            {
                _clouds.Rotate(0f, Time.deltaTime * 1.0f, 0f);
            }

            // Blender environment clouds drift slowly around the arena.
            if (Application.isPlaying && _envCloudsRoot != null)
            {
                _envCloudsRoot.Rotate(0f, Time.deltaTime * 0.8f, 0f);
            }

            // Grass tufts sway like wind is blowing through them.
            if (Application.isPlaying && _tufts.Count > 0)
            {
                float t = Time.time;
                foreach (var tuft in _tufts)
                {
                    if (tuft.root == null) continue;
                    float swayX = Mathf.Sin(t * 1.8f + tuft.phase) * 6f;
                    float swayZ = Mathf.Cos(t * 1.35f + tuft.phase * 1.7f) * 7f;
                    tuft.root.localRotation = Quaternion.Euler(swayX, tuft.yaw, swayZ);
                }
            }
        }

        private void QueueRebuild()
        {
            _rebuildQueued = true;
        }

        [ContextMenu("Rebuild Arena Visuals")]
        public void RebuildVisuals()
        {
            if (_grid == null) _grid = GetComponent<ArenaGrid>();
            _grid.EnsureInitialized();

            BuildTileMeshes();
            BuildGroutBase();
            BuildBorders();
            HideProceduralSurroundings();
            BuildEnvironment();
            EnsureSkybox();
            BuildTowerBasePlaceholders();
            BuildNavigationAndColliders();
        }

        private void BuildTileMeshes()
        {
            Transform container = GetOrCreateChild(TilesMeshName);
            MeshFilter mf = GetOrAddComponent<MeshFilter>(container.gameObject);
            MeshRenderer mr = GetOrAddComponent<MeshRenderer>(container.gameObject);

            // Submeshes: 0=GrassLight, 1=GrassDark, 2=Path, 3=River, 4=Bridge, 5=PlayerSlot, 6=EnemySlot
            const int submeshCount = 7;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var trianglesBySubmesh = new List<int>[submeshCount];
            for (int i = 0; i < submeshCount; i++)
            {
                trianglesBySubmesh[i] = new List<int>();
            }

            float halfTile = _grid.TileSize * 0.5f;
            float insetHalf = halfTile * tileFillRatio;

            for (int x = 0; x < _grid.Width; x++)
            {
                for (int y = 0; y < _grid.Height; y++)
                {
                    ArenaTile tile = _grid.GetTile(x, y);
                    Vector3 localCenter = transform.InverseTransformPoint(tile.WorldCenter);

                    int submesh = GetSubmeshIndex(tile);
                    float topY = GetTileTopY(tile.Type);
                    float bottomY = topY - 0.12f;
                    float extent = (tile.Type == TileType.River) ? halfTile : insetHalf;

                    AddTileBox(
                        vertices,
                        normals,
                        uvs,
                        trianglesBySubmesh[submesh],
                        localCenter,
                        extent,
                        topY,
                        bottomY,
                        tile.Type != TileType.River
                    );
                }
            }

            Mesh mesh = new Mesh
            {
                name = "ArenaTilesProceduralMesh",
                hideFlags = HideFlags.DontSave
            };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = submeshCount;
            for (int i = 0; i < submeshCount; i++)
            {
                mesh.SetTriangles(trianglesBySubmesh[i], i);
            }
            mesh.RecalculateBounds();

            if (mf.sharedMesh != null && mf.sharedMesh.hideFlags == HideFlags.DontSave)
            {
                DestroySafe(mf.sharedMesh);
            }
            mf.sharedMesh = mesh;

            mr.sharedMaterials = new[]
            {
                grassLightMaterial,
                grassDarkMaterial,
                pathMaterial,
                riverMaterial,
                bridgeMaterial,
                playerTowerBaseMaterial,
                enemyTowerBaseMaterial
            };

            // Trigger collider for grid raycasting only (does not block physics movement)
            BoxCollider col = GetOrAddComponent<BoxCollider>(container.gameObject);
            col.center = new Vector3(0f, 0f, 0f);
            col.size = new Vector3(_grid.Width * _grid.TileSize, 0.1f, _grid.Height * _grid.TileSize);
            col.isTrigger = true;
            SetNavigationStatic(container.gameObject, false, 0);
        }

        private int GetSubmeshIndex(ArenaTile tile)
        {
            switch (tile.Type)
            {
                case TileType.Grass:
                    return (tile.Coordinates.x + tile.Coordinates.y) % 2 == 0 ? 0 : 1;
                case TileType.Path:
                    return 2;
                case TileType.River:
                    return 3;
                case TileType.Bridge:
                    return 4;
                case TileType.TowerSlot:
                    return tile.OwnerSide == TeamSide.Player ? 5 : 6;
                default:
                    return 0;
            }
        }

        private float GetTileTopY(TileType type)
        {
            switch (type)
            {
                case TileType.River:
                    return riverDepth;
                case TileType.Bridge:
                    return bridgeHeight;
                case TileType.TowerSlot:
                    return grassHeight + 0.02f;
                default:
                    return grassHeight;
            }
        }

        private void BuildGroutBase()
        {
            Transform grout = GetOrCreateChild(GroutName);
            float totalW = _grid.Width * _grid.TileSize;
            float totalH = _grid.Height * _grid.TileSize;
            float riverH = 2 * _grid.TileSize;
            float halfSideH = (totalH - riverH) * 0.5f;

            // Two recessed grout planes (player half & enemy half) so the river channel dips cleanly below
            Transform playerHalf = GetOrCreateChild("PlayerGrout", grout);
            Transform enemyHalf = GetOrCreateChild("EnemyGrout", grout);

            float riverBottomOffset = -(riverH * 0.5f + halfSideH * 0.5f);
            ConfigurePrimitiveBox(playerHalf, new Vector3(0f, -0.04f, riverBottomOffset), new Vector3(totalW, 0.12f, halfSideH), groutMaterial);
            ConfigurePrimitiveBox(enemyHalf, new Vector3(0f, -0.04f, -riverBottomOffset), new Vector3(totalW, 0.12f, halfSideH), groutMaterial);
            GetOrAddComponent<BoxCollider>(playerHalf.gameObject);
            GetOrAddComponent<BoxCollider>(enemyHalf.gameObject);
            SetNavigationStatic(playerHalf.gameObject, true, 0);
            SetNavigationStatic(enemyHalf.gameObject, true, 0);

            // Riverbed under water
            Transform riverBed = GetOrCreateChild("RiverBed", grout);
            ConfigurePrimitiveBox(riverBed, new Vector3(0f, riverDepth - 0.15f, 0f), new Vector3(totalW, 0.1f, riverH + 0.1f), groutMaterial);
            SetNavigationStatic(riverBed.gameObject, false, 1);
        }

        private void BuildBorders()
        {
            Transform borders = GetOrCreateChild(BordersName);
            float totalW = _grid.Width * _grid.TileSize;
            float totalH = _grid.Height * _grid.TileSize;

            // Grey outer wall: thick enough to cover the terrain hole left by hiding
            // ArenaEmbankment (hole is 22 x 36, arena is 18 x 32) and so tall that the
            // outside is barely visible over it and nobody (even jumping troops) can
            // clear it. It also extends well below ground to close the hole from the side.
            const float outerHalfW = 11.4f;
            const float outerHalfD = 18.4f;
            const float wallHeight = 2.4f;
            const float wallBottom = -3.0f;
            float wallThicknessX = outerHalfW - totalW * 0.5f;
            float wallThicknessZ = outerHalfD - totalH * 0.5f;
            float wallCenterY = (wallHeight + wallBottom) * 0.5f;
            float wallYSize = wallHeight - wallBottom;

            // Side walls run the full outer depth (they also cover the four corners).
            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderLeft", borders),
                new Vector3(-(totalW * 0.5f + wallThicknessX * 0.5f), wallCenterY, 0f),
                new Vector3(wallThicknessX, wallYSize, outerHalfD * 2f),
                borderMaterial
            );

            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderRight", borders),
                new Vector3(totalW * 0.5f + wallThicknessX * 0.5f, wallCenterY, 0f),
                new Vector3(wallThicknessX, wallYSize, outerHalfD * 2f),
                borderMaterial
            );

            // Front/back walls span only the arena width so they butt against the sides
            // instead of overlapping them (no coplanar top-face z-fighting at the corners).
            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderBottom", borders),
                new Vector3(0f, wallCenterY, -(totalH * 0.5f + wallThicknessZ * 0.5f)),
                new Vector3(totalW, wallYSize, wallThicknessZ),
                borderMaterial
            );

            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderTop", borders),
                new Vector3(0f, wallCenterY, totalH * 0.5f + wallThicknessZ * 0.5f),
                new Vector3(totalW, wallYSize, wallThicknessZ),
                borderMaterial
            );
        }

        /// <summary>The old procedural surroundings are superseded by the Blender
        /// environment pack (exports_v3/environment, runtime copies in
        /// Resources/Environment): hide the legacy container so the two landscapes
        /// don't overlap.</summary>
        private void HideProceduralSurroundings()
        {
            Transform grass = transform.Find(GrassName);
            if (grass != null) grass.gameObject.SetActive(false);
        }

        /// <summary>Blender environment pack around the arena hole (120x120 m terrain
        /// with a 22x36 m hole the 18x32 arena sits in, trees/rocks, clouds, sun).
        /// All FBX pivots are at the world origin, so everything aligns at (0,0,0).</summary>
        private void BuildEnvironment()
        {
            Transform env = GetOrCreateChild("EnvBattlefield");

            GameObject Place(string assetName)
            {
                Transform existing = env.Find(assetName);
                if (existing != null) return existing.gameObject;
                var prefab = Resources.Load<GameObject>("Environment/" + assetName);
                if (prefab == null)
                {
                    Debug.LogWarning("Environment prefab missing: Environment/" + assetName);
                    return null;
                }
                GameObject inst = Instantiate(prefab, env, false);
                inst.name = assetName;
                return inst;
            }

            Place("Env_SurroundingBattlefield");
            Place("Env_Trees_And_Rocks");

            // The Blender embankment ring around the arena hole reads as a weird
            // green/khaki band outside the grey border - hide it; the widened grey
            // ArenaBorders wall now closes the hole instead.
            Transform embankment = env.Find("Env_SurroundingBattlefield/ArenaEmbankment");
            if (embankment == null)
            {
                foreach (Transform t in env.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "ArenaEmbankment") { embankment = t; break; }
                }
            }
            if (embankment != null) embankment.gameObject.SetActive(false);

            // Terrain material built from the shipped textures (the FBX embedded
            // material may not resolve external PNGs after import).
            Transform terrain = env.Find("Env_SurroundingBattlefield/Terrain");
            if (terrain == null)
            {
                foreach (Transform t in env.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Terrain") { terrain = t; break; }
                }
            }
            var terrainRend = terrain != null ? terrain.GetComponent<Renderer>() : null;
            if (terrainRend != null)
            {
                var albedo = Resources.Load<Texture2D>("Environment/Env_Terrain_Albedo");
                var normal = Resources.Load<Texture2D>("Environment/Env_Terrain_Normal");
                if (albedo != null)
                {
                    var mat = new Material(Shader.Find("Standard"))
                    {
                        mainTexture = albedo,
                        enableInstancing = false
                    };
                    if (normal != null)
                    {
                        mat.SetTexture("_BumpMap", normal);
                        mat.SetFloat("_BumpScale", 1f);
                    }
                    mat.SetFloat("_Metallic", 0f);
                    mat.SetFloat("_Glossiness", 0.07f);
                    terrainRend.sharedMaterial = mat;
                }
            }

            var clouds = Place("Env_Clouds");
            _envCloudsRoot = clouds != null ? clouds.transform : null;
            if (clouds != null)
            {
                foreach (Renderer r in clouds.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            var sun = Place("Env_Sun");
            if (sun != null)
            {
                // Stylized sun disc in the southern sky (per pack preview guidance).
                sun.transform.position = new Vector3(10f, 47f, 92f);
                sun.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(10f, 92f) * Mathf.Rad2Deg, 0f);
                foreach (Renderer r in sun.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        /// <summary>
        /// Dead, battle-scarred grass surrounding the arena (dry checkerboard stripes over a
        /// wide base field reaching the horizon, scattered craters and scorched patches) so
        /// the arena sits in a landscape, not in void. Purely visual dressing - the playfield
        /// itself is untouched.
        /// </summary>
        private void BuildSurroundingGrass()
        {
            // Remove the earlier colosseum-steps container if present.
            Transform oldSteps = transform.Find(ColosseumName);
            if (oldSteps != null)
            {
                if (Application.isPlaying) Destroy(oldSteps.gameObject);
                else DestroyImmediate(oldSteps.gameObject);
            }

            Transform grass = GetOrCreateChild(GrassName);
            float totalW = _grid.Width * _grid.TileSize;
            float totalH = _grid.Height * _grid.TileSize;
            float halfW = totalW * 0.5f;
            float halfD = totalH * 0.5f;

            Material baseMat = ApronMaterial();
            // Surroundings use their own dead/dry palette, not the arena's fresh grass mats.
            Material lightMat = GrassLightMaterial();
            Material darkMat = GrassDarkMaterial();

            // Base field under everything, reaching to the horizon. Its top sits BELOW the
            // riverbed (-0.28) so it can never cover the river channel/water tiles.
            ConfigurePrimitiveBox(
                GetOrCreateChild("GrassBase", grass),
                new Vector3(0f, -0.36f, 0f),
                new Vector3(240f, 0.12f, 240f),
                baseMat
            );

            // Clear old patches/scorch spots so layout changes don't leave strays.
            // (Crater objects are NOT swept: deletions are remembered below.)
            for (int c = grass.childCount - 1; c >= 0; c--)
            {
                Transform child = grass.GetChild(c);
                if (child.name.StartsWith("Patch_") || child.name.StartsWith("Scorch"))
                {
                    if (Application.isPlaying) Destroy(child.gameObject);
                    else DestroyImmediate(child.gameObject);
                }
            }

            // Checkerboard mowing stripes outside the arena footprint (wide range so the
            // checkerboard boundary sits far away and barely reads as a square edge).
            const float patch = 10f;
            for (int ix = -6; ix <= 6; ix++)
            {
                for (int iz = -6; iz <= 7; iz++)
                {
                    float cx = ix * patch;
                    float cz = iz * patch;
                    if (Mathf.Abs(cx) < halfW + 2f && Mathf.Abs(cz) < halfD + 2f) continue;
                    Material mat = ((ix + iz) & 1) == 0 ? lightMat : darkMat;
                    ConfigurePrimitiveBox(
                        GetOrCreateChild($"Patch_{ix}_{iz}", grass),
                        new Vector3(cx, -0.045f, cz),
                        new Vector3(patch, 0.09f, patch),
                        mat
                    );
                }
            }

            // Battle-scarred grass: scattered craters (dirt rim, scorched disc, charred
            // centre) clustered around the blue (player) King Tower side of the arena,
            // deterministic layout. Overlapping craters merge into one bigger crater.
            var rng = new System.Random(20240);
            var craterPts = new List<Vector3>();
            var craterRads = new List<float>();
            int guard = 0;
            while (craterPts.Count < 26 && guard++ < 600)
            {
                float cx = (float)(rng.NextDouble() * 40.0 - 20.0);
                float cz = (float)(rng.NextDouble() * 24.0 - 24.0);
                if (Mathf.Abs(cx) < halfW + 3f && Mathf.Abs(cz) < halfD + 3f) continue;
                float rad = 0.6f + (float)rng.NextDouble() * 1.1f;
                craterPts.Add(new Vector3(cx, 0f, cz));
                craterRads.Add(rad);
            }

            // Merge every cluster of overlapping craters into a single bigger crater at
            // the cluster centre (the merged-away indices are skipped below).
            var skipIdx = new HashSet<int>();
            var mergedCenter = new Dictionary<int, Vector3>();
            var mergedRad = new Dictionary<int, float>();
            var visited = new bool[craterPts.Count];
            for (int start = 0; start < craterPts.Count; start++)
            {
                if (visited[start]) continue;
                var cluster = new List<int> { start };
                visited[start] = true;
                for (int q = 0; q < cluster.Count; q++)
                {
                    int a = cluster[q];
                    for (int b = 0; b < craterPts.Count; b++)
                    {
                        if (visited[b]) continue;
                        float dx = craterPts[a].x - craterPts[b].x;
                        float dz = craterPts[a].z - craterPts[b].z;
                        float minDist = (craterRads[a] + craterRads[b]) * 1.3f;
                        if (dx * dx + dz * dz < minDist * minDist)
                        {
                            visited[b] = true;
                            cluster.Add(b);
                        }
                    }
                }
                if (cluster.Count > 1)
                {
                    int rep = cluster[0];
                    Vector3 sum = Vector3.zero;
                    float maxRad = 0f;
                    foreach (int m in cluster)
                    {
                        sum += craterPts[m];
                        maxRad = Mathf.Max(maxRad, craterRads[m]);
                        if (m != rep) skipIdx.Add(m);
                    }
                    mergedCenter[rep] = sum / cluster.Count;
                    mergedRad[rep] = maxRad * 1.3f;
                }
            }

            for (int idx = 0; idx < craterPts.Count; idx++)
            {
                if (skipIdx.Contains(idx))
                {
                    // Merged into a neighbour crater: remove any stale parts from the scene.
                    DestroyCraterPart(grass, $"CraterRim{idx}");
                    DestroyCraterPart(grass, $"Crater{idx}");
                    DestroyCraterPart(grass, $"CraterChar{idx}");
                    continue;
                }

                Transform rim = grass.Find($"CraterRim{idx}");
                Transform disc = grass.Find($"Crater{idx}");
                Transform chr = grass.Find($"CraterChar{idx}");
                bool known = _knownCraterIndices.Contains(idx);
                bool anyMissing = rim == null || disc == null || chr == null;
                if (anyMissing && known && !_deletedCraterIndices.Contains(idx))
                {
                    // The user deleted this crater in the editor: remember it and never
                    // recreate it (clean up any leftover parts of it too).
                    _deletedCraterIndices.Add(idx);
                    DestroyCraterPart(grass, $"CraterRim{idx}");
                    DestroyCraterPart(grass, $"Crater{idx}");
                    DestroyCraterPart(grass, $"CraterChar{idx}");
                }
                if (_deletedCraterIndices.Contains(idx)) continue;
                // Existing parts get repositioned to the current (possibly merged) layout
                // by the CreateDisc calls below; only deletions are respected across rebuilds.
                if (!known) _knownCraterIndices.Add(idx);

                Vector3 centre = mergedCenter.TryGetValue(idx, out Vector3 mc) ? mc : craterPts[idx];
                float cx = centre.x;
                float cz = centre.z;
                float rad = mergedRad.TryGetValue(idx, out float mr) ? mr : craterRads[idx];
                CreateDisc(grass, $"CraterRim{idx}", PrimitiveType.Sphere,
                    new Vector3(cx, -0.06f, cz), new Vector3(rad * 2.6f, 0.30f, rad * 2.6f), DirtMaterial());
                CreateDisc(grass, $"Crater{idx}", PrimitiveType.Cylinder,
                    new Vector3(cx, 0.065f, cz), new Vector3(rad * 2f, 0.05f, rad * 2f), CraterDarkMaterial());
                CreateDisc(grass, $"CraterChar{idx}", PrimitiveType.Cylinder,
                    new Vector3(cx, 0.095f, cz), new Vector3(rad * 1.1f, 0.04f, rad * 1.1f), CraterCharMaterial());
            }

            // Scorched grass spots: flat burnt patches with a charred core, scattered around.
            var rng2 = new System.Random(777);
            int scorched = 0;
            int guard2 = 0;
            while (scorched < 14 && guard2++ < 600)
            {
                float cx = (float)(rng2.NextDouble() * 76.0 - 38.0);
                float cz = (float)(rng2.NextDouble() * 88.0 - 34.0);
                if (Mathf.Abs(cx) < halfW + 2.5f && Mathf.Abs(cz) < halfD + 2.5f) continue;
                float rad = 1.2f + (float)rng2.NextDouble() * 1.6f;

                CreateDisc(grass, $"Scorch{scorched}", PrimitiveType.Cylinder,
                    new Vector3(cx, 0.02f, cz), new Vector3(rad * 2f, 0.045f, rad * 2f), ScorchMaterial());
                CreateDisc(grass, $"ScorchChar{scorched}", PrimitiveType.Cylinder,
                    new Vector3(cx, 0.045f, cz), new Vector3(rad * 1.1f, 0.04f, rad * 1.1f), CraterCharMaterial());
                scorched++;
            }

            BuildGrassBlades(grass);
            BuildSkyDressing(grass);
        }

        private struct TuftAnim
        {
            public Transform root;
            public float phase;
            public float yaw;
        }

        private readonly List<TuftAnim> _tufts = new List<TuftAnim>();

        /// <summary>Dry grass tufts (3 leaning cones each) scattered outside the arena; they sway in the wind.</summary>
        private void BuildGrassBlades(Transform grass)
        {
            Transform blades = GetOrCreateChild("GrassBlades", grass);
            for (int c = blades.childCount - 1; c >= 0; c--)
            {
                Transform child = blades.GetChild(c);
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
            _tufts.Clear();

            float halfW = _grid.Width * _grid.TileSize * 0.5f;
            float halfD = _grid.Height * _grid.TileSize * 0.5f;
            var rng = new System.Random(999);
            int placed = 0;
            int guard = 0;
            while (placed < 110 && guard++ < 3000)
            {
                float cx = (float)(rng.NextDouble() * 76.0 - 38.0);
                float cz = (float)(rng.NextDouble() * 88.0 - 34.0);
                if (Mathf.Abs(cx) < halfW + 2.5f && Mathf.Abs(cz) < halfD + 2.5f) continue;

                float yaw = (float)(rng.NextDouble() * 360.0);
                Transform tuft = GetOrCreateChild($"Tuft{placed}", blades);
                tuft.localPosition = new Vector3(cx, 0f, cz);
                tuft.localRotation = Quaternion.Euler(0f, yaw, 0f);

                for (int b = 0; b < 3; b++)
                {
                    float h = 0.45f + (float)rng.NextDouble() * 0.4f;
                    var blade = CreateDisc(tuft, $"Blade{b}", PrimitiveType.Sphere,
                        new Vector3((float)(rng.NextDouble() - 0.5) * 0.16f, h * 0.5f - 0.04f, (float)(rng.NextDouble() - 0.5) * 0.16f),
                        new Vector3(0.07f, h, 0.07f),
                        b == 0 ? DryBladeLightMaterial() : DryBladeDarkMaterial());
                    blade.localRotation = Quaternion.Euler(
                        (float)(rng.NextDouble() - 0.5) * 24f, 0f, (float)(rng.NextDouble() - 0.5) * 24f);
                }

                _tufts.Add(new TuftAnim { root = tuft, phase = (float)(rng.NextDouble() * Mathf.PI * 2.0), yaw = yaw });
                placed++;
            }
        }

        private Transform _clouds;
        private Transform _envCloudsRoot;

        /// <summary>Low-poly puff clouds slowly orbiting the arena, plus a bright sun ball on the far horizon.</summary>
        private void BuildSkyDressing(Transform grass)
        {
            CreateDisc(grass, "SunBall", PrimitiveType.Sphere,
                new Vector3(20f, 13f, 58f), new Vector3(4.5f, 4.5f, 4.5f), SunMaterial());

            _clouds = GetOrCreateChild("Clouds", grass);
            for (int c = _clouds.childCount - 1; c >= 0; c--)
            {
                Transform old = _clouds.GetChild(c);
                if (Application.isPlaying) Destroy(old.gameObject);
                else DestroyImmediate(old.gameObject);
            }

            var rng = new System.Random(4242);
            for (int i = 0; i < 7; i++)
            {
                float ang = (i / 7f) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.5f;
                float radius = 30f + (float)rng.NextDouble() * 14f;
                float y = 12f + (float)rng.NextDouble() * 6f;
                Transform cloud = GetOrCreateChild($"Cloud{i}", _clouds);
                cloud.localPosition = new Vector3(Mathf.Cos(ang) * radius, y, Mathf.Sin(ang) * radius);

                int puffs = 3 + rng.Next(2);
                for (int p = 0; p < puffs; p++)
                {
                    float sx = 2.6f + (float)rng.NextDouble() * 2.2f;
                    CreateDisc(cloud, $"Puff{p}", PrimitiveType.Sphere,
                        new Vector3((float)(rng.NextDouble() - 0.5) * 3f, (float)(rng.NextDouble() - 0.5) * 0.5f, (float)(rng.NextDouble() - 0.5) * 1.6f),
                        new Vector3(sx, sx * 0.32f, sx * 0.62f), CloudMaterial());
                }
            }
        }

        private static void DestroyCraterPart(Transform parent, string childName)
        {
            Transform part = parent.Find(childName);
            if (part == null) return;
            if (Application.isPlaying) Destroy(part.gameObject);
            else DestroyImmediate(part.gameObject);
        }

        private static Transform CreateDisc(Transform parent, string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material mat)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            Collider col = go.GetComponent<Collider>();
            if (col != null) DestroySafe(col);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
            Renderer rend = go.GetComponent<Renderer>();
            if (rend != null) rend.sharedMaterial = mat;
            return go.transform;
        }

        private static Material GetRuntimeStoneMaterial(Color color)
        {
            var mat = new Material(Shader.Find("Standard") ?? Shader.Find("Unlit/Color"));
            mat.color = color;
            return mat;
        }

        private static Material _apronMaterial;
        private static Material _grassLightMaterial;
        private static Material _grassDarkMaterial;
        private static Material _dirtMaterial;
        private static Material _craterDarkMaterial;
        private static Material _craterCharMaterial;
        private static Material _scorchMaterial;
        private static Material _cloudMaterial;
        private static Material _sunMaterial;
        private static Material _dryBladeLightMaterial;
        private static Material _dryBladeDarkMaterial;

        private static Material ApronMaterial()
        {
            // Dead dry base grass (olive-khaki), not fresh green.
            if (_apronMaterial == null) _apronMaterial = GetRuntimeStoneMaterial(new Color(0.46f, 0.47f, 0.29f));
            return _apronMaterial;
        }

        private static Material GrassLightMaterial()
        {
            // Dry straw stripes.
            if (_grassLightMaterial == null) _grassLightMaterial = GetRuntimeStoneMaterial(new Color(0.63f, 0.61f, 0.38f));
            return _grassLightMaterial;
        }

        private static Material GrassDarkMaterial()
        {
            // Scorched olive stripes.
            if (_grassDarkMaterial == null) _grassDarkMaterial = GetRuntimeStoneMaterial(new Color(0.49f, 0.47f, 0.28f));
            return _grassDarkMaterial;
        }

        private static Material ScorchMaterial()
        {
            if (_scorchMaterial == null) _scorchMaterial = GetRuntimeStoneMaterial(new Color(0.28f, 0.24f, 0.17f));
            return _scorchMaterial;
        }

        private static Material CloudMaterial()
        {
            if (_cloudMaterial == null) _cloudMaterial = GetRuntimeStoneMaterial(new Color(0.97f, 0.98f, 1.0f));
            return _cloudMaterial;
        }

        private static Material SunMaterial()
        {
            if (_sunMaterial == null) _sunMaterial = GetRuntimeStoneMaterial(new Color(1.0f, 0.85f, 0.40f));
            return _sunMaterial;
        }

        private static Material DryBladeLightMaterial()
        {
            if (_dryBladeLightMaterial == null) _dryBladeLightMaterial = GetRuntimeStoneMaterial(new Color(0.66f, 0.63f, 0.36f));
            return _dryBladeLightMaterial;
        }

        private static Material DryBladeDarkMaterial()
        {
            if (_dryBladeDarkMaterial == null) _dryBladeDarkMaterial = GetRuntimeStoneMaterial(new Color(0.52f, 0.50f, 0.30f));
            return _dryBladeDarkMaterial;
        }

        private static Material DirtMaterial()
        {
            if (_dirtMaterial == null) _dirtMaterial = GetRuntimeStoneMaterial(new Color(0.45f, 0.38f, 0.28f));
            return _dirtMaterial;
        }

        private static Material CraterDarkMaterial()
        {
            if (_craterDarkMaterial == null) _craterDarkMaterial = GetRuntimeStoneMaterial(new Color(0.30f, 0.25f, 0.18f));
            return _craterDarkMaterial;
        }

        private static Material CraterCharMaterial()
        {
            if (_craterCharMaterial == null) _craterCharMaterial = GetRuntimeStoneMaterial(new Color(0.13f, 0.11f, 0.09f));
            return _craterCharMaterial;
        }

        /// <summary>Procedural gradient skybox so the scene edges meet sky, not void (play mode only).</summary>
        private static bool _skyApplied;

        private void EnsureSkybox()
        {
            if (!Application.isPlaying) return;

            if (!_skyApplied)
            {
                Shader skyShader = Shader.Find("Skybox/Procedural");
                if (skyShader != null)
                {
                    var mat = new Material(skyShader);
                    mat.SetColor("_SkyTint", new Color(0.40f, 0.78f, 0.98f));
                    mat.SetColor("_GroundColor", new Color(0.70f, 0.68f, 0.62f));
                    mat.SetFloat("_AtmosphereThickness", 0.6f);
                    mat.SetFloat("_Exposure", 1.05f);
                    RenderSettings.skybox = mat;
                }
                _skyApplied = true;
            }

            Camera cam = Camera.main;
            if (cam != null) cam.clearFlags = CameraClearFlags.Skybox;
        }

        private void BuildTowerBasePlaceholders()
        {
            Transform towers = GetOrCreateChild(TowersName);

            // Player Towers (Blue)
            CreateTowerMarker(towers, "Player_KingTower_Slot", new Vector2(8.5f, 2.5f), 3.6f, 0.9f, playerTowerBaseMaterial);
            CreateTowerMarker(towers, "Player_LeftPrincess_Slot", new Vector2(3f, 6f), 2.6f, 0.7f, playerTowerBaseMaterial);
            CreateTowerMarker(towers, "Player_RightPrincess_Slot", new Vector2(14f, 6f), 2.6f, 0.7f, playerTowerBaseMaterial);

            // Enemy Towers (Red)
            CreateTowerMarker(towers, "Enemy_KingTower_Slot", new Vector2(8.5f, 28.5f), 3.6f, 0.9f, enemyTowerBaseMaterial);
            CreateTowerMarker(towers, "Enemy_LeftPrincess_Slot", new Vector2(3f, 25f), 2.6f, 0.7f, enemyTowerBaseMaterial);
            CreateTowerMarker(towers, "Enemy_RightPrincess_Slot", new Vector2(14f, 25f), 2.6f, 0.7f, enemyTowerBaseMaterial);
        }

        private void BuildNavigationAndColliders()
        {
            // Colliders + Not-Walkable flags on borders and towers
            Transform borders = GetOrCreateChild(BordersName);
            for (int i = 0; i < borders.childCount; i++)
            {
                GameObject child = borders.GetChild(i).gameObject;
                GetOrAddComponent<BoxCollider>(child);
                SetNavigationStatic(child, true, 1);
            }

            Transform towers = GetOrCreateChild(TowersName);
            for (int i = 0; i < towers.childCount; i++)
            {
                GameObject child = towers.GetChild(i).gameObject;
                GetOrAddComponent<BoxCollider>(child);
                SetNavigationStatic(child, true, 1);
            }

            // Walkable bridge strips + non-walkable river barriers
            Transform nav = GetOrCreateChild("ArenaNavigation");
            float ts = _grid.TileSize;
            float totalW = _grid.Width * ts;
            float riverH = 2f * ts;
            float riverZ = ((_grid.RiverStartRow + 1f) - _grid.Height * 0.5f) * ts;

            float leftBridgeCenterX = (3f - _grid.Width * 0.5f + 0.5f) * ts;
            float rightBridgeCenterX = (14f - _grid.Width * 0.5f + 0.5f) * ts;
            float bridgeW = 3f * ts;

            // Walkable bridge strips (MeshRenderer + BoxCollider flush with PlayerGrout/EnemyGrout so NavMesh welds cleanly)
            ConfigureWalkableBridge(GetOrCreateChild("BridgeLeft_Walk", nav), new Vector3(leftBridgeCenterX, -0.04f, riverZ), new Vector3(bridgeW, 0.12f, riverH + 0.2f));
            ConfigureWalkableBridge(GetOrCreateChild("BridgeRight_Walk", nav), new Vector3(rightBridgeCenterX, -0.04f, riverZ), new Vector3(bridgeW, 0.12f, riverH + 0.2f));

            // 3 river barrier segments preventing units from crossing river off-bridge
            float leftEdge = -totalW * 0.5f;
            float leftBridgeMin = leftBridgeCenterX - bridgeW * 0.5f;
            float leftBridgeMax = leftBridgeCenterX + bridgeW * 0.5f;
            float rightBridgeMin = rightBridgeCenterX - bridgeW * 0.5f;
            float rightBridgeMax = rightBridgeCenterX + bridgeW * 0.5f;
            float rightEdge = totalW * 0.5f;

            CreateRiverBarrier(nav, "RiverBarrier_Left", leftEdge, leftBridgeMin, riverZ, riverH);
            CreateRiverBarrier(nav, "RiverBarrier_Center", leftBridgeMax, rightBridgeMin, riverZ, riverH);
            CreateRiverBarrier(nav, "RiverBarrier_Right", rightBridgeMax, rightEdge, riverZ, riverH);
        }

        private void CreateRiverBarrier(Transform parent, string barrierName, float minX, float maxX, float z, float depth)
        {
            float width = maxX - minX;
            if (width <= 0.01f) return;
            float centerX = (minX + maxX) * 0.5f;
            ConfigureNavBox(GetOrCreateChild(barrierName, parent), new Vector3(centerX, 0.9f, z), new Vector3(width, 2f, depth), true, 1);
        }

        private void ConfigureWalkableBridge(Transform target, Vector3 localPos, Vector3 localScale)
        {
            ConfigurePrimitiveBox(target, localPos, localScale, bridgeMaterial);
            GetOrAddComponent<BoxCollider>(target.gameObject);
            SetNavigationStatic(target.gameObject, true, 0);
        }

        private static void ConfigureNavBox(Transform target, Vector3 localPos, Vector3 size, bool navStatic, int navArea)
        {
            target.localPosition = localPos;
            target.localRotation = Quaternion.identity;
            target.localScale = Vector3.one;
            BoxCollider col = GetOrAddComponent<BoxCollider>(target.gameObject);
            col.center = Vector3.zero;
            col.size = size;
            col.isTrigger = false;
            SetNavigationStatic(target.gameObject, navStatic, navArea);
        }

        private static void SetNavigationStatic(GameObject go, bool isStatic, int area)
        {
#if UNITY_EDITOR
#pragma warning disable CS0618
            var flags = UnityEditor.GameObjectUtility.GetStaticEditorFlags(go);
            if (isStatic)
                flags |= UnityEditor.StaticEditorFlags.NavigationStatic;
            else
                flags &= ~UnityEditor.StaticEditorFlags.NavigationStatic;

            UnityEditor.GameObjectUtility.SetStaticEditorFlags(go, flags);
            if (isStatic)
            {
                UnityEditor.GameObjectUtility.SetNavMeshArea(go, area);
            }
#pragma warning restore CS0618
#endif
        }

        private void CreateTowerMarker(Transform parent, string objectName, Vector2 gridCenter, float sizeXZ, float height, Material mat)
        {
            Transform t = GetOrCreateChild(objectName, parent);
            float worldX = (gridCenter.x - _grid.Width * 0.5f + 0.5f) * _grid.TileSize;
            float worldZ = (gridCenter.y - _grid.Height * 0.5f + 0.5f) * _grid.TileSize;
            Vector3 localPos = new Vector3(worldX, grassHeight + height * 0.5f, worldZ);
            Vector3 scale = new Vector3(sizeXZ * _grid.TileSize, height, sizeXZ * _grid.TileSize);
            ConfigurePrimitiveBox(t, localPos, scale, mat);
        }

        private static void ConfigurePrimitiveBox(Transform target, Vector3 localPos, Vector3 localScale, Material mat)
        {
            MeshFilter mf = target.GetComponent<MeshFilter>();
            if (mf == null)
            {
                GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Mesh cubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                DestroySafe(temp);

                mf = target.gameObject.AddComponent<MeshFilter>();
                mf.sharedMesh = cubeMesh;
            }

            MeshRenderer mr = GetOrAddComponent<MeshRenderer>(target.gameObject);
            mr.sharedMaterial = mat;

            target.localPosition = localPos;
            target.localRotation = Quaternion.identity;
            target.localScale = localScale;
        }

        private Transform GetOrCreateChild(string childName, Transform parentOverride = null)
        {
            Transform parent = parentOverride != null ? parentOverride : transform;
            Transform existing = parent.Find(childName);
            if (existing != null) return existing;

            GameObject go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static T GetOrAddComponent<T>(GameObject go) where T : Component
        {
            T comp = go.GetComponent<T>();
            return comp != null ? comp : go.AddComponent<T>();
        }

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private static void AddTileBox(
            List<Vector3> verts,
            List<Vector3> normals,
            List<Vector2> uvs,
            List<int> tris,
            Vector3 center,
            float halfExtent,
            float topY,
            float bottomY,
            bool addSides)
        {
            // Top face
            AddQuad(
                verts, normals, uvs, tris,
                new Vector3(center.x - halfExtent, topY, center.z - halfExtent),
                new Vector3(center.x - halfExtent, topY, center.z + halfExtent),
                new Vector3(center.x + halfExtent, topY, center.z + halfExtent),
                new Vector3(center.x + halfExtent, topY, center.z - halfExtent),
                Vector3.up
            );

            if (!addSides) return;

            // Front (-Z)
            AddQuad(
                verts, normals, uvs, tris,
                new Vector3(center.x - halfExtent, bottomY, center.z - halfExtent),
                new Vector3(center.x - halfExtent, topY, center.z - halfExtent),
                new Vector3(center.x + halfExtent, topY, center.z - halfExtent),
                new Vector3(center.x + halfExtent, bottomY, center.z - halfExtent),
                Vector3.back
            );

            // Back (+Z)
            AddQuad(
                verts, normals, uvs, tris,
                new Vector3(center.x + halfExtent, bottomY, center.z + halfExtent),
                new Vector3(center.x + halfExtent, topY, center.z + halfExtent),
                new Vector3(center.x - halfExtent, topY, center.z + halfExtent),
                new Vector3(center.x - halfExtent, bottomY, center.z + halfExtent),
                Vector3.forward
            );

            // Left (-X)
            AddQuad(
                verts, normals, uvs, tris,
                new Vector3(center.x - halfExtent, bottomY, center.z + halfExtent),
                new Vector3(center.x - halfExtent, topY, center.z + halfExtent),
                new Vector3(center.x - halfExtent, topY, center.z - halfExtent),
                new Vector3(center.x - halfExtent, bottomY, center.z - halfExtent),
                Vector3.left
            );

            // Right (+X)
            AddQuad(
                verts, normals, uvs, tris,
                new Vector3(center.x + halfExtent, bottomY, center.z - halfExtent),
                new Vector3(center.x + halfExtent, topY, center.z - halfExtent),
                new Vector3(center.x + halfExtent, topY, center.z + halfExtent),
                new Vector3(center.x + halfExtent, bottomY, center.z + halfExtent),
                Vector3.right
            );
        }

        private static void AddQuad(
            List<Vector3> verts,
            List<Vector3> normals,
            List<Vector2> uvs,
            List<int> tris,
            Vector3 v0,
            Vector3 v1,
            Vector3 v2,
            Vector3 v3,
            Vector3 normal)
        {
            int startIndex = verts.Count;
            verts.Add(v0);
            verts.Add(v1);
            verts.Add(v2);
            verts.Add(v3);

            normals.Add(normal);
            normals.Add(normal);
            normals.Add(normal);
            normals.Add(normal);

            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(0f, 1f));
            uvs.Add(new Vector2(1f, 1f));
            uvs.Add(new Vector2(1f, 0f));

            tris.Add(startIndex);
            tris.Add(startIndex + 1);
            tris.Add(startIndex + 2);
            tris.Add(startIndex);
            tris.Add(startIndex + 2);
            tris.Add(startIndex + 3);
        }
    }
}
