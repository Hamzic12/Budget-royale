using System;
using UnityEngine;

namespace ClashRoyale.Grid
{
    [Serializable]
    public class ArenaTile
    {
        public Vector2Int Coordinates { get; }
        public Vector3 WorldCenter { get; }
        public TileType Type { get; private set; }
        public TeamSide OwnerSide { get; private set; }
        public GameObject Occupant { get; set; }

        public bool IsWalkable => Type != TileType.River && Type != TileType.TowerSlot && Occupant == null;
        public bool IsFlyable => true;
        public bool IsBuildable => (Type == TileType.Grass || Type == TileType.Path) && Occupant == null;
        public bool IsOccupied => Occupant != null;

        public ArenaTile(Vector2Int coordinates, Vector3 worldCenter, TileType type, TeamSide ownerSide)
        {
            Coordinates = coordinates;
            WorldCenter = worldCenter;
            Type = type;
            OwnerSide = ownerSide;
        }

        public void SetType(TileType type, TeamSide ownerSide)
        {
            Type = type;
            OwnerSide = ownerSide;
        }
    }
}
