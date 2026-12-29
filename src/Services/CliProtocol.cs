using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Pesan antara docker.exe atau vmc.exe dan aplikasi. File ini dipakai kedua program, jadi tidak boleh bergantung pada file lain.
/// Terminal mengirim "request" untuk docker atau "exec" untuk perintah di container proyek, lalu "answer" (Yes, atau Code untuk "choose"), dan "exit" (Code).
/// Aplikasi mengirim "info" (Text), "ask" (Text), "choose" (Text, Args), "run" (Exe, Arguments), "done" (Code), dan "fail" (Text).
/// </summary>
public class CliMessage
{
    public string Type;
    public int Version;
    public string[] Args;
    public string Cwd;
    public Dictionary<string, string> Env;
    /// <summary>Tty: stdin dan stdout adalah terminal. CanAsk: pengguna bisa membaca pertanyaan dan menjawabnya.</summary>
    public bool Tty, CanAsk, Yes;
    /// <summary>Diketik dengan vmc, yang hanya melayani folder proyek terdaftar.</summary>
    public bool Vmc;
    public int Code;
    public string Text, Exe, Arguments;
}

[JsonSourceGenerationOptions(IncludeFields = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(CliMessage))]
partial class CliJson : JsonSerializerContext { }

public static class CliProtocol
{
    public const int Version = 1;

    /// <summary>Nama yang sama untuk file setelan yang sama. Juga menjadi nama pipe.</summary>
    public static string InstanceId(string configPath) =>
        "VMControl-" + BitConverter.ToString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(configPath).ToLowerInvariant())), 0, 8);

    /// <summary>
    /// Pipe itu dibuat akun ini. PipeOptions.CurrentUserOnly tidak cukup untuk terminal: pada akun admin, Windows mencatat grup Administrators sebagai pemilik,
    /// sedangkan Git Bash mengubah pemilik di token programnya menjadi akunnya sendiri, jadi keduanya tidak pernah sama.
    /// </summary>
    /// <param name="admin">Program ini berjalan sebagai admin.</param>
    public static bool Trusted(SecurityIdentifier pipeOwner, SecurityIdentifier user, bool admin) =>
        pipeOwner != null && (pipeOwner == user || admin && pipeOwner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

    /// <summary>Satu pesan adalah satu baris JSON.</summary>
    public static async Task Write(Stream s, CliMessage m, CancellationToken ct)
    {
        await s.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(m, CliJson.Default.CliMessage) + "\n"), ct);
        await s.FlushAsync(ct);
    }

    /// <summary>null jika terputus.</summary>
    public static async Task<CliMessage> Read(StreamReader r, CancellationToken ct)
    {
        try
        {
            var line = await r.ReadLineAsync(ct);
            return line == null ? null : JsonSerializer.Deserialize(line, CliJson.Default.CliMessage);
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }
}
