namespace DsmAccess.WinForms;

/// <summary>
/// The sizing rule of every dialog: a window asks for the size its content needs, is scaled from the
/// 96-DPI design size to the display's scale, and is then limited to the working area (screen minus task bar) of the monitor it opens on, window
/// frame included. What does not fit scrolls inside the window (text boxes, lists, the content panel); the action buttons sit outside every
/// scrolling area, so they stay reachable on a small desktop, at 200-300% scale or with long Polish text. A size is never "made bigger so that
/// it fits": nothing here enlarges a window beyond the screen.
/// </summary>
internal static class DialogSizing
{

    /// <summary>
    /// The window frame around the client area (title bar, borders) of <paramref name="form"/>. Once the window exists it is read from the system:
    /// the system limits a window to the largest tracking size while the form still remembers the size that was asked for, so the difference of
    /// the two sizes the form reports can be nonsense for a window that was asked for more than the screen.
    /// </summary>
    public static Size Chrome(Form form)
    {
        if (form.IsHandleCreated && GetWindowRect(form.Handle, out var window) && GetClientRect(form.Handle, out var client)
            && client.Right > 0 && client.Bottom > 0)
        {
            return new Size((window.Right - window.Left) - (client.Right - client.Left), (window.Bottom - window.Top) - (client.Bottom - client.Top));
        }

        return form.Size - form.ClientSize;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out Rect rect);

    /// <summary>The largest client size that keeps the whole window (frame included) inside <paramref name="workingArea"/>.</summary>
    public static Size MaximumClient(Rectangle workingArea, Size chrome) =>
        new(Math.Max(1, workingArea.Width - chrome.Width), Math.Max(1, workingArea.Height - chrome.Height));

    /// <summary>The wanted client size limited to what the working area allows.</summary>
    public static Size Fit(Size preferredClient, Size chrome, Rectangle workingArea)
    {
        var maximum = MaximumClient(workingArea, chrome);
        return new Size(Math.Min(Math.Max(1, preferredClient.Width), maximum.Width), Math.Min(Math.Max(1, preferredClient.Height), maximum.Height));
    }

    /// <summary>
    /// Where a window of <paramref name="outer"/> size opens: centered over the owner (or the working area), then moved so that the whole window
    /// is inside the working area.
    /// </summary>
    public static Point Place(Size outer, Rectangle workingArea, Rectangle? ownerBounds)
    {
        var centerOn = ownerBounds is { Width: > 0, Height: > 0 } owner ? owner : workingArea;
        var x = centerOn.Left + (centerOn.Width - outer.Width) / 2;
        var y = centerOn.Top + (centerOn.Height - outer.Height) / 2;
        x = Math.Max(workingArea.Left, Math.Min(x, workingArea.Right - outer.Width));
        y = Math.Max(workingArea.Top, Math.Min(y, workingArea.Bottom - outer.Height));
        return new Point(x, y);
    }

