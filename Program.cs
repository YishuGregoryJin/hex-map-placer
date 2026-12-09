using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace HexMapPlacer;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MapForm());
    }
}

// Pointy-top axial coordinates: each direction works on either side of the origin.
internal readonly record struct Hex(long Q, long R)
{
    internal const double Width = 1.7320508075688772;
    internal static readonly Hex[] Flower =
        [new(0, 0), new(1, 0), new(0, 1), new(-1, 1), new(-1, 0), new(0, -1), new(1, -1)];

    public static Hex operator +(Hex a, Hex b) => new(a.Q + b.Q, a.R + b.R);
    public static Hex operator -(Hex a, Hex b) => new(a.Q - b.Q, a.R - b.R);
    internal double X => Width * (Q + R * .5);
    internal double Y => 1.5 * R;

    internal static Hex Nearest(double x, double y)
    {
        double r = y / 1.5, q = x / Width - r / 2, s = -q - r;
        long rq = (long)Math.Round(q), rr = (long)Math.Round(r), rs = (long)Math.Round(s);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return new(rq, rr);
    }
}

internal sealed class Layout
{
    internal Dictionary<int, Hex> Centers { get; } = [];
    private readonly Dictionary<Hex, int> owners = [];
    internal int NextNumber => Centers.Count + 1;
    internal int Owner(Hex cell) => owners.GetValueOrDefault(cell);

    internal bool Fits(Hex center, int moving) =>
        Hex.Flower.All(d => Owner(center + d) is var n && (n == 0 || n == moving));

    internal bool Place(Hex center, int moving)
    {
        if (!Fits(center, moving)) return false;
        if (moving != 0)
            foreach (var d in Hex.Flower) owners.Remove(Centers[moving] + d);
        int number = moving == 0 ? NextNumber : moving;
        Centers[number] = center;
        foreach (var d in Hex.Flower) owners[center + d] = number;
        return true;
    }

    internal object ExportData()
    {
        var islands = Centers.OrderBy(entry => entry.Key).Select(entry =>
        {
            var adjacent = new SortedSet<int>();
            foreach (var tile in Hex.Flower)
            foreach (var direction in Hex.Flower.AsSpan(1))
            {
                int other = Owner(entry.Value + tile + direction);
                if (other > entry.Key) adjacent.Add(other);
            }
            return new { id = entry.Key, q = entry.Value.Q, r = entry.Value.R, adjacentHigherIds = adjacent };
        }).ToArray();
        return new { coordinateSystem = "pointy-top-axial", islands };
    }

    internal void Clear()
    {
        Centers.Clear();
        owners.Clear();
    }
}

internal readonly record struct View(double OriginX, double OriginY, double Radius)
{
    internal PointF Center(Hex h) => new((float)(OriginX + h.X * Radius), (float)(OriginY + h.Y * Radius));
    internal Hex Cell(Point p) => Hex.Nearest((p.X - OriginX) / Radius, (p.Y - OriginY) / Radius);
}

internal static class MapDrawing
{
    internal static readonly Color Ocean = Color.FromArgb(24, 69, 87);
    internal static readonly Color Mint = Color.FromArgb(94, 184, 166);
    private static readonly Color[] Colors = [Color.FromArgb(83,177,203), Color.FromArgb(70,153,192), Mint];
    private static readonly PointF[] Corners = Enumerable.Range(0, 6)
        .Select(i => (i * 60 - 90) * MathF.PI / 180)
        .Select(a => new PointF(MathF.Cos(a), MathF.Sin(a))).ToArray();

    private static void Tile(Graphics g, PointF center, float radius, Brush fill, Pen edge, PointF[] polygon)
    {
        for (int i = 0; i < 6; i++)
            polygon[i] = new(center.X + radius * Corners[i].X, center.Y + radius * Corners[i].Y);
        g.FillPolygon(fill, polygon);
        g.DrawPolygon(edge, polygon);
    }

