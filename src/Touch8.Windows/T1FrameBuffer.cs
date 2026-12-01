using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;
using Touch8.Core;

namespace Touch8.Windows;

internal sealed class T1FrameBuffer : IDisposable
{
    private const int Width = 2170;
    private const int Height = 60;
    private const int HeaderLength = 16;

    private readonly BarRenderer renderer = new();
    private readonly byte[] packet = new byte[HeaderLength + Width * Height * 3];
    private SKBitmap current = CreateBitmap();
    private SKBitmap previous = CreateBitmap();

    internal T1FrameBuffer() =>
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), 0x52474241);

    internal bool Send(SafeFileHandle handle, BarFrame frame, bool full, float brightness)
    {
        using (var canvas = new SKCanvas(current))
            renderer.Draw(canvas, new(Width, Height), frame);

        var pixels = current.GetPixelSpan();
        if (brightness < 1)
        {
            for (int pixel = 0; pixel < pixels.Length; pixel += 4)
            {
                pixels[pixel] = (byte)(pixels[pixel] * brightness);
                pixels[pixel + 1] = (byte)(pixels[pixel + 1] * brightness);
                pixels[pixel + 2] = (byte)(pixels[pixel + 2] * brightness);
            }
        }

        var bounds = full ? new SKRectI(0, 0, Width, Height) : ChangedBounds(pixels, previous.GetPixelSpan());
        if (bounds.IsEmpty)
            return false;

        BinaryPrimitives.WriteUInt16LittleEndian(packet, (ushort)bounds.Left);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), (ushort)bounds.Top);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), (ushort)bounds.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), (ushort)bounds.Height);
        int length = HeaderLength;
        for (int row = bounds.Top; row < bounds.Bottom; row++)
        {
            int start = row * current.RowBytes + bounds.Left * 4;
            int end = start + bounds.Width * 4;
            for (int pixel = start; pixel < end; pixel += 4)
            {
                packet[length++] = pixels[pixel];
                packet[length++] = pixels[pixel + 1];
                packet[length++] = pixels[pixel + 2];
            }
        }

        T1Device.UpdateDisplay(handle, packet, length);
        (current, previous) = (previous, current);
        return true;
    }

    private SKRectI ChangedBounds(ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> baseline)
    {
        int left = Width, right = 0, top = Height, bottom = 0;
        for (int row = 0; row < Height; row++)
        {
            int offset = row * current.RowBytes;
            var currentRow = MemoryMarshal.Cast<byte, uint>(pixels.Slice(offset, Width * 4));
            var previousRow = MemoryMarshal.Cast<byte, uint>(baseline.Slice(offset, Width * 4));
            if (currentRow.SequenceEqual(previousRow))
                continue;

            top = Math.Min(top, row);
            bottom = row + 1;
            int start = 0;
            while (start < left && currentRow[start] == previousRow[start])
                start++;
            left = Math.Min(left, start);

            int end = Width;
            while (end > right && currentRow[end - 1] == previousRow[end - 1])
                end--;
            right = Math.Max(right, end);
        }

        return top == Height ? SKRectI.Empty : new(left, top, right, bottom);
    }

    private static SKBitmap CreateBitmap() => new(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque);

    public void Dispose()
    {
        current.Dispose();
        previous.Dispose();
        renderer.Dispose();
    }
}
