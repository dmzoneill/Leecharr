export class TimeoutError extends Error {
  constructor(message = "Operation timed out") {
    super(message);
    this.name = "TimeoutError";
  }
}

export function withTimeout<T>(
  promise: Promise<T>,
  timeoutMs: number,
  message?: string,
): Promise<T> {
  let timer: ReturnType<typeof setTimeout> | undefined;

  const clearTimer = () => {
    if (timer !== undefined) {
      clearTimeout(timer);
      timer = undefined;
    }
  };

  return new Promise<T>((resolve, reject) => {
    timer = setTimeout(() => {
      timer = undefined;
      reject(new TimeoutError(message));
    }, timeoutMs);

    promise.then(
      (value) => {
        clearTimer();
        resolve(value);
      },
      (error: unknown) => {
        clearTimer();
        reject(error);
      },
    );
  });
}
