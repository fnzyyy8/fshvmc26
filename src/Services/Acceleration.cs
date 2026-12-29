using System;
using Windows.Win32;
using Windows.Win32.System.Hypervisor;

namespace VmControl;

/// <summary>
/// Windows Hypervisor Platform (WHPX): VM berjalan langsung di CPU, bukan diemulasikan. Memakainya tidak butuh admin,
/// tetapi mengaktifkannya butuh, jadi tidak ada di semua laptop.
/// </summary>
public static class Acceleration
{
    public static unsafe bool Available()
    {
        try
        {
            int present = 0;
            uint written = 0;
            return PInvoke.WHvGetCapability(WHV_CAPABILITY_CODE.WHvCapabilityCodeHypervisorPresent, &present, sizeof(int), &written).Succeeded && present != 0;
        }
        // DLL-nya hanya ada jika fitur Windows itu terpasang.
        catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
    }
}
