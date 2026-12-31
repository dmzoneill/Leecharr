import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { apiClient } from "../client";
import { useTorrentStore } from "../../stores/useTorrentStore";
import { useRefetchInterval } from "./useSystem";
import type {
  Torrent,
  TorrentFileInfo,
  Category,
  SeedingStats,
  SpeedSnapshot,
  TorrentSpeedSnapshot,
  Peer,
  TrackerEntry,
  PeerGraphData,
  SpeedScheduleEntry,
  SpeedLimits,
  Tag,
  PeerConnectionLogEntry,
  DownloadHistoryEntry,
  ReleaseInfo,
  DownloadReleaseRequest,
  TrackerBoostTracker,
  TrackerBoostStatusSummary,
  TrackerBoostSettings,
  TrackerCrossMatrixResult,
  SwarmBoostResult,
  TorrentTrackerInspectionResult,
  TrackerMetric,
  TrackerMetricsSummary,
  TrackerMetricSnapshot,
  TorrentEngine,
  ActiveEngineStatus,
  SwitchEngineRequest,
  SwitchEngineVersionRequest,
  SwitchEngineResult,
  EngineProbeResult,
  SubsystemOverview,
  SwitchSubsystemRequest,
  SwitchSubsystemResult,
  SubsystemProbeResult,
  TorrentEngineMetrics,
  TorrentResourceMetrics,
  SubtitleTrack,
  BulkTorrentActionResource,
  BulkActionResult,
} from "../types";

export type AddTorrentInput = {
  files?: File[];
  magnetLink?: string;
  category?: string;
  isPaused?: boolean;
  paused?: boolean;
  savePath?: string;
  tags?: number[];
  tagIds?: number[];
  downloadLimit?: number;
  uploadLimit?: number;
  sequentialDownload?: boolean;
  firstLastPiecePriority?: boolean;
};

export interface TorrentUploadFailure {
  fileName: string;
  reason: string;
}

export interface AddTorrentResult {
  added: Torrent[];
  failed: TorrentUploadFailure[];
}

export function useTorrents() {
  const interval = useRefetchInterval();
  return useQuery<Torrent[]>({
    queryKey: ["torrents"],
    queryFn: () => apiClient.get("/torrent"),
    refetchInterval: interval,
  });
}

export function useTorrent(id: number) {
  const interval = useRefetchInterval();
  return useQuery<Torrent>({
    queryKey: ["torrents", id],
    queryFn: () => apiClient.get(`/torrent/${id}`),
    enabled: id > 0,
    refetchInterval: interval,
  });
}

export function useTorrentFiles(torrentId: number) {
  const interval = useRefetchInterval();
  return useQuery<TorrentFileInfo[]>({
    queryKey: ["torrents", torrentId, "files"],
    queryFn: () => apiClient.get(`/torrent/${torrentId}/files`),
    enabled: torrentId > 0,
    refetchInterval: interval,
  });
}

export function useTorrentFileSubtitles(torrentId?: number, fileId?: number) {
  return useQuery<SubtitleTrack[]>({
    queryKey: ["torrents", torrentId, "files", fileId, "subtitles"],
    queryFn: () =>
      apiClient.get(`/torrent/${torrentId}/files/${fileId}/subtitles`),
    enabled:
      typeof torrentId === "number" &&
      torrentId > 0 &&
      typeof fileId === "number" &&
      fileId > 0,
  });
}

export function useSetFilePriority() {
  const queryClient = useQueryClient();
  return useMutation<
    unknown,
    Error,
    { torrentId: number; fileId: number; priority: number }
  >({
    mutationFn: ({ torrentId, fileId, priority }) =>
      apiClient.put(`/torrent/${torrentId}/files/${fileId}/priority`, {
        priority,
      }),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", vars.torrentId, "files"],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useSetFilesPriority() {
  const queryClient = useQueryClient();
  return useMutation<
    unknown,
    Error,
    { torrentId: number; files: Array<{ fileId: number; priority: number }> }
  >({
    mutationFn: ({ torrentId, files }) =>
      apiClient.put(`/torrent/${torrentId}/files/priorities`, { files }),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", vars.torrentId, "files"],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useTorrentTrackers(torrentId: number) {
  const interval = useRefetchInterval();
  return useQuery<TrackerEntry[]>({
    queryKey: ["torrents", torrentId, "trackers"],
    queryFn: () => apiClient.get(`/torrent/${torrentId}/trackers`),
    enabled: torrentId > 0,
    refetchInterval: interval,
  });
}

export function useDeleteTorrentTracker() {
  const queryClient = useQueryClient();
  return useMutation<unknown, Error, { torrentId: number; trackerId: number }>({
    mutationFn: ({ torrentId, trackerId }) =>
      apiClient.delete(`/torrent/${torrentId}/trackers/${trackerId}`),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", vars.torrentId, "trackers"],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

export function useCategories() {
  const interval = useRefetchInterval();
  return useQuery<Category[]>({
    queryKey: ["categories"],
    queryFn: () => apiClient.get("/categories"),
    refetchInterval: interval,
  });
}

export function useCreateCategory() {
  const queryClient = useQueryClient();
  return useMutation<Category, Error, Partial<Category>>({
    mutationFn: (data: Partial<Category>) =>
      apiClient.post("/categories", data),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["categories"] });
    },
  });
}

export function useUpdateCategory() {
  const queryClient = useQueryClient();
  return useMutation<Category, Error, { id: number; data: Partial<Category> }>({
    mutationFn: ({ id, data }) => apiClient.put(`/categories/${id}`, data),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["categories"] });
    },
  });
}

export function useDeleteCategory() {
  const queryClient = useQueryClient();
  return useMutation<unknown, Error, number>({
    mutationFn: (id: number) => apiClient.delete(`/categories/${id}`),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["categories"] });
    },
  });
}

