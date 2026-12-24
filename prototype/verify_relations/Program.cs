using System.Diagnostics; using ContextEncDec;
Console.OutputEncoding = new System.Text.UTF8Encoding(false); string mode = args.Length > 0 ? args[0] : "sizes", which = args.Length > 1 ? args[1] : "net10";
const string Core = @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\";
Db Open(string w) => w switch { "net10" => Load.Metadata(Core + "10.0.16", w), "net8" => Load.Metadata(Core + "8.0.34", w), "net11" => Load.Metadata(Core + "11.0.1", w), "asp" => Load.Metadata(@"C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App\" + new DirectoryInfo(@"C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App").GetDirectories("10.*")[0].Name, w), "files" => Load.Files(@"C:\Program Files\dotnet", w), "wide" => Load.Wide(Prepared("net10")), "files1" => Modes.Drop(Load.Files(@"C:\Program Files\dotnet", w), "File", "Created"), "git" => Modes.Git("git.log"), "sales" => Modes.Sales(1), "desk" => Load.Metadata(new DirectoryInfo(@"C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App").GetDirectories("10.*")[0].FullName, w), "shufall" => Modes.Shuffled(Prepared("net10"), 1, false), "shufin" => Modes.Shuffled(Prepared("net10"), 1, true), _ => throw new ArgumentException(w) };
Db Prepared(string w) { var d = Open(w); Search.Normalize(d); return d; }
var clock = Stopwatch.StartNew(); var db = Prepared(which); Console.WriteLine($"# {mode} {which}: {db.Tables.Count} 表、{db.Tables.Sum(t => t.Cols.Count(c => c.MaskOf < 0))} 列(ほかに有無の印 {db.Tables.Sum(t => t.Cols.Count(c => c.MaskOf >= 0))})、{db.Tables.Sum(t => (long)t.Rows):N0} 行。準備 {clock.Elapsed.TotalSeconds:F1} 秒");
switch (mode)
{
    case "parts": Modes.Parts(db, int.Parse(args[2]), int.Parse(args[3])); break;
    case "baseline": Modes.Baseline(db); break;
    case "fds": Modes.FdSeed = 100; Modes.FdPart = int.Parse(args[2]); Modes.Dependencies(db); break;
    case "export": Modes.Export(db, args[2]); break;
    case "greedy": Modes.GreedySample(db, int.Parse(args[2]), int.Parse(args[3])); break;
    case "fooled": Modes.Fooled(db, int.Parse(args[2])); break;
    case "blockall": Modes.BlockAll(db); break;
    case "counts": Modes.Counts(db); break;
    case "unions": Modes.Unions(db); break;
    case "sizes": Modes.Sizes(db); break;
    case "fd": Modes.Dependencies(db); break;
    case "noise": Modes.Noise(db); break;
    case "sample": Modes.Sample(db, args.Length > 2 ? int.Parse(args[2]) : 1); break;
    case "sample2": Modes.Sample2(db); break;
    case "ablate": Modes.Ablate(db); break;
    case "verify": Modes.Verify(db); break;
    case "block": Modes.Block(db); break;
    case "fk": Modes.ForeignKeys(db); break;
    case "cross": Modes.Cross(db, Prepared(args[2])); break;
}
