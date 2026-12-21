import { describe, it } from "node:test";
import assert from "node:assert/strict";

import {
  POPCOUNT_8,
  decodeBase64Bitfield,
  setPieceRangeInPlace,
  setPieceRangesInPlace,
  setPieceBitInPlace,
  setPieceBitsInPlace,
  setPieceRanges,
  setPieceBit,
  setPieceBits,
  mergeBitfields,
  isPieceVerifiedInBitfield,
  countVerifiedPieces,
  binBitfieldBlocks,
} from "./pieceMapUtils";

void describe("pieceMapUtils", () => {
  void it("precomputes POPCOUNT_8 accurately", () => {
    assert.strictEqual(POPCOUNT_8[0], 0);
    assert.strictEqual(POPCOUNT_8[0x0f], 4);
    assert.strictEqual(POPCOUNT_8[0xff], 8);
  });

  void it("decodes base64 bitfields and rejects invalid input", () => {
    const decoded = decodeBase64Bitfield(btoa("\xff\x80"));
    assert.ok(decoded !== null);
    assert.deepStrictEqual(Array.from(decoded), [0xff, 0x80]);
    assert.strictEqual(decodeBase64Bitfield(null), null);
    assert.strictEqual(decodeBase64Bitfield(""), null);
    assert.strictEqual(decodeBase64Bitfield("!!!not-base64!!!"), null);
  });

  void it("sets piece ranges and bits in-place and with allocation", () => {
    const buf = new Uint8Array(4);
    setPieceRangeInPlace(buf, 1, 3);
    assert.strictEqual(buf[0], 0b01110000);

    setPieceRangeInPlace(buf, 6, 25);
    assert.strictEqual(buf[0], 0b01110011);
    assert.strictEqual(buf[1], 0xff);
    assert.strictEqual(buf[2], 0xff);
    assert.strictEqual(buf[3], 0b11000000);

    const buf2 = new Uint8Array(2);
    setPieceRangesInPlace(buf2, [
      [0, 1],
      [14, 15],
    ]);
    assert.deepStrictEqual(Array.from(buf2), [0b11000000, 0b00000011]);

    setPieceBitInPlace(buf2, 7);
    assert.strictEqual(buf2[0], 0b11000001);

    setPieceBitsInPlace(buf2, [8, 9]);
    assert.strictEqual(buf2[1], 0b11000011);

    const allocated = setPieceRanges(undefined, [[0, 9]]);
    assert.strictEqual(allocated.length, 2);
    assert.strictEqual(countVerifiedPieces(allocated), 10);

    const withBit = setPieceBit(allocated, 16);
    assert.strictEqual(withBit.length, 3);
    assert.strictEqual(isPieceVerifiedInBitfield(withBit, 16), true);
    assert.strictEqual(isPieceVerifiedInBitfield(withBit, 17), false);

    const withBits = setPieceBits(undefined, [0, 7, 15]);
    assert.strictEqual(countVerifiedPieces(withBits), 3);
  });

  void it("merges bitfields and bins visual blocks", () => {
    const merged = mergeBitfields(
      new Uint8Array([0b10100000]),
      new Uint8Array([0b01010000, 0xff]),
    );
    assert.deepStrictEqual(Array.from(merged), [0b11110000, 0xff]);
    assert.strictEqual(countVerifiedPieces(merged), 12);
    assert.strictEqual(countVerifiedPieces(merged, 10), 10);

    const singleByteBlocks = binBitfieldBlocks(new Uint8Array([0xf0]), 8, 2);
    assert.strictEqual(singleByteBlocks.length, 2);
    assert.strictEqual(singleByteBlocks[0].status, "complete");
    assert.strictEqual(singleByteBlocks[1].status, "missing");

    const multiByteBlocks = binBitfieldBlocks(
      new Uint8Array([0xff, 0xff, 0x80, 0x00]),
      32,
      1,
    );
    assert.strictEqual(multiByteBlocks.length, 1);
    assert.strictEqual(multiByteBlocks[0].status, "active");
    assert.strictEqual(multiByteBlocks[0].completedCount, 17);
  });
});
