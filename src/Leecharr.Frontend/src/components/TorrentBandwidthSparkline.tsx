import React, { useEffect, useRef } from "react";
import { formatSpeed } from "../utils/formatters";
import {
  isTelemetryStale,
  useTorrentStore,
  type TorrentTelemetry,
} from "../stores/useTorrentStore";

const MAX_SAMPLES = 48;
const FRAME_INTERVAL_MS = 1000 / 24;
const UPLOAD_COLOR = "#c8a84e";
const DOWNLOAD_COLOR = "#35c987";

const UPLOAD_FILL = "rgba(200, 168, 78, 0.32)";
const DOWNLOAD_FILL = "rgba(53, 201, 135, 0.28)";

export type BandwidthSample = {
  timestamp: number;
  upload: number;
  download: number;
};

type RenderTarget = {
  canvas: HTMLCanvasElement;
  history: React.MutableRefObject<BandwidthSample[]>;
  dirty: React.MutableRefObject<boolean>;
  animated: React.MutableRefObject<boolean>;
};

type ChartPoint = {
  x: number;
  downloadY: number;
  totalY: number;
};

const targets = new Set<RenderTarget>();
const historyByTorrent = new Map<number, BandwidthSample[]>();
let animationFrame = 0;
let lastFrameAt = 0;

export function getTorrentHistory(torrentId: number): BandwidthSample[] {
  const existing = historyByTorrent.get(torrentId);
  if (existing) {
    return existing;
  }

  const history: BandwidthSample[] = [];
  historyByTorrent.set(torrentId, history);
  return history;
}

export function appendBandwidthSample(
  history: BandwidthSample[],
  nextSample: BandwidthSample,
  maxSamples = MAX_SAMPLES,
): BandwidthSample[] {
  const previous = history[history.length - 1];
  if (
    previous &&
    previous.upload === nextSample.upload &&
    previous.download === nextSample.download &&
    nextSample.timestamp - previous.timestamp < 250
  ) {
    return history;
  }

  return [...history, nextSample].slice(-maxSamples);
}

function drawTarget(target: RenderTarget, timestamp: number): void {
  const { canvas, history } = target;
  const rect = canvas.getBoundingClientRect();
  if (rect.width <= 0 || rect.height <= 0) {
    return;
  }

  const dpr = Math.min(window.devicePixelRatio || 1, 2);
  const width = Math.max(1, Math.round(rect.width * dpr));
  const height = Math.max(1, Math.round(rect.height * dpr));
  if (canvas.width !== width || canvas.height !== height) {
    canvas.width = width;
    canvas.height = height;
    target.dirty.current = true;
  }

  const context = canvas.getContext("2d");
  if (!context) {
    return;
  }

  context.setTransform(dpr, 0, 0, dpr, 0, 0);
  context.clearRect(0, 0, rect.width, rect.height);

  const samples = history.current;
  if (samples.length === 0) {
    return;
  }

  const maxSpeed = Math.max(
    1,
    ...samples.map((sample) => sample.upload + sample.download),
  );
  const left = 6;
  const right = Math.max(left + 1, rect.width - 6);
  const top = 5;
  const bottom = Math.max(top + 1, rect.height - 5);
  const chartWidth = right - left;
  const chartHeight = bottom - top;

  const xPositions = getSparklineSamplePositions(
    samples.length,
    chartWidth,
    left,
    MAX_SAMPLES,
  );
  const points: ChartPoint[] = samples.map((sample, index) => {
    const download = animatedValue(sample.download, index, timestamp);
    const total = download + animatedValue(sample.upload, index, timestamp);
    return {
      x: xPositions[index] ?? right,
      downloadY: bottom - (download / maxSpeed) * chartHeight,
      totalY: bottom - (total / maxSpeed) * chartHeight,
    };
  });

  context.lineWidth = 1.5;
  context.lineJoin = "round";
  context.lineCap = "round";
  context.globalCompositeOperation = "source-over";

  drawStackedArea(context, points, bottom, DOWNLOAD_FILL, "downloadY");
  drawStackedArea(context, points, bottom, UPLOAD_FILL, "totalY", "downloadY");
  drawBoundary(context, points, "downloadY", DOWNLOAD_COLOR, 0.78);
  drawBoundary(context, points, "totalY", UPLOAD_COLOR, 0.92);

  context.globalCompositeOperation = "source-over";
  context.globalAlpha = 1;
  target.dirty.current = false;
}

