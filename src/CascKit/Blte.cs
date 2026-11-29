using System.IO.Compression;
using System.Security.Cryptography;

namespace CascKit;

/// <summary>
/// A minimal encoder/decoder for the BLTE block container format (the content-encoding layer used
/// inside real CASC storage, beneath the much harder, per-title-varying root/encoding/index layer
/// that <see cref="PackArchive"/> deliberately doesn't attempt - see its remarks for why).
/// Decoding is done via CascLib's own <c>BLTEStream</c>, so there's no need for a hand-written
/// decoder here too; only encoding is implemented from scratch.
///
/// Format (multi-block form, matched against CascLib's BLTEStream.Parse/HandleDataBlock):
/// <code>
///   magic        "BLTE" (4 bytes)
///   headerSize   int32 big-endian = 12 + 24 * blockCount
///   flag byte    0x0F
///   blockCount   24-bit big-endian
///   per block    compSize int32 BE, decompSize int32 BE, MD5(blockPayload) 16 bytes
///   per block    1-byte type ('Z' zlib or 'N' none) + payload, back to back, compSize each
/// </code>
/// </summary>
public static class Blte
{
    private const int BlockSize = 256 * 1024;

    /// <summary>Encodes <paramref name="data"/> as a BLTE container, written to <paramref name="output"/>.</summary>
    public static void Encode(byte[] data, Stream output)
    {
        int blockCount = Math.Max(1, (data.Length + BlockSize - 1) / BlockSize);
        var payloads = new byte[blockCount][];
        var hashes = new byte[blockCount][];
        var decompSizes = new int[blockCount];

        for (int i = 0; i < blockCount; i++)
        {
            int offset = i * BlockSize;
            int len = Math.Min(BlockSize, data.Length - offset);

            byte[] compressed = ZlibCompress(data, offset, len);
            byte[] payload;
            if (compressed.Length < len)
            {
                payload = new byte[compressed.Length + 1];
                payload[0] = (byte)'Z';
                Buffer.BlockCopy(compressed, 0, payload, 1, compressed.Length);
            }
            else
            {
                payload = new byte[len + 1];
                payload[0] = (byte)'N';
                Buffer.BlockCopy(data, offset, payload, 1, len);
            }

            payloads[i] = payload;
            hashes[i] = MD5.HashData(payload);
            decompSizes[i] = len;
        }

        using var bw = new BinaryWriter(output, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write((byte)'B'); bw.Write((byte)'L'); bw.Write((byte)'T'); bw.Write((byte)'E');
        WriteInt32BE(bw, 12 + 24 * blockCount);
        bw.Write((byte)0x0F);
        WriteUInt24BE(bw, blockCount);
        for (int i = 0; i < blockCount; i++)
        {
            WriteInt32BE(bw, payloads[i].Length);
            WriteInt32BE(bw, decompSizes[i]);
            bw.Write(hashes[i]);
        }
        for (int i = 0; i < blockCount; i++)
        {
            bw.Write(payloads[i]);
        }
    }

    /// <summary>Decodes a BLTE container stream back into its original bytes. Takes ownership of
    /// <paramref name="bltePayload"/> - it's disposed before this method returns, so don't use it
    /// again afterward.</summary>
    public static byte[] Decode(Stream bltePayload)
    {
        // CascLib defaults to validating each block's hash *and* the overall header hash against
        // an expected encoding key, which only makes sense for a real CASC storage that tracks
        // encoding keys. We don't - our own pack format addresses blobs by content hash, not CASC
        // encoding keys - so validation is turned off; per-block corruption would still surface as
        // a decompression failure, just without the extra MD5 cross-check.
        CASCLib.CASCConfig.ValidateData = false;
        using var stream = new CASCLib.BLTEStream(bltePayload, in DefaultHash);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static readonly CASCLib.MD5Hash DefaultHash = default;

    private static byte[] ZlibCompress(byte[] data, int offset, int length)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data, offset, length);
        }
        return ms.ToArray();
    }

    private static void WriteInt32BE(BinaryWriter bw, int value)
    {
        bw.Write((byte)(value >> 24));
        bw.Write((byte)(value >> 16));
        bw.Write((byte)(value >> 8));
        bw.Write((byte)value);
    }

    private static void WriteUInt24BE(BinaryWriter bw, int value)
    {
        bw.Write((byte)(value >> 16));
        bw.Write((byte)(value >> 8));
        bw.Write((byte)value);
    }
}
