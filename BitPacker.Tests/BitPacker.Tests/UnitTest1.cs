using System;
using System.Numerics;
using Xunit;

public class BitPackerTests {
    private static BitPacker CreatePacker(int bytes = 64) => new BitPacker(bytes);

    // Raw Bit I/O

    [Theory]
    [InlineData(1, 0x1)]
    [InlineData(1, 0x0)]
    [InlineData(8, 0xAB)]
    [InlineData(16, 0xDEAD)]
    [InlineData(32, 0xDEADBEEF)]
    [InlineData(64, ulong.MaxValue)]
    public void WriteReadPackedBits_SingleSegment_RoundTrips(int length, ulong value) {
        var p = CreatePacker();
        p.WritePackedBits(value, length);
        p.ResetPositions();
        Assert.Equal(value, p.ReadPackedBits(length));
    }

    [Fact]
    void WriteReadPackedBits_Crosses64BitBoundary_RoundTrips() {
        var p = CreatePacker();
        p.WritePackedBits(0x1234567890AB, 48); // bits 0-47
        p.WritePackedBits(0xCAFEBABE, 32); // bits 48-79 (spills into segment 1)
        p.ResetPositions();
        Assert.Equal((ulong)0x1234567890AB, p.ReadPackedBits(48));
        Assert.Equal(0xCAFEBABE, p.ReadPackedBits(32));
    }

    [Fact]
    void WritePackedBits_InvalidLength_Throws() {
        var p = CreatePacker();
        Assert.Throws<ArgumentOutOfRangeException>(() => p.WritePackedBits(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.WritePackedBits(0, 65));
    }

    [Fact]
    void ReadPackedBits_InvalidLength_Throws() {
        var p = CreatePacker();
        Assert.Throws<ArgumentOutOfRangeException>(() => p.ReadPackedBits(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.ReadPackedBits(65));
    }

    [Fact]
    void WritePackedBits_ExceedsCapacity_Throws() {
        var p = CreatePacker(8); // 64 bits total
        for (int i = 0; i < 64; i++) p.WritePackedBits(1, 1);
        Assert.Throws<InvalidOperationException>(() => p.WritePackedBits(1, 1));
    }

    // Bool (single bit)

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WriteReadBool_RoundTrips(bool expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadBool());
    }

    // Int (variable-width)

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(127)]
    [InlineData(-128)]
    [InlineData(65535)]
    [InlineData(-65536)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void WriteReadInt_RoundTrips(int expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadInt());
    }

    [Fact]
    void WriteReadInt_Zero_UsesSingleBit() {
        var p = CreatePacker();
        p.Write(0);
        Assert.Equal(1, p.GetWriteBitPosition());
        p.ResetPositions();
        Assert.Equal(0, p.ReadInt());
    }

