using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PearUI.Native;
using PearUI.Shell;
using Forms = System.Windows.Forms;

namespace PearUI.Core;

/// <summary>
/// Draws a transparent, click-through mask over each display so its four corners appear rounded.
/// The mask is black to simulate the unlit area outside a monitor's rounded active display.
/// </summary>
public static class GlobalScreenCorners
{
    private static readonly List<CornerOverlay> Overlays = new();
    private static DispatcherTimer _fullscreenTimer;
    private static bool _enabled;
    private static bool _hideInFullscreen;
    private static int _radius = 28;

    public static void Apply(bool enabled, int radius, bool hideInFullscreen)
    {
        int nextRadius = Math.Clamp(radius, 0, 80);
        bool radiusChanged = nextRadius != _radius;
        _enabled = enabled;
        _hideInFullscreen = hideInFullscreen;
        _radius = nextRadius;

        if (!_enabled)
        {
            Stop();
            return;
        }

        if (Overlays.Count == 0)
            RebuildDisplays();
        else if (radiusChanged)
            foreach (var overlay in Overlays) overlay.SetRadius(_radius);

        if (_hideInFullscreen)
        {
            _fullscreenTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _fullscreenTimer.Tick -= FullscreenTick;
            _fullscreenTimer.Tick += FullscreenTick;
            _fullscreenTimer.Start();
        }
        else
        {
            _fullscreenTimer?.Stop();
        }

        UpdateVisibility();
    }

    /// <summary>Raises the corner masks above shell surfaces such as the menu bar.</summary>
    public static void BringToFront()
    {
        if (!_enabled) return;
        foreach (var overlay in Overlays) overlay.BringToFront();
    }

    /// <summary>Recreates overlays after Windows reports a display topology or resolution change.</summary>
    public static void RefreshDisplays()
    {
        if (!_enabled) return;
        RebuildDisplays();
        UpdateVisibility();
    }

    public static void Stop()
    {
        _fullscreenTimer?.Stop();
        foreach (var overlay in Overlays) overlay.Close();
        Overlays.Clear();
        _enabled = false;
    }

    private static void FullscreenTick(object sender, EventArgs e) => UpdateVisibility();

    private static void UpdateVisibility()
    {
        string fullscreenDisplay = null;
        if (_enabled && _hideInFullscreen)
        {
            IntPtr foreground = Win32.GetForegroundWindow();
            if (foreground != IntPtr.Zero)
            {
                Win32.GetWindowThreadProcessId(foreground, out uint pid);
                if (pid != (uint)Environment.ProcessId && FullScreenGuard.IsFullScreenWindow(foreground))
                {
                    try { fullscreenDisplay = Forms.Screen.FromHandle(foreground).DeviceName; }
                    catch { }
                }
            }
        }

        foreach (var overlay in Overlays)
            overlay.SetVisible(_enabled && !string.Equals(
                overlay.DeviceName, fullscreenDisplay, StringComparison.OrdinalIgnoreCase));
    }

    private static void RebuildDisplays()
    {
        foreach (var overlay in Overlays) overlay.Close();
        Overlays.Clear();

        foreach (var screen in Forms.Screen.AllScreens)
        {
            var overlay = new CornerOverlay(screen, _radius);
            overlay.Show();
            Overlays.Add(overlay);
        }
    }

    private sealed class CornerOverlay : OverlayWindow
    {
        private readonly Forms.Screen _screen;
        private readonly Canvas _surface = new();
        private int _radius;

        public string DeviceName => _screen.DeviceName;

        public CornerOverlay(Forms.Screen screen, int radius)
            : base(SurfaceKind.Transparent, noActivate: true)
        {
            _screen = screen;
            _radius = radius;

            WrapContent = false;
            ToolWindow = true;
            NoActivate = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Background = Brushes.Transparent;
            Content = _surface;

            var bounds = screen.Bounds;
            double scale = Win32.GetScaleForScreen(screen);
            Width = bounds.Width / scale;
            Height = bounds.Height / scale;
            Left = bounds.Left / scale;
            Top = bounds.Top / scale;

            SourceInitialized += (_, _) =>
            {
                Win32.AddExStyle(Handle, Win32.WS_EX_TRANSPARENT);
                PlacePx(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            };
            Loaded += (_, _) => DrawCorners();
            SizeChanged += (_, _) => DrawCorners();
        }

        public void SetRadius(int radius)
        {
            _radius = Math.Clamp(radius, 0, 80);
            DrawCorners();
        }

        public void SetVisible(bool visible)
        {
            if (visible)
            {
                if (!IsVisible) Show();
            }
            else if (IsVisible)
            {
                Hide();
            }
        }

        public void BringToFront()
        {
            if (!IsVisible || Handle == IntPtr.Zero) return;
            Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }

        private void DrawCorners()
        {
            _surface.Children.Clear();
            if (!IsLoaded || _radius <= 0) return;

            double width = ActualWidth;
            double height = ActualHeight;
            double radius = Math.Min(_radius, Math.Min(width, height) / 2);
            if (radius <= 0) return;

            // Each square minus a quarter-circle leaves only the outside corner black.
            AddCorner(new Rect(0, 0, radius, radius), new Rect(0, 0, radius * 2, radius * 2));
            AddCorner(new Rect(width - radius, 0, radius, radius),
                new Rect(width - radius * 2, 0, radius * 2, radius * 2));
            AddCorner(new Rect(0, height - radius, radius, radius),
                new Rect(0, height - radius * 2, radius * 2, radius * 2));
            AddCorner(new Rect(width - radius, height - radius, radius, radius),
                new Rect(width - radius * 2, height - radius * 2, radius * 2, radius * 2));
        }

        private void AddCorner(Rect square, Rect circle)
        {
            var outsideQuarterCircle = new CombinedGeometry(
                GeometryCombineMode.Exclude,
                new RectangleGeometry(square),
                new EllipseGeometry(circle));

            _surface.Children.Add(new Path
            {
                Data = outsideQuarterCircle,
                Fill = Brushes.Black,
                IsHitTestVisible = false
            });
        }
    }
}
