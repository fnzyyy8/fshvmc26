using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.JobObjects;

namespace VmControl;

/// <summary>Menjalankan ssh.exe di terminal yang sama. Jika docker.exe mati dengan cara apa pun, ssh.exe ikut mati.</summary>
static class SshProcess
{
    public static unsafe int Run(string exe, string arguments)
    {
        using SafeFileHandle job = PInvoke.CreateJobObject(null, null);
        var limit = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        limit.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        PInvoke.SetInformationJobObject((HANDLE)job.DangerousGetHandle(), JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, &limit, (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());

        // Tanpa pengalihan apa pun, ssh.exe mewarisi stdin, stdout, stderr, dan jendela terminalnya.
        using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false });
        PInvoke.AssignProcessToJobObject(job, p.SafeHandle);
        p.WaitForExit();
        return p.ExitCode;
    }
}