    // UInt (variable-width)

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(255u)]
    [InlineData(65535u)]
    [InlineData(0xFFFFFFFFu)]
    public void WriteReadUInt_RoundTrips(uint expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadUInt());
    }

    // Short / UShort (variable-width)

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(short.MaxValue)]
    [InlineData(short.MinValue)]
    public void WriteReadShort_RoundTrips(short expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadShort());
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(255u)]
    [InlineData(ushort.MaxValue)]
    public void WriteReadUShort_RoundTrips(ushort expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadUShort());
    }

    // SByte / Byte (variable-width)

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(sbyte.MaxValue)]
    [InlineData(sbyte.MinValue)]
    public void WriteReadSByte_RoundTrips(sbyte expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadSByte());
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(255u)]
    public void WriteReadByte_RoundTrips(byte expected) {
        var p = CreatePacker();
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadByte());
    }

    // Float (quantized, variable-width)

    [Theory]
    [InlineData(1, 3.0f)]
    [InlineData(2, 3.14f)]
    [InlineData(3, -0.007f)]
    [InlineData(4, 123.456f)]
    [InlineData(8, 0.00000001f)]
    public void WriteReadFloat_WithPrecision_RoundTrips(int places, float expected) {
        var p = CreatePacker();
        p.SetPrecision(places);
        p.Write(expected);
        p.ResetPositions();
        p.SetPrecision(places);
        float actual = p.ReadFloat();
        Assert.Equal(expected, actual, places);
    }

    [Fact]
    void SetPrecision_OutOfRange_Throws() {
        var p = CreatePacker();
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetPrecision(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetPrecision(9));
    }

    // Float (full 32-bit)

    [Theory]
    [InlineData(1.0f)]
    [InlineData(-2.718f)]
    [InlineData(float.MaxValue)]
    [InlineData(float.MinValue)]
    [InlineData(0f)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NaN)]
    public void WriteReadFullFloat_RoundTrips(float expected) {
        var p = CreatePacker();
        p.WriteFull(expected);
        p.ResetPositions();
        float actual = p.ReadFullFloat();
        if (float.IsNaN(expected)) Assert.True(float.IsNaN(actual));
        else Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void WriteReadFullInt_RoundTrips(int expected) {
        var p = CreatePacker();
        p.WriteFull(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadFullInt());
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue)]
    public void WriteReadFullUInt_RoundTrips(uint expected) {
        var p = CreatePacker();
        p.WriteFull(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadFullUInt());
    }

    // Byte Array

    [Theory]
    [InlineData(new byte[] { 0x01, 0x02, 0x03 })]
    [InlineData(new byte[] { 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0x00 })]
    public void WriteReadBytes_RoundTrips(byte[] expected) {
        var p = CreatePacker(256);
        p.Write(expected, expected.Length);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadBytes());
    }

    // String

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData("ping pong")]
    public void WriteReadString_RoundTrips(string expected) {
        var p = CreatePacker(256);
        p.Write(expected);
        p.ResetPositions();
        Assert.Equal(expected, p.ReadString());
    }

    // Position Tracking

    [Fact]
    void WriteUpdatesBitPosition() {
        var p = CreatePacker();
        p.WritePackedBits(0xFF, 8);
        Assert.Equal(8, p.GetWriteBitPosition());
        p.WritePackedBits(0xFF, 40);
        Assert.Equal(48, p.GetWriteBitPosition());
    }

    [Fact]
    void ReadUpdatesBitPosition() {
        var p = CreatePacker();
        p.SetReadPosition(0);
        p.ReadPackedBits(32);
        Assert.Equal(32, p.GetReadBitPosition());
        p.ReadPackedBits(16);
        Assert.Equal(48, p.GetReadBitPosition());
    }

    [Fact]
    void ResetPositions_ResetsBoth() {
        var p = CreatePacker();
        p.WritePackedBits(1, 10);
        p.SetReadPosition(5);
        p.ResetPositions();
        Assert.Equal(0, p.GetWriteBitPosition());
        Assert.Equal(0, p.GetReadBitPosition());
    }

    [Fact]
    void SetWriteBitPosition_OutOfRange_Throws() {
        var p = CreatePacker(8); // 64 bits
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetWriteBitPosition(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetWriteBitPosition(65));
    }

    [Fact]
    void SetReadPosition_OutOfRange_Throws() {
        var p = CreatePacker(8);
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetReadPosition(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SetReadPosition(65));
    }

    [Fact]
    void GetWriteByteCount_RoundsUpPartialByte() {
        var p = CreatePacker();
        p.WritePackedBits(0b101, 3);
        Assert.Equal(1, p.GetWriteByteCount()); // 3 bits -> 1 byte
        p.WritePackedBits(0, 5);
        Assert.Equal(1, p.GetWriteByteCount()); // 8 bits -> 1 byte
        p.WritePackedBits(1, 1);
        Assert.Equal(2, p.GetWriteByteCount()); // 9 bits -> 2 bytes
    }

    // Sequential / Mixed Writes

    [Fact]
    void MultipleSequentialWrites_AllRoundTrip() {
        var p = CreatePacker(256);
        p.Write(true);
        p.Write(-42);
        p.Write(70000u);
        p.Write((short)-32768);
        p.Write((ushort)65535);
        p.Write((sbyte)-128);
        p.Write((byte)255);
        p.WriteFull(3.14159f);
        p.WriteFull(int.MinValue);

        p.ResetPositions();
        Assert.True(p.ReadBool());
        Assert.Equal(-42, p.ReadInt());
        Assert.Equal(70000u, p.ReadUInt());
        Assert.Equal((short)-32768, p.ReadShort());
        Assert.Equal((ushort)65535, p.ReadUShort());
        Assert.Equal((sbyte)-128, p.ReadSByte());
        Assert.Equal((byte)255, p.ReadByte());
        Assert.Equal(3.14159f, p.ReadFullFloat());
        Assert.Equal(int.MinValue, p.ReadFullInt());
    }

    [Fact]
    void ManySmallWrites_SpillAcrossSegments_Correctly() {
        var p = CreatePacker(256);
        // Write 100 single bits (spans 2+ 64-bit segments)
        for (int i = 0; i < 100; i++)
            p.Write(i % 3 == 0);

        p.ResetPositions();
        for (int i = 0; i < 100; i++)
            Assert.Equal(i % 3 == 0, p.ReadBool());
    }

    // Buffer Validation

    [Fact]
    void Constructor_NonMultipleOf8_Throws() {
        Assert.Throws<InvalidOperationException>(() => new BitPacker(new byte[12]));
    }

    [Fact]
    void Constructor_RoundsUpCapacityToMultipleOf8() {
        var p = new BitPacker(10);
        Assert.Equal(16, p.GetInternalBuffer().Length);
    }

    // CountLeadingZeros

    [Theory]
    [InlineData(0u, 32)]
    [InlineData(1u, 31)]
    [InlineData(0x80000000u, 0)]
    [InlineData(0xFFFF0000u, 0)]
    [InlineData(0x0000FFFFu, 16)]
    public void CountLeadingZeros_ReturnsCorrectCount(uint value, int expected) {
        Assert.Equal(expected, BitPacker.CountLeadingZeros(value));
    }

    // Network-Specific: Repack via Raw Buffer

    [Fact]
    void WriteThenRead_ViaRawBuffer_SimulatesNetworkTransfer() {
        var writer = CreatePacker(256);
        writer.Write(-999);
        writer.WriteFull(2.5f);
        writer.Write("pkt");
        int writtenBytes = writer.GetWriteByteCount();

        // Simulate sending only the used bytes
        byte[] wire = new byte[writtenBytes];
        Buffer.BlockCopy(writer.GetInternalBuffer(), 0, wire, 0, writtenBytes);

        var reader = CreatePacker(256);
        Buffer.BlockCopy(wire, 0, reader.GetInternalBuffer(), 0, writtenBytes);

        Assert.Equal(-999, reader.ReadInt());
        Assert.Equal(2.5f, reader.ReadFullFloat());
        Assert.Equal("pkt", reader.ReadString());
    }
}