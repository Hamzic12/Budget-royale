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

        private const string TilesMeshName = "ArenaTiles_Visual";
        private const string GroutName = "ArenaGrout_Base";
        private const string BordersName = "ArenaBorders";
        private const string TowersName = "ArenaTowerBases";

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
            float wallThickness = 0.8f * _grid.TileSize;
            float wallHeight = 0.7f;

            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderLeft", borders),
                new Vector3(-(totalW * 0.5f + wallThickness * 0.5f), wallHeight * 0.25f, 0f),
                new Vector3(wallThickness, wallHeight, totalH + wallThickness * 2f),
                borderMaterial
            );

            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderRight", borders),
                new Vector3(totalW * 0.5f + wallThickness * 0.5f, wallHeight * 0.25f, 0f),
                new Vector3(wallThickness, wallHeight, totalH + wallThickness * 2f),
                borderMaterial
            );

            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderBottom", borders),
                new Vector3(0f, wallHeight * 0.25f, -(totalH * 0.5f + wallThickness * 0.5f)),
                new Vector3(totalW, wallHeight, wallThickness),
                borderMaterial
            );

            ConfigurePrimitiveBox(
                GetOrCreateChild("BorderTop", borders),
                new Vector3(0f, wallHeight * 0.25f, totalH * 0.5f + wallThickness * 0.5f),
                new Vector3(totalW, wallHeight, wallThickness),
                borderMaterial
            );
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
