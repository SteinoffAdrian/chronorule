using System.Runtime.InteropServices;
using ChronoRule.Core.Interfaces;

namespace ChronoRule.Core.Infrastructure;

public sealed class Win32IdleDetector : IIdleDetector
{
    public TimeSpan GetIdleDuration()
    {
        var info = new NativeMethods.LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.LASTINPUTINFO>()
        };

        if (!NativeMethods.GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        // Unchecked subtraction handles 32-bit Environment.TickCount wrap-around every 49.7 days
        uint currentTick = unchecked((uint)Environment.TickCount);
        uint idleMilliseconds = unchecked(currentTick - info.dwTime);
        return TimeSpan.FromMilliseconds(idleMilliseconds);
    }
}
