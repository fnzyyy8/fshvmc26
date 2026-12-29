using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>"vmc install php node": memasang alat di VM, satu kali untuk semua proyek. Yang sudah ada dilewati.</summary>
public static class ToolInstaller
{
    /// <param name="Commands">Alatnya dianggap ada jika semua perintah ini ada.</param>
    /// <param name="Npm">Paket npm, bukan paket Ubuntu. Node ikut dipasang.</param>
    sealed record Tool(string Name, string[] Aliases, string[] Commands, string Packages, string Version, bool Npm = false);

    static readonly Tool[] Tools =
    [
        new("php", ["composer"], ["php", "composer", "unzip"], "php-cli php-mbstring php-xml php-curl php-zip php-intl php-bcmath php-gd php-sqlite3 php-mysql php-pgsql php-redis composer unzip", "php -r 'echo PHP_VERSION;'"),
        // Node di Ubuntu terlalu lama untuk Vite, jadi diambil dari nodejs.org dan dicocokkan dengan hash-nya.
        new("node", ["nodejs", "npm", "npx"], ["node", "npm"], "xz-utils curl ca-certificates", "node --version"),
        new("java", ["jdk", "javac", "maven", "mvn"], ["javac", "mvn"], "default-jdk-headless maven", "javac --version"),
        new("python", ["python3", "pip", "pip3"], ["python", "pip"], "python3-venv python3-pip python-is-python3", "python --version"),
        new("go", ["golang"], ["go"], "golang-go", "go version"),
        // Nama programnya bukan nama paketnya.
        new("mysql", ["mysqldump"], ["mysql"], "mysql-client", "mysql --version"),
        new("psql", ["pg_dump", "pg_restore"], ["psql"], "postgresql-client", "psql --version"),
        new("redis-cli", [], ["redis-cli"], "redis-tools", "redis-cli --version"),
        new("pnpm", [], ["pnpm"], "", "pnpm --version", true),
        new("yarn", [], ["yarn"], "", "yarn --version", true)
    ];

    const string NodeRelease = "https://nodejs.org/dist/latest-v24.x";

    static Tool Find(string name) => Tools.FirstOrDefault(t => t.Name == name || t.Aliases.Contains(name));

    /// <summary>Nama untuk "vmc install" yang menyediakan perintah ini, atau null jika nama paketnya tidak diketahui.</summary>
    public static string For(string command) => Find(command)?.Name;

    /// <summary>Skrip bash untuk root. Melempar pesan untuk pengguna jika namanya tidak bisa menjadi nama paket.</summary>
    public static string Script(IEnumerable<string> names)
    {
        var all = names.Select(n => n.ToLowerInvariant()).ToList();
        foreach (var n in all.Where(n => !Regex.IsMatch(n, @"^[a-z0-9][a-z0-9+.-]*\z")))
            throw new InvalidOperationException(T.VmcBadPackage(n));
        var known = all.Select(Find).Where(t => t != null).Distinct().ToList();
        var npm = known.Where(t => t.Npm).ToList();
        known.RemoveAll(npm.Contains);
        if (npm.Count > 0 && known.All(t => t.Name != "node"))
            known.Add(Find("node"));
        var other = all.Where(n => Find(n) == null).Distinct().ToList();
        var s = new StringBuilder("set -eo pipefail\n" +
            // Tanpa NEEDRESTART_SUSPEND, Ubuntu bisa menyalakan ulang Docker beserta semua container setelah memasang paket.
            "export DEBIAN_FRONTEND=noninteractive NEEDRESTART_SUSPEND=1\n" +
            "say() { echo \"[VM Control] $*\"; }\nhas() { for c in \"$@\"; do command -v \"$c\" >/dev/null 2>&1 || return 1; done; }\npackages=; node=\n");
        foreach (var t in known)
            s.Append("if has " + string.Join(" ", t.Commands) + "; then say \"" + t.Name + " is already installed: $(" + t.Version + ")\"; else packages=\"$packages " + t.Packages + "\"" + (t.Name == "node" ? "; node=1" : "") + "; fi\n");
        foreach (var n in other)
            s.Append("if dpkg-query -W -f='${Status}' " + n + " 2>/dev/null | grep -q 'ok installed'; then say \"" + n + " is already installed\"; else packages=\"$packages " + n + "\"; fi\n");
        s.Append("if [ -n \"$packages\" ]; then\n" +
            "  apt-get -o DPkg::Lock::Timeout=300 update\n" +
            "  apt-get -o DPkg::Lock::Timeout=300 install -y --no-install-recommends $packages\n" +
            "fi\n");
        if (known.Any(t => t.Name == "node"))
            s.Append("if [ -n \"$node\" ]; then\n" +
                "  t=$(mktemp -d); trap 'rm -rf \"$t\"' EXIT; cd \"$t\"\n" +
                "  curl -fsSL " + NodeRelease + "/SHASUMS256.txt | grep -- '-linux-x64.tar.xz$' > sum\n" +
                "  f=$(awk '{print $2}' sum)\n" +
                "  curl -fSL --progress-bar -O " + NodeRelease + "/$f\n" +
                "  sha256sum -c sum\n" +
                "  tar -xJf \"$f\" -C /usr/local --strip-components=1 --no-same-owner --exclude='*.md' --exclude='*/LICENSE'\n" +
                "fi\n");
        foreach (var t in npm)
            s.Append("if has " + t.Name + "; then say \"" + t.Name + " is already installed: $(" + t.Version + ")\"; else npm install -g --prefix /usr/local " + t.Name + "; fi\n");
        s.Append("if [ -n \"$packages\" ]; then say \"Done.\"; fi\n");
        return s.ToString();
    }

    public const string Paths = "export PATH=\"$HOME/.local/bin:$HOME/.config/composer/vendor/bin:$HOME/go/bin:$PATH\"";

    /// <summary>
    /// Disiapkan sebelum perintah berjalan langsung di VM: program dari "npm install -g", "composer global require", dan "pip install" ikut ditemukan,
    /// dan alat yang belum ada dijelaskan cara memasangnya.
    /// </summary>
    public static string Prepare(string command, string missing) =>
        Paths + " NPM_CONFIG_PREFIX=\"$HOME/.local\" PIP_BREAK_SYSTEM_PACKAGES=1" +
        (command.Contains('/') ? "" : " && { command -v " + Shell.Quote(command) + " >/dev/null || { echo " + Shell.Quote("[VM Control] " + missing) + " >&2; exit 127; }; }");
}
