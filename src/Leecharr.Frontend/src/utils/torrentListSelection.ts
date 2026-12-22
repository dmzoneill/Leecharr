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
  // An out-of-range index matches nothing, so the id may be undefined.
  const clickedId = torrentIds.find((_id, index) => index === clickedIndex);

  // Shift-click selects every torrent from the anchor through the clicked row.
  // Ctrl/Cmd is ignored while Shift is held so range select does not require Ctrl.
  if (shiftKey) {
    const anchor = anchorIndex ?? clickedIndex;
    const range = computeRangeSelection(torrentIds, anchor, clickedIndex);
    return { selectedIds: range, anchorIndex: anchor };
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
