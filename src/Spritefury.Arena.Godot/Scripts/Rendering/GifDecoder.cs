namespace Spritefury.Arena.Godot.Rendering;

/// <summary>
/// Minimal, zero-dependency GIF87a/GIF89a decoder producing composited RGBA32 frames.
/// Supports global/local color tables, transparency, disposal methods 0–3, interlacing, and LZW decompression.
/// </summary>
public static class GifDecoder
{
    public sealed record Frame(byte[] RgbaPixels, double DelaySeconds);

    public sealed record DecodedGif(int Width, int Height, IReadOnlyList<Frame> Frames);

    public static DecodedGif Decode(string path, bool allFrames) =>
        Decode(File.ReadAllBytes(path), allFrames);

    public static DecodedGif Decode(ReadOnlySpan<byte> data, bool allFrames)
    {
        var pos = 0;
        if (data.Length < 13 || data[0] != (byte)'G' || data[1] != (byte)'I' || data[2] != (byte)'F')
        {
            throw new InvalidDataException("Not a valid GIF header.");
        }

        pos = 6;
        var width = ReadUInt16(data, ref pos);
        var height = ReadUInt16(data, ref pos);
        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException($"Invalid GIF dimensions {width}x{height}.");
        }

        var packed = data[pos++];
        pos++; // background color index
        pos++; // pixel aspect ratio

        byte[]? globalColorTable = null;
        if ((packed & 0x80) != 0)
        {
            var gctSize = 1 << ((packed & 0x07) + 1);
            globalColorTable = data.Slice(pos, gctSize * 3).ToArray();
            pos += gctSize * 3;
        }

        var canvas = new byte[width * height * 4];
        byte[]? previousCanvas = null;
        var frames = new List<Frame>();

        // Graphic Control Extension state for the next image descriptor
        var disposalMethod = 0;
        var hasTransparency = false;
        var transparentIndex = 0;
        var delayCs = 10;

        while (pos < data.Length)
        {
            var blockId = data[pos++];
            if (blockId == 0x3B) // Trailer
            {
                break;
            }

            if (blockId == 0x21) // Extension
            {
                if (pos >= data.Length)
                {
                    break;
                }

                var label = data[pos++];
                if (label == 0xF9 && pos + 5 < data.Length) // Graphic Control Extension
                {
                    var blockSize = data[pos++];
                    if (blockSize >= 4)
                    {
                        var gcePacked = data[pos];
                        disposalMethod = (gcePacked >> 2) & 0x07;
                        hasTransparency = (gcePacked & 0x01) != 0;
                        delayCs = data[pos + 1] | (data[pos + 2] << 8);
                        transparentIndex = data[pos + 3];
                    }

                    pos += blockSize;
                    SkipSubBlocks(data, ref pos);
                }
                else
                {
                    SkipSubBlocks(data, ref pos);
                }

                continue;
            }

            if (blockId != 0x2C) // Image Descriptor
            {
                break;
            }

            if (pos + 9 > data.Length)
            {
                break;
            }

            var left = ReadUInt16(data, ref pos);
            var top = ReadUInt16(data, ref pos);
            var frameW = ReadUInt16(data, ref pos);
            var frameH = ReadUInt16(data, ref pos);
            var imgPacked = data[pos++];

            var interlaced = (imgPacked & 0x40) != 0;
            byte[]? colorTable = globalColorTable;
            if ((imgPacked & 0x80) != 0)
            {
                var lctSize = 1 << ((imgPacked & 0x07) + 1);
                colorTable = data.Slice(pos, lctSize * 3).ToArray();
                pos += lctSize * 3;
            }

            if (pos >= data.Length)
            {
                break;
            }

            var minCodeSize = data[pos++];
            if (minCodeSize is < 2 or > 11)
            {
                throw new InvalidDataException($"Invalid GIF LZW minimum code size: {minCodeSize}.");
            }

            var lzwData = ReadSubBlocks(data, ref pos);
            var indices = DecompressLzw(lzwData, minCodeSize, frameW * frameH);

            if (disposalMethod == 3)
            {
                previousCanvas = (byte[])canvas.Clone();
            }

            if (colorTable is not null)
            {
                BlitFrame(canvas, width, height, left, top, frameW, frameH, interlaced, indices, colorTable, hasTransparency, transparentIndex);
            }

            var snapshot = (byte[])canvas.Clone();
            var delaySeconds = delayCs > 0 ? delayCs / 100d : 0.1d;
            frames.Add(new Frame(snapshot, delaySeconds));

            if (!allFrames)
            {
                break;
            }

            // Apply disposal for next frame
            if (disposalMethod == 2) // Restore to background (transparent)
            {
                ClearRect(canvas, width, height, left, top, frameW, frameH);
            }
            else if (disposalMethod == 3 && previousCanvas is not null) // Restore to previous
            {
                Buffer.BlockCopy(previousCanvas, 0, canvas, 0, canvas.Length);
            }

            // Reset GCE state for subsequent frame
            disposalMethod = 0;
            hasTransparency = false;
            transparentIndex = 0;
            delayCs = 10;
        }

