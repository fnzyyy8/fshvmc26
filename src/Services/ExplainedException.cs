using System;

namespace VmControl;

/// <summary>Kesalahan dengan pesan untuk pengguna. Rincian teknisnya hanya dicatat di Aktivitas.</summary>
public class ExplainedException(string message, string detail) : Exception(message)
{
    public string Detail { get; } = detail;
}
