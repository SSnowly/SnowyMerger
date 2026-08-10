using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Aprillz.MewUI;
using YmapMerger.Core;
using YmapMerger.UI;

namespace YmapMerger
{
    internal static class Program
    {
        [STAThread]
        static async Task Main(string[] args)
        {
            if (OperatingSystem.IsWindows())
            {
                Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
            }

            string? gta    = Arg(args, "-g", "--gta");
            string? input  = Arg(args, "-i", "--input");
            string? output = Arg(args, "-o", "--output");

            if (gta != null && input != null && output != null)
            {
                AttachConsole(-1);
                await RunCliAsync(gta, input, output);
                FreeConsole();
                return;
            }

            if (args.Length > 0)
            {
                AttachConsole(-1);
                Console.Error.WriteLine("Usage: YmapMerger.exe -g <gta_path> -i <mods_folder> -o <output_folder>");
                FreeConsole();
                return;
            }

            Win32Platform.Register();

            if (args.Any(a => a is "--gdi"))
                GdiBackend.Register();
            else
                Direct2DBackend.Register();

            Application.DispatcherUnhandledException += e =>
            {
                Console.WriteLine(e.Exception.ToString());
                e.Handled = true;
            };

            Application.Run(new MainWindow().Build());
        }

        private static async Task RunCliAsync(string gta, string input, string output)
        {
            Console.WriteLine($"Snowy Merger v{Updater.CurrentVersion} — CLI mode");
            Console.WriteLine($"  GTA:    {gta}");
            Console.WriteLine($"  Input:  {input}");
            Console.WriteLine($"  Output: {output}");
            Console.WriteLine();

            var conflicts = MergeRunner.ScanConflicts(new[] { input });
            if (conflicts.Count == 0)
            {
                Console.WriteLine("No conflicts found.");
                return;
            }

            Console.WriteLine($"Found {conflicts.Count} conflict(s):");
            foreach (var c in conflicts)
                Console.WriteLine($"  {c.Name}  ({c.Paths.Count} mods)");
            Console.WriteLine();

            try
            {
                await MergeRunner.RunAsync(
                    gta, new[] { input }, output, conflicts,
                    msg => Console.WriteLine(msg),
                    msg => Console.WriteLine(msg),
                    pct => { });

                Console.WriteLine();
                Console.WriteLine($"Done. Output: {System.IO.Path.Combine(output, "snowy_merger")}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                Environment.Exit(1);
            }
        }

        private static string? Arg(string[] args, params string[] flags)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (flags.Contains(args[i], StringComparer.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern bool FreeConsole();
    }
}