export function getSparklineSamplePositions(
  sampleCount: number,
  chartWidth: number,
  left = 0,
  maxSamples = MAX_SAMPLES,
): number[] {
  if (sampleCount <= 0 || maxSamples <= 0) {
    return [];
  }

  const count = Math.min(Math.floor(sampleCount), Math.floor(maxSamples));
  const right = left + chartWidth;
  if (count <= 0) {
    return [];
  }
  if (maxSamples === 1) {
    return [right];
  }

  const spacing = chartWidth / (maxSamples - 1);
  return Array.from(
    { length: count },
    (_, index) => right - (count - 1 - index) * spacing,
  );
}

function animatedValue(
  value: number,
  index: number,
  timestamp: number,
): number {
  const movement =
    value > 0 ? Math.sin(timestamp / 420 + index * 0.45) * 0.025 : 0;
  return Math.max(0, value * (1 + movement));
}

function drawStackedArea(
  context: CanvasRenderingContext2D,
  points: ChartPoint[],
  bottom: number,
  fillStyle: string,
  topKey: "downloadY" | "totalY",
  baseKey?: "downloadY",
): void {
  if (points.length === 0) {
    return;
  }

  context.globalAlpha = 1;
  context.fillStyle = fillStyle;
  context.beginPath();
  const first = points[0];
  context.moveTo(first.x, baseKey ? first[baseKey] : bottom);
  points.forEach((point) => {
    context.lineTo(point.x, point[topKey]);
  });
  for (let index = points.length - 1; index >= 0; index -= 1) {
    const point = points[index];
    context.lineTo(point.x, baseKey ? point[baseKey] : bottom);
  }
  context.closePath();
  context.fill();
}

function drawBoundary(
  context: CanvasRenderingContext2D,
  points: ChartPoint[],
  key: "downloadY" | "totalY",
  strokeStyle: string,
  alpha: number,
): void {
  if (points.length === 0) {
    return;
  }

  context.strokeStyle = strokeStyle;
  context.globalAlpha = alpha;
  context.beginPath();
  points.forEach((point, index) => {
    if (index === 0) {
      context.moveTo(point.x, point[key]);
    } else {
      context.lineTo(point.x, point[key]);
    }
  });
  context.stroke();
}

function ensureAnimationLoop(): void {
  if (animationFrame || typeof window === "undefined") {
    return;
  }

  const render = (timestamp: number) => {
    animationFrame = 0;
    if (targets.size === 0) {
      return;
    }

    if (timestamp - lastFrameAt >= FRAME_INTERVAL_MS) {
      let shouldContinue = false;
      for (const target of targets) {
        if (target.animated.current || target.dirty.current) {
          drawTarget(target, timestamp);
        }
        shouldContinue ||= target.animated.current || target.dirty.current;
      }
      lastFrameAt = timestamp;
      if (!shouldContinue) {
        return;
      }
    }

    animationFrame = window.requestAnimationFrame(render);
  };

  animationFrame = window.requestAnimationFrame(render);
}

function registerTarget(target: RenderTarget): () => void {
  targets.add(target);
  ensureAnimationLoop();

  return () => {
    targets.delete(target);
    if (targets.size === 0 && animationFrame && typeof window !== "undefined") {
      window.cancelAnimationFrame(animationFrame);
      animationFrame = 0;
      lastFrameAt = 0;
    }
  };
}

function toNonNegativeSpeed(value: number | undefined): number {
  return typeof value === "number" && Number.isFinite(value)
    ? Math.max(0, value)
    : 0;
}