export function useAddTorrentTracker() {
  const queryClient = useQueryClient();
  return useMutation<
    TrackerEntry,
    Error,
    { torrentId: number; url: string; tier?: number }
  >({
    mutationFn: ({ torrentId, url, tier }) =>
      apiClient.post(`/torrent/${torrentId}/trackers`, {
        url,
        tier: tier ?? 1,
      }),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", vars.torrentId, "trackers"],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

export function useAnnounceTorrentTracker() {
  const queryClient = useQueryClient();
  return useMutation<
    { success: boolean; message: string },
    Error,
    { torrentId: number; trackerId: number }
  >({
    mutationFn: ({ torrentId, trackerId }) =>
      apiClient.post(
        `/torrent/${torrentId}/trackers/${trackerId}/announce`,
        {},
      ),
    onSuccess: (_, { torrentId }) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", torrentId, "trackers"],
      });
      void queryClient.invalidateQueries({
        queryKey: ["torrents", torrentId, "logs"],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents", torrentId] });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useAddTorrent() {
  const queryClient = useQueryClient();
  return useMutation<AddTorrentResult, Error, AddTorrentInput>({
    mutationFn: async (input) => {
      const isPaused = input.isPaused ?? input.paused ?? false;
      const tagList = input.tags ?? input.tagIds;
      if (input.files && input.files.length > 0) {
        const formData = new FormData();
        input.files.forEach((file) => { formData.append("file", file); });
        if (input.category) formData.append("category", input.category);
        if (isPaused) formData.append("paused", "true");
        if (input.savePath) formData.append("savePath", input.savePath);
        if (input.sequentialDownload !== undefined) {
          formData.append("sequentialDownload", String(input.sequentialDownload));
        }
        if (input.firstLastPiecePriority !== undefined) {
          formData.append("firstLastPiecePriority", String(input.firstLastPiecePriority));
        }
        if (input.downloadLimit !== undefined) {
          formData.append("downloadLimit", String(input.downloadLimit));
        }
        if (input.uploadLimit !== undefined) {
          formData.append("uploadLimit", String(input.uploadLimit));
        }
        if (tagList && tagList.length > 0) {
          tagList.forEach((tagId) => { formData.append("tags", String(tagId)); });
        }
        return apiClient.postForm<AddTorrentResult>(
          "/torrents/upload",
          formData,
        );
      }
      return apiClient.post("/torrents", {
        magnetLink: input.magnetLink,
        category: input.category,
        paused: isPaused,
        savePath: input.savePath,
        sequentialDownload: input.sequentialDownload,
        firstLastPiecePriority: input.firstLastPiecePriority,
        downloadLimit: input.downloadLimit,
        uploadLimit: input.uploadLimit,
        tags: tagList,
      });
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["torrents"] }),
  });
}

export function useUpdateTorrent() {
  const queryClient = useQueryClient();
  return useMutation<Torrent, Error, Torrent>({
    mutationFn: (torrent) => apiClient.put(`/torrent/${torrent.id}`, torrent),
    onSuccess: (_, torrent) => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents", torrent.id] });
    },
  });
}

export function useDeleteTorrent() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      id,
      deleteFiles = false,
    }: {
      id: number;
      deleteFiles?: boolean;
    }) =>
      apiClient.delete(
        `/torrent/${id}${deleteFiles ? "?deleteFiles=true" : ""}`,
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["torrents"] }),
  });
}

