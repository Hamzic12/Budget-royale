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
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private CardDeckManager deckManager;
        [SerializeField] private TeamSide activeTeam = TeamSide.Player;
        [SerializeField] private Color validColor = new Color(0.2f, 0.95f, 0.35f, 0.55f);
        [SerializeField] private Color invalidColor = new Color(0.95f, 0.25f, 0.25f, 0.55f);

        [Header("Spell Radius Preview")]
        [SerializeField] private Color spellRadiusValidColor = new Color(0.30f, 0.85f, 1f, 0.22f);
        [SerializeField] private Color spellRadiusInvalidColor = new Color(0.95f, 0.25f, 0.25f, 0.22f);

        private Renderer _cursorRenderer;
        private Material _runtimeMaterial;
        private Renderer _spellRadiusRenderer;
        private Material _spellRadiusMaterial;
        private Vector2Int? _hoveredCoords;

        public Vector2Int? HoveredCoords => _hoveredCoords;

        private void Awake()
        {
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (targetCamera == null) targetCamera = Camera.main;
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();

            CreateCursorQuad();
            CreateSpellRadiusDisc();
        }

        private void Update()
        {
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
                float radius = isBarrel ? 1.3f : Mathf.Max(0.5f, card.spellRadius);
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
        }
    }
}
