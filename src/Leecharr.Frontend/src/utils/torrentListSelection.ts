export function computeRangeSelection(
  torrentIds: number[],
  anchorIndex: number,
  targetIndex: number,
): number[] {
  const start = Math.min(anchorIndex, targetIndex);
  const end = Math.max(anchorIndex, targetIndex);
  return torrentIds.slice(start, end + 1);
}

export interface TorrentListClickSelectionInput {
  torrentIds: number[];
  clickedIndex: number;
  selectedIds: ReadonlySet<number>;
  anchorIndex: number | null;
  shiftKey: boolean;
  ctrlKey: boolean;
  metaKey: boolean;
}

export interface TorrentListClickSelectionResult {
  selectedIds: number[];
  anchorIndex: number;
}

function idsInListOrder(
  torrentIds: number[],
  selected: ReadonlySet<number>,
): number[] {
  return torrentIds.filter((id) => selected.has(id));
}

export function computeTorrentListClickSelection(
  input: TorrentListClickSelectionInput,
): TorrentListClickSelectionResult {
  const {
    torrentIds,
    clickedIndex,
    selectedIds,
    anchorIndex,
    shiftKey,
    ctrlKey,
    metaKey,
  } = input;
  const additive = ctrlKey || metaKey;
  const clickedId = torrentIds[clickedIndex];

  if (shiftKey) {
    const anchor = anchorIndex ?? clickedIndex;
    const range = computeRangeSelection(torrentIds, anchor, clickedIndex);
    if (!additive) {
      return { selectedIds: range, anchorIndex: anchor };
    }
    const next = new Set(selectedIds);
    for (const id of range) {
      next.add(id);
    }
    return {
      selectedIds: idsInListOrder(torrentIds, next),
      anchorIndex: anchor,
    };
  }

  if (additive) {
    const next = new Set(selectedIds);
    if (clickedId !== undefined) {
      if (next.has(clickedId)) {
        next.delete(clickedId);
      } else {
        next.add(clickedId);
      }
    }
    return {
      selectedIds: idsInListOrder(torrentIds, next),
      anchorIndex: clickedIndex,
    };
  }

  return {
    selectedIds: clickedId === undefined ? [] : [clickedId],
    anchorIndex: clickedIndex,
  };
}
