using System.Runtime.InteropServices;

namespace LecteurWord.Flow;

internal static partial class ThreadCpuClock
{
    internal static long? Nanoseconds()
    {
        if (OperatingSystem.IsWindows())
            return GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user)
                ? (kernel + user) * 100L : null;
        if(!OperatingSystem.IsLinux()||RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            return null;
        // Linux CLOCK_THREAD_CPUTIME_ID excludes time descheduled and other threads.
        return ClockGetTime(3,out var time)==0?time.Seconds*1_000_000_000L+time.Nanoseconds:null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Timespec
    {
        internal long Seconds,Nanoseconds;
    }

    [LibraryImport("libc",EntryPoint="clock_gettime")]
    private static partial int ClockGetTime(int clock,out Timespec time);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
}
