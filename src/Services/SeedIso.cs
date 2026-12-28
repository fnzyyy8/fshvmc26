using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using DiscUtils.Iso9660;

namespace VmControl;

/// <param name="InstanceId">Cloud-init menyiapkan ulang VM hanya jika ini berganti.</param>
/// <param name="Proxy">Alamat proxy Windows, atau null.</param>
/// <param name="CaCertificates">Sertifikat perusahaan yang dipercaya Windows, dalam PEM.</param>
public record SeedOptions(string InstanceId, string User, string PublicKey, string Proxy, IReadOnlyList<string> CaCertificates);

/// <summary>Cakram kecil yang dibaca cloud-init saat booting pertama: akun, kunci, proxy, sertifikat, dan skrip pemasangan Docker.</summary>
public static class SeedIso
{
    /// <summary>Alamat laptop ini dilihat dari dalam VM (jaringan "user" QEMU).</summary>
    public const string Host = "10.0.2.2";
    public const string Script = "/usr/local/sbin/vmcontrol-siapkan";
    /// <summary>Dibuat setelah Docker terbukti berjalan.</summary>
    public const string Done = "/var/lib/vmcontrol/siap";

    public static void Write(string path, SeedOptions o)
    {
        if (!Regex.IsMatch(o.InstanceId ?? "", @"^[A-Za-z0-9._-]{1,64}\z"))
            throw new ArgumentException(T.BadVmId);
        if (!Regex.IsMatch(o.User ?? "", @"^[a-z][a-z0-9_-]{0,30}\z"))
            throw new ArgumentException(T.BadVmAccount(o.User));
        if (!Regex.IsMatch(o.PublicKey ?? "", @"^ssh-ed25519 [A-Za-z0-9+/=]+( [A-Za-z0-9@._-]+)?\z"))
            throw new ArgumentException(T.BadPublicKey);
        // JSON adalah YAML yang sah. Dengan begitu tidak ada karakter yang bisa merusak susunannya.
        var user = "#cloud-config\n" + Json(UserData(o)) + "\n";
        var meta = Json(new Dictionary<string, object> { ["instance-id"] = o.InstanceId, ["local-hostname"] = "vmcontrol" }) + "\n";

        var b = new CDBuilder { UseJoliet = true, VolumeIdentifier = "CIDATA" };
        b.AddFile("user-data", Encoding.UTF8.GetBytes(user));
        b.AddFile("meta-data", Encoding.UTF8.GetBytes(meta));
        var tmp = path + ".tmp";
        b.Build(tmp);
        using (var f = new FileStream(tmp, FileMode.Open, FileAccess.Write))
        {
            // CDBuilder mengisi sisa label Joliet dengan byte 0x20 0x20, bukan spasi UTF-16. Cloud-init lalu tidak mengenali cakramnya.
            f.Position = 17 * 2048 + 40;
            f.Write(Encoding.BigEndianUnicode.GetBytes("CIDATA".PadRight(16)));
        }
        for (int i = 1; ; i++)
            try
            {
                File.Move(tmp, path, true);
                return;
            }
            catch (Exception e) when (i < 20 && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(100); } // pemindai Windows
    }

