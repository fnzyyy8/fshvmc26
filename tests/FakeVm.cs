using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VmControl;

/// <summary>Folder proyek di VM, di memori.</summary>
class FakeVm : IVmFiles
{
    public readonly Dictionary<string, (byte[] Data, double Mtime)> Files = new Dictionary<string, (byte[], double)>();
    double clock = 1_800_000_000.25;

    public void Put(string path, string text) => Files[path] = (Encoding.UTF8.GetBytes(text), clock += 1.001);

    public Task<bool> HasFiles() => Task.FromResult(Files.Count > 0);
}