    internal static void Grid(Graphics g, View view, Rectangle clip)
    {
        g.Clear(Ocean);
        if (view.Radius < 2 || (double)clip.Width * clip.Height / (2.598 * view.Radius * view.Radius) > 150000) return;
        double rowStep = 1.5 * view.Radius, width = Hex.Width * view.Radius;
        long rMin = (long)Math.Floor((clip.Top - view.OriginY) / rowStep) - 1;
        long rMax = (long)Math.Ceiling((clip.Bottom - view.OriginY) / rowStep) + 1;
        using var ocean = new SolidBrush(Ocean);
        using var light = new SolidBrush(Color.FromArgb(26, 73, 90));
        using var edge = new Pen(Color.FromArgb(52, 113, 133), Math.Min(1.1f, (float)view.Radius / 15));
        var poly = new PointF[6];
        for (long r = rMin; r <= rMax; r++)
        {
            long qMin = (long)Math.Floor((clip.Left - view.OriginX) / width - r * .5);
            long qMax = (long)Math.Ceiling((clip.Right - view.OriginX) / width - r * .5);
            for (long q = qMin; q <= qMax; q++)
                Tile(g, view.Center(new(q, r)), (float)view.Radius, (q-r)%3 == 0 ? light : ocean, edge, poly);
        }
    }

    internal static void Island(Graphics g, PointF center, float radius, int number, bool preview = false, bool blocked = false)
    {
        Color color = number == 0 ? Mint : Colors[(number - 1) % Colors.Length];
        using var fill = new SolidBrush(Color.FromArgb(preview ? 178 : 255, blocked ? Color.IndianRed : color));
        using var edge = new Pen(blocked ? Color.MistyRose : Color.FromArgb(188, 234, 229), Math.Clamp(radius / 20, .4f, 2));
        var poly = new PointF[6];
        foreach (var d in Hex.Flower)
            Tile(g, new(center.X + (float)d.X * radius, center.Y + (float)d.Y * radius), radius, fill, edge, poly);
        if (number == 0) return;
        string label = number.ToString();
        using var font = new Font("Segoe UI", Math.Max(9f, radius * Math.Min(.82f, 2.2f / label.Length)), FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat {Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center};
        using var badge = new SolidBrush(Color.FromArgb(112, 9, 44, 60));
        var bounds = new RectangleF(center.X-radius*.76f, center.Y-radius*.76f, radius*1.52f, radius*1.52f);
        g.FillEllipse(badge, bounds);
        g.DrawString(label, font, Brushes.White, center, format);
    }

    internal static void Map(Graphics g, View view, Rectangle bounds, Layout layout, int hidden = 0)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Grid(g, view, bounds);
        var visible = bounds;
        visible.Inflate((int)Math.Ceiling(view.Radius*3), (int)Math.Ceiling(view.Radius*3));
        foreach (var (number, cell) in layout.Centers)
        {
            var center = view.Center(cell);
            if (number != hidden && visible.Contains(Point.Round(center)))
                Island(g, center, (float)view.Radius, number);
        }
    }
}

internal sealed class MapForm : Form
{
    private readonly Layout layout = new();
    private double zoom = 1;
    private double panX, panY;
    private bool panning, dragging;
    private int moving;
    private Point pointer;
    private PointF grabOffset;
    private float ScaleFactor => DeviceDpi / 96f;
    private float TrayRadius => 32 * ScaleFactor;
    private float Radius => (float)(TrayRadius * zoom);
    private View Camera => new(ClientSize.Width * .5 + panX, ClientSize.Height * .5 + panY, Radius);
    private RectangleF Tray
    {
        get
        {
            float width = TrayRadius * (float)Hex.Width * 3 + 40 * ScaleFactor;
            float height = TrayRadius * 5 + 40 * ScaleFactor;
            float margin = 16 * ScaleFactor;
            return new(ClientSize.Width - margin - width, ClientSize.Height - margin - height, width, height);
        }
    }
    private PointF TrayCenter => new(Tray.Left + Tray.Width / 2, Tray.Top + Tray.Height / 2);

