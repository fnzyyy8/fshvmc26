using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>Memahami argumen docker secukupnya: path Windows mana yang harus diterjemahkan, dan apakah perintahnya memakai folder proyek.</summary>
public class DockerCommandLine
{
    /// <summary>Perlu proyek dan sinkronisasi.</summary>
    public bool NeedsProject;
    public bool ChangesContainers;
    /// <summary>Compose bisa membuat container, jadi portnya harus dipilih dulu.</summary>
    public bool CreatesContainers;
    /// <summary>Letak perintah compose, misalnya "up", di antara argumennya. 0 jika bukan compose.</summary>
    public int ComposeAt;
    /// <summary>Container yang dinyalakan tetap berjalan setelah perintahnya selesai.</summary>
    public bool LeavesRunning;
    /// <summary>Container bisa membuat atau mengubah file proyek.</summary>
    public bool MayWriteFiles;
    /// <summary>Path Windows, seperti yang diketik, yang akan ditulis perintah ini.</summary>
    public List<string> Outputs = new List<string>();
    /// <summary>Nilai -f milik compose, seperti yang diketik.</summary>
    public List<string> ComposeFiles = new List<string>();
    /// <summary>Nama dari -e NAMA tanpa nilai.</summary>
    public List<string> EnvNames = new List<string>();

    readonly List<string> args;
    /// <summary>Path Windows bisa ditulis /c/folder.</summary>
    readonly bool gitBash;
    /// <summary>Argumen yang berisi path: nomor argumen dan cara menerjemahkannya.</summary>
    readonly Dictionary<int, Func<Func<string, string>, string>> edits = new Dictionary<int, Func<Func<string, string>, string>>();

    static HashSet<string> Set(string names) => new HashSet<string>(names.Split(' '));

    // Hanya opsi TANPA nilai yang didaftar. Opsi lain dianggap mengambil nilai.
    static readonly HashSet<string> GlobalFlags = Set("-D --debug --tls --tlsverify -v --version --help");
    static readonly HashSet<string> RunFlags = Set("-d -i -t -P -q --detach --interactive --tty --rm --init --privileged --publish-all --quiet --read-only --no-healthcheck --oom-kill-disable --sig-proxy --use-api-socket --help");
    static readonly HashSet<string> ExecFlags = Set("-d -i -t --detach --interactive --tty --privileged --help");
    static readonly HashSet<string> CopyFlags = Set("-a -L -q --archive --follow-link --quiet --all --help");
    static readonly HashSet<string> BuildFlags = Set("-q -D --quiet --debug --no-cache --pull --push --load --check --rm --force-rm --squash --compress --help");
    static readonly HashSet<string> ComposeValues = Set("-f --file -p --project-name --profile --env-file --project-directory --ansi --progress --parallel");
    static readonly HashSet<string> ComposeRunFlags = Set("-d -i -t -T -P -q --detach --interactive --tty --no-TTY --no-tty --build --rm --no-deps --quiet --quiet-pull --quiet-build --remove-orphans --service-ports --use-aliases --help");
    static readonly HashSet<string> ComposeExecFlags = Set("-d -i -t -T --detach --interactive --tty --no-TTY --no-tty --privileged --help");
    static readonly HashSet<string> Changing = Set("up down stop start restart rm kill run");
    static readonly HashSet<string> Creating = Set("up run create scale watch");
    static readonly HashSet<string> Writing = Set("up down stop start restart kill run exec cp save export");
    static readonly string[] Remote = { "https://", "http://", "git://", "ssh://", "oci://", "git@", "github.com/" };

    DockerCommandLine(IReadOnlyList<string> args, bool gitBash)
    {
        this.args = args.ToList();
        this.gitBash = gitBash;
    }

    public static DockerCommandLine Parse(IReadOnlyList<string> args, bool gitBash = false)
    {
        var c = new DockerCommandLine(args, gitBash);
        c.Read();
        return c;
    }

    /// <param name="toVm">Menerima path seperti yang diketik dan mengembalikan path VM, atau melempar pesan untuk pengguna.</param>
    public List<string> Translate(Func<string, string> toVm) =>
        args.Select((a, i) => edits.TryGetValue(i, out var edit) ? edit(toVm) : a).ToList();

    bool Leaves(string command, int from) => command == "start" || command == "restart" ||
        (command == "up" || command == "run") && args.Skip(from).Any(a => a == "--detach" || a == "--wait" || Regex.IsMatch(a, "^-[a-zA-Z]*d[a-zA-Z]*\\z"));

