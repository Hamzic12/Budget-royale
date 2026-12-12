using System.Collections.Generic;
using ClashRoyale.Player;
using ClashRoyale.Units;
using UnityEngine;

namespace ClashRoyale.Grid
{
    /// <summary>
    /// Play-mode grid hover cursor that snaps to the nearest tile and shows valid/invalid deployment feedback.
    /// </summary>
    public class ArenaGridCursor : MonoBehaviour
    {
        // Slightly larger than the actual Goblin spawn ring so the preview visibly surrounds a Princess Tower.
        public const float BarrelPreviewRadius = 1.8f;

        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private TeamSide activeTeam = TeamSide.Player;
        [SerializeField] private Color validColor = new Color(0.2f, 0.95f, 0.35f, 0.55f);
        [SerializeField] private Color invalidColor = new Color(0.95f, 0.25f, 0.25f, 0.55f);

        [Header("Spell Radius Preview")]
        [SerializeField] private Color spellRadiusValidColor = new Color(0.30f, 0.85f, 1f, 0.30f);
        [SerializeField] private Color spellRadiusInvalidColor = new Color(0.95f, 0.25f, 0.25f, 0.30f);

        [Header("Deployment Lockout Overlay")]
        [SerializeField] private Color forbiddenDeploymentColor = new Color(0.90f, 0f, 0f, 0.88f);

        private Renderer _cursorRenderer;
        private Material _runtimeMaterial;
        private Renderer _spellRadiusRenderer;
        private Material _spellRadiusMaterial;
        private Renderer _forbiddenRenderer;
        private Material _forbiddenMaterial;
        private Mesh _forbiddenMesh;
        private UnitStats _overlayCard;
        private int _overlayFootprint;
        private bool _overlayLeftPocketUnlocked;
        private bool _overlayRightPocketUnlocked;
        private bool _overlayBuilt;
        private Vector2Int? _hoveredCoords;

        public Vector2Int? HoveredCoords => _hoveredCoords;

        private void Awake()
        {
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (targetCamera == null) targetCamera = Camera.main;
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();

            CreateCursorQuad();
            CreateSpellRadiusDisc();
            CreateForbiddenDeploymentOverlay();
        }

        private void Update()
        {
            UpdateForbiddenDeploymentOverlay();

            if (arenaGrid == null || targetCamera == null || _cursorRenderer == null) return;

            Ray ray = targetCamera.ScreenPointToRay(Input.mousePosition);
            Plane arenaPlane = new Plane(arenaGrid.transform.up, arenaGrid.transform.position + Vector3.up * 0.05f);

            if (arenaPlane.Raycast(ray, out float distance))
            {
                Vector3 hitPoint = ray.GetPoint(distance);
                if (arenaGrid.TryWorldToGrid(hitPoint, out Vector2Int coords))
                {
                    _hoveredCoords = coords;
                    _cursorRenderer.enabled = true;

                    UnitStats hoveredCard = (deckManager != null && deckManager.HasSelection) ? deckManager.SelectedCard : null;
                    int footprint = (hoveredCard != null && hoveredCard.category == CardCategory.Building)
                        ? Mathf.Max(1, hoveredCard.footprintTiles)
                        : 1;

                    Vector3 worldCenter = footprint > 1
                        ? arenaGrid.GetFootprintCenter(coords, footprint, 0.1f)
                        : arenaGrid.GridToWorld(coords, 0.1f);
                    _cursorRenderer.transform.position = worldCenter;

                    float footprintSize = arenaGrid.TileSize * footprint;
                    float gap = arenaGrid.TileSize * 0.04f;
                    _cursorRenderer.transform.localScale = new Vector3(footprintSize - gap, 0.04f, footprintSize - gap);

                    bool valid;
                    if (hoveredCard != null)
                    {
                        if (hoveredCard.canDeployAnywhere)
                            valid = true;
                        else if (hoveredCard.category == CardCategory.Spell)
                            valid = arenaGrid.CanCastOwnSideSpell(coords, activeTeam);
                        else if (hoveredCard.category == CardCategory.Building)
                            valid = arenaGrid.CanDeployFootprint(coords, activeTeam, hoveredCard.footprintTiles);
                        else
                            valid = arenaGrid.CanDeployAt(coords, activeTeam);
                    }
                    else
                    {
                        valid = arenaGrid.CanDeployAt(coords, activeTeam);
                    }
                    if (_runtimeMaterial != null)
                    {
                        _runtimeMaterial.color = valid ? validColor : invalidColor;
                    }

                    UpdateSpellPreview(coords, valid);
                    return;
                }
            }

            _hoveredCoords = null;
            _cursorRenderer.enabled = false;
            HideSpellPreview();
        }

