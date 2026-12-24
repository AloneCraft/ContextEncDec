using System.Diagnostics;

namespace ContextEncDec.Probe;

internal static class ProbeProcess
{
    /// <summary>今動いている .NET と同じ版で、試験用のプログラムを別のプロセスとして起動し、表示された行を返す。</summary>
    /// <param name="turnOff">0 にして止める機能の、環境変数の名前。</param>
    public static async Task<string[]> Run(string? turnOff, params string[] args)
    {
        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string host = Path.Combine(runtime, "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        var start = new ProcessStartInfo(host, [Path.Combine(AppContext.BaseDirectory, typeof(ProbeProcess).Assembly.GetName().Name!.Replace(".Tests", ".Probe") + ".dll"), .. args]) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (turnOff is not null) start.Environment[turnOff] = "0";
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await error);
        return output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }
}
