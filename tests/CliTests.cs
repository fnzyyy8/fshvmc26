using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Perintah docker dari terminal Windows.</summary>
static partial class Tests
{
    static async Task Cli()
    {
        var toko = new ProjectConfig { VmDir = "/home/dev/toko" };
        Ok(toko.Owns("/home/dev/toko") && toko.Owns("/home/dev/toko/docker"), "container dari subfolder milik proyek");
        Ok(!toko.Owns("/home/dev/toko-2") && !toko.Owns("") && !toko.Owns(null), "folder bernama mirip bukan milik proyek");
        await Task.CompletedTask;
    }
}
