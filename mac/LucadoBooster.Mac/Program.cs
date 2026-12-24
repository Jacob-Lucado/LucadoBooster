using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace LucadoBooster.Mac
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) => App.Log("Crash: " + e.ExceptionObject);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
            // For support: "LucadoBooster --probe" prints what it can read from this Mac, without opening the window.
            if (args.Contains("--probe"))
            {
                MacSystem.CpuPercent(); System.Threading.Thread.Sleep(1000);
                var s = MacSystem.ReadAsync().GetAwaiter().GetResult(); var i = MacSystem.InfoAsync().GetAwaiter().GetResult();
                Console.WriteLine($"{i.chip} | {i.model} | {i.os} | {i.cores} cores | {i.gpu}");
                Console.WriteLine($"cpu {s.Cpu:0.0}% | memory {Cleaner.Size(s.MemUsed)} of {Cleaner.Size(s.MemTotal)} (free {s.MemFreePct}%) | disk {Cleaner.Size(s.DiskFree)} free of {Cleaner.Size(s.DiskTotal)} | battery {s.Battery}");
                Console.WriteLine("top: " + string.Join(", ", s.Top.Take(4).Select(x => $"{x.name} {x.cpu}%")));
                Console.WriteLine("apps: " + string.Join(", ", MacSystem.OpenAppsAsync().GetAwaiter().GetResult().Select(a => a.Name + " (" + a.Id + ")")));
                Console.WriteLine("steam games: " + MacSystem.SteamGames().Count);
                return;
            }
            AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace().StartWithClassicDesktopLifetime(args);
        }
    }

    public sealed class App : Application
    {
        public static string Version { get; } = (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0").Split('+')[0];
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Lucado Booster");

        public override void Initialize()
        {
            Name = "Lucado Booster";
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Skins.Apply();
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                var w = new MainWindow();
                d.MainWindow = w;
                d.ShutdownRequested += (_, _) => w.StopAwake();
            }
            base.OnFrameworkInitializationCompleted();
        }

        public static void Log(string line)
        {
            try { Directory.CreateDirectory(Folder); File.AppendAllText(Path.Combine(Folder, "booster.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}"); } catch { }
        }
    }
}