export function useAnnounceTorrent() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => apiClient.post(`/torrent/${id}/announce`),
    onSuccess: (_, id) => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({
        queryKey: ["torrents", id, "peers"],
      });
    },
  });
}

export function useRecheckTorrent() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) =>
      apiClient.post<Torrent>(`/torrent/${id}/recheck`),
    onMutate: (id: number) => {
      useTorrentStore.getState().updateTelemetry([
        { id, status: "checking" },
      ]);
    },
    onError: (_error, id) => {
      void queryClient.invalidateQueries({ queryKey: ["torrents", id] });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
    onSuccess: (data, id) => {
      if (data && typeof data === "object" && data.id) {
        useTorrentStore.getState().updateTelemetry([
          {
            id: data.id,
            status: data.status,
            progress: data.progress,
          },
        ]);
      } else {
        useTorrentStore.getState().updateTelemetry([
          {
            id,
            status: "checking",
          },
        ]);
      }
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents", id] });
    },
  });
}

export function useMoveTorrentQueue() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ id, position }: { id: number; position: string }) =>
      apiClient.put(`/torrent/${id}/queue`, { position }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useMoveTorrentQueueBatch() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ ids, position }: { ids: number[]; position: string }) =>
      apiClient.post(`/torrent/queue/batch`, { ids, position }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useResumeTorrent() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) =>
      apiClient.post<Torrent>(`/torrents/${id}/resume`),
    onSuccess: (data, id) => {
      if (data && typeof data === "object" && data.id) {
        useTorrentStore.getState().updateTelemetry([
          {
            id: data.id,
            status: data.status,
            progress: data.progress,
            downloadSpeed: data.downloadSpeed,
            uploadSpeed: data.uploadSpeed,
          },
        ]);
      } else {
        useTorrentStore.getState().updateTelemetry([
          {
            id,
            status: "downloading",
          },
        ]);
      }
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents", id] });
      void queryClient.invalidateQueries({ queryKey: ["seeding"] });
    },
  });
}

export function usePauseTorrent() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) =>
      apiClient.post<Torrent>(`/torrents/${id}/pause`),
    onSuccess: (data, id) => {
      if (data && typeof data === "object" && data.id) {
        useTorrentStore.getState().updateTelemetry([
          {
            id: data.id,
            status: data.status,
            downloadSpeed: 0,
            uploadSpeed: 0,
          },
        ]);
      } else {
        useTorrentStore.getState().updateTelemetry([
          {
            id,
            status: "paused",
            downloadSpeed: 0,
            uploadSpeed: 0,
          },
        ]);
      }
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents", id] });
      void queryClient.invalidateQueries({ queryKey: ["seeding"] });
    },
  });
}

export function useStartSeeding() {
  return useResumeTorrent();
}

export function useStopSeeding() {
  return usePauseTorrent();
}

export function useStartAllSeeding() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => apiClient.post("/seeding/start-all"),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["seeding"] });
    },
  });
}

export function useStopAllSeeding() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => apiClient.post("/seeding/stop-all"),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["seeding"] });
    },
  });
}

export function useSeedingStats() {
  const interval = useRefetchInterval();
  return useQuery<SeedingStats>({
    queryKey: ["seeding", "stats"],
    queryFn: () => apiClient.get("/seeding/stats"),
    refetchInterval: interval,
  });
}

export function useSpeedHistory() {
  const interval = useRefetchInterval(10_000);
  return useQuery<SpeedSnapshot[]>({
    queryKey: ["seeding", "history"],
    queryFn: () => apiClient.get("/seeding/history"),
    staleTime: 10_000,
    refetchInterval: interval,
    refetchOnWindowFocus: false,
  });
}

export function useTorrentSpeedHistory(torrentId: number) {
  const interval = useRefetchInterval(10_000);
  return useQuery<TorrentSpeedSnapshot[]>({
    queryKey: ["seeding", "history", torrentId],
    queryFn: () => apiClient.get(`/seeding/history/${torrentId}`),
    staleTime: 10_000,
    refetchInterval: interval,
    refetchOnWindowFocus: false,
    enabled: torrentId > 0,
  });
}

export function usePeers(torrentId: number) {
  const interval = useRefetchInterval();
  return useQuery<Peer[]>({
    queryKey: ["torrents", torrentId, "peers"],
    queryFn: () => apiClient.get(`/torrent/${torrentId}/peers`),
    enabled: torrentId > 0,
    refetchInterval: interval,
  });
}