    string Windows(string typed) => gitBash ? TerminalInput.Drive(typed) : typed;

    string At(int i) => i < args.Count ? args[i] : "";

    void Read()
    {
        int i = Options(0, n => !GlobalFlags.Contains(n), (o, v, at) =>
        {
            if (o == "-H" || o == "--host" || o == "-c" || o == "--context")
                throw new InvalidOperationException(T.OptionUnsupported(o));
        });
        var command = At(i++);
        if (command == "compose")
        {
            Compose(i);
            return;
        }
        if (command == "buildx" && At(i) == "build" || command == "image" && (At(i) == "build" || At(i) == "save" || At(i) == "load")
            || command == "builder" && At(i) == "build" || command == "container")
            command = At(i++);
        MayWriteFiles = Writing.Contains(command);
        ChangesContainers = Changing.Contains(command) && command != "up" && command != "down";
        LeavesRunning = ChangesContainers && Leaves(command, i);
        switch (command)
        {
            case "run":
            case "create":
                Options(i, n => !RunFlags.Contains(n), RunOption);
                break;
            case "exec":
                Options(i, n => !ExecFlags.Contains(n), (o, v, at) =>
                {
                    EnvName(o, v.Text);
                    if (o == "--env-file")
                        Local(at, v);
                });
                break;
            case "build":
                NeedsProject = true;
                Build(i);
                break;
            case "cp":
                Copy(i);
                break;
            case "save":
            case "export":
            case "load":
                Options(i, n => n == "-o" || n == "--output" || n == "-i" || n == "--input" || n == "--platform", (o, v, at) =>
                {
                    if (command == "load" && (o == "-i" || o == "--input"))
                        Local(at, v);
                    else if (o != "--platform")
                        Output(at, v);
                }, _ => { });
                break;
        }
    }

    void Compose(int i)
    {
        i = Options(i, ComposeValues.Contains, (o, v, at) =>
        {
            if (o == "-f" || o == "--file")
                ComposeFiles.Add(Windows(v.Text));
            if (o == "-f" || o == "--file" || o == "--env-file" || o == "--project-directory")
                Local(at, v);
        });
        ComposeAt = i;
        var command = At(i++);
        CreatesContainers = Creating.Contains(command);
        NeedsProject = command != "" && command != "version" && command != "ls" && command != "help";
        ChangesContainers = Changing.Contains(command);
        MayWriteFiles = Writing.Contains(command);
        LeavesRunning = Leaves(command, i);
        if (command == "run")
            Options(i, n => !ComposeRunFlags.Contains(n), (o, v, at) =>
            {
                EnvName(o, v.Text);
                if (o == "-v" || o == "--volume")
                    Volume(at, v);
            });
        else if (command == "exec")
            Options(i, n => !ComposeExecFlags.Contains(n), (o, v, at) => EnvName(o, v.Text));
        else if (command == "cp")
            Copy(i);
    }

    void RunOption(string o, Value v, int at)
    {
        EnvName(o, v.Text);
        if (o == "-v" || o == "--volume")
            Volume(at, v);
        else if (o == "--mount")
            Fields(at, v, v.Text.Split(',').Contains("type=bind"), "source", "src");
        else if (o == "--env-file" || o == "--label-file")
            Local(at, v);
        else if (o == "--cidfile")
            throw new InvalidOperationException(T.CidfileUnsupported);
    }

    void Build(int i)
    {
        Options(i, n => !BuildFlags.Contains(n), (o, v, at) =>
        {
            if (o == "-f" || o == "--file")
                Local(at, v);
            else if (o == "--secret")
                Fields(at, v, true, "source", "src");
            else if (o == "--build-context" && v.Text.Contains('=') && !v.Text.Contains("://"))
            {
                int eq = v.Text.IndexOf('=') + 1;
                Local(at, new Value(v.Prefix + v.Text.Substring(0, eq), v.Text.Substring(eq)));
            }
        }, at => Local(at, new Value("", args[at])));
    }

    void Copy(int i)
    {
        var paths = new List<int>();
        Options(i, n => !CopyFlags.Contains(n), (o, v, at) => { }, paths.Add);
        if (paths.Count != 2)
            return; // docker sendiri yang menjelaskan kesalahannya
        var target = args[paths[1]];
        if (target != "-" && !InContainer(target))
            Output(paths[1], new Value("", target));
        if (!InContainer(args[paths[0]]))
            Local(paths[0], new Value("", args[paths[0]]));
    }