        private void UpdateSpellPreview(Vector2Int coords, bool valid)
        {
            UnitStats card = (deckManager != null && deckManager.HasSelection) ? deckManager.SelectedCard : null;
            if (card == null || card.category != CardCategory.Spell || _spellRadiusRenderer == null)
            {
                HideSpellPreview();
                return;
            }

            bool isLog = card.isLineKnockbackSpell;
            bool isBarrel = card.secondarySpawnUnit != null && card.secondarySpawnCount > 0;
            float width;
            float depth;

            if (isLog)
            {
                // Matches the sweep box in SpellEffect (half width 1.85) along the roll direction.
                width = 3.7f;
                depth = Mathf.Max(1f, card.lineLength);
            }
            else
            {
                float radius = isBarrel ? BarrelPreviewRadius : Mathf.Max(0.5f, card.spellRadius);
                width = radius * 2f;
                depth = radius * 2f;
            }

            Vector3 center = arenaGrid.GridToWorld(coords, 0.16f);
            if (isLog)
            {
                float dirZ = activeTeam == TeamSide.Player ? 1f : -1f;
                center += Vector3.forward * (dirZ * depth * 0.5f);
            }

            _spellRadiusRenderer.enabled = true;
            _spellRadiusRenderer.transform.position = center;
            _spellRadiusRenderer.transform.localScale = new Vector3(width, 0.02f, depth);

            if (_spellRadiusMaterial != null)
            {
                _spellRadiusMaterial.color = valid ? spellRadiusValidColor : spellRadiusInvalidColor;
            }
        }

        private void UpdateForbiddenDeploymentOverlay()
        {
            UnitStats card = (deckManager != null && deckManager.HasSelection) ? deckManager.SelectedCard : null;
            bool shouldShow = card != null
                && arenaGrid != null
                && !card.canDeployAnywhere
                && card.category != CardCategory.Spell;

            if (!shouldShow || _forbiddenRenderer == null)
            {
                if (_forbiddenRenderer != null) _forbiddenRenderer.enabled = false;
                _overlayBuilt = false;
                _overlayCard = null;
                return;
            }

            int footprint = card.category == CardCategory.Building
                ? Mathf.Max(1, card.footprintTiles)
                : 1;
            bool leftPocketUnlocked = arenaGrid.IsPocketUnlocked(activeTeam, LaneSide.Left);
            bool rightPocketUnlocked = arenaGrid.IsPocketUnlocked(activeTeam, LaneSide.Right);

            if (_overlayBuilt
                && _overlayCard == card
                && _overlayFootprint == footprint
                && _overlayLeftPocketUnlocked == leftPocketUnlocked
                && _overlayRightPocketUnlocked == rightPocketUnlocked)
            {
                _forbiddenRenderer.enabled = _forbiddenMesh != null && _forbiddenMesh.vertexCount > 0;
                return;
            }

            RebuildForbiddenDeploymentOverlay(card, footprint, leftPocketUnlocked, rightPocketUnlocked);
        }

        private void RebuildForbiddenDeploymentOverlay(UnitStats card, int footprint, bool leftPocketUnlocked, bool rightPocketUnlocked)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            float half = arenaGrid.TileSize * 0.48f;
            for (int y = arenaGrid.RiverEndRow + 1; y < arenaGrid.Height; y++)
            {
                for (int x = 0; x < arenaGrid.Width; x++)
                {
                    Vector2Int coords = new Vector2Int(x, y);
                    bool valid = card.category == CardCategory.Building
                        ? arenaGrid.CanDeployFootprint(coords, activeTeam, footprint)
                        : arenaGrid.CanDeployAt(coords, activeTeam);
                    if (valid) continue;

                    Vector3 worldCenter = arenaGrid.GridToWorld(coords, 0.12f);
                    Vector3 localCenter = arenaGrid.transform.InverseTransformPoint(worldCenter);
                    AddForbiddenQuad(vertices, normals, uvs, triangles, localCenter, half);
                }
            }