export function useDisconnectPeer() {
  const queryClient = useQueryClient();
  return useMutation<
    { success: boolean; ip: string; message: string },
    Error,
    { torrentId: number; ip: string }
  >({
    mutationFn: ({ torrentId, ip }) =>
      apiClient.post(`/torrent/${torrentId}/peers/disconnect`, { ip }),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", vars.torrentId, "peers"],
      });
      void queryClient.invalidateQueries({ queryKey: ["peerlog"] });
    },
  });
}

export function useBanPeer() {
  const queryClient = useQueryClient();
  return useMutation<
    { success: boolean; ip: string; message: string },
    Error,
    { torrentId: number; ip: string }
  >({
    mutationFn: ({ torrentId, ip }) =>
      apiClient.post(`/torrent/${torrentId}/peers/ban`, { ip }),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({
        queryKey: ["torrents", vars.torrentId, "peers"],
      });
      void queryClient.invalidateQueries({ queryKey: ["peerlog"] });
      void queryClient.invalidateQueries({ queryKey: ["blocklist"] });
    },
  });
}

export function usePeerGraph(start?: string, end?: string) {
  const interval = useRefetchInterval();
  const params = new URLSearchParams();
  if (start) params.set("start", start);
  if (end) params.set("end", end);
  const query = params.toString();
  return useQuery<PeerGraphData>({
    queryKey: ["peerlog", "graph", start, end],
    queryFn: () => apiClient.get(`/peerlog/graph${query ? `?${query}` : ""}`),
    refetchInterval: interval,
  });
}

export function useSpeedSchedules() {
  const interval = useRefetchInterval();
  return useQuery<SpeedScheduleEntry[]>({
    queryKey: ["speedschedule"],
    queryFn: () => apiClient.get("/speedschedule"),
    refetchInterval: interval,
  });
}

export function useActiveSpeedLimits() {
  const interval = useRefetchInterval();
  return useQuery<SpeedLimits>({
    queryKey: ["speedschedule", "active"],
    queryFn: () => apiClient.get("/speedschedule/active"),
    refetchInterval: interval,
  });
}

export function useCreateSpeedSchedule() {
  const queryClient = useQueryClient();
  return useMutation<SpeedScheduleEntry, Error, Partial<SpeedScheduleEntry>>({
    mutationFn: (schedule) => apiClient.post("/speedschedule", schedule),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: ["speedschedule"] }),
  });
}

export function useUpdateSpeedSchedule() {
  const queryClient = useQueryClient();
  return useMutation<SpeedScheduleEntry, Error, SpeedScheduleEntry>({
    mutationFn: (schedule) =>
      apiClient.put(`/speedschedule/${schedule.id}`, schedule),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: ["speedschedule"] }),
  });
}

export function useDeleteSpeedSchedule() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => apiClient.delete(`/speedschedule/${id}`),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: ["speedschedule"] }),
  });
}

export function useTags() {
  const interval = useRefetchInterval();
  return useQuery<Tag[]>({
    queryKey: ["tags"],
    queryFn: () => apiClient.get("/tag"),
    refetchInterval: interval,
  });
}

export function useCreateTag() {
  const queryClient = useQueryClient();
  return useMutation<Tag, Error, Partial<Tag>>({
    mutationFn: (tag) => apiClient.post("/tag", tag),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["tags"] }),
  });
}

export function useUpdateTag() {
  const queryClient = useQueryClient();
  return useMutation<Tag, Error, Tag>({
    mutationFn: (tag) => apiClient.put(`/tag/${tag.id}`, tag),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["tags"] }),
  });
}

export function useDeleteTag() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => apiClient.delete(`/tag/${id}`),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["tags"] }),
  });
}

