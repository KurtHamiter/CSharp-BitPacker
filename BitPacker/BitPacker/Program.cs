using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public class BitPacker {
    // Internal byte buffer.
    private byte[] _dataBuffer8;

    // Total bits inside of the current _dataBuffer8 ulong that we've written.
    private int _segmentBitsWritten;
    // Total ulongs inside of _dataBuffer8 that we've completely filled with bits.
    private int _segmentsWritten;

    // Total bits inside of the current _dataBuffer8 ulong that we've read.
    private int _segmentBitsRead;
    // Total ulongs inside of _dataBuffer8 that we've completely read.
    private int _segmentsRead;

    // Power of 10 that floats get multiplied by, so we can quantize them into the integer range.
    private int _quantizationFactor;


    // Private Methods

    private static uint ZigZagEncode(int value) {
        return (uint)((value << 1) ^ (value >> 31));
    }

    private static int ZigZagDecode(uint value) {
        return (int)(value >> 1) ^ (-(int)(value & 1));
    }

    public void WritePackedBits(ulong bits, int length) {
        if (length < 1 || length > 64)
            throw new ArgumentOutOfRangeException(nameof(length), "Length must be between 1 and 64.");

        Span<ulong> dataBuffer64 = MemoryMarshal.Cast<byte, ulong>(_dataBuffer8.AsSpan());

        if (_segmentsWritten == dataBuffer64.Length) {
            throw new InvalidOperationException("Bit write beyond buffer capacity.");
        }

        ulong mask = ~(ulong.MaxValue << length);

        if (length == 64) {
            mask = ulong.MaxValue;
        }

        // Mask input bits.
        bits &= mask;

        // First pass. Write into the current 64-bit segment.
        dataBuffer64[_segmentsWritten] &= ~(mask << _segmentBitsWritten);
        dataBuffer64[_segmentsWritten] |= bits << _segmentBitsWritten;
        _segmentBitsWritten += length;

        // Second pass. Spill into the next segment if we crossed the 64-bit boundary.
        if (_segmentBitsWritten >= 64) {
            int overflowBits = _segmentBitsWritten - 64;
            int underflowBits = length - overflowBits;
            ulong spillMask = ~(ulong.MaxValue << overflowBits);

            _segmentsWritten++;
            _segmentBitsWritten -= 64;

            if (overflowBits > 0) {
                if (_segmentsWritten == dataBuffer64.Length) {
                    throw new InvalidOperationException("Bit write beyond buffer capacity.");
                }

                dataBuffer64[_segmentsWritten] &= ~spillMask;
                dataBuffer64[_segmentsWritten] |= bits >> underflowBits;
            }
        }
    }

    public ulong ReadPackedBits(int length) {
        if (length < 1 || length > 64)
            throw new ArgumentOutOfRangeException(nameof(length), "Length must be between 1 and 64.");

        Span<ulong> dataBuffer64 = MemoryMarshal.Cast<byte, ulong>(_dataBuffer8.AsSpan());

        ulong mask = ~(ulong.MaxValue << length);

        if (length == 64) {
            mask = ulong.MaxValue;
        }

        ulong result = (dataBuffer64[_segmentsRead] >> _segmentBitsRead) & mask;

        _segmentBitsRead += length;

        // Second pass. Pull from the next segment if we crossed the 64-bit boundary.
        if (_segmentBitsRead >= 64) {
            int overflowBits = _segmentBitsRead - 64;
            int underflowBits = length - overflowBits;
            ulong spillMask = ~(ulong.MaxValue << overflowBits);

            _segmentsRead++;
            _segmentBitsRead -= 64;

            if (_segmentsRead == dataBuffer64.Length) {
                throw new InvalidOperationException("Bit read beyond buffer capacity.");
            }

            ulong nextChunk = (dataBuffer64[_segmentsRead] & spillMask) << underflowBits;
            result |= nextChunk;
        }

        return result;
    }

    // Unity uses an outdated .NET runtime that doesn't have CLZ intrinsics.
    // So we must do it by hand.
    public static int CountLeadingZeros(uint x) {
        const uint NumBits = sizeof(uint) * 8;

        // Smear
        x |= x >> 1;
        x |= x >> 2;
        x |= x >> 4;
        x |= x >> 8;
        x |= x >> 16;

        // Count ones (Hacker's Delight popcount)
        x -= (x >> 1) & 0x55555555;
        x = (x >> 2 & 0x33333333) + (x & 0x33333333);
        x = (x >> 4) + x & 0x0F0F0F0F;
        x += x >> 8;
        x += x >> 16;

        return (int)(NumBits - (x & 0x0000003F));
    }

    private void AdvanceWriteToNextByte() {
        int mod = _segmentBitsWritten % 8;
        if (mod != 0) { _segmentBitsWritten += 8 - mod; }
        _segmentsWritten += _segmentBitsWritten / 64;
        _segmentBitsWritten %= 64;
    }

    private void AdvanceReadToNextByte() {
        int mod = _segmentBitsRead % 8;
        if (mod != 0) { _segmentBitsRead += 8 - mod; }
        _segmentsRead += _segmentBitsRead / 64;
        _segmentBitsRead %= 64;
    }

    private void EnsureSufficientSpace(int byteOffset, int byteCount) {
        Span<ulong> dataBuffer64 = MemoryMarshal.Cast<byte, ulong>(_dataBuffer8.AsSpan());
        //if (byteOffset + byteCount > dataBuffer64.Length * 8) {
        if (byteOffset < 0 ||
            byteOffset > _dataBuffer8.Length ||
            byteCount < 0 ||
            byteCount > (_dataBuffer8.Length - byteOffset)) {
            throw new InvalidOperationException(
                $"Insufficient buffer space: need {byteOffset + byteCount} bytes, have {dataBuffer64.Length * 8}.");
        }
    }


    // Public Methods

    public BitPacker(byte[] existingBuffer) {
        _dataBuffer8 = existingBuffer;
        _segmentBitsWritten = 0;
        _segmentsWritten = 0;
        _segmentBitsRead = 0;
        _segmentsRead = 0;
        _quantizationFactor = 1;

        CheckBuffer(existingBuffer);
    }

    public BitPacker(int byteCapacity) {
        _segmentBitsWritten = 0;
        _segmentsWritten = 0;
        _segmentBitsRead = 0;
        _segmentsRead = 0;
        _quantizationFactor = 1;

        _dataBuffer8 = CreateBuffer(byteCapacity);
    }

    private void CheckBuffer(byte[] buffer) {
        int mod = buffer.Length % 8;
        if (mod > 0) {
            throw new InvalidOperationException("Existing buffer must be multiple of 8.");
        }
    }

    private byte[] CreateBuffer(int byteCapacity) {
        int mod = byteCapacity % 8;

        int trueCapacity = 0;
        if (mod > 0) {
            int difference = 8 - mod;
            trueCapacity = byteCapacity + difference;
        } else { trueCapacity = byteCapacity; }

        byte[] newBuffer = new byte[trueCapacity];

        // Zero-fill
        for (int i = 0; i < newBuffer.Length; i++) {
            newBuffer[i] = 0;
        }

        return newBuffer;
    }

    public byte[] GetInternalBuffer() {
        return _dataBuffer8;
    }

    public int GetWriteBitPosition() {
        return (_segmentsWritten * 64) + _segmentBitsWritten;
    }

    public int GetReadBitPosition() {
        return (_segmentsRead * 64) + _segmentBitsRead;
    }

    public void SetWriteBitPosition(int bitIndex) {
        int maxBits = _dataBuffer8.Length * 8;
        if (bitIndex < 0 || bitIndex > maxBits)
            throw new ArgumentOutOfRangeException(nameof(bitIndex), $"Bit index {bitIndex} exceeds buffer capacity ({maxBits} bits).");

        _segmentsWritten = bitIndex / 64;
        _segmentBitsWritten = bitIndex % 64;
    }

    public void SetReadPosition(int bitIndex) {
        int maxBits = _dataBuffer8.Length * 8;
        if (bitIndex < 0 || bitIndex > maxBits)
            throw new ArgumentOutOfRangeException(nameof(bitIndex), $"Bit index {bitIndex} exceeds buffer capacity ({maxBits} bits).");

        _segmentsRead = bitIndex / 64;
        _segmentBitsRead = bitIndex % 64;
    }

    public int GetWriteByteCount() {
        // Integer round up so a partial-byte always becomes a full byte
        return (_segmentsWritten * 8) + ((_segmentBitsWritten + 7) / 8);
    }

    public int GetReadByteCount() {
        // Integer round up so a partial-byte always becomes a full byte
        return (_segmentsRead * 8) + ((_segmentBitsRead + 7) / 8);
    }

    public void ResetPositions() {
        _segmentBitsWritten = 0;
        _segmentsWritten = 0;
        _segmentBitsRead = 0;
        _segmentsRead = 0;
    }

    public void SetPrecision(int places) {
        if (places < 1 || places > 8)
            throw new ArgumentOutOfRangeException(nameof(places), "Precision places must be 1-8 to avoid uint overflow.");

        int factor = 1;
        for (int i = 0; i < places; i++) factor *= 10;
        _quantizationFactor = factor;
    }

    private int Quantize(float value) {
        return (int)(value * _quantizationFactor);
    }

    private float Dequantize(int value) {
        if (_quantizationFactor == 0)
            throw new InvalidOperationException("SetPrecision must be called before Dequantize.");
        return (float)value / _quantizationFactor;
    }

    public void Write(bool value) {
        WritePackedBits(value ? 1ul : 0ul, 1);
    }

    public void Write(int value) {
        Write(ZigZagEncode(value));
    }

    public void Write(uint value) {
        int zeroCount = CountLeadingZeros(value);
        int bitLength = 32 - zeroCount;

        if (bitLength == 0) {
            WritePackedBits(0, 1);
            return;
        }

        WritePackedBits(1, 1);
        WritePackedBits((ulong)bitLength - 1, 5);
        WritePackedBits(value, bitLength);
    }

    public void Write(short value) {
        Write((ushort)ZigZagEncode(value));
    }

    public void Write(ushort value) {
        int zeroCount = CountLeadingZeros(value) - 16;
        int bitLength = 16 - zeroCount;

        if (bitLength == 0) {
            WritePackedBits(0, 1);
            return;
        }

        WritePackedBits(1, 1);
        WritePackedBits((ulong)bitLength - 1, 4);
        WritePackedBits(value, bitLength);
    }

    public void Write(sbyte value) {
        Write((byte)ZigZagEncode(value));
    }

    public void Write(byte value) {
        int zeroCount = CountLeadingZeros(value) - 24;
        int bitLength = 8 - zeroCount;

        if (bitLength == 0) {
            WritePackedBits(0, 1);
            return;
        }

        WritePackedBits(1, 1);
        WritePackedBits((ulong)bitLength - 1, 3);
        WritePackedBits(value, bitLength);
    }

    public void Write(float value) {
        Write(Quantize(value));
    }

    public void Write(byte[] buffer, int byteCount) {
        if (byteCount < 0)
            throw new ArgumentOutOfRangeException(nameof(byteCount));

        Write((uint)byteCount);
        AdvanceWriteToNextByte();

        int destOffset = GetWriteByteCount();
        EnsureSufficientSpace(destOffset, byteCount);

        Buffer.BlockCopy(buffer, 0, _dataBuffer8, destOffset, byteCount);

        _segmentBitsWritten += byteCount * 8;
        _segmentsWritten += _segmentBitsWritten / 64;
        _segmentBitsWritten %= 64;
    }

    public void Write(string value) {
        byte[] payload = Encoding.Unicode.GetBytes(value);
        Write(payload, payload.Length);
    }

    /*
    public void Write<T>(T t) where T : unmanaged, INetworkSerializer {
        t.Serialize(ref this);
    }
    */

    public void WriteFull(float value) {
        //uint writeValue = *(uint*)&value;
        uint writeValue = (uint)BitConverter.SingleToInt32Bits(value);
        WritePackedBits(writeValue, 32);
    }

    public void WriteFull(int value) {
        //uint writeValue = *(uint*)&value;
        uint writeValue = (uint)value;
        WritePackedBits(writeValue, 32);
    }

    public void WriteFull(uint value) {
        WritePackedBits(value, 32);
    }

    public bool ReadBool() {
        return ReadPackedBits(1) != 0;
    }

    public int ReadInt() {
        return ZigZagDecode(ReadUInt());
    }

    public uint ReadUInt() {
        ulong flag = ReadPackedBits(1);
        if (flag == 0) return 0;

        int bitLength = (int)ReadPackedBits(5) + 1;
        return (uint)ReadPackedBits(bitLength);
    }

    public short ReadShort() {
        return (short)ZigZagDecode(ReadUShort());
    }

    public ushort ReadUShort() {
        ulong flag = ReadPackedBits(1);
        if (flag == 0) return 0;

        int bitLength = (int)ReadPackedBits(4) + 1;
        return (ushort)ReadPackedBits(bitLength);
    }

    public sbyte ReadSByte() {
        return (sbyte)ZigZagDecode(ReadByte());
    }

    public byte ReadByte() {
        ulong flag = ReadPackedBits(1);
        if (flag == 0) return 0;

        int bitLength = (int)ReadPackedBits(3) + 1;
        return (byte)ReadPackedBits(bitLength);
    }

    public float ReadFloat() {
        return Dequantize(ReadInt());
    }

    /*
    public T Read<T>() where T : unmanaged, INetworkSerializer {
        T result = new T();
        result.Deserialize(ref this);
        return result;
    }
    */

    public float ReadFullFloat() {
        uint value = (uint)ReadPackedBits(32);
        return BitConverter.Int32BitsToSingle((int)value);
        //return *(float*)&value;
    }

    public int ReadFullInt() {
        uint value = (uint)ReadPackedBits(32);
        return (int)value;
        //return *(int*)&value;
    }

    public uint ReadFullUInt() {
        return (uint)ReadPackedBits(32);
    }

    public byte[] ReadBytes() {
        uint byteCount = ReadUInt();
        AdvanceReadToNextByte();

        int srcOffset = GetReadByteCount();
        EnsureSufficientSpace(srcOffset, (int)byteCount);

        byte[] payload = new byte[byteCount];
        Buffer.BlockCopy(_dataBuffer8, srcOffset, payload, 0, (int)byteCount);

        _segmentBitsRead += (int)byteCount * 8;
        _segmentsRead += _segmentBitsRead / 64;
        _segmentBitsRead %= 64;

        return payload;
    }

    public string ReadString() {
        byte[] payload = ReadBytes();
        return Encoding.Unicode.GetString(payload);
    }

    static void Main(string[] args) {
    }
}