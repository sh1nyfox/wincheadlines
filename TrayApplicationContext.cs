using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace TrayHeadlines;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private const long ToggleDebounceMs = 250;
    private const string WebsiteUrl = "https://www.windowscentral.com/";
    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupRegistryValueName = "WinCHeadlines";
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(15);

    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _trayIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _startWithWindowsMenuItem;
    private readonly HeadlinesPopupForm _popupForm;
    private readonly FeedService _feedService = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private long _lastDeactivatedTick;

    public TrayApplicationContext()
    {
        _popupForm = new HeadlinesPopupForm();
        _popupForm.DeactivatedByFocusLoss += OnPopupDeactivated;
        _popupForm.RefreshRequested += OnRefreshRequested;

        _startWithWindowsMenuItem = new ToolStripMenuItem("Start with Windows", null, OnStartWithWindowsClick)
        {
            Checked = IsStartWithWindowsEnabled()
        };

        _contextMenu = new ContextMenuStrip();
        _contextMenu.Opening += OnContextMenuOpening;
        _contextMenu.Items.Add("Refresh now", null, OnRefreshRequested);
        _contextMenu.Items.Add("Open website", null, OnOpenWebsiteClick);
        _contextMenu.Items.Add(_startWithWindowsMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add("Exit", null, OnExitClick);

        _trayIcon = LoadTrayIcon();
        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon ?? SystemIcons.Information,
            Text = "Windows Central Headlines",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.MouseClick += OnTrayIconMouseClick;

        _ = RunBackgroundRefreshLoopAsync(_shutdownCts.Token);
    }

    private async Task RunBackgroundRefreshLoopAsync(CancellationToken cancellationToken)
    {
        await RefreshFeedAsync(cancellationToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(RefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await RefreshFeedAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private void OnRefreshRequested(object? sender, EventArgs e)
    {
        _ = RefreshFeedAsync(_shutdownCts.Token);
    }

    private async Task RefreshFeedAsync(CancellationToken cancellationToken)
    {
        bool acquired;
        try
        {
            acquired = _refreshGate.Wait(0);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!acquired)
        {
            return;
        }

        try
        {
            _popupForm.SetLoading(true);
            List<FeedItem> items = await _feedService
                .FetchAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _popupForm.UpdateHeadlines(items, DateTimeOffset.Now);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[FeedService] Unexpected refresh error: {ex.Message}");
            if (!cancellationToken.IsCancellationRequested)
            {
                _popupForm.UpdateHeadlines([], DateTimeOffset.Now);
            }
        }
        finally
        {
            try
            {
                _refreshGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Ignore if disposed during shutdown.
            }
        }
    }

    private void OnPopupDeactivated(object? sender, EventArgs e)
    {
        _lastDeactivatedTick = Environment.TickCount64;
    }

    private void OnTrayIconMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (_popupForm.Visible)
        {
            _popupForm.Hide();
            return;
        }

        if (Environment.TickCount64 - _lastDeactivatedTick < ToggleDebounceMs)
        {
            return;
        }

        _popupForm.ShowAtBottomRight();
    }

    private void OnContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _startWithWindowsMenuItem.Checked = IsStartWithWindowsEnabled();
    }

    private void OnOpenWebsiteClick(object? sender, EventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(WebsiteUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayApplicationContext] Failed to open website '{WebsiteUrl}': {ex.Message}");
        }
    }

    private void OnStartWithWindowsClick(object? sender, EventArgs e)
    {
        bool enable = !IsStartWithWindowsEnabled();
        SetStartWithWindows(enable);
        _startWithWindowsMenuItem.Checked = IsStartWithWindowsEnabled();
    }

    private static bool IsStartWithWindowsEnabled()
    {
        try
        {
            using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: false);
            return runKey?.GetValue(StartupRegistryValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayApplicationContext] Failed to read startup registry key: {ex.Message}");
            return false;
        }
    }

    private static void SetStartWithWindows(bool enable)
    {
        try
        {
            using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true);
            if (runKey is null)
            {
                return;
            }

            if (enable)
            {
                string executablePath = Environment.ProcessPath ?? Application.ExecutablePath;
                if (!string.IsNullOrWhiteSpace(executablePath))
                {
                    runKey.SetValue(StartupRegistryValueName, $"\"{executablePath}\"", RegistryValueKind.String);
                }
            }
            else
            {
                runKey.DeleteValue(StartupRegistryValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayApplicationContext] Failed to update startup registry key: {ex.Message}");
        }
    }

    private static Icon? LoadTrayIcon()
    {
        try
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            string? resourceName = assembly
                .GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith("Assets.tray-logo.ico", StringComparison.OrdinalIgnoreCase));

            if (resourceName is null)
            {
                Debug.WriteLine("[TrayApplicationContext] Embedded tray icon resource not found.");
                return null;
            }

            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                Debug.WriteLine($"[TrayApplicationContext] Failed to open resource stream '{resourceName}'.");
                return null;
            }

            using var icon = new Icon(stream);
            return (Icon)icon.Clone();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayApplicationContext] Failed to load embedded tray icon: {ex.Message}");
            return null;
        }
    }

    private void OnExitClick(object? sender, EventArgs e)
    {
        _notifyIcon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _shutdownCts.Cancel();
            _shutdownCts.Dispose();
            _refreshGate.Dispose();
            _notifyIcon.MouseClick -= OnTrayIconMouseClick;
            _contextMenu.Opening -= OnContextMenuOpening;
            _popupForm.DeactivatedByFocusLoss -= OnPopupDeactivated;
            _popupForm.RefreshRequested -= OnRefreshRequested;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _trayIcon?.Dispose();
            _contextMenu.Dispose();
            _popupForm.Dispose();
        }

        base.Dispose(disposing);
    }
}