export function useBulkTorrentAction() {
  const queryClient = useQueryClient();
  return useMutation<
    BulkActionResult,
    Error,
    BulkTorrentActionResource,
    { previousTorrents?: Torrent[] }
  >({
    mutationFn: (data: BulkTorrentActionResource) =>
      apiClient.post<BulkActionResult>("/torrent/bulk", data),
    onMutate: async (newAction) => {
      const previousTorrents = queryClient.getQueryData<Torrent[]>([
        "torrents",
      ]);

      if (
        previousTorrents &&
        newAction.action === "delete" &&
        newAction.torrentIds
      ) {
        const idSet = new Set(newAction.torrentIds);
        queryClient.setQueryData<Torrent[]>(["torrents"], (old) =>
          old?.filter((torrent) => !idSet.has(torrent.id)) ?? [],
        );
      }

      await queryClient.cancelQueries({ queryKey: ["torrents"] });

      if (
        previousTorrents &&
        (newAction.action === "addtags" || newAction.action === "removetags") &&
        newAction.tagIds &&
        newAction.torrentIds
      ) {
        const idSet = new Set(newAction.torrentIds);
        const tagIdSet = new Set(newAction.tagIds);
        queryClient.setQueryData<Torrent[]>(["torrents"], (old) => {
          if (!old) return [];
          return old.map((tor) => {
            if (!idSet.has(tor.id)) return tor;
            const currentTags = tor.tagIds || [];
            let nextTags: number[];
            if (newAction.action === "addtags") {
              const combined = new Set([
                ...currentTags,
                ...(newAction.tagIds ?? []),
              ]);
              nextTags = Array.from(combined);
            } else {
              nextTags = currentTags.filter((t) => !tagIdSet.has(t));
            }
            return { ...tor, tagIds: nextTags };
          });
        });
      }
      return { previousTorrents };
    },
    onError: (_err, _newAction, context) => {
      if (context?.previousTorrents) {
        queryClient.setQueryData(["torrents"], context.previousTorrents);
      }
    },
    onSuccess: (result, action) => {
      if (action.action === "delete") {
        const deletedIds = new Set(
          result.succeededIds ?? action.torrentIds,
        );
        queryClient.setQueryData<Torrent[]>(["torrents"], (current) =>
          current?.filter((torrent) => !deletedIds.has(torrent.id)) ?? [],
        );
      }
    },
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["seeding"] });
      void queryClient.invalidateQueries({ queryKey: ["tags"] });
    },
  });
}

export function useActivePeers() {
  const interval = useRefetchInterval();
  return useQuery<PeerConnectionLogEntry[]>({
    queryKey: ["peerlog", "active"],
    queryFn: () => apiClient.get("/peerlog/active"),
    refetchInterval: interval,
  });
}

export function useDownloadHistory(params?: {
  query?: string;
  status?: string;
  limit?: number;
  startDate?: string;
  endDate?: string;
}) {
  const interval = useRefetchInterval();
  const searchParams = new URLSearchParams();
  if (params?.query) searchParams.set("query", params.query);
  if (params?.status) searchParams.set("status", params.status);
  if (params?.limit) searchParams.set("limit", String(params.limit));
  if (params?.startDate) searchParams.set("startDate", params.startDate);
  if (params?.endDate) searchParams.set("endDate", params.endDate);
  const queryString = searchParams.toString();

  return useQuery<DownloadHistoryEntry[]>({
    queryKey: [
      "downloadhistory",
      params?.query,
      params?.status,
      params?.limit,
      params?.startDate,
      params?.endDate,
    ],
    queryFn: () =>
      apiClient.get(`/downloadhistory${queryString ? `?${queryString}` : ""}`),
    refetchInterval: interval,
  });
}

export function useReAddHistoryTorrent() {
  const queryClient = useQueryClient();
  return useMutation<Torrent, Error, number>({
    mutationFn: (id: number) => apiClient.post(`/downloadhistory/${id}/readd`),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useDeleteHistoryTorrent() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean }, Error, number>({
    mutationFn: (id: number) => apiClient.delete(`/downloadhistory/${id}`),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
    },
  });
}

export function useClearDownloadHistory() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; clearedCount: number }, Error, undefined>({
    mutationFn: () => apiClient.delete("/downloadhistory"),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
    },
  });
}

export function useEnrichHistoryTorrent() {
  const queryClient = useQueryClient();
  return useMutation<DownloadHistoryEntry, Error, number>({
    mutationFn: (id: number) => apiClient.post(`/downloadhistory/${id}/enrich`),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
    },
  });
}

export function useEnrichAllHistory() {
  const queryClient = useQueryClient();
  return useMutation<{ message: string }, Error, undefined>({
    mutationFn: () => apiClient.post("/downloadhistory/enrich-all"),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
    },
  });
}

export function useReconcileDownloadHistory() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; processedCount: number }, Error, undefined>(
    {
      mutationFn: () => apiClient.post("/downloadhistory/reconcile"),
      onSuccess: () => {
        void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
        void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      },
    },
  );
}

export function useIndexerSearch(
  params: { query: string; category?: string; indexerId?: number },
  enabled = true,
) {
  const searchParams = new URLSearchParams();
  searchParams.set("query", params.query);
  if (params.category) searchParams.set("category", params.category);
  if (params.indexerId) searchParams.set("indexerId", String(params.indexerId));
  const queryString = searchParams.toString();

  return useQuery<ReleaseInfo[]>({
    queryKey: [
      "indexers",
      "search",
      params.query,
      params.category,
      params.indexerId,
    ],
    queryFn: async () => {
      const data = await apiClient.get<
        ReleaseInfo[] | { results?: ReleaseInfo[] }
      >(`/indexers/search?${queryString}`);
      return Array.isArray(data) ? data : (data.results ?? []);
    },
    enabled: enabled && Boolean(params.query.trim()),
    staleTime: 30_000,
  });
}

