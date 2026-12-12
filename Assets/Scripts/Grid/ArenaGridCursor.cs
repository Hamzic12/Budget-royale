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

        private Renderer _cursorRenderer;
        private Material _runtimeMaterial;
        private Vector2Int? _hoveredCoords;

        public Vector2Int? HoveredCoords => _hoveredCoords;

        private void Awake()
        {
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (targetCamera == null) targetCamera = Camera.main;
            if (deckManager == null) deckManager = FindAnyObjectByType<CardDeckManager>();

            CreateCursorQuad();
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

                    Vector3 worldCenter = arenaGrid.GridToWorld(coords, 0.1f);
                    _cursorRenderer.transform.position = worldCenter;
                    _cursorRenderer.transform.localScale = new Vector3(arenaGrid.TileSize * 0.96f, 0.04f, arenaGrid.TileSize * 0.96f);

                    bool valid;
                    if (deckManager != null && deckManager.HasSelection)
                    {
                        UnitStats card = deckManager.SelectedCard;
                        if (card.canDeployAnywhere)
                            valid = true;
                        else if (card.category == CardCategory.Spell)
                            valid = arenaGrid.CanCastOwnSideSpell(coords, activeTeam);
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
                    return;
                }
            }

            _hoveredCoords = null;
            _cursorRenderer.enabled = false;
        }

        private void CreateCursorQuad()
        {
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "CursorTileHighlight";
            visual.transform.SetParent(transform, false);
            Destroy(visual.GetComponent<Collider>());

            _cursorRenderer = visual.GetComponent<Renderer>();
            Shader shader = Shader.Find("Standard");
            _runtimeMaterial = new Material(shader);
            // Configure transparent mode on Standard shader
            _runtimeMaterial.SetFloat("_Mode", 3f);
            _runtimeMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _runtimeMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _runtimeMaterial.SetInt("_ZWrite", 0);
            _runtimeMaterial.DisableKeyword("_ALPHATEST_ON");
            _runtimeMaterial.EnableKeyword("_ALPHABLEND_ON");
            _runtimeMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            _runtimeMaterial.renderQueue = 3000;
            _runtimeMaterial.color = validColor;

            _cursorRenderer.sharedMaterial = _runtimeMaterial;
            _cursorRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _cursorRenderer.enabled = false;
        }

        private void OnDestroy()
        {
            if (_runtimeMaterial != null)
            {
                Destroy(_runtimeMaterial);
            }
        }
    }
}
