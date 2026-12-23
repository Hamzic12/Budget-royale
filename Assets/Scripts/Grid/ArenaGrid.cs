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

        // Tower footprints freed by FreeTowerFootprint: deployable by the attacker too.
        private readonly HashSet<Vector2Int> _freedTowerTiles = new HashSet<Vector2Int>();
        private readonly List<(TeamSide owner, int xMin, int xMax, int yMin, int yMax)> _freedTowerRects =
            new List<(TeamSide, int, int, int, int)>();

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

        public bool CanDeployAt(Vector2Int coords, TeamSide side)
        {
            if (side == TeamSide.Neutral || !IsInBounds(coords))
            {
                return false;
            }

            ArenaTile tile = GetTile(coords);
            if (tile == null || !tile.IsBuildable)
            {
                return false;
            }

            // A destroyed tower's own spot is deployable (by its owner like any
            // own-half tile, and by the attacker like an extended pocket).
            if (_freedTowerTiles.Contains(coords)) return true;

            if (side == TeamSide.Player)
            {
                if (coords.y < riverStartRow)
                {
                    return true;
                }

                // Clash Royale pocket rule: after destroying an enemy Princess Tower, the front corner pocket opens.
                if (coords.y > RiverEndRow && coords.y <= RiverEndRow + 4)
                {
                    bool isLeftHalf = coords.x < width / 2;
                    return isLeftHalf ? _playerLeftPocketUnlocked : _playerRightPocketUnlocked;
                }

                return false;
            }

            // Enemy side
            if (coords.y > RiverEndRow)
            {
                return true;
            }

            if (coords.y < riverStartRow && coords.y >= riverStartRow - 4)
            {
                bool isLeftHalf = coords.x < width / 2;
                return isLeftHalf ? _enemyLeftPocketUnlocked : _enemyRightPocketUnlocked;
            }

            return false;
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
        public Vector2Int ClampToDeployableCoords(Vector2Int mouse, TeamSide side, int footprintTiles)
        {
            int n = Mathf.Max(1, footprintTiles);
            int half = width / 2;

            // Rects are (xMin, xMax, yMin, yMax) inclusive ranges for the footprint ORIGIN.
            var rects = new List<(int xMin, int xMax, int yMin, int yMax)>();
            if (side == TeamSide.Player)
            {
                rects.Add((0, width - n, 0, riverStartRow - n));
                if (IsPocketUnlocked(side, LaneSide.Left))
                    rects.Add((0, half - n, RiverEndRow + 1, RiverEndRow + 5 - n));
                if (IsPocketUnlocked(side, LaneSide.Right))
                    rects.Add((half, width - n, RiverEndRow + 1, RiverEndRow + 5 - n));
            }
            else
            {
                rects.Add((0, width - n, RiverEndRow + 1, height - n));
                if (IsPocketUnlocked(side, LaneSide.Left))
                    rects.Add((0, half - n, riverStartRow - 4, riverStartRow - n));
                if (IsPocketUnlocked(side, LaneSide.Right))
                    rects.Add((half, width - n, riverStartRow - 4, riverStartRow - n));
            }

            // Freed enemy tower spots act as extra pocket rects for the attacker.
            foreach (var r in _freedTowerRects)
            {
                if (r.owner == side) continue;
                rects.Add((r.xMin, r.xMax - (n - 1), r.yMin, r.yMax - (n - 1)));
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
        /// plain grass again, so the spot is deployable/walkable like any own-half tile
        /// (pocket rules still gate the enemy side). Called on tower death.
        /// </summary>
        public void FreeTowerFootprint(TeamSide side, LaneSide lane)
        {
            EnsureInitialized();
            int xMin = int.MaxValue, xMax = int.MinValue, yMin = int.MaxValue, yMax = int.MinValue;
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
                    _freedTowerTiles.Add(new Vector2Int(x, y));
                    xMin = Mathf.Min(xMin, x); xMax = Mathf.Max(xMax, x);
                    yMin = Mathf.Min(yMin, y); yMax = Mathf.Max(yMax, y);
                }
            }
            if (xMax >= xMin) _freedTowerRects.Add((side, xMin, xMax, yMin, yMax));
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