    public MapForm()
    {
        Text = "hex-map-placer";
        ClientSize = new(1160, 780);
        MinimumSize = new(620, 440);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        ResizeRedraw = true;
        KeyPreview = true;
        AddButton("导出", Export);
        AddButton("重置", ResetMap);
        AddButton("复位", (_, _) => Home());

    }

    private void AddButton(string title, EventHandler click)
    {
        var button = new Button {Text = title, Size = new(70, 34), Location = new(12 + Controls.Count * 76, 12),
            BackColor = Color.FromArgb(15, 48, 65), ForeColor = Color.White, FlatStyle = FlatStyle.Flat};
        button.FlatAppearance.BorderColor = Color.FromArgb(91, 153, 169);
        button.Click += click;
        button.MouseWheel += (_, e) =>
        {
            ZoomAt(PointToClient(button.PointToScreen(e.Location)), e.Delta);
            if (e is HandledMouseEventArgs wheel) wheel.Handled = true;
        };
        Controls.Add(button);
    }

    private void Home()
    {
        zoom = 1;
        panX = panY = 0;
        Invalidate();
    }

    private void ResetMap(object? sender, EventArgs e)
    {
        if (layout.Centers.Count > 0 && MessageBox.Show(this, "清空全部岛屿并从 1 重新编号？", "重置",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        layout.Clear();
        Home();
    }

    private void Export(object? sender, EventArgs e)
    {
        try
        {
            ExportNext(Path.Combine(AppContext.BaseDirectory, "output"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
        {
            MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal void ExportNext(string directory)
    {
        Directory.CreateDirectory(directory);
        // Serialize numbering for copies of the application sharing an output folder.
        var key = System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant());
        using var gate = new Mutex(false, @"Local\HexMapPlacer-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key)));
        try { gate.WaitOne(); }
        catch (AbandonedMutexException) { /* The following scan recovers existing exports. */ }
        try
        {
            string history = Path.Combine(directory, ".export-count");
            long highest = 0;
            if (File.Exists(history) && (!long.TryParse(File.ReadAllText(history), out highest) || highest < 0))
                throw new IOException("导出计数文件损坏，请检查 output 中的 .export-count。");
            foreach (string path in Directory.EnumerateFiles(directory, "方案*"))
            {
                string ext = Path.GetExtension(path);
                if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".json", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileNameWithoutExtension(path);
                if (long.TryParse(name.AsSpan(2), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out long existing))
                    highest = Math.Max(highest, existing);
            }
            if (highest == long.MaxValue) throw new IOException("导出序号已达上限。");
            long next = highest + 1;
            string stem = Path.Combine(directory, $"方案{next:D4}");
            string draft = Path.Combine(directory, "." + Guid.NewGuid().ToString("N"));
            string png = stem + ".png", json = stem + ".json";
            bool movedPng = false, movedJson = false;
            try
            {
                using (var image = RenderExport()) image.Save(draft + ".png", ImageFormat.Png);
                File.WriteAllText(draft + ".json", System.Text.Json.JsonSerializer.Serialize(layout.ExportData(),
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllText(draft + ".count", next.ToString(System.Globalization.CultureInfo.InvariantCulture));
                File.Move(draft + ".png", png);
                movedPng = true;
                File.Move(draft + ".json", json);
                movedJson = true;
                File.Move(draft + ".count", history, true);
            }
            catch
            {
                if (movedJson) File.Delete(json);
                if (movedPng) File.Delete(png);
                throw;
            }
            finally
            {
                File.Delete(draft + ".png");
                File.Delete(draft + ".json");
                File.Delete(draft + ".count");
            }
        }
        finally { gate.ReleaseMutex(); }
    }
    internal Bitmap RenderExport()
    {
        double radius = 32;
        var size = ClientSize;
        var view = Camera;
        if (layout.Centers.Count > 0)
        {
            double left = layout.Centers.Values.Min(h => h.X) - Hex.Width * 1.5;
            double right = layout.Centers.Values.Max(h => h.X) + Hex.Width * 1.5;
            double top = layout.Centers.Values.Min(h => h.Y) - 2.5;
            double bottom = layout.Centers.Values.Max(h => h.Y) + 2.5;
            double width = right - left, height = bottom - top;
            const int margin = 16;
            radius = Math.Min(radius, Math.Min(16000 / Math.Max(width, height), Math.Sqrt(24000000 / (width * height))));
            size = new((int)Math.Ceiling(width * radius) + margin * 2, (int)Math.Ceiling(height * radius) + margin * 2);
            view = new(margin - left * radius, margin - top * radius, radius);
        }
        var bitmap = new Bitmap(size.Width, size.Height);
        using var g = Graphics.FromImage(bitmap);
        MapDrawing.Map(g, view, new(Point.Empty, size), layout);
        return bitmap;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        MapDrawing.Map(g, Camera, ClientRectangle, layout, moving);
        if (dragging && OnMap(pointer))
        {
            var target = Target(pointer);
            MapDrawing.Island(g, Camera.Center(target), Radius, moving == 0 ? layout.NextNumber : moving, true, !layout.Fits(target, moving));
        }
        using var bg = new SolidBrush(Color.FromArgb(14, 47, 63));
        using var edge = new Pen(Color.FromArgb(95, 155, 169), 1.5f);
        g.FillRoundedRectangle(bg, Tray, new SizeF(16,16));
        g.DrawRoundedRectangle(edge, Tray, new SizeF(16,16));
        MapDrawing.Island(g, TrayCenter, TrayRadius, 0);
    }

    private bool OnMap(Point p) => ClientRectangle.Contains(p) && !Tray.Contains(p) && GetChildAtPoint(p) == null;
    private Hex Target(Point p) => Hex.Nearest((p.X - grabOffset.X * Radius - Camera.OriginX) / Radius,
                                                (p.Y - grabOffset.Y * Radius - Camera.OriginY) / Radius);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (dragging || panning) return;
        pointer = e.Location;
        if (e.Button == MouseButtons.Right && OnMap(pointer)) panning = true;
        else if (e.Button == MouseButtons.Left)
        {
            PointF center;
            float sourceRadius = Radius;
            if (Tray.Contains(pointer))
            {
                center = TrayCenter;
                sourceRadius = TrayRadius;
                var tile = Hex.Nearest((pointer.X-center.X)/sourceRadius, (pointer.Y-center.Y)/sourceRadius);
                if (!Hex.Flower.Contains(tile)) return;
            }
            else
            {
                if (!OnMap(pointer)) return;
                moving = layout.Owner(Camera.Cell(pointer));
                if (moving == 0) return;
                center = Camera.Center(layout.Centers[moving]);
            }
            grabOffset = new((pointer.X-center.X)/sourceRadius, (pointer.Y-center.Y)/sourceRadius);
            dragging = true;
        }
        else return;
        Capture = true;
        Cursor = panning ? Cursors.SizeAll : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging && !panning) return;
        if (panning)
        {
            panX += e.X - pointer.X;
            panY += e.Y - pointer.Y;
        }
        pointer = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (panning && e.Button == MouseButtons.Right)
        {
            panX += e.X - pointer.X;
            panY += e.Y - pointer.Y;
        }
        else if (dragging && e.Button == MouseButtons.Left)
        {
            if (OnMap(e.Location)) layout.Place(Target(e.Location), moving);
        }
        else return;
        EndGesture();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomAt(e.Location, e.Delta);
    }

    private void ZoomAt(Point anchor, int delta)
    {
        if (delta == 0 || !ClientRectangle.Contains(anchor)) return;
        var before = Camera;
        zoom = Math.Clamp(zoom * Math.Pow(1.2, delta / 120.0), .35, 4);
        double change = 1 - Radius / before.Radius;
        panX += (anchor.X - before.OriginX) * change;
        panY += (anchor.Y - before.OriginY) * change;
        if (dragging || panning) pointer = anchor;
        Invalidate();
    }

    private void EndGesture()
    {
        dragging = panning = false;
        moving = 0;
        Capture = false;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && (dragging || panning)) EndGesture();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape && (dragging || panning)) EndGesture();
    }
}
