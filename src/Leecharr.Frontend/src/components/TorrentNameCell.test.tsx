import { describe, it } from "node:test";
import assert from "node:assert/strict";
import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import type { Torrent } from "../api/types";
import { TorrentNameCell } from "./TorrentTable";

const torrent = {
  id: 77,
  name: "Example torrent",
  infoHash: "",
  totalSize: 1,
  pieceCount: 1,
  pieceLength: 1,
  comment: null,
  createdBy: null,
  creationDate: null,
  isPrivate: false,
  status: "Downloading",
  uploaded: 0,
  downloaded: 0,
  ratio: 0,
  progress: 0.25,
  seeders: 5,
  leechers: 2,
  trackerUrl: null,
  sourcePath: null,
  dateAdded: "2026-12-26T00:00:00Z",
  lastActive: null,
  priority: 1,
  uploadLimit: 0,
  downloadLimit: 0,
  initialSeeding: false,
  forceStart: false,
  label: null,
  sequentialDownload: false,
  announceInterval: 0,
  nextUpdate: 0,
  sessionUploaded: 0,
  sessionDownloaded: 0,
  smallTorrentLimit: 0,
  threshold: 0,
  uploadSpeed: 12,
  downloadSpeed: 34,
  active: true,
  availability: 1,
  eta: 0,
  sortOrder: 0,
  forceCompleted: false,
} satisfies Torrent;

void describe("TorrentNameCell", () => {
  void it("renders the bandwidth activity canvas behind the name content", () => {
    const html = renderToStaticMarkup(
      React.createElement(TorrentNameCell, {
        torrent,
        historyByHash: new Map(),
        historyByTitle: new Map(),
      }),
    );

    assert.match(
      html,
      /aria-hidden="true" style="position:absolute;inset:0;z-index:0;opacity:0\.29;pointer-events:none"/,
    );
    assert.match(html, /width:100%;height:100%/);
    assert.match(html, /<canvas/);
    assert.match(
      html,
      /style="position:relative;z-index:1;display:flex;flex-direction:column/,
    );
    assert.match(html, />Example torrent</);
  });
});
