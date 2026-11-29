using CascKit;

namespace CascKit.Tests;

public class BlteTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(17)]
    [InlineData(4096)]
    [InlineData(256 * 1024 - 1)] // one byte under a block boundary
    [InlineData(256 * 1024)]     // exactly one block
    [InlineData(256 * 1024 + 1)] // one byte over a block boundary
    [InlineData(256 * 1024 * 3)] // exactly three blocks
    [InlineData(256 * 1024 * 2 + 777)] // multi-block, uneven remainder
    public void EncodeDecode_RoundTripsExactBytes(int length)
    {
        byte[] data = new byte[length];
        new Random(length).NextBytes(data);

        using var encoded = new MemoryStream();
        Blte.Encode(data, encoded);
        encoded.Position = 0;

        byte[] decoded = Blte.Decode(encoded);

        Assert.Equal(data, decoded);
    }

    [Fact]
    public void EncodeDecode_RoundTripsHighlyCompressibleData()
    {
        // All-zero data compresses far below its original size, exercising the 'Z' (zlib) block
        // path rather than the 'N' (stored raw) fallback used for incompressible data.
        byte[] data = new byte[300_000];

        using var encoded = new MemoryStream();
        Blte.Encode(data, encoded);
        long encodedLength = encoded.Length;
        encoded.Position = 0;

        // Note: CascLib's BLTEStream (used inside Decode) takes ownership of and disposes the
        // stream passed to it, so `encoded` must not be touched again after this call.
        byte[] decoded = Blte.Decode(encoded);

        Assert.Equal(data, decoded);
        Assert.True(encodedLength < data.Length, "expected the zlib-compressed encoding to be smaller than the input");
    }

    [Fact]
    public void EncodeDecode_RoundTripsIncompressibleData()
    {
        // Random data doesn't shrink under zlib, which should make Encode fall back to the raw
        // 'N' block type rather than storing an expanded 'Z' block.
        byte[] data = new byte[50_000];
        new Random(42).NextBytes(data);

        using var encoded = new MemoryStream();
        Blte.Encode(data, encoded);
        encoded.Position = 0;
        byte[] decoded = Blte.Decode(encoded);

        Assert.Equal(data, decoded);
    }

    [Fact]
    public void Encode_StartsWithBlteMagic()
    {
        using var encoded = new MemoryStream();
        Blte.Encode(new byte[] { 1, 2, 3 }, encoded);
        byte[] bytes = encoded.ToArray();

        Assert.Equal((byte)'B', bytes[0]);
        Assert.Equal((byte)'L', bytes[1]);
        Assert.Equal((byte)'T', bytes[2]);
        Assert.Equal((byte)'E', bytes[3]);
    }
}
