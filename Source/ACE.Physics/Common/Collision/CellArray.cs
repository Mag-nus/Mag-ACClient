using System.Collections.Generic;

namespace ACE.Physics.Common
{
    /// <summary>
    /// The cells that something touches, in the order they were found, which the results depend on. Looking for the cells again empties the set first.
    /// </summary>
    public sealed class CellArray
    {
        public bool AddedOutside;

        /// <summary>
        /// Whether the cells are for something that moves: cells that can't be seen from an indoor position stay in the set.
        /// </summary>
        public bool LoadCells = true;

        private readonly List<(uint Id, ObjCell Cell)> cells = new List<(uint Id, ObjCell Cell)>();

        public int Count => cells.Count;

        /// <summary>
        /// Empties the set, for an object that does not move.
        /// </summary>
        public void SetStatic()
        {
            Clear();
            LoadCells = false;
        }

        /// <summary>
        /// Empties the set, for an object that moves.
        /// </summary>
        public void SetDynamic()
        {
            Clear();
            LoadCells = true;
        }

        public void Clear()
        {
            AddedOutside = false;
            cells.Clear();
        }

        /// <param name="cell">Null for a cell that is not loaded.</param>
        public void AddCell(uint cellId, ObjCell cell)
        {
            foreach (var entry in cells)
            {
                if (entry.Id == cellId)
                    return;
            }

            cells.Add((cellId, cell));
        }

        /// <summary>
        /// By position, for the loops that add cells while they walk the set.
        /// </summary>
        public ObjCell GetCellAt(int index)
        {
            return cells[index].Cell;
        }

        public uint GetCellIdAt(int index)
        {
            return cells[index].Id;
        }

        /// <summary>
        /// retail: CELLARRAY::remove_cell moves the last cell into the gap.
        /// </summary>
        public void RemoveCellAt(int index)
        {
            cells[index] = cells[^1];
            cells.RemoveAt(cells.Count - 1);
        }
    }
}
