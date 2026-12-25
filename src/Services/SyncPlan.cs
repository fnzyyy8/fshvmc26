using System;
using System.Collections.Generic;
using System.Linq;

namespace VmControl;

public enum SyncAction
{
    /// <summary>Kedua sisi sudah sama, atau sama-sama tidak ada.</summary>
    None,
    Send,
    Pull,
    /// <summary>Versi Windows dipakai, versi VM dicadangkan dulu.</summary>
    SendKeepVm,
    /// <summary>Versi VM dipakai, versi Windows dicadangkan dulu.</summary>
    PullKeepLocal,
    DeleteInVm,
    /// <summary>Dihapus di VM: versi Windows dipindahkan ke folder cadangan.</summary>
    RecoverLocal,
    /// <summary>Kedua sisi berubah. Isinya harus dibandingkan, lalu diputuskan lewat Differs.</summary>
    NeedHash
}

/// <summary>Menentukan arah sinkronisasi tiap file. Tidak membaca disk dan tidak menghubungi VM.</summary>
public static class SyncPlan
{
    public static Dictionary<string, SyncAction> Decide(Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, SyncRecord record)
    {
        var plan = new Dictionary<string, SyncAction>(StringComparer.Ordinal);
        foreach (var f in local.Keys.Union(remote.Keys).Union(record.Files.Keys))
        {
            local.TryGetValue(f, out FileEntry l);
            remote.TryGetValue(f, out FileEntry r);
            record.Files.TryGetValue(f, out FileEntry was);
            plan[f] = One(l, r, was);
        }
        return plan;
    }

    static SyncAction One(FileEntry l, FileEntry r, FileEntry was)
    {
        if (l == null && r == null)
            return SyncAction.None;
        // Tanpa catatan tidak bisa dibedakan antara "dibuat di sini" dan "dihapus di sana", jadi file hanya digabungkan.
        if (was == null)
            return r == null ? SyncAction.Send : l == null ? SyncAction.Pull : SyncRecord.Same(l, r) ? SyncAction.None : SyncAction.NeedHash;
        bool here = l == null || !SameLocal(was, l), there = r == null || !SameInVm(was, r);
        if (!here && !there)
            return SyncAction.None;
        if (!there)
            return l == null ? SyncAction.DeleteInVm : SyncAction.Send;
        if (!here)
            return r == null ? SyncAction.RecoverLocal : SyncAction.Pull;
        return l == null ? SyncAction.Pull : r == null ? SyncAction.Send : SyncAction.NeedHash;
    }

    /// <summary>Setelah isinya terbukti berbeda. Tanpa catatan, yang lebih baru dipakai; yang lain selalu dicadangkan.</summary>
    public static SyncAction Differs(FileEntry local, FileEntry remote, bool recorded) =>
        recorded || local.Mtime - remote.Mtime >= -2 ? SyncAction.SendKeepVm : SyncAction.PullKeepLocal;

    public static bool SameLocal(FileEntry was, FileEntry now) => was.Size == now.Size && Math.Abs(was.Mtime - now.Mtime) <= 0.001;

    /// <summary>Catatan lama tidak menyimpan waktu di VM. Untuk itu berlaku selisih 2 detik, karena tar hanya mengirim detiknya.</summary>
    public static bool SameInVm(FileEntry was, FileEntry now) =>
        was.VmMtime == 0 ? SyncRecord.Same(was, now) : was.Size == now.Size && Math.Abs(was.VmMtime - now.Mtime) <= 0.0005;
}
