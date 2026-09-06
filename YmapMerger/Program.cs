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
            var    inputs  = Args(args, "-i", "--input");
            string? output = Arg(args, "-o", "--output");
            float  down    = float.TryParse(Arg(args, "-d", "--down"), out float dv) ? dv : 999f;

            if (gta != null && inputs.Count > 0 && output != null)
            {
                AttachConsole(-1);
                await RunCliAsync(gta, inputs, output, down);
                FreeConsole();
                return;
            }

            if (args.Length > 0)
            {
                AttachConsole(-1);
                Console.Error.WriteLine("Usage: YmapMerger.exe -g <gta_path> -i <mod1> [-i <mod2> ...] -o <output_folder> [-d <down_distance>]");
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

        private static async Task RunCliAsync(string gta, IReadOnlyList<string> inputs, string output, float down)
        {
            Console.WriteLine($"Snowy Merger v{Updater.CurrentVersion} — CLI mode");
            Console.WriteLine($"  GTA:    {gta}");
            foreach (var inp in inputs)
                Console.WriteLine($"  Input:  {inp}");
            Console.WriteLine($"  Output: {output}");
            Console.WriteLine();

            var conflicts = MergeRunner.ScanConflicts(inputs);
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
                    gta, inputs, output, conflicts,
                    msg => Console.WriteLine(msg),
                    msg => Console.WriteLine(msg),
                    pct => { },
                    down);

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

        private static List<string> Args(string[] args, params string[] flags)
        {
            var result = new List<string>();
            for (int i = 0; i < args.Length - 1; i++)
                if (flags.Contains(args[i], StringComparer.OrdinalIgnoreCase))
                    result.Add(args[i + 1]);
            return result;
        }

        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern bool FreeConsole();
    }
}