export function effectiveTelemetry(
  telemetry: TorrentTelemetry | undefined,
  fallbackUploadSpeed: number,
  fallbackDownloadSpeed: number,
): { upload: number; download: number; status?: string; animate: boolean } {
  if (!telemetry || isTelemetryStale(telemetry)) {
    return {
      upload: toNonNegativeSpeed(fallbackUploadSpeed),
      download: toNonNegativeSpeed(fallbackDownloadSpeed),
      animate: false,
    };
  }

  const status = telemetry.status?.toLowerCase();
  if (
    status === "paused" ||
    status === "stopped" ||
    status === "error" ||
    status === "queued"
  ) {
    return { upload: 0, download: 0, status: telemetry.status, animate: false };
  }

  const upload = toNonNegativeSpeed(
    telemetry.uploadSpeed ?? fallbackUploadSpeed,
  );
  const download = toNonNegativeSpeed(
    telemetry.downloadSpeed ?? fallbackDownloadSpeed,
  );
  return {
    upload,
    download,
    status: telemetry.status,
    animate: upload > 0 || download > 0,
  };
}

export interface TorrentBandwidthSparklineProps {
  torrentId: number;
  fallbackUploadSpeed?: number;
  fallbackDownloadSpeed?: number;
  className?: string;
  style?: React.CSSProperties;
  showValues?: boolean;
  ariaLabel?: string;
}

export const TorrentBandwidthSparkline =
  React.memo<TorrentBandwidthSparklineProps>(
    ({
      torrentId,
      fallbackUploadSpeed = 0,
      fallbackDownloadSpeed = 0,
      className,
      style,
      showValues = false,
      ariaLabel,
    }) => {
      const canvasRef = useRef<HTMLCanvasElement>(null);
      const historyRef = useRef<BandwidthSample[]>(
        getTorrentHistory(torrentId),
      );
      const dirtyRef = useRef(true);
      const animatedRef = useRef(false);
      const telemetry = useTorrentStore((state) => state.telemetry[torrentId]);
      const effective = effectiveTelemetry(
        telemetry,
        fallbackUploadSpeed,
        fallbackDownloadSpeed,
      );

      useEffect(() => {
        historyRef.current = getTorrentHistory(torrentId);
        dirtyRef.current = true;
      }, [torrentId]);

      useEffect(() => {
        const nextSample = {
          timestamp: Date.now(),
          upload: effective.upload,
          download: effective.download,
        };
        animatedRef.current = effective.animate;
        historyRef.current = appendBandwidthSample(
          historyRef.current,
          nextSample,
        );
        historyByTorrent.set(torrentId, historyRef.current);
        dirtyRef.current = true;
        ensureAnimationLoop();
      }, [effective.animate, effective.download, effective.upload, torrentId]);

      useEffect(() => {
        const canvas = canvasRef.current;
        if (!canvas) {
          return undefined;
        }

        const target: RenderTarget = {
          canvas,
          history: historyRef,
          dirty: dirtyRef,
          animated: animatedRef,
        };
        const unregister = registerTarget(target);
        const observer =
          typeof ResizeObserver === "undefined"
            ? undefined
            : new ResizeObserver(() => {
                dirtyRef.current = true;
                ensureAnimationLoop();
              });
        observer?.observe(canvas);

        return () => {
          observer?.disconnect();
          unregister();
        };
      }, []);

      const latest = historyRef.current[historyRef.current.length - 1];
      const label =
        ariaLabel ??
        `Upload ${formatSpeed(latest?.upload ?? effective.upload)}, download ${formatSpeed(latest?.download ?? effective.download)}`;

      return (
        <span
          className={className}
          style={{
            position: "relative",
            display: "block",
            overflow: "hidden",
            pointerEvents: "none",
            ...style,
          }}
          role="img"
          aria-label={label}
        >
          <canvas
            ref={canvasRef}
            aria-hidden="true"
            style={{ display: "block", width: "100%", height: "100%" }}
          />
          {showValues && (
            <span
              aria-hidden="true"
              style={{
                position: "absolute",
                right: 6,
                bottom: 3,
                display: "flex",
                gap: 8,
                fontSize: 10,
                lineHeight: 1,
                textShadow: "0 1px 3px rgba(0,0,0,.9)",
                whiteSpace: "nowrap",
              }}
            >
              <span style={{ color: DOWNLOAD_COLOR }}>
                ↓ {formatSpeed(latest?.download ?? effective.download)}
              </span>
              <span style={{ color: UPLOAD_COLOR }}>
                ↑ {formatSpeed(latest?.upload ?? effective.upload)}
              </span>
            </span>
          )}
        </span>
      );
    },
  );

TorrentBandwidthSparkline.displayName = "TorrentBandwidthSparkline";
