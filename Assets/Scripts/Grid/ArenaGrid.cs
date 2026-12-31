using System;
using System.Collections.Generic;
using UnityEngine;

namespace ClashRoyale.Grid
{
    /// <summary>
    /// Core 18x32 Clash Royale grid model handling layout, coordinate conversion, and deployment rules.
    /// </summary>
    [ExecuteAlways]
    public class ArenaGrid : MonoBehaviour
    {
        public const int DefaultWidth = 18;
        public const int DefaultHeight = 32;

        [Header("Grid Dimensions")]
        [SerializeField, Min(4)] private int width = DefaultWidth;
        [SerializeField, Min(8)] private int height = DefaultHeight;
        [SerializeField, Min(0.25f)] private float tileSize = 1f;

        [Header("River & Bridges")]
        [SerializeField] private int riverStartRow = 15;
        [SerializeField] private int riverRowCount = 2;
        [SerializeField] private int leftBridgeStartCol = 2;
        [SerializeField] private int rightBridgeStartCol = 13;
        [SerializeField] private int bridgeWidth = 3;

        [Header("Debug Gizmos")]
        [SerializeField] private bool drawGridGizmos = true;
        [SerializeField] private Color gizmoGridColor = new Color(1f, 1f, 1f, 0.2f);
        [SerializeField] private Color gizmoRiverColor = new Color(0.2f, 0.65f, 1f, 0.35f);

        private ArenaTile[,] _tiles;
        private bool _playerLeftPocketUnlocked;
        private bool _playerRightPocketUnlocked;
        private bool _enemyLeftPocketUnlocked;
        private bool _enemyRightPocketUnlocked;

        public int Width => width;
        public int Height => height;
        public float TileSize => tileSize;
        public int RiverStartRow => riverStartRow;
        public int RiverEndRow => riverStartRow + riverRowCount - 1;
        public int LeftBridgeStartCol => leftBridgeStartCol;
        public int RightBridgeStartCol => rightBridgeStartCol;
        public int BridgeWidth => bridgeWidth;

        public event Action OnGridRebuilt;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            EnsureInitialized();
        }

        private void OnValidate()
        {
            width = Mathf.Max(4, width);
            height = Mathf.Max(8, height);
            tileSize = Mathf.Max(0.25f, tileSize);
            InitializeGrid();
        }

        public void EnsureInitialized()
        {
            if (_tiles == null || _tiles.GetLength(0) != width || _tiles.GetLength(1) != height)
            {
                InitializeGrid();
            }
        }

        [ContextMenu("Rebuild Grid")]
        public void InitializeGrid()
        {
            _tiles = new ArenaTile[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    Vector2Int coords = new Vector2Int(x, y);
                    Vector3 worldCenter = GridToWorld(coords);
                    TeamSide side = DetermineSide(y);
                    TileType type = DetermineDefaultTileType(x, y);
                    _tiles[x, y] = new ArenaTile(coords, worldCenter, type, side);
                }
            }