    static string Json(object x) => JsonSerializer.Serialize(x, new JsonSerializerOptions { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    static Dictionary<string, object> UserData(SeedOptions o)
    {
        var files = new List<object> { TextFile(Script, "0755", Install(o.User)) };
        if (ProxyFor(o.Proxy) is string proxy)
        {
            const string direct = "localhost,127.0.0.1,::1," + Host;
            files.Add(TextFile("/etc/docker/daemon.json", "0644", Json(new Dictionary<string, object>
            {
                ["proxies"] = new Dictionary<string, object> { ["http-proxy"] = proxy, ["https-proxy"] = proxy, ["no-proxy"] = direct }
            }) + "\n"));
            files.Add(TextFile("/etc/apt/apt.conf.d/95vmcontrol-proxy", "0644", "Acquire::http::Proxy \"" + proxy + "\";\nAcquire::https::Proxy \"" + proxy + "\";\n"));
            files.Add(TextFile("/etc/profile.d/vmcontrol-proxy.sh", "0644", string.Concat(new[] { "http_proxy", "https_proxy", "HTTP_PROXY", "HTTPS_PROXY" }.Select(n => "export " + n + "='" + proxy + "'\n")) +
                "export no_proxy='" + direct + "' NO_PROXY='" + direct + "'\n"));
        }
        var d = new Dictionary<string, object>
        {
            ["users"] = new[] { new Dictionary<string, object> {
                ["name"] = o.User,
                ["shell"] = "/bin/bash",
                ["lock_passwd"] = true,
                ["sudo"] = "ALL=(ALL) NOPASSWD:ALL",
                ["groups"] = new[] { "docker" },
                ["ssh_authorized_keys"] = new[] { o.PublicKey } } },
            ["ssh_pwauth"] = false,
            ["disable_root"] = true,
            ["write_files"] = files
        };
        if (o.CaCertificates?.Count > 0)
            d["ca_certs"] = new Dictionary<string, object> { ["trusted"] = o.CaCertificates.Select(Pem).ToArray() };
        return d;
    }

    static Dictionary<string, object> TextFile(string path, string mode, string content) =>
        new Dictionary<string, object> { ["path"] = path, ["permissions"] = mode, ["content"] = content };

    /// <summary>Hanya sertifikatnya: keterangan di sekitar PEM dibuang.</summary>
    static string Pem(string text)
    {
        try
        {
            using var c = X509Certificate2.CreateFromPem(text);
            return c.ExportCertificatePem() + "\n";
        }
        catch (CryptographicException e) { throw new ArgumentException(T.BadCertificate(e.Message)); }
    }

    /// <summary>Alamat proxy seperti yang harus dipakai dari dalam VM, atau null.</summary>
    static string ProxyFor(string proxy)
    {
        if (string.IsNullOrWhiteSpace(proxy))
            return null;
        if (!Uri.TryCreate(proxy.Trim(), UriKind.Absolute, out Uri u) || u.Scheme != "http" && u.Scheme != "https" || u.Host.Length == 0)
            throw new ArgumentException(T.BadProxy(proxy));
        if (u.UserInfo.Length > 0)
            throw new ArgumentException(T.ProxyLoginUnsupported);
        return u.Scheme + "://" + (u.IsLoopback ? Host : u.IdnHost.Contains(':') ? "[" + u.IdnHost + "]" : u.IdnHost) + ":" + u.Port + "/";
    }

    /// <summary>Dijalankan VM Control lewat SSH, dan boleh diulang. Jaringan sering belum siap saat booting pertama, jadi tiap unduhan dicoba beberapa kali. Baris berawalan @@ diterjemahkan SetupService.</summary>
    static string Install(string user) => $$"""
        #!/bin/bash
        # Dibuat oleh VM Control.
        set -euo pipefail
        exec 9>/run/vmcontrol-siapkan.lock
        flock 9 # skrip sebelumnya bisa masih berjalan setelah koneksinya putus
        [ -e {{Done}} ] && exit 0
        timeout 900 cloud-init status --wait >/dev/null || true
        [ -r /etc/profile.d/vmcontrol-proxy.sh ] && . /etc/profile.d/vmcontrol-proxy.sh
        export DEBIAN_FRONTEND=noninteractive
        coba() {
            for i in 1 2 3 4 5 6; do
                "$@" && return 0
                echo "@@ULANG $i $*"
                sleep $((i * 5))
            done
            return 1
        }
        . /etc/os-release
        echo "@@PASANG"
        dpkg --configure -a # pemasangan sebelumnya bisa terputus
        install -m 0755 -d /etc/apt/keyrings
        coba curl -fsSL --connect-timeout 20 {{Components.DockerRepository}}/gpg -o /etc/apt/keyrings/docker.asc
        chmod 0644 /etc/apt/keyrings/docker.asc
        echo "deb [arch=amd64 signed-by=/etc/apt/keyrings/docker.asc] {{Components.DockerRepository}} $VERSION_CODENAME stable" > /etc/apt/sources.list.d/docker.list
        coba apt-get -o DPkg::Lock::Timeout=600 update
        coba apt-get -o DPkg::Lock::Timeout=600 install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin acl
        usermod -aG docker {{user}}
        systemctl enable --now docker
        coba docker info >/dev/null
        docker compose version
        mkdir -p {{Path.GetDirectoryName(Done).Replace('\\', '/')}}
        touch {{Done}}
        echo "@@SIAP"
        """.Replace("\r", "") + "\n";
}
