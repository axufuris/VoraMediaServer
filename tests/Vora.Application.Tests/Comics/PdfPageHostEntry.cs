using System.Runtime.CompilerServices;
using Vora.Application.Comics.Pdf;

namespace Vora.Application.Tests.Comics;

internal static class PdfPageHostEntry
{
    public const string HangSwitch = "--hang";
    public const string FillMemorySwitch = "--fill-memory";

    public static PdfPageProcessOptions Options(params string[] extra) => new("dotnet", [typeof(PdfPageHostEntry).Assembly.Location, .. extra]);

    [ModuleInitializer]
    internal static void RunWhenRequested()
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length > 0 && args[0] == HangSwitch) Thread.Sleep(Timeout.Infinite);
        if (args.Length > 0 && args[0] == FillMemorySwitch) FillMemory();
        if (PdfPageHost.IsRequested(args)) Environment.Exit(PdfPageHost.Run(args));
    }

    private static void FillMemory()
    {
        var held = new List<byte[]>();
        for (var i = 0; i < 40; i++)
        {
            var block = new byte[16 * 1024 * 1024];
            Array.Fill(block, (byte)1);
            held.Add(block);
        }
        Thread.Sleep(Timeout.Infinite);
        GC.KeepAlive(held);
    }
}
