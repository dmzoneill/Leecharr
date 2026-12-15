# CUDA Execution Provider Source Port Design

## Goal

Add an optional CUDA-backed ONNX Runtime path for `OnnxLocalAiProvider` without making the base Leecharr image GPU-dependent or changing the existing provider contract. CPU execution remains the default fallback.

## Proposed shape

```text
OnnxLocalAiProvider
  -> OnnxSessionFactory
       -> CudaOnnxSessionFactory (when configured and available)
       -> CpuOnnxSessionFactory (fallback)
  -> model-specific inference adapter
  -> existing IAiEngineProvider methods
```

The provider should own no CUDA handles directly. CUDA initialization and provider options belong in a session factory so the same inference code works with CPU and CUDA sessions.

## Configuration

Add configuration values with safe defaults:

- `OnnxExecutionProvider`: `Auto`, `Cpu`, or `Cuda`
- `OnnxCudaDeviceId`: integer, default `0`
- `OnnxCudaMemoryLimitMb`: optional limit
- `OnnxCudaArenaExtendStrategy`: optional runtime setting
- Existing `OnnxModelPath` remains unchanged

`Auto` attempts CUDA only when the native CUDA EP dependencies can be loaded and the requested device is present. If initialization fails, it logs a warning and creates a CPU session. `Cuda` should report an unhealthy probe instead of silently claiming GPU execution when CUDA is unavailable.

## Dependency and packaging strategy

Keep CUDA dependencies out of the main project output. Introduce a separate optional adapter project or build configuration that references the ONNX Runtime CUDA package and publishes native CUDA EP assets only for supported RID/runtime combinations. The base `Leecharr.Core` project should reference the provider-neutral ONNX Runtime package only.

Container images should have separate CPU and CUDA variants:

- CPU image: existing runtime plus managed ONNX Runtime CPU assets.
- CUDA image: matching application image plus the CUDA/cuDNN libraries required by the selected ONNX Runtime version.

The CUDA image must pin compatible CUDA, cuDNN, driver, and ONNX Runtime versions. Do not copy arbitrary host libraries into the image. Document the minimum NVIDIA driver and use `NVIDIA_VISIBLE_DEVICES` for device selection.

## Session lifecycle

1. Validate the model path and execution-provider setting.
2. Build session options once per model/configuration tuple.
3. Append the CUDA execution provider with the configured device ID and options.
4. Create the session and expose the selected provider in health metadata.
5. Cache the session behind a keyed, thread-safe lazy value.
6. Dispose and recreate the session when model path or provider configuration changes.

The first inference should not race session creation. A failed CUDA session creation in `Auto` mode must dispose all partially created resources before retrying with CPU.

## Probe and observability

`ProbeHealthAsync` should distinguish:

- `Cuda`: available and selected
- `Cpu`: available and selected
- `CudaUnavailableCpuFallback`: usable, but CUDA initialization failed
- `ModelMissing` or `ModelInvalid`

Include selected provider, device ID, model path, model metadata, and initialization latency. Never report CUDA merely because a CUDA preference was configured. Log the native-load exception once per configuration generation, with actionable guidance and without dumping secrets or full model inputs.

## Inference adapter

Introduce a narrow adapter around `InferenceSession.Run`. The adapter should centralize input/output name lookup, tensor shape validation, disposal of `NamedOnnxValue` and output tensors, and cancellation boundaries. Existing heuristic behavior remains available when the model is absent, invalid, or an operation fails, subject to the provider's fallback policy.

Do not mix model-specific tensor contracts into the CUDA selection layer. A model manifest or strongly typed adapter should define input names, output names, data types, and supported operations.

## Tests

Add tests for:

- CPU selection when `OnnxExecutionProvider=Cpu`.
- CUDA selection when the CUDA factory reports availability.
- `Auto` fallback after CUDA native-load/session failure.
- Strict failure for `Cuda` when CUDA is unavailable.
- Device ID and options passed to the factory.
- Session cache reuse and recreation after configuration changes.
- Health status and selected-provider reporting.
- Disposal after failed initialization.
- Concurrent first-use initialization.

Use an injectable `IOnnxSessionFactory` and fake session in unit tests. Keep one optional GPU integration test outside the default test suite, gated by an explicit environment variable and a detected CUDA device.

## Rollout

1. Land provider-neutral interfaces, configuration, health states, and CPU implementation.
2. Add the CUDA factory behind `Auto`, with CPU fallback and no default behavior change.
3. Publish and validate a CUDA image on supported NVIDIA hardware.
4. Enable CUDA only through explicit configuration in deployment examples.
5. Promote CUDA support after model correctness, resource usage, and restart behavior are verified.

## Non-goals

- Replacing the ONNX model or defining a new model format.
- Supporting arbitrary GPU vendors through the CUDA path.
- Making CUDA a hard dependency of the server.
- Exposing CUDA handles or ONNX Runtime types through `IAiEngineProvider`.
