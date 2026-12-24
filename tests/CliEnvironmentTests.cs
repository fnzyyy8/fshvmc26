using System;
using System.Collections.Generic;
using System.Linq;
using VmControl;

/// <summary>Variabel lingkungan Windows yang ikut dikirim ke VM.</summary>
static partial class Tests
{
    static void Environments()
    {
        var env = new Dictionary<string, string> { ["tag"] = "v2", ["API_KEY"] = "x y'z", ["COMPOSE_PROFILES"] = "dev", ["PATH"] = @"C:\x", ["LAIN"] = "1", ["TOKEN"] = "t" };
        var e1 = ComposeEnvironment.Select(new[] { "image: a:${TAG:-v1}\nenvironment:\n  - API_KEY\n  - P=$PATH\n" }, new[] { "TOKEN" }, env);
        Ok(e1["TAG"] == "v2" && e1["API_KEY"] == "x y'z" && e1["COMPOSE_PROFILES"] == "dev" && e1["TOKEN"] == "t", "variabel yang dirujuk ikut dikirim");
        Ok(!e1.ContainsKey("LAIN") && !e1.ContainsKey("PATH"), "variabel lain dan PATH tidak dikirim");

        var small = new Dictionary<string, string> { ["A"] = "1", ["B"] = "2", ["Path"] = "p" };
        Func<string, string[], string> pick = (text, names) => string.Join(",", ComposeEnvironment.Select(new[] { text }, names, small).Keys.OrderBy(x => x));
        var none = new string[0];
        Ok(pick("x: ${A:-${B}}", none) == "A,B" && pick("x: $$A $${B}", none) == "" && pick("x: $$$A", none) == "A", "rujukan bertingkat dan tanda dolar ganda");
        Ok(pick("- \"A\"\r\n- B # catatan\r\n", none) == "A,B" && pick("- A=3", none) == "", "butir daftar dengan kutip, catatan, dan nilai");
        Ok(pick("x: ${PATH}", new[] { "PATH", "path", "TIDAK_ADA" }) == "", "nama terlarang dan yang tidak ada diabaikan");

        var two = ComposeEnvironment.Select(none, none, new Dictionary<string, string> { ["COMPOSE_FILE"] = "a.yml;b.yml" });
        var one = ComposeEnvironment.Select(none, none, new Dictionary<string, string> { ["COMPOSE_FILE"] = "a.yml" });
        Ok(two["COMPOSE_PATH_SEPARATOR"] == ";" && !one.ContainsKey("COMPOSE_PATH_SEPARATOR"), "pemisah COMPOSE_FILE Windows dijelaskan ke Linux");
    }
}
