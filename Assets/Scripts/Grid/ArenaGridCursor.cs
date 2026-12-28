using System.Collections.Generic;
using ClashRoyale.Player;
using GInput = ClashRoyale.InputSystem.GameInput;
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

        private PossessionController _possessionController;
        private Renderer _cursorRenderer;
        private Material _runtimeMaterial;
        private Renderer _spellRadiusRenderer;
        private Material _spellRadiusMaterial;
        private Renderer _spellRimRenderer;
        private Material _spellRimMaterial;
        private Renderer _logPreviewRenderer;
        private Material _logPreviewMaterial;
        private GameObject _logGhost;
        private readonly List<Material> _logGhostMaterials = new List<Material>();
        private readonly List<Color> _logGhostBaseColors = new List<Color>();
        private Renderer _forbiddenRenderer;
        private Material _forbiddenMaterial;
        private Mesh _forbiddenMesh;
        private UnitStats _overlayCard;
        private int _overlayFootprint;
        private bool _overlayLeftPocketUnlocked;
        private bool _overlayRightPocketUnlocked;
        private int _overlayOccupancyHash;
        private bool _overlayBuilt;
        private GameObject _ghostRoot;
        private UnitStats _ghostCard;
        private readonly List<Material> _ghostMaterials = new List<Material>();
        private readonly List<Color> _ghostColors = new List<Color>();
        private Vector2Int? _hoveredCoords;

        public Vector2Int? HoveredCoords => _hoveredCoords;

        private void Awake()
        {
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (_possessionController == null) _possessionController = FindAnyObjectByType<PossessionController>();
            if (targetCamera == null) targetCamera = Camera.main;
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();

            CreateCursorQuad();
            CreateSpellRadiusDisc();
            CreateLogPreview();
            CreateForbiddenDeploymentOverlay();
        }

        private void Update()
        {
            // In first person there is no tile placement: hide the hover tile, the
            // forbidden-deployment overlay and all placement previews entirely.
            if (_possessionController != null && _possessionController.IsPossessing)
            {
                if (_cursorRenderer != null) _cursorRenderer.enabled = false;
                if (_forbiddenRenderer != null) _forbiddenRenderer.enabled = false;
                HideSpellPreview();
                HidePlacementGhost();
                _hoveredCoords = null;
                return;
            }

            UpdateForbiddenDeploymentOverlay();

            if (arenaGrid == null || targetCamera == null || _cursorRenderer == null) return;

            Ray ray = targetCamera.ScreenPointToRay(GInput.MousePosition);
            Plane arenaPlane = new Plane(arenaGrid.transform.up, arenaGrid.transform.position + Vector3.up * 0.05f);

            if (arenaPlane.Raycast(ray, out float distance))
            {
                Vector3 hitPoint = ray.GetPoint(distance);
                if (arenaGrid.TryWorldToGrid(hitPoint, out Vector2Int coords))
                {
                    UnitStats hoveredCard = (deckManager != null && deckManager.HasSelection) ? deckManager.SelectedCard : null;
                    int footprint = (hoveredCard != null && hoveredCard.category == CardCategory.Building)
                        ? Mathf.Max(1, hoveredCard.footprintTiles)
                        : 1;

                    // Clash Royale style deployment preview: troops/buildings can only hover
                    // on deployable tiles. Outside the zone the ghost clamps to the nearest
                    // deployable tile, sliding along the boundary with the mouse's X axis -
                    // and into an unlocked pocket when one is open on that lane. The Log
                    // (line spell) follows the same troop rules; other spells hover free
                    // and only turn invalid outside the caster's own half.
                    Vector2Int deployCoords = coords;
                    if (hoveredCard != null && !hoveredCard.canDeployAnywhere &&
                        (hoveredCard.category != CardCategory.Spell || hoveredCard.isLineKnockbackSpell))
                    {
                        deployCoords = arenaGrid.ClampToDeployableCoords(coords, activeTeam, footprint);
                    }
                    _hoveredCoords = deployCoords;
                    _cursorRenderer.enabled = true;

                    Vector3 worldCenter = footprint > 1
                        ? arenaGrid.GetFootprintCenter(deployCoords, footprint, 0.1f)
                        : arenaGrid.GridToWorld(deployCoords, 0.1f);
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
                            valid = hoveredCard.isLineKnockbackSpell
                                ? arenaGrid.CanDeployAt(deployCoords, activeTeam)
                                : arenaGrid.CanCastOwnSideSpell(coords, activeTeam);
                        else if (hoveredCard.category == CardCategory.Building)
                            valid = arenaGrid.CanDeployFootprint(deployCoords, activeTeam, hoveredCard.footprintTiles);
                        else
                            valid = arenaGrid.CanDeployAt(deployCoords, activeTeam);
                    }
                    else
                    {
                        valid = arenaGrid.CanDeployAt(coords, activeTeam);
                    }
                    if (_runtimeMaterial != null)
                    {
                        _runtimeMaterial.color = valid ? validColor : invalidColor;
                    }

                    UpdateSpellPreview(hoveredCard != null && hoveredCard.isLineKnockbackSpell ? deployCoords : coords, valid);
                    UpdatePlacementGhost(hoveredCard, worldCenter, valid);
                    return;
                }
            }

            _hoveredCoords = null;
            _cursorRenderer.enabled = false;
            HideSpellPreview();
            HidePlacementGhost();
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
                _spellRadiusRenderer.enabled = false;
                if (_spellRimRenderer != null) _spellRimRenderer.enabled = false;

                // Ghost log at the clamped cast origin, on top of the white path preview.
                // No red tint: the Log preview stays white whether the spot is valid or not.
                if (_logGhost != null && _logGhostMaterials.Count > 0)
                {
                    _logGhost.transform.position = arenaGrid.GridToWorld(coords, 0.45f);
                    _logGhost.SetActive(true);
                    for (int i = 0; i < _logGhostMaterials.Count; i++)
                        _logGhostMaterials[i].color = _logGhostBaseColors[i];
                }

                float dirZ = activeTeam == TeamSide.Player ? 1f : -1f;
                center += Vector3.forward * (dirZ * depth * 0.5f);

                // Flat rectangle showing the roll path (how far the Log travels).
                if (_logPreviewRenderer != null)
                {
                    _logPreviewRenderer.enabled = true;
                    _logPreviewRenderer.transform.position = center;
                    _logPreviewRenderer.transform.localScale = new Vector3(width, 0.02f, depth);
                    if (_logPreviewMaterial != null)
                    {
                        // White at the original preview opacity, valid or invalid.
                        _logPreviewMaterial.color = new Color(1f, 1f, 1f, spellRadiusValidColor.a);
                    }
                }
                return;
            }

            if (_logPreviewRenderer != null) _logPreviewRenderer.enabled = false;
            if (_logGhost != null) _logGhost.SetActive(false);

            _spellRadiusRenderer.enabled = true;
            _spellRadiusRenderer.transform.position = center;
            _spellRadiusRenderer.transform.localScale = new Vector3(width, 0.02f, depth);

            // Tint by validity: valid = white fill/rim; invalid = red-tinted (same alphas).
            Color fillColor = valid ? new Color(1f, 1f, 1f, 0.07f) : new Color(1f, 0.35f, 0.3f, 0.10f);
            Color rimColor = valid ? new Color(1f, 1f, 1f, 0.75f) : new Color(1f, 0.35f, 0.3f, 0.85f);
            if (_spellRadiusMaterial != null)
            {
                _spellRadiusMaterial.color = fillColor;
                _spellRadiusMaterial.SetColor("_EmissionColor", fillColor);
            }
            if (_spellRimMaterial != null)
            {
                _spellRimMaterial.color = rimColor;
                _spellRimMaterial.SetColor("_EmissionColor", rimColor);
            }
            if (_spellRimRenderer != null) _spellRimRenderer.enabled = true;
        }

        private void UpdateForbiddenDeploymentOverlay()
        {
            UnitStats card = (deckManager != null && deckManager.HasSelection) ? deckManager.SelectedCard : null;
            // The Log does not use the red forbidden overlay: its cast-origin ghost,
            // white path preview and valid/invalid tint convey placement instead.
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
            int occupancyHash = ComputeOccupancyHash();

            if (_overlayBuilt
                && _overlayCard == card
                && _overlayFootprint == footprint
                && _overlayLeftPocketUnlocked == leftPocketUnlocked
                && _overlayRightPocketUnlocked == rightPocketUnlocked
                && _overlayOccupancyHash == occupancyHash)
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
            // Red runs from the viewer's side of the river all the way into enemy territory
            // (pocket tiles that are deployable stay clear). The river strip itself is
            // painted red too while the lane's pocket is still locked - it reads as part
            // of the forbidden zone across the river. Once that lane's pocket unlocks
            // (enemy Princess destroyed), the strip tint disappears, but deployment
            // there stays blocked (CanDeployAt: river is never buildable).
            int yMin = activeTeam == TeamSide.Player ? arenaGrid.RiverStartRow : 0;
            int yMaxExclusive = activeTeam == TeamSide.Player ? arenaGrid.Height : arenaGrid.RiverEndRow + 1;

            // A tile stays clear when ANY valid placement covers it (union of all valid
            // footprints), not only when a footprint anchored exactly on that tile fits.
            // The allowance therefore looks identical for 1x1 troops and 3x3 buildings
            // (the whole footprint must still lie inside the allowed area - the ghost
            // clamp + CanDeployFootprint enforce that), while edge origins of a 3x3 that
            // would spill out of the pocket no longer paint pocket tiles red.
            var covered = new bool[arenaGrid.Width, arenaGrid.Height];
            // Origin loop starts a footprint BELOW the painted band so straddle origins
            // anchored on the own bank (rows 13-14 for a 3x3) still mark bridge tiles covered.
            int originYMin = card.category == CardCategory.Building
                ? Mathf.Max(0, yMin - (footprint - 1))
                : yMin;
            int originYMaxExclusive = card.category == CardCategory.Building && activeTeam == TeamSide.Player
                ? yMin + 1
                : yMaxExclusive;
            for (int y = originYMin; y < originYMaxExclusive; y++)
            {
                for (int x = 0; x < arenaGrid.Width; x++)
                {
                    Vector2Int origin = new Vector2Int(x, y);
                    bool valid = card.category == CardCategory.Building
                        ? arenaGrid.CanDeployFootprint(origin, activeTeam, footprint)
                        : arenaGrid.CanDeployAt(origin, activeTeam);
                    if (!valid) continue;
                    int fn = card.category == CardCategory.Building ? footprint : 1;
                    for (int dx = 0; dx < fn; dx++)
                    {
                        for (int dy = 0; dy < fn; dy++)
                        {
                            int cx = x + dx, cy = y + dy;
                            if (cx >= 0 && cx < arenaGrid.Width && cy >= 0 && cy < arenaGrid.Height)
                                covered[cx, cy] = true;
                        }
                    }
                }
            }

            for (int y = yMin; y < yMaxExclusive; y++)
            {
                for (int x = 0; x < arenaGrid.Width; x++)
                {
                    Vector2Int coords = new Vector2Int(x, y);
                    ArenaTile tile = arenaGrid.GetTile(coords);
                    if (tile != null && tile.Type == TileType.River)
                    {
                        // River water: red while that lane's pocket is locked, clear once
                        // unlocked (deploy stays blocked either way - tint only).
                        bool laneUnlocked = coords.x < arenaGrid.Width / 2 ? leftPocketUnlocked : rightPocketUnlocked;
                        if (laneUnlocked) continue;
                    }
                    else if (tile != null && tile.Type == TileType.Bridge)
                    {
                        // Bridge: deployable (clear) only on an unlocked lane; red while locked.
                        if (covered[x, y]) continue;
                    }
                    else if (covered[x, y]) continue;

                    Vector3 worldCenter = arenaGrid.GridToWorld(coords, 0.12f);
                    Vector3 localCenter = arenaGrid.transform.InverseTransformPoint(worldCenter);
                    AddForbiddenQuad(vertices, normals, uvs, triangles, localCenter, half);
                }
            }

            // Reuse the mesh (Clear + refill) instead of Destroy/new each rebuild:
            // avoids allocation churn and Destroy() errors if ever called in edit mode.
            if (_forbiddenMesh == null)
            {
                _forbiddenMesh = new Mesh
                {
                    name = "ForbiddenDeploymentOverlayMesh",
                    hideFlags = HideFlags.DontSave
                };
            }
            else
            {
                _forbiddenMesh.Clear();
            }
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
            _overlayOccupancyHash = ComputeOccupancyHash();
            _overlayBuilt = true;
        }

        /// <summary>Cheap fingerprint of tile occupancy so the overlay rebuilds when a
        /// Cannon deploys/dies on a pocket or bridge tile while a card stays selected
        /// (previously the red/clear painting went stale until selection changed).</summary>
        private int ComputeOccupancyHash()
        {
            int hash = 17;
            for (int y = 0; y < arenaGrid.Height; y++)
            {
                for (int x = 0; x < arenaGrid.Width; x++)
                {
                    ArenaTile tile = arenaGrid.GetTile(x, y);
                    if (tile != null && tile.Occupant != null)
                        hash = hash * 31 + (x * 131 + y * 17 + tile.Occupant.GetEntityId().GetHashCode());
                }
            }
            return hash;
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

        private void UpdatePlacementGhost(UnitStats card, Vector3 worldCenter, bool valid)
        {
            if (card == null || card.category == CardCategory.Spell)
            {
                HidePlacementGhost();
                return;
            }

            if (_ghostCard != card) RebuildPlacementGhost(card);
            if (_ghostRoot == null) return;

            _ghostRoot.SetActive(true);

            Vector3 pos = worldCenter;
            pos.y = 0.04f + (card.isFlying ? 1.35f : 0f);
            _ghostRoot.transform.position = pos;
            _ghostRoot.transform.rotation = Quaternion.Euler(0f, activeTeam == TeamSide.Enemy ? 180f : 0f, 0f);

            float alpha = valid ? 0.85f : 0.30f;
            Color invalidTint = new Color(0.95f, 0.20f, 0.20f, 1f);
            for (int i = 0; i < _ghostMaterials.Count; i++)
            {
                Color c = _ghostColors[i];
                if (!valid) c = Color.Lerp(c, invalidTint, 0.5f);
                c.a = alpha;
                _ghostMaterials[i].color = c;
            }
        }

        /// <summary>Flat annulus ring (outer diameter as given, inner = outer * innerRatio)
        /// used as the solid white perimeter of the Cannon range preview.</summary>
        private void AddRangeRing(string ringName, float diameter, float innerRatio, float y, float alpha)
        {
            const int segments = 64;
            float outerR = diameter * 0.5f;
            float innerR = outerR * innerRatio;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                vertices.Add(new Vector3(cos * innerR, 0f, sin * innerR));
                vertices.Add(new Vector3(cos * outerR, 0f, sin * outerR));
                normals.Add(Vector3.up);
                normals.Add(Vector3.up);
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                triangles.Add(b);
                triangles.Add(b + 2);
                triangles.Add(b + 1);
                triangles.Add(b + 1);
                triangles.Add(b + 2);
                triangles.Add(b + 3);
            }
            var mesh = new Mesh { name = ringName + "Mesh" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            GameObject ring = new GameObject(ringName);
            ring.transform.SetParent(_ghostRoot.transform, false);
            ring.transform.localPosition = new Vector3(0f, y, 0f);
            ring.AddComponent<MeshFilter>().sharedMesh = mesh;
            Renderer rend = ring.AddComponent<MeshRenderer>();
            // Unlit-bright white rim: emission keeps it pure white under any arena
            // lighting. Alpha < 1 uses normal transparent blending (lightly translucent,
            // still far more opaque than the barely-visible fill inside).
            Material rimMat = CreateTransparentMaterial(new Color(1f, 1f, 1f, alpha), 3100);
            rimMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            rimMat.SetFloat("_Glossiness", 0f);
            rimMat.SetColor("_SpecColor", Color.black);
            rimMat.EnableKeyword("_EMISSION");
            rimMat.SetColor("_EmissionColor", Color.white);
            if (alpha >= 0.999f)
            {
                rimMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                rimMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                rimMat.SetInt("_ZWrite", 1);
                rimMat.DisableKeyword("_ALPHABLEND_ON");
            }
            rend.sharedMaterial = rimMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Filled cone/disc fan (radius as given) used as the very translucent
        /// white fill between the Cannon and its range ring. Drawn with emission so it
        /// stays pure white under any arena lighting; alpha keeps it barely visible.</summary>
        private void AddRangeFill(string fillName, float diameter, float y, float alpha)
        {
            const int segments = 64;
            float radius = diameter * 0.5f;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            vertices.Add(Vector3.zero);
            normals.Add(Vector3.up);
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                vertices.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
                normals.Add(Vector3.up);
            }
            for (int i = 1; i <= segments; i++)
            {
                triangles.Add(0);
                triangles.Add(i + 1);
                triangles.Add(i);
            }
            var mesh = new Mesh { name = fillName + "Mesh" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            GameObject fill = new GameObject(fillName);
            fill.transform.SetParent(_ghostRoot.transform, false);
            fill.transform.localPosition = new Vector3(0f, y, 0f);
            fill.AddComponent<MeshFilter>().sharedMesh = mesh;
            Renderer rend = fill.AddComponent<MeshRenderer>();
            Material fillMat = CreateTransparentMaterial(new Color(1f, 1f, 1f, alpha), 3090);
            fillMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            fillMat.SetFloat("_Glossiness", 0f);
            fillMat.SetColor("_SpecColor", Color.black);
            fillMat.EnableKeyword("_EMISSION");
            fillMat.SetColor("_EmissionColor", Color.white);
            rend.sharedMaterial = fillMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private void RebuildPlacementGhost(UnitStats card)
        {
            _ghostCard = card;
            ClearGhostMaterials();

            if (_ghostRoot != null) Destroy(_ghostRoot);

            _ghostRoot = new GameObject("PlacementGhost");
            _ghostRoot.transform.SetParent(transform, false);
            _ghostRoot.transform.localScale = Vector3.one * card.visualScale;

            if (card.category == CardCategory.Building)
            {
                float footprintWorld = Mathf.Max(1, card.footprintTiles) * arenaGrid.TileSize;
                BuildingVisuals.BuildCannon(_ghostRoot.transform, footprintWorld, activeTeam, out _, out _);
            }
            else
            {
                if (card.unitName == "Goblin Gang" && card.secondarySpawnUnit != null && card.secondarySpawnCount > 0)
                {
                    // Whole gang in hover: 3 stab goblins front row, 3 spear goblins behind.
                    float invGang = 1f / Mathf.Max(0.01f, card.visualScale);
                    for (int i = 0; i < card.spawnCount; i++)
                    {
                        GameObject sub = new GameObject($"GhostTroopFront{i}");
                        sub.transform.SetParent(_ghostRoot.transform, false);
                        sub.transform.localPosition = UnitSpawner.GetGoblinGangOffset(i, true, activeTeam) * invGang;
                        TroopVisuals.Build(card, activeTeam, sub.transform);
                    }
                    float invSpear = 1f / Mathf.Max(0.01f, card.visualScale);
                    for (int i = 0; i < card.secondarySpawnCount; i++)
                    {
                        GameObject sub = new GameObject($"GhostTroopBack{i}");
                        sub.transform.SetParent(_ghostRoot.transform, false);
                        sub.transform.localScale = Vector3.one * (card.secondarySpawnUnit.visualScale / Mathf.Max(0.01f, card.visualScale));
                        sub.transform.localPosition = UnitSpawner.GetGoblinGangOffset(i, false, activeTeam) * invSpear;
                        TroopVisuals.Build(card.secondarySpawnUnit, activeTeam, sub.transform);
                    }
                }
                else if (card.spawnCount > 1)
                {
                    // Hover shows the whole gang in the same triangle formation used on spawn
                    // (0.55 tile spacing; ghost root is scaled by visualScale, so counter-scale).
                    float inv = 1f / Mathf.Max(0.01f, card.visualScale);
                    for (int i = 0; i < card.spawnCount; i++)
                    {
                        GameObject sub = new GameObject($"GhostTroop{i}");
                        sub.transform.SetParent(_ghostRoot.transform, false);
                        sub.transform.localPosition = UnitSpawner.GetFormationOffset(card, i, card.spawnCount, activeTeam) * inv;
                        TroopVisuals.Build(card, activeTeam, sub.transform);
                    }
                }
                else
                {
                    TroopVisuals.Build(card, activeTeam, _ghostRoot.transform);
                }
            }

            // Mega Knight: preview his spawn/jump smash radius under the ghost so the player
            // sees exactly what the landing will hit. Ghost root is scaled by visualScale, so
            // the disc is counter-scaled to keep the world radius exact.
            if (card.unitName == "Mega Knight" && card.spawnOrJumpDamage > 0f)
            {
                float radius = card.splashRadius > 0f ? card.splashRadius : 1.5f;
                GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "MegaSmashRangePreview";
                disc.transform.SetParent(_ghostRoot.transform, false);
                disc.transform.localPosition = new Vector3(0f, 0.02f, 0f);
                float diameter = radius * 2f / Mathf.Max(0.01f, card.visualScale);
                disc.transform.localScale = new Vector3(diameter, 0.02f, diameter);
                Collider discCollider = disc.GetComponent<Collider>();
                if (discCollider != null) Destroy(discCollider);
                Renderer discRenderer = disc.GetComponent<Renderer>();
                if (discRenderer != null)
                {
                    discRenderer.sharedMaterial = CreateTransparentMaterial(new Color(1f, 0.5f, 0.12f, 0.35f), 3100);
                    discRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            // Cannon: attack-range indicator in the placement preview only, so the deployer
            // can see whether the spot reaches the lanes/enemies. The rim is mostly opaque
            // (lightly translucent, clearly stronger than the fill), while the fill between
            // the cannon and the ring stays barely visible. The fill sits just below the
            // rim (and above tile tops) to avoid z-fighting.
            if (card.category == CardCategory.Building && card.attackRange > 0f)
            {
                const float rimInnerRatio = 0.955f;
                float diameter = card.attackRange * 2f / Mathf.Max(0.01f, card.visualScale);
                AddRangeFill("CannonRangeFill", diameter * (rimInnerRatio + 0.01f), 0.048f, 0.07f);
                AddRangeRing("CannonRangeRim", diameter, rimInnerRatio, 0.06f, 0.75f);
            }

            _ghostRoot.SetActive(false);

            Renderer[] renderers = _ghostRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || renderer.sharedMaterial == null) continue;
                // Range preview discs keep their own white opacity (not the ghost dimming).
                if (renderer.gameObject.name.StartsWith("CannonRange")) continue;

                Material mat = new Material(renderer.sharedMaterial);
                SetupTransparentMaterial(mat);
                mat.renderQueue = 3200;
                Color c = mat.color;
                c.a = 0.35f;
                mat.color = c;

                renderer.sharedMaterial = mat;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                _ghostMaterials.Add(mat);
                _ghostColors.Add(new Color(c.r, c.g, c.b, 1f));
            }
        }

        private void HidePlacementGhost()
        {
            if (_ghostRoot != null) _ghostRoot.SetActive(false);
        }

        private void ClearGhostMaterials()
        {
            for (int i = 0; i < _ghostMaterials.Count; i++)
            {
                if (_ghostMaterials[i] != null) Destroy(_ghostMaterials[i]);
            }
            _ghostMaterials.Clear();
            _ghostColors.Clear();
        }

        private static void SetupTransparentMaterial(Material material)
        {
            if (material.HasProperty("_Mode")) material.SetFloat("_Mode", 3f);
            if (material.HasProperty("_SrcBlend")) material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetInt("_ZWrite", 0);
            material.EnableKeyword("_ALPHABLEND_ON");
            material.DisableKeyword("_ALPHATEST_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        }

        private void HideSpellPreview()
        {
            if (_spellRadiusRenderer != null)
            {
                _spellRadiusRenderer.enabled = false;
            }

            if (_spellRimRenderer != null)
            {
                _spellRimRenderer.enabled = false;
            }

            if (_logPreviewRenderer != null)
            {
                _logPreviewRenderer.enabled = false;
            }

            if (_logGhost != null)
            {
                _logGhost.SetActive(false);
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
            // Idempotent: remove stale preview objects from earlier calls first.
            var staleDisc = new List<Transform>();
            foreach (Transform child in transform.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "SpellRadiusPreview" || child.name == "SpellRadiusRim")
                    staleDisc.Add(child);
            }
            foreach (var s in staleDisc)
            {
                if (s != null) DestroyImmediate(s.gameObject);
            }
            _spellRadiusRenderer = null;
            _spellRimRenderer = null;

            // Filled disc (very translucent, like the Cannon fill) + thin white rim ring
            // on the perimeter (lightly translucent like the Cannon rim, clearly stronger
            // than the fill). Both scale together via the parent transforms in Update.
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            visual.name = "SpellRadiusPreview";
            visual.transform.SetParent(transform, false);
            Destroy(visual.GetComponent<Collider>());

            _spellRadiusRenderer = visual.GetComponent<Renderer>();
            _spellRadiusMaterial = CreateTransparentMaterial(new Color(1f, 1f, 1f, 0.07f), 3090);
            _spellRadiusMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _spellRadiusMaterial.SetFloat("_Glossiness", 0f);
            _spellRadiusMaterial.SetColor("_SpecColor", Color.black);
            _spellRadiusMaterial.EnableKeyword("_EMISSION");
            _spellRadiusMaterial.SetColor("_EmissionColor", Color.white);
            _spellRadiusRenderer.sharedMaterial = _spellRadiusMaterial;
            _spellRadiusRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spellRadiusRenderer.enabled = false;

            // Thin rim: annulus mesh. The Cylinder primitive has radius 0.5 at scale 1,
            // and the disc is scaled by (diameter, ., diameter) in Update - so the rim
            // mesh must use outer radius 0.5 in local space to sit exactly ON the effect
            // boundary (outerR=1 previously made it 2x too large, outside the effect zone).
            const int segments = 64;
            var rimVertices = new System.Collections.Generic.List<Vector3>();
            var rimNormals = new System.Collections.Generic.List<Vector3>();
            var rimTriangles = new System.Collections.Generic.List<int>();
            float outerR = 0.5f, innerR = 0.5f * 0.955f;
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                rimVertices.Add(new Vector3(cos * innerR, 0f, sin * innerR));
                rimVertices.Add(new Vector3(cos * outerR, 0f, sin * outerR));
                rimNormals.Add(Vector3.up);
                rimNormals.Add(Vector3.up);
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                rimTriangles.Add(b); rimTriangles.Add(b + 2); rimTriangles.Add(b + 1);
                rimTriangles.Add(b + 1); rimTriangles.Add(b + 2); rimTriangles.Add(b + 3);
            }
            var rimMesh = new Mesh { name = "SpellRadiusRimMesh" };
            rimMesh.SetVertices(rimVertices);
            rimMesh.SetNormals(rimNormals);
            rimMesh.SetTriangles(rimTriangles, 0);
            rimMesh.RecalculateBounds();

            GameObject rim = new GameObject("SpellRadiusRim");
            rim.transform.SetParent(visual.transform, false);
            rim.transform.localPosition = new Vector3(0f, 0.62f, 0f);
            rim.AddComponent<MeshFilter>().sharedMesh = rimMesh;
            _spellRimRenderer = rim.AddComponent<MeshRenderer>();
            _spellRimMaterial = CreateTransparentMaterial(new Color(1f, 1f, 1f, 0.75f), 3100);
            _spellRimMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            _spellRimMaterial.SetFloat("_Glossiness", 0f);
            _spellRimMaterial.SetColor("_SpecColor", Color.black);
            _spellRimMaterial.EnableKeyword("_EMISSION");
            _spellRimMaterial.SetColor("_EmissionColor", Color.white);
            _spellRimRenderer.sharedMaterial = _spellRimMaterial;
            _spellRimRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spellRimRenderer.enabled = false;
        }

        private void CreateLogPreview()
        {
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "LogPreviewRectangle";
            visual.transform.SetParent(transform, false);
            Destroy(visual.GetComponent<Collider>());

            _logPreviewRenderer = visual.GetComponent<Renderer>();
            _logPreviewMaterial = CreateTransparentMaterial(spellRadiusValidColor, 3100);
            _logPreviewRenderer.sharedMaterial = _logPreviewMaterial;
            _logPreviewRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _logPreviewRenderer.enabled = false;

            // Ghost log model shown while hovering with the Log selected (troop-style preview).
            _logGhost = new GameObject("LogGhostPreview");
            _logGhost.transform.SetParent(transform, false);
            GameObject logInst = FbxModels.Instantiate("TheLog", _logGhost.transform, activeTeam);
            if (logInst != null)
            {
                logInst.transform.localPosition = Vector3.zero;
                // Same stretched width as the placed Log (its 3.7-tile sweep area).
                Vector3 ls = logInst.transform.localScale;
                logInst.transform.localScale = new Vector3(ls.x * 2.32f, ls.y, ls.z);
                foreach (Renderer r in logInst.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.sharedMaterial == null) continue;
                    Material mat = new Material(r.sharedMaterial);
                    SetupTransparentMaterial(mat);
                    mat.renderQueue = 3200;
                    mat.color = new Color(mat.color.r, mat.color.g, mat.color.b, 0.8f);
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    _logGhostMaterials.Add(mat);
                    _logGhostBaseColors.Add(mat.color);
                }
            }
            _logGhost.SetActive(false);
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
            foreach (Material mat in _logGhostMaterials)
            {
                if (mat != null) Destroy(mat);
            }
            _logGhostMaterials.Clear();
            _logGhostBaseColors.Clear();

            if (_runtimeMaterial != null)
            {
                Destroy(_runtimeMaterial);
            }

            if (_spellRadiusMaterial != null)
            {
                Destroy(_spellRadiusMaterial);
            }

            if (_spellRimMaterial != null)
            {
                Destroy(_spellRimMaterial);
            }

            if (_logPreviewMaterial != null)
            {
                Destroy(_logPreviewMaterial);
            }

            if (_forbiddenMaterial != null)
            {
                Destroy(_forbiddenMaterial);
            }

            if (_forbiddenMesh != null)
            {
                Destroy(_forbiddenMesh);
            }

            ClearGhostMaterials();
        }
    }
}