        if (frames.Count == 0)
        {
            throw new InvalidDataException("GIF contains no image frames.");
        }

        return new DecodedGif(width, height, frames);
    }

    private static void BlitFrame(
        byte[] canvas,
        int canvasW,
        int canvasH,
        int left,
        int top,
        int frameW,
        int frameH,
        bool interlaced,
        byte[] indices,
        byte[] colorTable,
        bool hasTransparency,
        int transparentIndex)
    {
        var paletteEntries = colorTable.Length / 3;
        var srcIdx = 0;

        if (!interlaced)
        {
            for (var y = 0; y < frameH; y++)
            {
                BlitRow(canvas, canvasW, canvasH, left, top + y, frameW, indices, ref srcIdx, colorTable, paletteEntries, hasTransparency, transparentIndex);
            }

            return;
        }

        ReadOnlySpan<int> passStarts = [0, 4, 2, 1];
        ReadOnlySpan<int> passSteps = [8, 8, 4, 2];
        for (var pass = 0; pass < 4; pass++)
        {
            for (var y = passStarts[pass]; y < frameH; y += passSteps[pass])
            {
                BlitRow(canvas, canvasW, canvasH, left, top + y, frameW, indices, ref srcIdx, colorTable, paletteEntries, hasTransparency, transparentIndex);
            }
        }
    }

    private static void BlitRow(
        byte[] canvas,
        int canvasW,
        int canvasH,
        int left,
        int destY,
        int frameW,
        byte[] indices,
        ref int srcIdx,
        byte[] colorTable,
        int paletteEntries,
        bool hasTransparency,
        int transparentIndex)
    {
        if (destY < 0 || destY >= canvasH)
        {
            srcIdx += frameW;
            return;
        }

        var rowOffset = destY * canvasW;
        for (var x = 0; x < frameW; x++)
        {
            if (srcIdx >= indices.Length)
            {
                return;
            }

            var colorIdx = indices[srcIdx++];
            if (hasTransparency && colorIdx == transparentIndex)
            {
                continue;
            }

            var destX = left + x;
            if (destX < 0 || destX >= canvasW || colorIdx >= paletteEntries)
            {
                continue;
            }

            var dst = (rowOffset + destX) * 4;
            var pal = colorIdx * 3;
            canvas[dst] = colorTable[pal];
            canvas[dst + 1] = colorTable[pal + 1];
            canvas[dst + 2] = colorTable[pal + 2];
            canvas[dst + 3] = 255;
        }
    }

    private static void ClearRect(byte[] canvas, int canvasW, int canvasH, int left, int top, int frameW, int frameH)
    {
        var x0 = Math.Clamp(left, 0, canvasW);
        var x1 = Math.Clamp(left + frameW, 0, canvasW);
        var y0 = Math.Clamp(top, 0, canvasH);
        var y1 = Math.Clamp(top + frameH, 0, canvasH);
        var spanBytes = (x1 - x0) * 4;
        if (spanBytes <= 0)
        {
            return;
        }

        for (var y = y0; y < y1; y++)
        {
            Array.Clear(canvas, (y * canvasW + x0) * 4, spanBytes);
        }
    }

    private static byte[] DecompressLzw(byte[] lzwData, int minCodeSize, int expectedPixels)
    {
        const int maxTableSize = 4096;
        var clearCode = 1 << minCodeSize;
        var eoiCode = clearCode + 1;

        var prefix = new int[maxTableSize];
        var suffix = new byte[maxTableSize];
        var stack = new byte[maxTableSize];
        var output = new byte[expectedPixels];

        var codeSize = minCodeSize + 1;
        var codeMask = (1 << codeSize) - 1;
        var available = clearCode + 2;
        var oldCode = -1;
        var firstChar = 0;

        for (var i = 0; i < clearCode; i++)
        {
            prefix[i] = 0;
            suffix[i] = (byte)i;
        }

        var bitBuf = 0;
        var bitCount = 0;
        var dataPos = 0;
        var outPos = 0;

        while (outPos < expectedPixels)
        {
            while (bitCount < codeSize)
            {
                if (dataPos >= lzwData.Length)
                {
                    return output;
                }

                bitBuf |= lzwData[dataPos++] << bitCount;
                bitCount += 8;
            }

            var code = bitBuf & codeMask;
            bitBuf >>= codeSize;
            bitCount -= codeSize;

            if (code == clearCode)
            {
                codeSize = minCodeSize + 1;
                codeMask = (1 << codeSize) - 1;
                available = clearCode + 2;
                oldCode = -1;
                continue;
            }

            if (code == eoiCode)
            {
                break;
            }

            if (oldCode == -1)
            {
                if (code < clearCode)
                {
                    output[outPos++] = suffix[code];
                    firstChar = code;
                    oldCode = code;
                }

                continue;
            }

            var inCode = code;
            var stackTop = 0;
            if (code >= available)
            {
                if (code > available)
                {
                    break;
                }

                stack[stackTop++] = (byte)firstChar;
                code = oldCode;
            }

            while (code >= clearCode)
            {
                if (stackTop >= maxTableSize)
                {
                    break;
                }

                stack[stackTop++] = suffix[code];
                code = prefix[code];
            }

            firstChar = suffix[code];
            stack[stackTop++] = (byte)firstChar;

            while (stackTop > 0 && outPos < expectedPixels)
            {
                output[outPos++] = stack[--stackTop];
            }

            if (available < maxTableSize)
            {
                prefix[available] = oldCode;
                suffix[available] = (byte)firstChar;
                available++;
                if ((available & codeMask) == 0 && available < maxTableSize)
                {
                    codeSize++;
                    codeMask = (1 << codeSize) - 1;
                }
            }

            oldCode = inCode;
        }

        return output;
    }

    private static byte[] ReadSubBlocks(ReadOnlySpan<byte> data, ref int pos)
    {
        var chunks = new List<(int Offset, int Length)>();
        var total = 0;
        while (pos < data.Length)
        {
            var len = data[pos++];
            if (len == 0)
            {
                break;
            }

            var actual = Math.Min(len, data.Length - pos);
            chunks.Add((pos, actual));
            total += actual;
            pos += actual;
        }

        var buffer = new byte[total];
        var dst = 0;
        foreach (var (offset, length) in chunks)
        {
            data.Slice(offset, length).CopyTo(buffer.AsSpan(dst, length));
            dst += length;
        }

        return buffer;
    }

    private static void SkipSubBlocks(ReadOnlySpan<byte> data, ref int pos)
    {
        while (pos < data.Length)
        {
            var len = data[pos++];
            if (len == 0)
            {
                break;
            }

            pos = Math.Min(data.Length, pos + len);
        }
    }

    private static int ReadUInt16(ReadOnlySpan<byte> data, ref int pos)
    {
        var value = data[pos] | (data[pos + 1] << 8);
        pos += 2;
        return value;
    }
}
