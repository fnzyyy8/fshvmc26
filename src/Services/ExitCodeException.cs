using System;

namespace VmControl;

/// <summary>Perintah di VM selesai dengan kode selain 0. 255 berarti koneksinya yang gagal.</summary>
public class ExitCodeException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