    /// <summary>The working area of the monitor the owner window is on; without an owner, of the active window, else of the mouse pointer.</summary>
    public static Rectangle WorkingAreaFor(IWin32Window? owner)
    {
        try
        {
            if (owner is Control control && control.IsHandleCreated)
            {
                return Screen.FromControl(control).WorkingArea;
            }

            if (owner is not null && owner.Handle != IntPtr.Zero)
            {
                return Screen.FromHandle(owner.Handle).WorkingArea;
            }

            if (Form.ActiveForm is { IsHandleCreated: true } active)
            {
                return Screen.FromControl(active).WorkingArea;
            }

            return Screen.FromPoint(Cursor.Position).WorkingArea;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            return Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 728);
        }
    }

    /// <summary>
    /// The height a multi-line text box needs to show <paramref name="text"/> without a scroll bar at <paramref name="outerWidth"/>, between
    /// <paramref name="minLines"/> and <paramref name="maxLines"/> lines (a longer text scrolls inside the box).
    /// </summary>
    public static int TextBoxHeight(TextBox box, string text, int outerWidth, int minLines, int maxLines)
    {
        var inner = Math.Max(40, outerWidth - SystemInformation.VerticalScrollBarWidth - 2 * SystemInformation.BorderSize.Width - 8);
        var measured = TextRenderer.MeasureText(
            text, box.Font, new Size(inner, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height;
        var line = Math.Max(1, box.Font.Height);
        var lines = Math.Clamp((int)Math.Ceiling(measured / (double)line), minLines, Math.Max(minLines, maxLines));
        return lines * line + 2 * SystemInformation.BorderSize.Height + 8;
    }

    /// <summary>A design size (96 DPI) in device pixels for <paramref name="control"/>'s display scale.</summary>
    public static Size Scale(Control control, Size design) => Scale(design, control.DeviceDpi);

    /// <summary>A design size (96 DPI) in device pixels at <paramref name="dpi"/> (96 = 100%, 192 = 200%, 288 = 300%).</summary>
    public static Size Scale(Size design, int dpi) =>
        new((int)Math.Round(design.Width * dpi / 96.0, MidpointRounding.AwayFromZero), (int)Math.Round(design.Height * dpi / 96.0, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Sets the client size of a window from its design size and limits it to <paramref name="workingArea"/>; the minimum size follows the result,
    /// so a window squeezed onto a small desktop can still be shown. Used while a window is built (the monitor of the active window) and again
    /// when it is about to be shown (<see cref="Constrain"/>).
    /// </summary>
    public static void Apply(Form form, Size designClient, Rectangle workingArea, bool minimumFollowsSize = true, Size? designMinimum = null, int? dpi = null)
    {
        form.MinimumSize = Size.Empty;
        // Fit before assigning: WinForms clips a window without a handle to the largest tracking size but keeps the asked ClientSize,
        // so the frame (Size - ClientSize) would be wrong afterwards. Here the frame is still read at the window's default size.
        form.ClientSize = Fit(Scale(designClient, dpi ?? form.DeviceDpi), Chrome(form), workingArea);
        if (designMinimum is { } minimum)
        {
            // A window with its own smallest size keeps it (scaled), unless the screen is smaller than that (Constrain then lowers it).
            form.MinimumSize = form.SizeFromClientSizeScaled(Scale(minimum, dpi ?? form.DeviceDpi));
        }

        Constrain(form, workingArea);
        if (minimumFollowsSize && designMinimum is null)
        {
            form.MinimumSize = form.Size;
        }
    }

    /// <summary>The outer size of a window whose client area is <paramref name="client"/>: the client size plus the frame this window has.</summary>
    internal static Size SizeFromClientSizeScaled(this Form form, Size client) => client + Chrome(form);

    /// <summary>
    /// Window setup for a form that sets its own size instead of going through <see cref="DialogUi.Setup"/> (File Station, the hub, progress
    /// windows): design size and optional smallest size are scaled, limited to the working area and kept there when the window is shown.
    /// </summary>
    public static void Initialize(Form form, Size designClient, Size? designMinimum = null)
    {
        Apply(form, designClient, WorkingAreaFor(Form.ActiveForm), minimumFollowsSize: false, designMinimum);
        ConstrainOnLoad(form);
    }

    /// <summary>
    /// Shrinks <paramref name="form"/> (client area, minimum size) until the whole window fits in <paramref name="workingArea"/> and moves it
    /// inside. Never grows a window.
    /// </summary>
    public static void Constrain(Form form, Rectangle workingArea)
    {
        var minimum = form.MinimumSize;
        if (minimum.Width > workingArea.Width || minimum.Height > workingArea.Height)
        {
            form.MinimumSize = new Size(Math.Min(minimum.Width, workingArea.Width), Math.Min(minimum.Height, workingArea.Height));
        }

        var chrome = Chrome(form);
        var limited = Fit(form.ClientSize, chrome, workingArea);
        if (limited != form.ClientSize)
        {
            form.ClientSize = limited;
        }

        if (form.StartPosition == FormStartPosition.Manual || form.IsHandleCreated && form.Visible)
        {
            var bounds = form.Bounds;
            var inside = new Rectangle(Place(bounds.Size, workingArea, bounds), bounds.Size);
            if (inside.Location != bounds.Location)
            {
                form.Location = inside.Location;
            }
        }
    }

    /// <summary>A window that sizes itself to its content (AutoSize) may not become larger than the working area of the active monitor.</summary>
    public static void LimitAutoSized(Form form, Rectangle? workingArea = null)
    {
        var area = workingArea ?? WorkingAreaFor(Form.ActiveForm);
        form.MaximumSize = new Size(area.Width, area.Height);
    }

    /// <summary>
    /// Keeps a window inside the working area of the monitor it really opens on: a handler of <see cref="Form.Load"/>, which runs after the
    /// owner is known and before the first paint. The first sizing already used the active window's monitor.
    /// </summary>
    public static void ConstrainOnLoad(Form form)
    {
        AccessKeys.Watch(form); // one access key per scope, resolved when the handle exists and when the window loads
        ConstrainOnLoadCore(form);
    }

    private static void ConstrainOnLoadCore(Form form) =>
        form.Load += (_, _) =>
        {
            var area = WorkingAreaFor(form.Owner);
            Constrain(form, area);
            if (form.StartPosition == FormStartPosition.CenterParent)
            {
                form.Location = Place(form.Size, area, form.Owner?.Bounds);
            }
        };
}
