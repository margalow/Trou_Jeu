using System;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace UnityEditor.Tilemaps
{
    // Per-cell snapshot of a GridSelection, shared by the Inspector (GridBrushEditor) and the
    // Scene view gizmo (GridSelectionTool). Owns storage and decomposition only; when to refresh
    // and how to write back differ between the two and stay with each caller.
    internal class GridSelectionTransformCache
    {
        private TileBase[] m_Tiles = Array.Empty<TileBase>();
        private TileFlags[] m_Flags = Array.Empty<TileFlags>();
        private Vector3[] m_Positions = Array.Empty<Vector3>();
        private Quaternion[] m_Rotations = Array.Empty<Quaternion>();
        private Vector3[] m_EulerAngles = Array.Empty<Vector3>();
        private Vector3[] m_Scales = Array.Empty<Vector3>();
        private int m_FirstCellWithTile = -1;

        public TileBase[] tiles => m_Tiles;
        public TileFlags[] flags => m_Flags;
        public Vector3[] positions => m_Positions;
        public Quaternion[] rotations => m_Rotations;
        public Vector3[] eulerAngles => m_EulerAngles;
        public Vector3[] scales => m_Scales;
        public int count => m_Tiles.Length;
        public int firstCellWithTile => m_FirstCellWithTile;

        public static int CellCount(BoundsInt bounds)
        {
            return Math.Abs(bounds.size.x * bounds.size.y * bounds.size.z);
        }

        /// <summary>Resizes every array to hold cellCount cells, returning whether it reallocated.</summary>
        public bool Resize(int cellCount)
        {
            if (m_Tiles.Length == cellCount)
                return false;

            m_Tiles = new TileBase[cellCount];
            m_Flags = new TileFlags[cellCount];
            m_Positions = new Vector3[cellCount];
            m_Rotations = new Quaternion[cellCount];
            m_EulerAngles = new Vector3[cellCount];
            m_Scales = new Vector3[cellCount];
            return true;
        }

        public void BeginRead()
        {
            m_FirstCellWithTile = -1;
        }

        public void SetTile(int index, TileBase tile, TileFlags tileFlags)
        {
            m_Tiles[index] = tile;
            m_Flags[index] = tileFlags;
            if (m_FirstCellWithTile == -1 && tile != null)
                m_FirstCellWithTile = index;
        }

        // The one place a cell matrix is decomposed, so the Euler and Quaternion views of the
        // rotation cannot disagree.
        public void SetTransform(int index, Matrix4x4 matrix)
        {
            var rotation = matrix.rotation;
            m_Positions[index] = matrix.GetPosition();
            m_Rotations[index] = rotation;
            m_EulerAngles[index] = rotation.eulerAngles;
            m_Scales[index] = matrix.lossyScale;
        }

        // Stores the components as given, so a raw negative scale or an Euler angle past 90
        // survives instead of being normalized by a Matrix4x4 round-trip.
        public void SetTransform(int index, Vector3 position, Vector3 euler, Vector3 scale)
        {
            m_Positions[index] = position;
            m_Rotations[index] = Quaternion.Euler(euler);
            m_EulerAngles[index] = euler;
            m_Scales[index] = scale;
        }

        public void ReadAll(Tilemap tilemap, BoundsInt selection)
        {
            BeginRead();
            int index = 0;
            foreach (var p in selection.allPositionsWithin)
            {
                SetTile(index, tilemap.GetTile(p), tilemap.GetTileFlags(p));
                SetTransform(index, tilemap.GetTransformMatrix(p));
                index++;
            }
        }

        public bool AllFlagsEqual(TileFlags mask)
        {
            var first = m_Flags[0] & mask;
            for (int i = 1; i < m_Flags.Length; ++i)
            {
                if ((m_Flags[i] & mask) != first)
                    return false;
            }
            return true;
        }
    }
}