            if (_forbiddenMesh != null) Destroy(_forbiddenMesh);
            _forbiddenMesh = new Mesh
            {
                name = "ForbiddenDeploymentOverlayMesh",
                hideFlags = HideFlags.DontSave
            };
            _forbiddenMesh.SetVertices(vertices);
            _forbiddenMesh.SetNormals(normals);
            _forbiddenMesh.SetUVs(0, uvs);
            _forbiddenMesh.SetTriangles(triangles, 0);
            _forbiddenMesh.RecalculateBounds();

            MeshFilter filter = _forbiddenRenderer.GetComponent<MeshFilter>();
            if (filter == null) filter = _forbiddenRenderer.gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh = _forbiddenMesh;

            _forbiddenRenderer.enabled = triangles.Count > 0;

            _overlayCard = card;
            _overlayFootprint = footprint;
            _overlayLeftPocketUnlocked = leftPocketUnlocked;
            _overlayRightPocketUnlocked = rightPocketUnlocked;
            _overlayBuilt = true;
        }

        private static void AddForbiddenQuad(
            List<Vector3> vertices,
            List<Vector3> normals,
            List<Vector2> uvs,
            List<int> triangles,
            Vector3 center,
            float half)
        {
            int start = vertices.Count;
            vertices.Add(center + new Vector3(-half, 0f, -half));
            vertices.Add(center + new Vector3(half, 0f, -half));
            vertices.Add(center + new Vector3(half, 0f, half));
            vertices.Add(center + new Vector3(-half, 0f, half));

            for (int i = 0; i < 4; i++)
            {
                normals.Add(Vector3.up);
                uvs.Add(Vector2.zero);
            }

            triangles.Add(start);
            triangles.Add(start + 2);
            triangles.Add(start + 1);
            triangles.Add(start);
            triangles.Add(start + 3);
            triangles.Add(start + 2);
        }

        private void HideSpellPreview()
        {
            if (_spellRadiusRenderer != null)
            {
                _spellRadiusRenderer.enabled = false;
            }
        }

        private void CreateCursorQuad()
        {
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "CursorTileHighlight";
            visual.transform.SetParent(transform, false);
            Destroy(visual.GetComponent<Collider>());

            _cursorRenderer = visual.GetComponent<Renderer>();
            _runtimeMaterial = CreateTransparentMaterial(validColor, 3000);
            _cursorRenderer.sharedMaterial = _runtimeMaterial;
            _cursorRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _cursorRenderer.enabled = false;
        }

        private void CreateSpellRadiusDisc()
        {
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            visual.name = "SpellRadiusPreview";
            visual.transform.SetParent(transform, false);
            Destroy(visual.GetComponent<Collider>());

            _spellRadiusRenderer = visual.GetComponent<Renderer>();
            _spellRadiusMaterial = CreateTransparentMaterial(spellRadiusValidColor, 3100);
            _spellRadiusRenderer.sharedMaterial = _spellRadiusMaterial;
            _spellRadiusRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spellRadiusRenderer.enabled = false;
        }

        private void CreateForbiddenDeploymentOverlay()
        {
            if (arenaGrid == null) return;

            GameObject visual = new GameObject("ForbiddenDeploymentOverlay");
            visual.transform.SetParent(arenaGrid.transform, false);
            visual.AddComponent<MeshFilter>();

            _forbiddenRenderer = visual.AddComponent<MeshRenderer>();
            _forbiddenMaterial = CreateTransparentMaterial(forbiddenDeploymentColor, 2900);
            _forbiddenMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _forbiddenMaterial.SetFloat("_Glossiness", 0f);
            _forbiddenMaterial.SetColor("_SpecColor", Color.black);
            _forbiddenRenderer.sharedMaterial = _forbiddenMaterial;
            _forbiddenRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _forbiddenRenderer.enabled = false;
        }

        private static Material CreateTransparentMaterial(Color color, int renderQueue)
        {
            Material material = new Material(Shader.Find("Standard"));
            material.SetFloat("_Mode", 3f);
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.DisableKeyword("_ALPHATEST_ON");
            material.EnableKeyword("_ALPHABLEND_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.renderQueue = renderQueue;
            material.color = color;
            return material;
        }

        private void OnDestroy()
        {
            if (_runtimeMaterial != null)
            {
                Destroy(_runtimeMaterial);
            }

            if (_spellRadiusMaterial != null)
            {
                Destroy(_spellRadiusMaterial);
            }

            if (_forbiddenMaterial != null)
            {
                Destroy(_forbiddenMaterial);
            }

            if (_forbiddenMesh != null)
            {
                Destroy(_forbiddenMesh);
            }
        }
    }
}
