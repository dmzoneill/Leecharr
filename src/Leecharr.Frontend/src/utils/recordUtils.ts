/**
 * Reads an own (non-inherited) property from a plain record.
 *
 * Unlike `record[key]`, this never resolves keys from the prototype chain
 * (for example `"constructor"` or `"__proto__"`), so it is safe to use with
 * keys that come from data rather than code.
 */
export function ownValue<V>(
  record: Readonly<Partial<Record<PropertyKey, V>>>,
  key: PropertyKey,
): V | undefined {
  const descriptor = Object.getOwnPropertyDescriptor(record, key);
  return descriptor?.value as V | undefined;
}

/**
 * Returns a shallow copy of a plain record without the entry for `key`.
 */
export function withoutKey<V>(
  record: Readonly<Partial<Record<PropertyKey, V>>>,
  key: PropertyKey,
): Record<string, V> {
  return Object.fromEntries(
    Object.entries(record).filter(([entryKey]) => entryKey !== String(key)),
  ) as Record<string, V>;
}