export function useDownloadIndexerRelease() {
  const queryClient = useQueryClient();
  return useMutation<Torrent, Error, DownloadReleaseRequest>({
    mutationFn: (req) => apiClient.post("/indexers/download", req),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["downloadhistory"] });
    },
  });
}

export function useTrackerBoostStatus() {
  const interval = useRefetchInterval(10_000);
  return useQuery<TrackerBoostStatusSummary>({
    queryKey: ["trackerboost", "status"],
    queryFn: () => apiClient.get("/trackerboost/status"),
    refetchInterval: interval,
  });
}

export function useTrackerBoostTrackers() {
  return useQuery<TrackerBoostTracker[]>({
    queryKey: ["trackerboost", "trackers"],
    queryFn: () => apiClient.get("/trackerboost/trackers"),
  });
}

export function useInspectTorrentTrackers(torrentId: number, enabled = true) {
  return useQuery<TorrentTrackerInspectionResult>({
    queryKey: ["trackerboost", "check", torrentId],
    queryFn: () => apiClient.get(`/trackerboost/check/${torrentId}`),
    enabled: enabled && torrentId > 0,
  });
}

export function useInspectHashTrackers(
  infoHash: string,
  name = "",
  enabled = true,
) {
  return useQuery<TorrentTrackerInspectionResult>({
    queryKey: ["trackerboost", "check-hash", infoHash],
    queryFn: () => {
      const search = name ? `?name=${encodeURIComponent(name)}` : "";
      return apiClient.get(`/trackerboost/check-hash/${infoHash}${search}`);
    },
    enabled: enabled && Boolean(infoHash),
  });
}

export function useTrackerBoostSettings() {
  return useQuery<TrackerBoostSettings>({
    queryKey: ["trackerboost", "settings"],
    queryFn: () => apiClient.get("/trackerboost/settings"),
  });
}

export function useUpdateTrackerBoostSettings() {
  const queryClient = useQueryClient();
  return useMutation<TrackerBoostSettings, Error, TrackerBoostSettings>({
    mutationFn: (settings) => apiClient.put("/trackerboost/settings", settings),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

export function useTrackerBoostMatrix() {
  const interval = useRefetchInterval(15_000);
  return useQuery<TrackerCrossMatrixResult>({
    queryKey: ["trackerboost", "matrix"],
    queryFn: () => apiClient.get("/trackerboost/matrix"),
    refetchInterval: interval,
  });
}

export function useScanTrackerBoostTrackers() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; testedCount: number }, Error, undefined>({
    mutationFn: () => apiClient.post("/trackerboost/scan"),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

export function useHarvestDownloadTrackers() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; harvestedCount: number }, Error, undefined>(
    {
      mutationFn: () => apiClient.post("/trackerboost/harvest/downloads"),
      onSuccess: () => {
        void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      },
    },
  );
}

export function useHarvestProwlarrTrackers() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; harvestedCount: number }, Error, undefined>(
    {
      mutationFn: () => apiClient.post("/trackerboost/harvest/prowlarr"),
      onSuccess: () => {
        void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      },
    },
  );
}

export function useHarvestFeedTrackers() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; harvestedCount: number }, Error, undefined>(
    {
      mutationFn: () => apiClient.post("/trackerboost/harvest/feeds"),
      onSuccess: () => {
        void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      },
    },
  );
}

