# C# BitPacker

A lightweight, dependency-free C# bit-level packer designed for network transit. It writes and reads values into a raw byte buffer at **bit granularity**, so a packet can hold many small values with zero per-field overhead. Ideal for game networking, replication messages, and any bandwidth-sensitive protocol.

## Features

- **True bit packing** - write and read values 1–64 bits wide; no value is ever padded to a byte boundary (except explicit byte-aligned blobs).
- **Variable-length integers** - small integers cost only a few bits instead of a fixed 32.
- **Signed integer support via ZigZag** - negative numbers close to zero stay short.
- **Bandwidth-friendly floats** - quantize to a configurable decimal precision and store as a compact integer, or write full IEEE 754 when exactness matters.
- **Length-prefixed blobs and strings** - raw `byte[]` payloads and UTF-16 strings with a compact length prefix and automatic byte alignment.
- **Independent read/write cursors** - seek, reset, and track both positions in bits or bytes.
- **No allocations in the hot path** - just a `byte[]` buffer; no `Span`/`ArrayPool` dependencies beyond `MemoryMarshal`.

## How It Works

The internal `byte[]` is viewed as a series of 64-bit segments (`ulong`). A write cursor and a read cursor track how many full segments, plus how many bits into the current segment, have been consumed. Values are packed **little-endian, least-significant-bit first**, crossing segment boundaries transparently.

Encoding summary:

| Type | Encoding |
|---|---|
| `bool` | 1 bit |
| `uint` | 1 flag bit (`0` = zero), else 5 bits for `bitLength - 1` + the value in `bitLength` bits |
| `ushort` | 1 flag bit, else 4 bits of length + value |
| `byte` | 1 flag bit, else 3 bits of length + value |
| `int`, `short`, `sbyte` | ZigZag-encoded, then stored as the matching unsigned type |
| `float` | Quantized to `int` (see `SetPrecision`), then stored like `int` |
| `float` / `int` / `uint` (`WriteFull`) | Fixed 32 bits, raw bits |
| `byte[]` | Variable-length `uint` byte count, then byte-aligned raw copy |
| `string` | UTF-16 (`Encoding.Unicode`) encoded as a `byte[]` blob |

Example: writing `uint 5` produces `1 00100 101` - 1 flag bit + 5 length bits + 3 value bits = **9 bits**, versus 32 for a fixed-width write.

## Requirements

- C# 7.2+ / `System.Memory` (`MemoryMarshal`, `AsSpan`). Built into .NET Core 2.1+, .NET 5+, and recent Unity. On older Unity versions, add the `System.Memory` NuGet package.
- Little-endian platforms (x86/x64, ARM) - the wire format stores `ulong` segments in native byte order.

## Quick Start

### Sending

```csharp
// Sender
var packer = new BitPacker(256); // 256-byte capacity (auto-rounded up to a multiple of 8)
packer.SetPrecision(2);          // floats will keep 2 decimal places

packer.Write((byte)42);          // entity id
packer.Write(12.34f);            // quantized float
packer.Write(-5);                // zigzag int
packer.Write(true);              // 1 bit
packer.Write("hello");           // length-prefixed string

// Extract byte array for network transit
byte[] payload = packer.GetInternalBuffer();
int payloadSize = packer.GetWriteByteCount();

SendOverNetwork(payload, payloadSize);
```

### Receiving

```csharp
// Receiver

var packer = new BitPacker(256); // 256-byte capacity (auto-rounded up to a multiple of 8)
packer.SetPrecision(2);          // must match the sender

byte[] buffer = packer.GetInternalBuffer();
ReceiveFromNetwork(buffer);

byte id = packer.ReadByte();    // 42
float f = packer.ReadFloat();   // 12.34
int n = packer.ReadInt();       // -5
bool b = packer.ReadBool();     // true
string s = packer.ReadString(); // "hello"
```

Reads must happen in **exactly the same order** as writes, with the **same `SetPrecision`** on both ends. You can also reuse a single packer per connection by calling `ResetPositions()` between messages.

## API

### Construction

```csharp
public BitPacker(byte[] existingBuffer) // buffer must be a multiple of 8 bytes
public BitPacker(int byteCapacity)      // rounded up to the next multiple of 8, zero-filled
```

### Writing

| Method | Description |
|---|---|
| `Write(bool)` | 1 bit |
| `Write(int)` / `Write(uint)` | Variable-length, 1–32 bits (signed is ZigZag) |
| `Write(short)` / `Write(ushort)` | Variable-length, 1–16 bits |
| `Write(sbyte)` / `Write(byte)` | Variable-length, 1–8 bits |
| `Write(float)` | Quantized float (see `SetPrecision`) |
| `WriteFull(float)` / `WriteFull(int)` / `WriteFull(uint)` | Fixed 32-bit raw write |
| `Write(byte[] buffer, int byteCount)` | Length-prefixed, byte-aligned raw blob |
| `Write(string)` | Length-prefixed UTF-16 string |
| `WritePackedBits(ulong bits, int length)` | Raw 1–64 bits (input is masked to `length`) |

### Reading

Mirrors the writers one-to-one: `ReadBool`, `ReadInt`, `ReadUInt`, `ReadShort`, `ReadUShort`, `ReadSByte`, `ReadByte`, `ReadFloat`, `ReadFullFloat`, `ReadFullInt`, `ReadFullUInt`, `ReadBytes`, `ReadString`, and `ReadPackedBits(int length)`.

### Positions & Buffer

| Method | Description |
|---|---|
| `GetWriteBitPosition()` / `GetReadBitPosition()` | Absolute cursor position in bits |
| `SetWriteBitPosition(int bitIndex)` | Seek the write cursor |
| `SetReadPosition(int bitIndex)` | Seek the read cursor |
| `ResetPositions()` | Move both cursors back to bit 0 |
| `GetWriteByteCount()` / `GetReadByteCount()` | Bytes consumed so far, partial bytes rounded up |
| `GetInternalBuffer()` | The raw backing `byte[]` (full capacity, not just used bytes) |
| `SetPrecision(int places)` | 1–8 decimal places for quantized floats; must match on both ends |
| `CountLeadingZeros(uint)` | Public static utility (implemented by hand - Unity's runtime lacks CLZ intrinsics) |

## Wire-Format Notes

- **Padding:** the receiver's buffer must be a multiple of 8 bytes. Send `GetWriteByteCount()` bytes and pad the receiving buffer up to the next multiple of 8 (as in the example above).
- **Ordering:** the format is a stream. Reads must mirror writes exactly; there is no field tagging.
- **Float precision:** `SetPrecision(n)` stores `value * 10^n` as an integer, so a float like `12.34` at precision 2 takes ~18 bits instead of 32. Use `WriteFull`/`ReadFullFloat` when you need bit-exact IEEE 754 values. The default precision factor is 1 (whole numbers only).
- **Alignment:** byte blobs and strings are copied at byte-aligned offsets; the length prefix is written *before* aligning, and the reader re-aligns identically.
- **Errors:** writing or reading past the buffer throws `InvalidOperationException`; out-of-range lengths or bit indices throw `ArgumentOutOfRangeException`.
