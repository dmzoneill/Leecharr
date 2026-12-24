import { useCallback } from "react";
import { useAnnounceTorrent } from "../api/hooks";
import type { Torrent } from "../api/types";
import { useToast } from "../context/ToastContext";
import { useTranslation } from "../i18n";
import { TimeoutError, withTimeout } from "../utils/asyncTimeout";

export const TRACKER_ANNOUNCE_TIMEOUT_MS = 15_000;

function getErrorText(error: unknown): string {
  return error instanceof Error
    ? error.message
    : String(error || "Unknown error");
}

export function useAnnounceFeedback(torrents: Torrent[]) {
  const announceTorrent = useAnnounceTorrent();
  const { showToast } = useToast();
  const { t } = useTranslation();

  const announceOne = useCallback(
    (id: number) => {
      const torrent = torrents.find((item) => item.id === id);
      const name = torrent?.name || `Torrent #${id}`;
      showToast(
        t(
          "torrents.contextMenu.announceStarting",
          { name },
          'Asking tracker for more peers for "{name}"...',
        ),
        "info",
      );

      void withTimeout(
        announceTorrent.mutateAsync(id),
        TRACKER_ANNOUNCE_TIMEOUT_MS,
        `Tracker announce timed out for "${name}"`,
      )
        .then(() => {
          showToast(
            t(
              "torrents.contextMenu.announceSuccess",
              { name },
              'Tracker announce sent for "{name}"',
            ),
            "success",
          );
        })
        .catch((error: unknown) => {
          const message =
            error instanceof TimeoutError
              ? t(
                  "torrents.contextMenu.announceTimeout",
                  { name },
                  'Tracker announce timed out for "{name}"',
                )
              : t(
                  "torrents.contextMenu.announceFailed",
                  { name, error: getErrorText(error) },
                  'Failed to ask tracker for more peers for "{name}": {error}',
                );
          showToast(message, "error");
        });
    },
    [announceTorrent, showToast, t, torrents],
  );

  const announceMany = useCallback(
    (ids: number[]) => {
      const uniqueIds = Array.from(new Set(ids));
      if (uniqueIds.length === 0) return;

      showToast(
        t(
          "torrents.contextMenu.announceBatchStarting",
          { count: uniqueIds.length },
          "Asking trackers for more peers for {count} torrents...",
        ),
        "info",
      );

      void Promise.allSettled(
        uniqueIds.map((id) =>
          withTimeout(
            announceTorrent.mutateAsync(id),
            TRACKER_ANNOUNCE_TIMEOUT_MS,
            `Tracker announce timed out for torrent ${id}`,
          ),
        ),
      ).then((results) => {
        let succeeded = 0;
        let timedOut = 0;
        let failed = 0;

        for (const result of results) {
          if (result.status === "fulfilled") {
            succeeded++;
          } else if (result.reason instanceof TimeoutError) {
            timedOut++;
          } else {
            failed++;
          }
        }

        if (succeeded === uniqueIds.length) {
          showToast(
            t(
              "torrents.contextMenu.announceBatchSuccess",
              { count: succeeded },
              "Tracker announces sent for {count} torrents",
            ),
            "success",
          );
          return;
        }

        const summary = t(
          "torrents.contextMenu.announceBatchSummary",
          { succeeded, timedOut, failed },
          "Tracker announce results: {succeeded} succeeded, {timedOut} timed out, {failed} failed",
        );
        showToast(summary, succeeded === 0 ? "error" : "info");
      });
    },
    [announceTorrent, showToast, t],
  );

  return { announceOne, announceMany };
}