export function useBoostTorrent() {
  const queryClient = useQueryClient();
  return useMutation<SwarmBoostResult, Error, number>({
    mutationFn: (torrentId) =>
      apiClient.post(`/trackerboost/boost/${torrentId}`),
    onSuccess: (_, torrentId) => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      void queryClient.invalidateQueries({
        queryKey: ["trackerboost", "check", torrentId],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({
        queryKey: ["torrents", torrentId, "trackers"],
      });
    },
  });
}

export function useBoostHash() {
  const queryClient = useQueryClient();
  return useMutation<
    SwarmBoostResult,
    Error,
    { infoHash: string; name?: string }
  >({
    mutationFn: (vars) => {
      const search = vars.name ? `?name=${encodeURIComponent(vars.name)}` : "";
      return apiClient.post(
        `/trackerboost/boost-hash/${vars.infoHash}${search}`,
      );
    },
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      void queryClient.invalidateQueries({
        queryKey: ["trackerboost", "check-hash", vars.infoHash],
      });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useInjectTrackerToTorrent() {
  const queryClient = useQueryClient();
  return useMutation<
    SwarmBoostResult,
    Error,
    { torrentId?: number; infoHash?: string; trackerUrl: string }
  >({
    mutationFn: (payload) => apiClient.post("/trackerboost/inject", payload),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      if (vars.torrentId) {
        void queryClient.invalidateQueries({
          queryKey: ["trackerboost", "check", vars.torrentId],
        });
        void queryClient.invalidateQueries({
          queryKey: ["torrents", vars.torrentId, "trackers"],
        });
      }
      if (vars.infoHash) {
        void queryClient.invalidateQueries({
          queryKey: ["trackerboost", "check-hash", vars.infoHash],
        });
      }
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useBoostAllTorrents() {
  const queryClient = useQueryClient();
  return useMutation<SwarmBoostResult[], Error, undefined>({
    mutationFn: () => apiClient.post("/trackerboost/boost-all"),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    },
  });
}

export function useAddTrackerBoostTracker() {
  const queryClient = useQueryClient();
  return useMutation<TrackerBoostTracker, Error, { url: string }>({
    mutationFn: (payload) => apiClient.post("/trackerboost/trackers", payload),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

export function useDeleteTrackerBoostTracker() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean }, Error, number>({
    mutationFn: (id) => apiClient.delete(`/trackerboost/trackers/${id}`),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

export function useBulkImportTrackerBoostTrackers() {
  const queryClient = useQueryClient();
  return useMutation<
    { success: boolean; importedCount: number },
    Error,
    { trackersText: string }
  >({
    mutationFn: (payload) =>
      apiClient.post("/trackerboost/trackers/bulk", payload),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
    },
  });
}

// Aliases for backward compatibility
export const useDownloadPlusPlusStatus = useTrackerBoostStatus;
export const useDownloadPlusPlusTrackers = useTrackerBoostTrackers;
export const useScanDownloadPlusPlusTrackers = useScanTrackerBoostTrackers;
export const useAddDownloadPlusPlusTracker = useAddTrackerBoostTracker;
export const useDeleteDownloadPlusPlusTracker = useDeleteTrackerBoostTracker;
export const useBulkImportDownloadPlusPlusTrackers =
  useBulkImportTrackerBoostTrackers;

export function useTrackerMetrics(refetchInterval: number | false = 4000) {
  const interval = useRefetchInterval(
    refetchInterval === false ? 0 : refetchInterval,
  );
  return useQuery<TrackerMetric[]>({
    queryKey: ["trackermetrics"],
    queryFn: () => apiClient.get("/trackermetrics"),
    refetchInterval: refetchInterval === false ? false : interval,
  });
}

export function useTrackerMetricsSummary(
  refetchInterval: number | false = 4000,
) {
  const interval = useRefetchInterval(
    refetchInterval === false ? 0 : refetchInterval,
  );
  return useQuery<TrackerMetricsSummary>({
    queryKey: ["trackermetrics", "summary"],
    queryFn: () => apiClient.get("/trackermetrics/summary"),
    refetchInterval: refetchInterval === false ? false : interval,
  });
}

export function useTrackerMetric(id: number) {
  return useQuery<TrackerMetric>({
    queryKey: ["trackermetrics", id],
    queryFn: () => apiClient.get(`/trackermetrics/${id}`),
    enabled: id > 0,
  });
}

export function useTrackerMetricHistory(id: number, hours = 24) {
  return useQuery<TrackerMetricSnapshot[]>({
    queryKey: ["trackermetrics", id, "history", hours],
    queryFn: () =>
      apiClient.get(`/trackermetrics/${id}/history?hours=${hours}`),
    enabled: id > 0,
  });
}

export function useResetTrackerMetric() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; message: string }, Error, number>({
    mutationFn: (id: number) =>
      apiClient.post(`/trackermetrics/${id}/reset`, {}),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackermetrics"] });
    },
  });
}

export function useDeleteTrackerMetric() {
  const queryClient = useQueryClient();
  return useMutation<{ success: boolean; message: string }, Error, number>({
    mutationFn: (id: number) => apiClient.delete(`/trackermetrics/${id}`),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["trackermetrics"] });
    },
  });
}

export function useTorrentEngines() {
  const interval = useRefetchInterval(10_000);
  return useQuery<TorrentEngine[]>({
    queryKey: ["torrentengine", "list"],
    queryFn: () => apiClient.get("/torrentengine"),
    refetchInterval: interval,
  });
}

export function useActiveTorrentEngine() {
  const interval = useRefetchInterval(3_000);
  return useQuery<ActiveEngineStatus>({
    queryKey: ["torrentengine", "active"],
    queryFn: () => apiClient.get("/torrentengine/active"),
    refetchInterval: interval,
  });
}

export function useSwitchTorrentEngine() {
  const queryClient = useQueryClient();
  return useMutation<SwitchEngineResult, Error, SwitchEngineRequest>({
    mutationFn: (req: SwitchEngineRequest) => {
      const params = req.version
        ? `?version=${encodeURIComponent(req.version)}`
        : "";
      return apiClient.post(`/torrentengine/switch${params}`, req);
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrentengine"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["config"] });
    },
  });
}

export function useSwitchTorrentEngineVersion() {
  const queryClient = useQueryClient();
  return useMutation<SwitchEngineResult, Error, SwitchEngineVersionRequest>({
    mutationFn: (req: SwitchEngineVersionRequest) =>
      apiClient.post("/torrentengine/version", req),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["torrentengine"] });
      void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      void queryClient.invalidateQueries({ queryKey: ["config"] });
    },
  });
}

