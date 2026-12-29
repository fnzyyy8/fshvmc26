using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using VmControl;

/// <summary>Memasang docker.exe ke PATH, memakai kunci registry sementara dan bukan PATH sungguhan.</summary>
static partial class Tests
{
    static async Task Installer()
    {
        var root = TempDir();
        var name = @"Software\VMControlTes-" + Guid.NewGuid().ToString("N");
        var bin = Path.Combine(root, "bin");
        var exe = Path.Combine(bin, "vmc.exe");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(name);
            Func<string> path = () => (string)key.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            byte[] content = Encoding.ASCII.GetBytes("satu");
            var cli = new CliInstaller(bin, key, () => new MemoryStream(content));

            cli.Update();
            Ok(!cli.Enabled && !Directory.Exists(bin), "belum diaktifkan: tidak ada yang dipasang");
            cli.Enabled = true;
            Ok(cli.Enabled && path() == bin && File.ReadAllText(exe) == "satu" && File.ReadAllText(Path.Combine(bin, "app.path")) == Environment.ProcessPath, "PATH yang belum ada dibuat, vmc.exe dan app.path ditulis");
            cli.Enabled = false;
            Ok(!cli.Enabled && path() == null, "melepas dari PATH yang tadinya tidak ada");

            foreach (var old in new[] { @"%USERPROFILE%\x;C:\a b", @"%USERPROFILE%\x;", @"C:\a;;C:\b" })
            {
                key.SetValue("Path", old, RegistryValueKind.ExpandString);
                cli.Enabled = true;
                cli.Enabled = true;
                var parts = path().Split(';');
                bool once = parts.Count(p => p == bin) == 1 && key.GetValueKind("Path") == RegistryValueKind.ExpandString;
                cli.Enabled = false;
                Ok(once && path() == old && key.GetValueKind("Path") == RegistryValueKind.ExpandString, "PATH kembali persis seperti semula: " + old);
            }
            key.SetValue("Path", @"C:\a;" + bin.ToUpperInvariant() + @"\;C:\b", RegistryValueKind.String);
            Ok(cli.Enabled, "folder yang ditulis berbeda tetap dikenali");
            cli.Enabled = false;
            Ok(path() == @"C:\a;C:\b" && key.GetValueKind("Path") == RegistryValueKind.String, "isi PATH lain dan tipenya tidak berubah");

            content = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "PING.EXE"));
            cli.Enabled = true;
            using (var running = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false }))
            {
                content = Encoding.ASCII.GetBytes("dua");
                cli.Update();
                bool alive = !running.HasExited;
                content = Encoding.ASCII.GetBytes("tiga");
                cli.Update();
                Ok(alive && !running.HasExited && File.ReadAllText(exe) == "tiga", "diperbarui dua kali saat vmc.exe lama masih berjalan");
                running.Kill();
                running.WaitForExit();
            }
            // Windows kadang meninggalkan salinan seperti ini saat program lama dihapus.
            File.WriteAllText(Path.Combine(bin, "DOCKER.OLD-1A2B.EXE.tmp"), "");
            Func<bool> clean = () =>
            {
                cli.Update();
                return Directory.GetFiles(bin).Length == 3;
            };
            // Windows bisa memegang salinannya lebih dari 5 detik.
            Ok(await Eventually(clean) || await Eventually(clean) || await Eventually(clean), "sisa docker.exe lama dibersihkan: " + string.Join(", ", Directory.GetFiles(bin).Select(Path.GetFileName)));

            var docker = Path.Combine(bin, "docker.exe");
            Ok(!cli.Docker && !File.Exists(docker) && cli.FindOther() == null, "hanya vmc.exe yang dipasang, docker tanpa vmc tidak");
            Ok(File.ReadAllText(Path.Combine(bin, "vmc")) == TerminalInput.GitBashScript && !TerminalInput.GitBashScript.Contains('\r'), "skrip vmc untuk Git Bash dipasang");
            cli.Docker = true;
            content = Encoding.ASCII.GetBytes("empat");
            cli.Update();
            Ok(cli.Docker && File.ReadAllText(docker) == "empat" && File.ReadAllText(exe) == "empat", "docker dinyalakan: tetap ada setelah pembaruan");
            cli.Docker = false;
            cli.Update();
            Ok(!cli.Docker && !File.Exists(docker) && File.ReadAllText(exe) == "empat", "docker dimatikan lagi, vmc tetap ada");
            File.Move(exe, docker);
            cli.Update();
            Ok(!cli.Docker && !File.Exists(docker) && File.Exists(exe), "pembaruan dari versi lama yang hanya punya docker.exe: diganti vmc.exe");

            var other = Path.Combine(root, "lain");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "docker.exe"), "");
            Ok(CliInstaller.OtherDocker(@"C:\tidak-ada;" + other, bin, bin) == Path.Combine(other, "docker.exe"), "docker lain di PATH sistem ditemukan");
            Ok(CliInstaller.OtherDocker("", bin + ";" + other, bin) == null && CliInstaller.OtherDocker("", other + ";" + bin, bin) != null, "di PATH pengguna, hanya yang lebih dulu yang mengganggu");
            Ok(CliInstaller.OtherDocker(null, null, bin) == null, "PATH kosong");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(name, false);
            Directory.Delete(root, true);
        }
    }
}