    static bool InContainer(string path) => !IsDrive(path) && !path.StartsWith('.') && !path.StartsWith('/') && !path.StartsWith('\\') && path.Contains(':');

    static bool IsDrive(string s) => s.Length > 1 && char.IsAsciiLetter(s[0]) && s[1] == ':' && (s.Length == 2 || s[2] == '\\' || s[2] == '/');

    void EnvName(string option, string value)
    {
        if ((option == "-e" || option == "--env") && value.Length > 0 && !value.Contains('='))
            EnvNames.Add(value);
    }

    /// <summary>Path di Windows. Alamat web dan "-" dibiarkan.</summary>
    void Local(int at, Value v)
    {
        if (v.Text.Length == 0 || v.Text == "-" || Remote.Any(r => v.Text.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
            return;
        NeedsProject = true;
        edits[at] = toVm => v.Prefix + toVm(Windows(v.Text));
    }

    /// <summary>Path di Windows yang akan ditulis. Docker menulisnya di VM, lalu sinkronisasi membawanya ke Windows.</summary>
    void Output(int at, Value v)
    {
        Outputs.Add(Windows(v.Text));
        Local(at, v);
    }

    /// <summary>asal:tujuan[:opsi]. Nama volume dan path Linux dibiarkan.</summary>
    void Volume(int at, Value v)
    {
        int end = v.Text.IndexOf(':', IsDrive(v.Text) ? 2 : 0);
        if (end < 0)
            return;
        var source = Windows(v.Text.Substring(0, end));
        if (!IsLocal(source))
            return;
        NeedsProject = true;
        edits[at] = toVm => v.Prefix + toVm(source) + v.Text.Substring(end);
    }

    static bool IsLocal(string source) => IsDrive(source) || source.StartsWith('.') || source.Contains('\\');

    /// <summary>Isian berbentuk kunci=nilai yang dipisah koma.</summary>
    void Fields(int at, Value v, bool local, params string[] keys)
    {
        var fields = v.Text.Split(',');
        Func<string, bool> path = f => keys.Any(k => f.StartsWith(k + "=")) && IsLocal(Windows(f.Substring(f.IndexOf('=') + 1)));
        if (!local || !fields.Any(path))
            return;
        NeedsProject = true;
        edits[at] = toVm => v.Prefix + string.Join(",", fields.Select(f => path(f) ? f.Substring(0, f.IndexOf('=') + 1) + toVm(Windows(f.Substring(f.IndexOf('=') + 1))) : f));
    }

    /// <summary>Nilai opsi, dan bagian argumen di depannya jika ditulis menyatu, misalnya "--file=".</summary>
    record struct Value(string Prefix, string Text);

    /// <summary>
    /// Membaca opsi mulai dari argumen ke-i. Tanpa onPositional, berhenti di argumen posisi pertama dan mengembalikan nomornya:
    /// setelah nama image atau layanan, opsinya milik program di dalam container.
    /// </summary>
    int Options(int i, Func<string, bool> takesValue, Action<string, Value, int> onOption, Action<int> onPositional = null)
    {
        for (; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "--")
            {
                if (onPositional == null)
                    return i + 1;
                for (i++; i < args.Count; i++)
                    onPositional(i);
                return i;
            }
            if (a.Length < 2 || a[0] != '-')
            {
                if (onPositional == null)
                    return i;
                onPositional(i);
                continue;
            }
            if (a[1] == '-')
            {
                int eq = a.IndexOf('=');
                var name = eq < 0 ? a : a.Substring(0, eq);
                if (eq >= 0)
                    onOption(name, new Value(a.Substring(0, eq + 1), a.Substring(eq + 1)), i);
                else if (takesValue(name) && i + 1 < args.Count)
                {
                    i++;
                    onOption(name, new Value("", args[i]), i);
                }
                continue;
            }
            // Huruf-huruf pendek boleh digabung, misalnya -dit atau -itv ASAL:TUJUAN.
            for (int k = 1; k < a.Length; k++)
            {
                var name = "-" + a[k];
                if (!takesValue(name))
                    continue;
                if (k + 1 < a.Length)
                {
                    int start = a[k + 1] == '=' ? k + 2 : k + 1;
                    onOption(name, new Value(a.Substring(0, start), a.Substring(start)), i);
                }
                else if (i + 1 < args.Count)
                {
                    i++;
                    onOption(name, new Value("", args[i]), i);
                }
                break;
            }
        }
        return i;
    }
}