export function useProbeTorrentEngine() {
  return useMutation<
    EngineProbeResult,
    Error,
    { engineId: string; version?: string } | string
  >({
    mutationFn: (arg: { engineId: string; version?: string } | string) => {
      const engineId = typeof arg === "string" ? arg : arg.engineId;
      const version = typeof arg === "object" ? arg.version : undefined;
      const params = version ? `?version=${encodeURIComponent(version)}` : "";
      return apiClient.post(`/torrentengine/${engineId}/probe${params}`, {});
    },
  });
}

export function useSubsystems() {
  const interval = useRefetchInterval(10_000);
  return useQuery<SubsystemOverview[]>({
    queryKey: ["subsystems"],
    queryFn: () => apiClient.get("/subsystems"),
    refetchInterval: interval,
  });
}

export function useSubsystemDetails(subsystemId: string) {
  const interval = useRefetchInterval(10_000);
  return useQuery<SubsystemOverview>({
    queryKey: ["subsystems", subsystemId],
    queryFn: () => apiClient.get(`/subsystems/${subsystemId}`),
    enabled: !!subsystemId,
    refetchInterval: interval,
  });
}

export function useSwitchSubsystem() {
  const queryClient = useQueryClient();
  return useMutation<SwitchSubsystemResult, Error, SwitchSubsystemRequest>({
    mutationFn: (req: SwitchSubsystemRequest) =>
      apiClient.post(`/subsystems/${req.subsystemId}/switch`, {
        providerId: req.providerId,
      }),
    onSuccess: (_, req) => {
      void queryClient.invalidateQueries({ queryKey: ["subsystems"] });
      void queryClient.invalidateQueries({
        queryKey: ["subsystems", req.subsystemId],
      });
      void queryClient.invalidateQueries({ queryKey: ["config"] });
      if (req.subsystemId === "bittorrent") {
        void queryClient.invalidateQueries({ queryKey: ["torrentengine"] });
        void queryClient.invalidateQueries({ queryKey: ["torrents"] });
      }
    },
  });
}

export function useProbeSubsystemProvider() {
  return useMutation<
    SubsystemProbeResult,
    Error,
    { subsystemId: string; providerId: string }
  >({
    mutationFn: (vars) =>
      apiClient.post(
        `/subsystems/${vars.subsystemId}/probe/${vars.providerId}`,
        {},
      ),
  });
}

export function useTorrentEngineMetrics(
  refetchInterval: number | false = 2000,
) {
  const interval = useRefetchInterval(
    refetchInterval === false ? 0 : refetchInterval,
  );
  return useQuery<TorrentEngineMetrics>({
    queryKey: ["system", "resources", "engine"],
    queryFn: () => apiClient.get("/system/resources/engine"),
    refetchInterval: refetchInterval === false ? false : interval,
  });
}

export function usePerTorrentMetrics(refetchInterval: number | false = 2000) {
  const interval = useRefetchInterval(
    refetchInterval === false ? 0 : refetchInterval,
  );
  return useQuery<TorrentResourceMetrics[]>({
    queryKey: ["system", "resources", "torrents"],
    queryFn: () => apiClient.get("/system/resources/torrents"),
    refetchInterval: refetchInterval === false ? false : interval,
  });
}

export function useTorrentResourceMetrics(
  id: number,
  refetchInterval: number | false = 2000,
) {
  const interval = useRefetchInterval(
    refetchInterval === false ? 0 : refetchInterval,
  );
  return useQuery<TorrentResourceMetrics>({
    queryKey: ["system", "resources", "torrents", id],
    queryFn: () => apiClient.get(`/system/resources/torrents/${id}`),
    refetchInterval: refetchInterval === false ? false : interval,
    enabled: id > 0,
  });
}
