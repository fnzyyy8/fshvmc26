using System.Collections.Generic;
using System.Linq;

namespace VmControl;

public enum DockerState { NotSetUp, SettingUp, Unknown, Off, Starting, Stopping, Ready, Attention, DockerDown, Lost, Crashed }

/// <summary>Tombol di samping judul. Paling banyak satu, sesuai keadaan.</summary>
public enum HeadAction { None, TurnOn, Look, Restart }

/// <summary>Status Docker di atas jendela.</summary>
/// <param name="LookKey">Yang dipilih oleh tombol Lihat, misalnya "p:Toko". Selain itu null.</param>
public record StatusHead(DockerState State, Health Health, string Title, string Detail, HeadAction Action, string LookKey)
{
    /// <param name="wasOk">VM pernah menjawab sejak dinyalakan, jadi diam berarti terputus, bukan masih booting.</param>
    public static StatusHead Of(VmStatus s, bool loaded, bool wasOk, PowerPhase power, IReadOnlyList<ProjectConfig> projects)
    {
        if (!loaded)
            return new(DockerState.Unknown, Health.Off, T.CheckingDocker, "", HeadAction.None, null);
        if (s.VmRunning && power == PowerPhase.Stopping)
            return new(DockerState.Stopping, Health.Warn, T.DockerStopping, T.DockerStoppingHint, HeadAction.None, null);
        if (power == PowerPhase.Starting && !s.DockerOk)
            return Starting();
        if (!s.VmRunning)
            return new(DockerState.Off, Health.Off, T.DockerOff, T.DockerOffHint, HeadAction.TurnOn, null);
        if (s.Panic)
            return new(DockerState.Crashed, Health.Bad, T.DockerCrashed, T.DockerCrashedHint, HeadAction.Restart, null);
        if (!s.SshOk)
            return wasOk ? new(DockerState.Lost, Health.Warn, T.DockerLost, T.DockerLostHint, HeadAction.None, null) : Starting();
        if (!s.DockerOk)
            return new(DockerState.DockerDown, Health.Warn, T.DockerTrouble, T.DockerTroubleHint, HeadAction.Restart, null);
        var troubles = Troubles(s, projects).ToList();
        if (troubles.Count > 0)
        {
            var (text, key) = troubles[0];
            return new(DockerState.Attention, Health.Warn, T.DockerAttention, troubles.Count == 1 ? text : T.AndMore(text, troubles.Count - 1), HeadAction.Look, key);
        }
        int n = RunningProjects(s, projects).Count;
        return new(DockerState.Ready, Health.Ok, T.DockerReady, n == 0 ? T.NoProjectsRunning : T.ProjectsRunning(n), HeadAction.None, null);
    }

    /// <summary>Nama proyek yang minimal satu container-nya berjalan: yang terdaftar dulu, lalu proyek compose lain. Container lepas tidak dihitung.</summary>
    public static List<string> RunningProjects(VmStatus s, IReadOnlyList<ProjectConfig> projects)
    {
        var dirs = s.Containers.Where(c => c.Running && !string.IsNullOrEmpty(c.WorkingDir)).Select(c => c.WorkingDir.TrimEnd('/')).Distinct().ToList();
        return projects.Where(p => dirs.Any(p.Owns)).Select(p => p.Name)
            .Concat(dirs.Where(d => projects.All(p => !p.Owns(d))).Select(d => d.Substring(d.LastIndexOf('/') + 1)).Order()).ToList();
    }

    /// <summary>Selama halaman Siapkan belum selesai. Tombolnya ada di halaman itu.</summary>
    public static StatusHead Of(SetupState setup) => setup == SetupState.Running
        ? new(DockerState.SettingUp, Health.Warn, T.DockerSettingUp, T.DockerSettingUpHint, HeadAction.None, null)
        : new(DockerState.NotSetUp, Health.Off, T.DockerNotSetUp, setup switch { SetupState.Failed => T.DockerFailedHint, SetupState.Unfinished => T.DockerUnfinishedHint, _ => T.DockerNotSetUpHint }, HeadAction.None, null);

    static StatusHead Starting() => new(DockerState.Starting, Health.Warn, T.DockerStarting, T.DockerStartingHint, HeadAction.None, null);

    /// <summary>Paling banyak satu untuk tiap proyek. Container yang sengaja dihentikan bukan masalah.</summary>
    static IEnumerable<(string Text, string Key)> Troubles(VmStatus s, IReadOnlyList<ProjectConfig> projects)
    {
        var bad = s.Containers.Where(c => c.Unhealthy || DockerInfo.Of(c) == Health.Bad).OrderBy(c => c.Name, System.StringComparer.Ordinal).ToList();
        foreach (var p in projects)
        {
            var mine = bad.FirstOrDefault(c => p.Owns(c.WorkingDir));
            if (mine != null)
                yield return (T.ProjectTrouble(p.Name, mine.Name), NavRow.KeyOf(p));
            else if (s.Urls.TryGetValue(p.Name, out bool opens) && !opens && !s.Starting.Contains(p.Name))
                yield return (T.ProjectNotOpening(p.Name), NavRow.KeyOf(p));
        }
        foreach (var c in bad.Where(c => projects.All(p => !p.Owns(c.WorkingDir))))
            yield return (T.ContainerTrouble(c.Name), NavRow.KeyOf(c));
    }
}
