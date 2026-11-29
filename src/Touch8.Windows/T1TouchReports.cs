using System.Buffers.Binary;
using Touch8.Core;

namespace Touch8.Windows;

public enum TouchBarTouchPhase { Pressed, Moved, Released }

public readonly record struct TouchBarTouch(TouchBarTouchPhase Phase, float X, float Y);

internal sealed class T1TouchReports
{
    internal const int ReportLength = 53;
    private const int ContactCount = 10;
    private const int ContactLength = 4;
    private const byte Touch = 0x20;
    private const int MaxX = 32767;
    private const int MaxY = 127;

    private int activeSlot = -1;
    private bool waitingForLift;
    private float lastX;
    private float lastY;

    internal TouchBarTouch? Read(ReadOnlySpan<byte> report)
    {
        if (report.Length != ReportLength || report[0] != 0)
            return null;

        int first = -1;
        for (int slot = 0; slot < ContactCount; slot++)
        {
            if ((report[1 + slot * ContactLength] & Touch) != 0)
            {
                first = slot;
                break;
            }
        }

        if (waitingForLift)
        {
            waitingForLift = first >= 0;
            return null;
        }

        int selected = activeSlot >= 0 ? activeSlot : first;
        if (selected < 0)
            return null;

        var contact = report.Slice(1 + selected * ContactLength, ContactLength);
        if ((contact[0] & Touch) == 0)
        {
            activeSlot = -1;
            waitingForLift = first >= 0;
            return new(TouchBarTouchPhase.Released, lastX, lastY);
        }

        int x = BinaryPrimitives.ReadUInt16LittleEndian(contact[1..]);
        int y = contact[3];
        if (x > MaxX || y > MaxY)
            return null;

        bool pressed = activeSlot < 0;
        activeSlot = selected;
        float logicalX = x * BarGeometry.Width / MaxX;
        float logicalY = y * BarGeometry.Height / MaxY;
        if (!pressed && logicalX == lastX && logicalY == lastY)
            return null;

        lastX = logicalX;
        lastY = logicalY;
        return new(pressed ? TouchBarTouchPhase.Pressed : TouchBarTouchPhase.Moved, logicalX, logicalY);
    }
}