            OnGridRebuilt?.Invoke();
        }

        public bool IsInBounds(int x, int y)
        {
            return x >= 0 && x < width && y >= 0 && y < height;
        }

        public bool IsInBounds(Vector2Int coords)
        {
            return IsInBounds(coords.x, coords.y);
        }

        public ArenaTile GetTile(int x, int y)
        {
            EnsureInitialized();
            return IsInBounds(x, y) ? _tiles[x, y] : null;
        }

        public ArenaTile GetTile(Vector2Int coords)
        {
            return GetTile(coords.x, coords.y);
        }

        public Vector3 GridToWorld(Vector2Int coords, float yOffset = 0f)
        {
            float worldX = (coords.x - width * 0.5f + 0.5f) * tileSize;
            float worldZ = (coords.y - height * 0.5f + 0.5f) * tileSize;
            return transform.TransformPoint(new Vector3(worldX, yOffset, worldZ));
        }

        public Vector2Int WorldToGrid(Vector3 worldPosition)
        {
            Vector3 localPos = transform.InverseTransformPoint(worldPosition);
            int x = Mathf.FloorToInt(localPos.x / tileSize + width * 0.5f);
            int y = Mathf.FloorToInt(localPos.z / tileSize + height * 0.5f);
            return new Vector2Int(x, y);
        }

        public bool TryWorldToGrid(Vector3 worldPosition, out Vector2Int coords)
        {
            coords = WorldToGrid(worldPosition);
            return IsInBounds(coords);
        }

        public bool CanCastOwnSideSpell(Vector2Int coords, TeamSide side)
        {
            if (!IsInBounds(coords)) return false;
            if (side == TeamSide.Player) return coords.y < riverStartRow;
            if (side == TeamSide.Enemy) return coords.y > RiverEndRow;
            return false;
        }

        /// <summary>
        /// The ONE deployment allowance as TILE rectangles (inclusive), identical for every
        /// card regardless of footprint: the side's own half plus any unlocked pocket.
        /// A placement is valid iff every tile of its footprint lies inside one of these
        /// rectangles (and is buildable) - see CanDeployFootprint. The pocket is 4 rows
        /// deep past the river on the unlocked lane's half. Bridge tiles over the river
        /// count as allowed only for the lane whose pocket is unlocked - river water
        /// itself NEVER counts.
        /// </summary>
        private List<(int xMin, int xMax, int yMin, int yMax)> GetAllowedTileRects(TeamSide side)
        {
            var rects = new List<(int, int, int, int)>();
            int half = width / 2;
            if (side == TeamSide.Player)
            {
                rects.Add((0, width - 1, 0, riverStartRow - 1));
                if (_playerLeftPocketUnlocked)
                {
                    rects.Add((0, half - 1, RiverEndRow + 1, RiverEndRow + 4));
                    rects.Add((leftBridgeStartCol, leftBridgeStartCol + bridgeWidth - 1, riverStartRow, RiverEndRow));
                }
                if (_playerRightPocketUnlocked)
                {
                    rects.Add((half, width - 1, RiverEndRow + 1, RiverEndRow + 4));
                    rects.Add((rightBridgeStartCol, rightBridgeStartCol + bridgeWidth - 1, riverStartRow, RiverEndRow));
                }
            }
            else if (side == TeamSide.Enemy)
            {
                rects.Add((0, width - 1, RiverEndRow + 1, height - 1));
                if (_enemyLeftPocketUnlocked)
                {
                    rects.Add((0, half - 1, riverStartRow - 4, riverStartRow - 1));
                    rects.Add((leftBridgeStartCol, leftBridgeStartCol + bridgeWidth - 1, riverStartRow, RiverEndRow));
                }
                if (_enemyRightPocketUnlocked)
                {
                    rects.Add((half, width - 1, riverStartRow - 4, riverStartRow - 1));
                    rects.Add((rightBridgeStartCol, rightBridgeStartCol + bridgeWidth - 1, riverStartRow, RiverEndRow));
                }
            }
            return rects;
        }

        /// <summary>True when the tile is inside the side's deployment allowance
        /// (own half, an unlocked pocket, or an unlocked lane's bridge), independent
        /// of any card footprint. River water is never allowed.</summary>
        public bool IsInAllowedDeployArea(Vector2Int coords, TeamSide side)
        {
            if (side == TeamSide.Neutral || !IsInBounds(coords)) return false;
            foreach (var r in GetAllowedTileRects(side))
            {
                if (coords.x >= r.xMin && coords.x <= r.xMax && coords.y >= r.yMin && coords.y <= r.yMax)
                    return true;
            }
            return false;
        }

        public bool CanDeployAt(Vector2Int coords, TeamSide side)
        {
            if (side == TeamSide.Neutral || !IsInBounds(coords))
            {
                return false;
            }

            ArenaTile tile = GetTile(coords);
            if (tile == null)
            {
                return false;
            }

            // River water is never deployable - ground or flying.
            if (tile.Type == TileType.River)
            {
                return false;
            }

            // Bridge tiles are deployable only within an unlocked pocket lane (then they
            // count via IsInAllowedDeployArea); otherwise the strip stays blocked.
            if (tile.Type == TileType.Bridge)
            {
                return tile.Occupant == null && IsInAllowedDeployArea(coords, side);
            }

            if (!tile.IsBuildable)
            {
                return false;
            }

            return IsInAllowedDeployArea(coords, side);
        }

        /// <summary>
        /// Checks whether a square footprint anchored at <paramref name="origin"/> (growing +x/+y) can be deployed.
        /// </summary>
        public bool CanDeployFootprint(Vector2Int origin, TeamSide side, int footprintTiles)
        {
            int n = Mathf.Max(1, footprintTiles);
            for (int dx = 0; dx < n; dx++)
            {
                for (int dy = 0; dy < n; dy++)
                {
                    if (!CanDeployAt(new Vector2Int(origin.x + dx, origin.y + dy), side))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Clash Royale style deploy clamp: returns the nearest tile origin where the
        /// footprint can actually be deployed. Candidates are the own-half rectangle plus
        /// any unlocked pocket rectangle on the side's lanes; the mouse tile is clamped
        /// into each and the closest wins, so hovering past the river slides the preview
        /// along the boundary (X follows the mouse) and an open pocket captures it instead.
        /// Used by both the placement ghost and the actual spawn click.
        /// </summary>
        /// <summary>
        /// Converts the mouse/hover tile into the footprint origin so the hovered tile
        /// is the MIDDLE tile of an odd-sized footprint (Cannon 3x3: mouse on center tile).
        /// </summary>
        public static Vector2Int FootprintOriginAtMouse(Vector2Int mouse, int footprintTiles)
        {
            int n = Mathf.Max(1, footprintTiles);
            int offset = (n - 1) / 2;
            return new Vector2Int(mouse.x - offset, mouse.y - offset);
        }

        public Vector2Int ClampToDeployableCoords(Vector2Int mouse, TeamSide side, int footprintTiles)
        {
            int n = Mathf.Max(1, footprintTiles);

            // Origin rects are derived from the shared TILE allowance rects by shrinking
            // them by (n-1): a footprint is placeable exactly when all n x n of its tiles
            // lie inside an allowed rectangle. This keeps the allowance identical for
            // troops and 3x3 buildings alike - only the valid origins differ.
            // Rects that shrink to nothing (the 2-row bridge rect for n=3) are DROPPED
            // as standalone rects, but their tiles still contribute via the spiral
            // fallback below (and via overlaps with own-half/pocket rects when adjacent).
            var rects = new List<(int xMin, int xMax, int yMin, int yMax)>();
            foreach (var t in GetAllowedTileRects(side))
            {
                int xMax = t.xMax - (n - 1);
                int yMax = t.yMax - (n - 1);
                if (t.xMin <= xMax && t.yMin <= yMax)
                    rects.Add((t.xMin, xMax, t.yMin, yMax));
            }

            // Bridge-straddle origins: a 3x3 Cannon cannot fit INSIDE the 2-row bridge
            // rect, but it CAN straddle bank+bridge (e.g. origin rows 14/15/16 when the
            // lane pocket is unlocked, with every tile individually allowed). Add those
            // origin rows explicitly so hovering the bridge clamps onto them instead of
            // only reaching them via the spiral fallback.
            if (n > 1)
            {
                bool leftUnlocked = side == TeamSide.Player ? _playerLeftPocketUnlocked : _enemyLeftPocketUnlocked;
                bool rightUnlocked = side == TeamSide.Player ? _playerRightPocketUnlocked : _enemyRightPocketUnlocked;
                if (leftUnlocked)
                    rects.Add((leftBridgeStartCol, leftBridgeStartCol + bridgeWidth - n,
                        riverStartRow - n + 1, RiverEndRow));
                if (rightUnlocked)
                    rects.Add((rightBridgeStartCol, rightBridgeStartCol + bridgeWidth - n,
                        riverStartRow - n + 1, RiverEndRow));
            }

            Vector2Int best = mouse;
            float bestDistSq = float.MaxValue;
            foreach (var r in rects)
            {
                int cx = Mathf.Clamp(mouse.x, r.xMin, r.xMax);
                int cy = Mathf.Clamp(mouse.y, r.yMin, r.yMax);
                float dSq = (cx - mouse.x) * (cx - mouse.x) + (cy - mouse.y) * (cy - mouse.y);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = new Vector2Int(cx, cy);
                }
            }

            // The clamped tile itself may be occupied/non-buildable - spiral out to the
            // nearest tile where the footprint actually fits.
            for (int radius = 0; radius <= 12; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                        var cand = new Vector2Int(best.x + dx, best.y + dy);
                        if (CanDeployFootprint(cand, side, n)) return cand;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// World position of the center of a square footprint anchored at <paramref name="origin"/>.
        /// </summary>
        public Vector3 GetFootprintCenter(Vector2Int origin, int footprintTiles, float yOffset = 0f)
        {
            int n = Mathf.Max(1, footprintTiles);
            Vector3 corner = GridToWorld(origin, yOffset);
            float offset = (n - 1) * 0.5f * tileSize;
            return corner + transform.rotation * new Vector3(offset, 0f, offset);
        }

        public void MarkFootprintOccupied(Vector2Int origin, int footprintTiles, GameObject occupant)
        {
            int n = Mathf.Max(1, footprintTiles);
            for (int dx = 0; dx < n; dx++)
            {
                for (int dy = 0; dy < n; dy++)
                {
                    ArenaTile tile = GetTile(new Vector2Int(origin.x + dx, origin.y + dy));
                    if (tile != null) tile.Occupant = occupant;
                }
            }
        }

        public void ClearFootprintOccupied(Vector2Int origin, int footprintTiles, GameObject occupant)
        {
            int n = Mathf.Max(1, footprintTiles);
            for (int dx = 0; dx < n; dx++)
            {
                for (int dy = 0; dy < n; dy++)
                {
                    ArenaTile tile = GetTile(new Vector2Int(origin.x + dx, origin.y + dy));
                    if (tile != null && tile.Occupant == occupant) tile.Occupant = null;
                }
            }
        }

        /// <summary>
        /// Frees a destroyed Princess Tower's footprint: its TowerSlot tiles become
        /// plain grass again, so the spot is walkable and deployable by its owner on
        /// their own half like any other tile. The enemy side stays gated by the normal
        /// pocket rules (destroying a tower never makes its spot deployable to the attacker).
        /// Called on tower death.
        /// </summary>
        public void FreeTowerFootprint(TeamSide side, LaneSide lane)
        {
            EnsureInitialized();
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    ArenaTile tile = GetTile(new Vector2Int(x, y));
                    if (tile == null || tile.Type != TileType.TowerSlot || tile.OwnerSide != side) continue;
                    // Only the destroyed Princess Tower's own 3x3 spot is freed. The King
                    // Tower's TowerSlot tiles share the same type (and x<half / x>=half
                    // lane split), so without this guard half of the living King became
                    // deployable grass once a Princess fell.
                    if (!IsPrincessTowerTile(x, y)) continue;
                    bool isLeft = x < width / 2;
                    if (isLeft != (lane == LaneSide.Left)) continue;
                    tile.SetType(TileType.Grass, side);
                    tile.Occupant = null;
                }
            }
        }

        public void SetPocketUnlocked(TeamSide forSide, LaneSide lane, bool unlocked)
        {
            if (forSide == TeamSide.Player)
            {
                if (lane == LaneSide.Left) _playerLeftPocketUnlocked = unlocked;
                else _playerRightPocketUnlocked = unlocked;
            }
            else if (forSide == TeamSide.Enemy)
            {
                if (lane == LaneSide.Left) _enemyLeftPocketUnlocked = unlocked;
                else _enemyRightPocketUnlocked = unlocked;
            }
        }

        public bool IsPocketUnlocked(TeamSide forSide, LaneSide lane)
        {
            if (forSide == TeamSide.Player)
            {
                return lane == LaneSide.Left ? _playerLeftPocketUnlocked : _playerRightPocketUnlocked;
            }
            if (forSide == TeamSide.Enemy)
            {
                return lane == LaneSide.Left ? _enemyLeftPocketUnlocked : _enemyRightPocketUnlocked;
            }
            return false;
        }

        private TeamSide DetermineSide(int y)
        {
            if (y < riverStartRow) return TeamSide.Player;
            if (y > RiverEndRow) return TeamSide.Enemy;
            return TeamSide.Neutral;
        }

        private TileType DetermineDefaultTileType(int x, int y)
        {
            if (y >= riverStartRow && y <= RiverEndRow)
            {
                bool onLeftBridge = x >= leftBridgeStartCol && x < leftBridgeStartCol + bridgeWidth;
                bool onRightBridge = x >= rightBridgeStartCol && x < rightBridgeStartCol + bridgeWidth;
                return (onLeftBridge || onRightBridge) ? TileType.Bridge : TileType.River;
            }

            if (IsTowerFootprint(x, y))
            {
                return TileType.TowerSlot;
            }

            // Ring of tiles immediately around each King Tower is stone path, so troops
            // walking around the King (including the strip behind him) run on the same
            // path tiles as the lanes instead of dead grass.
            if (IsKingRingTile(x, y))
            {
                return TileType.Path;
            }

            if (IsStonePath(x, y))
            {
                return TileType.Path;
            }

            return TileType.Grass;
        }

        private static bool IsTowerFootprint(int x, int y)
        {
            // Player King Tower (4x4: x=7..10, y=1..4)
            if (x >= 7 && x <= 10 && y >= 1 && y <= 4) return true;
            // Player Princess Towers (3x3: x=2..4 and x=13..15, y=5..7)
            if ((x >= 2 && x <= 4 || x >= 13 && x <= 15) && y >= 5 && y <= 7) return true;

            // Enemy Princess Towers (3x3: x=2..4 and x=13..15, y=24..26)
            if ((x >= 2 && x <= 4 || x >= 13 && x <= 15) && y >= 24 && y <= 26) return true;
            // Enemy King Tower (4x4: x=7..10, y=27..30)
            if (x >= 7 && x <= 10 && y >= 27 && y <= 30) return true;

            return false;
        }

        private static bool IsPrincessTowerTile(int x, int y)
        {
            // Player Princess Towers (3x3: x=2..4 and x=13..15, y=5..7)
            if ((x >= 2 && x <= 4 || x >= 13 && x <= 15) && y >= 5 && y <= 7) return true;
            // Enemy Princess Towers (3x3: x=2..4 and x=13..15, y=24..26)
            if ((x >= 2 && x <= 4 || x >= 13 && x <= 15) && y >= 24 && y <= 26) return true;
            return false;
        }

        private static bool IsKingRingTile(int x, int y)
        {
            // One-tile ring around the Player King footprint (x=7..10, y=1..4).
            if (x >= 6 && x <= 11 && y >= 0 && y <= 5 && !IsTowerFootprint(x, y)) return true;
            // One-tile ring around the Enemy King footprint (x=7..10, y=27..30).
            if (x >= 6 && x <= 11 && y >= 26 && y <= 31 && !IsTowerFootprint(x, y)) return true;
            return false;
        }

        private static bool IsStonePath(int x, int y)
        {
            // Vertical lanes along center of bridges & princess towers (x=3 and x=14)
            bool isLaneColumn = (x == 3 || x == 14) && y >= 3 && y <= 28;
            // Horizontal connectors from King Tower to lanes (y=3 and y=28)
            bool isConnectorRow = (y == 3 || y == 28) && ((x >= 3 && x <= 6) || (x >= 11 && x <= 14));
            return isLaneColumn || isConnectorRow;
        }

        private void OnDrawGizmos()
        {
            if (!drawGridGizmos) return;

            EnsureInitialized();
            Gizmos.matrix = transform.localToWorldMatrix;

            float totalW = width * tileSize;
            float totalH = height * tileSize;
            float minX = -totalW * 0.5f;
            float minZ = -totalH * 0.5f;

            Gizmos.color = gizmoGridColor;
            for (int x = 0; x <= width; x++)
            {
                float px = minX + x * tileSize;
                Gizmos.DrawLine(new Vector3(px, 0.02f, minZ), new Vector3(px, 0.02f, minZ + totalH));
            }

            for (int y = 0; y <= height; y++)
            {
                float pz = minZ + y * tileSize;
                Gizmos.DrawLine(new Vector3(minX, 0.02f, pz), new Vector3(minX + totalW, 0.02f, pz));
            }

            // Highlight river strip in gizmos
            Gizmos.color = gizmoRiverColor;
            float riverCenterZ = minZ + (riverStartRow + riverRowCount * 0.5f) * tileSize;
            Gizmos.DrawCube(new Vector3(0f, -0.05f, riverCenterZ), new Vector3(totalW, 0.05f, riverRowCount * tileSize));
        }
    }
}
