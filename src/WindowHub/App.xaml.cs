// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Xaml;

namespace WindowHub;

public partial class App : Application
{
    // Single version source: the SDK-generated assembly version in WindowHub.csproj.
    public static string DisplayTitle
    {
        get
        {
            var v = typeof(App).Assembly.GetName().Version;
            return v is null ? "WindowHub Explore" : $"WindowHub Explore v{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    private Window? _window;
    private Mutex? _instanceMutex;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string windowName);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int showCommand);


    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    public App()
    {
        StartupLog("Application constructing");
        try
        {
            InitializeComponent();
            StartupLog("Application resources initialized");
        }
        catch (Exception ex)
        {
            StartupLog("Application initialization failed: " + ex);
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        StartupLog("OnLaunched started");
        _ = SetCurrentProcessExplicitAppUserModelID("drbarhan.WindowHubExplore");
        _instanceMutex = new Mutex(false, @"Local\WindowHubExplore_SingleInstance");
        bool first;
        try { first = _instanceMutex.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            var existing = FindWindow(null, DisplayTitle);
            if (existing != IntPtr.Zero)
            {
                ShowWindow(existing, 9); // SW_RESTORE
                SetForegroundWindow(existing);
            }
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Exit();
            return;
        }
        try
        {
            _window = new MainWindow();
            StartupLog("MainWindow created");
            _window.Activate();
            StartupLog("MainWindow activated");
        }
        catch (Exception ex)
        {
            StartupLog("Window startup failed: " + ex);
            throw;
        }
    }

    private static void StartupLog(string message)
    {
        // Lightweight temporary diagnostics; no messages, secrets, or tokens are logged.
        if (!LocalExploreState.IsAccepted()) return;
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WindowHubExplore");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "startup.log"),
                DateTimeOffset.Now.ToString("O") + " | " + message + Environment.NewLine);
        }
        catch
        {
            // Startup logging must never prevent the application from launching.
        }
    }
}
