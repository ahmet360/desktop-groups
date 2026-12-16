// GroupPopup: phone-style folders for the Windows desktop.
//   GroupPopup.exe "<folder>"                     show the group as a popup grid at the cursor
//   GroupPopup.exe "<folder>" <file> [<file>...]  add files to the group (this is what Windows runs when
//                                                 icons are dropped onto the group's desktop icon), then show it
//   GroupPopup.exe --new [<file>...]              ask for a name, make a new group from the files, put it on the desktop
//   GroupPopup.exe --refresh [<name>]             rebuild group icons and desktop shortcuts (all groups, or one)
//   GroupPopup.exe --makeicon "<folder>" "<out.ico>"   build a 2x2 preview icon from the folder's first items
//   GroupPopup.exe "<folder>" --selftest          show for a moment and exit (used to verify a build)
// Groups are the folders next to GroupPopup.exe. Inside the popup you can drop icons in,
// drag icons out (onto the desktop or any folder), or right-click an icon to move it back to the desktop.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class Shell {
  [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }
  [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
  static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
    [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
  [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern void SHChangeNotify(int evt, uint flags, string a, IntPtr b);
  [DllImport("shell32.dll")] static extern void SHChangeNotify(int evt, uint flags, IntPtr a, IntPtr b);

  // Tell Explorer an item (or every icon) changed so the desktop redraws it.
  public static void Changed(string path) {
    if (path != null) SHChangeNotify(0x00002000, 0x0005, path, IntPtr.Zero);   // SHCNE_UPDATEITEM, SHCNF_PATHW
    SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);                    // SHCNE_ASSOCCHANGED
  }

  // A Steam-style .url names its icon in an IconFile= line. Windows sometimes hands back a generic
  // globe for these, so the icon file is loaded directly instead.
  static string UrlIconFile(string url) {
    try {
      foreach (string line in System.IO.File.ReadAllLines(url))
        if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)) {
          string f = line.Substring(9).Trim();
          return f.Length > 0 && System.IO.File.Exists(f) ? f : null;
        }
    } catch { }
    return null;
  }

  // The item's real icon (shortcut target, Steam .url icon, folder...) at the requested size, with transparency.
  public static Bitmap Icon(string path, int size) {
    if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) { string f = UrlIconFile(path); if (f != null) path = f; }
    try {
      IShellItemImageFactory factory;
      SHCreateItemFromParsingName(path, IntPtr.Zero, new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), out factory);
      SIZE s; s.cx = size; s.cy = size; IntPtr hbm;
      if (factory.GetImage(s, 0x4, out hbm) != 0) return Fallback(path, size);   // SIIGBF_ICONONLY
      try {
        using (Bitmap raw = Image.FromHbitmap(hbm)) {
          if (Image.GetPixelFormatSize(raw.PixelFormat) < 32) return new Bitmap(raw);
          // FromHbitmap drops the alpha channel; re-read the same pixels as premultiplied ARGB.
          Rectangle r = new Rectangle(0, 0, raw.Width, raw.Height);
          BitmapData d = raw.LockBits(r, ImageLockMode.ReadOnly, raw.PixelFormat);
          try {
            using (Bitmap view = new Bitmap(d.Width, d.Height, d.Stride, PixelFormat.Format32bppPArgb, d.Scan0)) {
              Bitmap copy = new Bitmap(d.Width, d.Height, PixelFormat.Format32bppArgb);
              using (Graphics g = Graphics.FromImage(copy)) g.DrawImage(view, 0, 0, d.Width, d.Height);
              return copy;
            }
          } finally { raw.UnlockBits(d); }
        }
      } finally { DeleteObject(hbm); }
    } catch { return Fallback(path, size); }
  }

  static Bitmap Fallback(string path, int size) {
    try { using (Icon i = System.Drawing.Icon.ExtractAssociatedIcon(path)) return new Bitmap(i.ToBitmap(), size, size); }
    catch { return new Bitmap(size, size); }
  }
}

// Desktop shortcuts through WScript.Shell, called late-bound so no extra references are needed.
static class Lnk {
  static object shell;
  static object Open(string lnk) {
    if (shell == null) shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    return shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
  }
  static object Get(object sc, string prop) { return sc.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, sc, null); }
  static void Set(object sc, string prop, object v) { sc.GetType().InvokeMember(prop, BindingFlags.SetProperty, null, sc, new object[] { v }); }

  public static string Target(string lnk) {
    try { return (string)Get(Open(lnk), "TargetPath"); } catch { return null; }
  }

  public static void Write(string lnk, string target, string args, string icon, string description) {
    object sc = Open(lnk);
    Set(sc, "TargetPath", target); Set(sc, "Arguments", args);
    Set(sc, "WorkingDirectory", Path.GetDirectoryName(target));
    if (icon != null) Set(sc, "IconLocation", icon + ",0");
    Set(sc, "Description", description);
    sc.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
  }
}

static class Items {
  // Everything launchable in the group folder, by name.
  public static List<string> In(string folder) {
    var list = new List<string>();
    if (!Directory.Exists(folder)) return list;
    foreach (string f in Directory.GetFileSystemEntries(folder)) {
      string n = Path.GetFileName(f);
      if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) continue;
      if ((File.GetAttributes(f) & FileAttributes.Hidden) != 0) continue;
      list.Add(f);
    }
    list.Sort(StringComparer.CurrentCultureIgnoreCase);
    return list;
  }

  public static string Label(string path) {
    return Directory.Exists(path) ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
  }
}

static class Groups {
  public static readonly string Root = Path.GetDirectoryName(Application.ExecutablePath);
  public static readonly string Exe = Application.ExecutablePath;
  // DESKTOPGROUPS_DESKTOP lets a test run point at a stand-in desktop folder.
  public static readonly string Desktop = Environment.GetEnvironmentVariable("DESKTOPGROUPS_DESKTOP")
    ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
  static string Icons { get { return Path.Combine(Root, "_icons"); } }
  static string Log { get { return Path.Combine(Root, "added.tsv"); } }

  public static string Name(string folder) { return Path.GetFileName(folder.TrimEnd('\\', '/')); }
  public static string ShortcutFor(string folder) { return Path.Combine(Desktop, Name(folder) + ".lnk"); }

  public static IEnumerable<string> All() {
    return Directory.GetDirectories(Root).Where(d => !Name(d).StartsWith("_") && !Name(d).StartsWith(".")
      && !Name(d).Equals(NewGroupName, StringComparison.OrdinalIgnoreCase));
  }

  static bool Same(string a, string b) {
    return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
  }
  static bool Inside(string path, string dir) {
    string p = Path.GetFullPath(path).TrimEnd('\\') + "\\", d = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
    return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
  }

  // Group shortcuts, the New group shortcut and GroupPopup itself never go inside a group.
  static bool IsGroupThing(string path) {
    if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) {
      string t = Lnk.Target(path);
      if (t != null && Same(t, Exe)) return true;
    }
    return Same(path, Exe) || Same(path, Root) || Inside(Root, path);
  }

  static string Unique(string dir, string fileName) {
    string dest = Path.Combine(dir, fileName);
    string stem = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
    for (int i = 2; File.Exists(dest) || Directory.Exists(dest); i++) dest = Path.Combine(dir, stem + " (" + i + ")" + ext);
    return dest;
  }

  static void Move(string from, string to) {
    if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
  }

  // Moves dropped items into the group. Items on the shared Public desktop need admin rights to move,
  // so those are copied instead and the original stays. Returns a note about anything skipped.
  public static string Add(string folder, IEnumerable<string> paths) {
    Directory.CreateDirectory(folder);
    var notes = new List<string>();
    foreach (string raw in paths) {
      string path = raw.TrimEnd('\\');
      if (!File.Exists(path) && !Directory.Exists(path)) continue;
      if (Inside(path, folder)) continue;                  // already in this group
      if (IsGroupThing(path)) { notes.Add(Items.Label(path) + " (a group can't go inside a group)"); continue; }
      string dest = Unique(folder, Path.GetFileName(path));
      bool copied = false;
      try { Move(path, dest); }
      catch (Exception) {
        try {
          if (Directory.Exists(path)) throw new IOException("folder could not be moved");
          File.Copy(path, dest); copied = true;
        } catch (Exception ex) { notes.Add(Items.Label(path) + ": " + ex.Message); continue; }
      }
      try { File.AppendAllText(Log, path + "\t" + dest + "\t" + (copied ? "copy" : "move") + Environment.NewLine); } catch { }
    }
    UpdateIcon(folder);
    Shell.Changed(Desktop);
    return notes.Count == 0 ? null : string.Join("\n", notes);
  }

  // Puts an item back on the desktop (where Windows chooses its spot).
  public static void ToDesktop(string item) {
    Move(item, Unique(Desktop, Path.GetFileName(item)));
  }

  // Rebuilds the group's preview icon and (re)writes its desktop shortcut. Each rebuild gets a new
  // icon file name, because Explorer keeps showing a cached icon when only the file's contents change.
  public static void UpdateIcon(string folder) {
    string name = Name(folder);
    Directory.CreateDirectory(Icons);
    string ico = Path.Combine(Icons, name + ".v" + DateTime.Now.Ticks + ".ico");
    Program.MakeIcon(folder, ico);
    string lnk = ShortcutFor(folder);
    Lnk.Write(lnk, Exe, "\"" + Path.GetFullPath(folder) + "\"", ico, "Group: " + name + " (drop icons here to add them)");
    Regex old = new Regex("^" + Regex.Escape(name) + @"(\.v\d+)?\.ico$", RegexOptions.IgnoreCase);
    foreach (string f in Directory.GetFiles(Icons, "*.ico"))
      if (!Same(f, ico) && old.IsMatch(Path.GetFileName(f))) try { File.Delete(f); } catch { }
    Shell.Changed(lnk);
  }

  // Desktop icon that makes a new group from whatever is dropped on it.
  public static void EnsureNewGroupShortcut() {
    string lnk = Path.Combine(Desktop, NewGroupName + ".lnk");
    Lnk.Write(lnk, Exe, "--new", NewGroupIcon(), "Drop icons here to make a new group from them");
    Shell.Changed(lnk);
  }

  static string NewGroupIcon() {
    // A plain preview tile with a plus sign, so it looks like an empty folder slot.
    Directory.CreateDirectory(Icons);
    string ico = Path.Combine(Icons, "_new-group.ico");
    using (Bitmap b = new Bitmap(256, 256, PixelFormat.Format32bppArgb)) {
      using (Graphics g = Graphics.FromImage(b)) {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
        using (GraphicsPath p = Program.Rounded(8, 8, 240, 240, 56))
        using (SolidBrush back = new SolidBrush(Color.FromArgb(150, 44, 46, 56))) g.FillPath(back, p);
        using (Pen pen = new Pen(Color.White, 18)) {
          pen.StartCap = pen.EndCap = LineCap.Round;
          g.DrawLine(pen, 128, 76, 128, 180); g.DrawLine(pen, 76, 128, 180, 128);
        }
      }
      Program.SaveIco(b, ico);
    }
    return ico;
  }

  public const string NewGroupName = "New group";   // the drop target's own desktop name

  // Why a group can't have this name, or null if it can. The name becomes a desktop shortcut,
  // so it must not replace the New group icon or any other icon already on the desktop.
  public static string NameProblem(string name) {
    if (name.Length == 0 || name.StartsWith("_") || name.StartsWith(".")) return "Type a name for the group.";
    if (name.Equals(NewGroupName, StringComparison.OrdinalIgnoreCase)) return "\"" + NewGroupName + "\" is the name of the icon you drop things on. Pick another name.";
    if (Directory.Exists(Path.Combine(Root, name))) return "There is already a group called \"" + name + "\".";
    if (File.Exists(Path.Combine(Desktop, name + ".lnk"))) return "There is already a desktop icon called \"" + name + "\".";
    return null;
  }

  public static string Clean(string name) {
    return Regex.Replace(name ?? "", "[\\\\/:*?\"<>|]", "").Trim().TrimEnd('.');
  }

  // A free default like "Group 3".
  public static string SuggestName() {
    for (int i = 1; ; i++) { string n = "Group " + i; if (NameProblem(n) == null) return n; }
  }

  public static string Create(string name) {
    name = Clean(name);
    if (NameProblem(name) != null) return null;
    string dir = Path.Combine(Root, name);
    Directory.CreateDirectory(dir);
    return dir;
  }
}

class Tile : Control {
  public string Target; Bitmap icon; bool hot; int iconSize;
  public Tile(string target, Bitmap icon, int w, int h, int iconSize) {
    Target = target; this.icon = icon; this.iconSize = iconSize;
    Text = Items.Label(target); Size = new Size(w, h); Cursor = Cursors.Hand;
    SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
  }
  protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
  protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
  protected override void OnPaint(PaintEventArgs e) {
    Graphics g = e.Graphics;
    g.Clear(hot ? Color.FromArgb(62, 62, 72) : Parent.BackColor);
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    int top = Height / 10;
    g.DrawImage(icon, (Width - iconSize) / 2, top, iconSize, iconSize);
    Rectangle text = new Rectangle(3, top + iconSize + 4, Width - 6, Height - top - iconSize - 6);
    TextRenderer.DrawText(g, Text, Font, text, Color.White,
      TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
  }
}

class Popup : Form {
  public bool KeepOpen;   // self-test: do not close when focus is lost
  readonly string folder;
  bool busy;              // launching, dragging out, or showing a message: do not close on focus loss
  bool dropping;          // something is being dragged over the popup
  bool justDropped;       // a drop just landed: keep the popup open even if Windows did not refocus it
  Point? anchor;          // where the popup was first centred; it stays there when it grows
  Point dragStart; Tile pressed;
  readonly Timer watch = new Timer();
  readonly Color back = Color.FromArgb(32, 32, 38), backDrop = Color.FromArgb(44, 50, 66);

  public Popup(string folder) {
    this.folder = folder;
    FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
    StartPosition = FormStartPosition.Manual; AllowDrop = true;
    BackColor = back; ForeColor = Color.White;
    Font = new Font("Segoe UI", 9f);
    Build();

    KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
    Shown += delegate { Activate(); };
    // Clicking elsewhere closes the popup, like a phone folder. If the mouse is held down at that moment,
    // the user may be starting to drag a desktop icon in, so wait for the button to come up first.
    Deactivate += delegate {
      if (KeepOpen || busy) return;
      if ((Control.MouseButtons & MouseButtons.Left) != 0) watch.Start(); else Close();
    };
    watch.Interval = 120;
    watch.Tick += delegate {
      if ((Control.MouseButtons & MouseButtons.Left) != 0 || dropping) return;
      watch.Stop();
      if (justDropped) { justDropped = false; return; }
      if (!busy && Form.ActiveForm != this) Close();
    };
    WireDrop(this);
  }

  // Lays out the tiles for the folder's current contents.
  void Build() {
    SuspendLayout();
    foreach (Control old in Controls.Cast<Control>().ToList()) { Controls.Remove(old); old.Dispose(); }
    float s = DeviceDpi / 96f;
    int pad = (int)(14 * s), tileW = (int)(104 * s), tileH = (int)(108 * s), iconSize = (int)(48 * s), titleH = (int)(38 * s);
    List<string> items = Items.In(folder);
    int cols = Math.Max(2, Math.Min(6, (int)Math.Ceiling(Math.Sqrt(Math.Max(1, items.Count)))));
    int rows = Math.Max(1, (int)Math.Ceiling(items.Count / (double)cols));
    ClientSize = new Size(pad * 2 + cols * tileW, pad + titleH + rows * tileH + pad);

    Label title = new Label();
    title.Text = Groups.Name(folder);
    title.Font = new Font("Segoe UI Semibold", 12f);
    title.ForeColor = Color.White; title.TextAlign = ContentAlignment.MiddleCenter;
    title.Bounds = new Rectangle(pad, pad / 2, ClientSize.Width - pad * 2, titleH);
    Controls.Add(title); WireDrop(title); WireMenu(title, null);

    if (items.Count == 0) {
      Label empty = new Label(); empty.Text = "Drag icons here"; empty.ForeColor = Color.Gray;
      empty.TextAlign = ContentAlignment.MiddleCenter;
      empty.Bounds = new Rectangle(pad, pad + titleH, ClientSize.Width - pad * 2, tileH);
      Controls.Add(empty); WireDrop(empty); WireMenu(empty, null);
    }
    for (int i = 0; i < items.Count; i++) {
      Tile t = new Tile(items[i], Shell.Icon(items[i], iconSize), tileW, tileH, iconSize);
      t.Location = new Point(pad + (i % cols) * tileW, pad + titleH + (i / cols) * tileH);
      t.MouseDown += TileDown; t.MouseMove += TileMove; t.MouseUp += TileUp;
      Controls.Add(t); WireDrop(t); WireMenu(t, t);
    }
    WireMenu(this, null);

    // Centre on the cursor (the first time), kept inside that screen's work area.
    if (anchor == null) anchor = Cursor.Position;
    Point c = anchor.Value; Rectangle wa = Screen.FromPoint(c).WorkingArea;
    int x = Math.Max(wa.Left + 8, Math.Min(c.X - Width / 2, wa.Right - Width - 8));
    int y = Math.Max(wa.Top + 8, Math.Min(c.Y - Height / 2, wa.Bottom - Height - 8));
    Location = new Point(x, y);

    int radius = (int)(16 * s);
    Region = new Region(Program.Rounded(0, 0, Width, Height, radius));
    ResumeLayout();
    Invalidate(true);
  }

  // --- dropping icons in ---
  void WireDrop(Control c) {
    c.AllowDrop = true;
    c.DragEnter += OnDragIn; c.DragOver += OnDragIn;
    c.DragLeave += delegate { SetDropping(false); };
    c.DragDrop += OnDrop;
  }
  void SetDropping(bool on) {
    if (dropping == on) return;
    dropping = on; BackColor = on ? backDrop : back; Invalidate(true);
  }
  void OnDragIn(object sender, DragEventArgs e) {
    if (pressed != null || !e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.None; return; }
    e.Effect = (e.AllowedEffect & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.Copy;
    SetDropping(true);
  }
  void OnDrop(object sender, DragEventArgs e) {
    SetDropping(false);
    string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
    if (files == null || files.Length == 0) return;
    justDropped = true;
    string note = Groups.Add(folder, files);
    Build(); Activate();
    if (note != null) Say("Some items were not added:\n" + note);
  }

  // --- dragging icons out, and clicking to launch ---
  void TileDown(object sender, MouseEventArgs e) {
    if (e.Button == MouseButtons.Left) { pressed = (Tile)sender; dragStart = e.Location; }
  }
  void TileMove(object sender, MouseEventArgs e) {
    if (pressed == null || (e.Button & MouseButtons.Left) == 0) return;
    Size min = SystemInformation.DragSize;
    if (Math.Abs(e.X - dragStart.X) < min.Width && Math.Abs(e.Y - dragStart.Y) < min.Height) return;
    Tile t = pressed;
    busy = true;
    try {
      DataObject data = new DataObject(DataFormats.FileDrop, new[] { t.Target });
      t.DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link);
    } finally { busy = false; pressed = null; }
    // Explorer moves the file itself; if it left the group, refresh the popup and the desktop icon.
    if (!File.Exists(t.Target) && !Directory.Exists(t.Target)) { Groups.UpdateIcon(folder); Build(); }
    Activate();
  }
  void TileUp(object sender, MouseEventArgs e) {
    Tile t = sender as Tile;
    bool click = pressed == t && e.Button == MouseButtons.Left && t.ClientRectangle.Contains(e.Location);
    pressed = null;
    if (click) Launch(t.Target);
  }

  // --- right-click menu ---
  void WireMenu(Control c, Tile t) {
    ContextMenuStrip m = new ContextMenuStrip();
    if (t != null) {
      m.Items.Add("Open", null, delegate { Launch(t.Target); });
      m.Items.Add("Move back to desktop", null, delegate {
        try { Groups.ToDesktop(t.Target); Groups.UpdateIcon(folder); Shell.Changed(Groups.Desktop); Build(); }
        catch (Exception ex) { Say("Could not move " + Items.Label(t.Target) + ":\n" + ex.Message); }
      });
      m.Items.Add(new ToolStripSeparator());
    }
    m.Items.Add("Open group folder", null, delegate { busy = true; Process.Start("explorer.exe", "\"" + folder + "\""); Close(); });
    m.Opening += delegate { busy = true; };
    m.Closed += delegate { busy = false; };
    c.ContextMenuStrip = m;
  }

  void Say(string text) {
    busy = true;
    try { MessageBox.Show(this, text, Groups.Name(folder)); } finally { busy = false; }
  }

  void Launch(string target) {
    busy = true;
    try {
      ProcessStartInfo psi = new ProcessStartInfo(target);
      psi.UseShellExecute = true;
      Process.Start(psi);
    } catch (Exception ex) {
      MessageBox.Show("Could not open " + Items.Label(target) + ":\n" + ex.Message, "Group");
    }
    Close();
  }
}

// Small "name your group" box.
class NameBox : Form {
  TextBox box = new TextBox();
  public string Value { get { return box.Text; } }
  public NameBox(int count) {
    Text = "New group"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
    StartPosition = FormStartPosition.Manual; TopMost = true; Font = new Font("Segoe UI", 9.5f);
    AutoScaleMode = AutoScaleMode.Dpi;
    Label l = new Label(); l.AutoSize = true; l.Location = new Point(12, 12);
    l.Text = count > 0 ? "Name for the new group (" + count + " item" + (count == 1 ? "" : "s") + "):" : "Name for the new group:";
    box.SetBounds(12, 38, 300, 26); box.Text = Groups.SuggestName();
    Button ok = new Button(); ok.Text = "Create"; ok.SetBounds(156, 74, 75, 28);
    // Keep the box open until the name is usable, saying what is wrong with it.
    ok.Click += delegate {
      string problem = Groups.NameProblem(Groups.Clean(box.Text));
      if (problem == null) { DialogResult = DialogResult.OK; return; }
      MessageBox.Show(this, problem, "New group"); box.SelectAll(); box.Focus();
    };
    Button cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(237, 74, 75, 28);
    Controls.AddRange(new Control[] { l, box, ok, cancel });
    AcceptButton = ok; CancelButton = cancel;
    ClientSize = new Size(324, 114);
    Point c = Cursor.Position; Rectangle wa = Screen.FromPoint(c).WorkingArea;
    Location = new Point(Math.Max(wa.Left, Math.Min(c.X - Width / 2, wa.Right - Width)), Math.Max(wa.Top, Math.Min(c.Y - Height / 2, wa.Bottom - Height)));
    Shown += delegate { Activate(); box.SelectAll(); box.Focus(); };
  }
}

static class Program {
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

  public static GraphicsPath Rounded(int x, int y, int w, int h, int r) {
    GraphicsPath p = new GraphicsPath();
    p.AddArc(x, y, r, r, 180, 90); p.AddArc(x + w - r, y, r, r, 270, 90);
    p.AddArc(x + w - r, y + h - r, r, r, 0, 90); p.AddArc(x, y + h - r, r, r, 90, 90);
    p.CloseFigure();
    return p;
  }

  public static void SaveIco(Bitmap b, string outPath) {
    using (MemoryStream png = new MemoryStream()) {
      b.Save(png, ImageFormat.Png);
      using (BinaryWriter w = new BinaryWriter(File.Create(outPath))) {
        w.Write((short)0); w.Write((short)1); w.Write((short)1);          // ICO header, one image
        w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);   // 256x256, no palette
        w.Write((short)1); w.Write((short)32); w.Write((int)png.Length); w.Write(22);
        w.Write(png.ToArray());
      }
    }
  }

  // 256px icon: rounded dark tile with the first four items in a 2x2 grid, like a phone folder.
  public static void MakeIcon(string folder, string outPath) {
    List<string> items = Items.In(folder);
    using (Bitmap b = new Bitmap(256, 256, PixelFormat.Format32bppArgb)) {
      using (Graphics g = Graphics.FromImage(b)) {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.Transparent);
        using (GraphicsPath p = Rounded(8, 8, 240, 240, 56))
        using (SolidBrush back = new SolidBrush(Color.FromArgb(235, 44, 46, 56))) g.FillPath(back, p);
        for (int i = 0; i < Math.Min(4, items.Count); i++)
          using (Bitmap icon = Shell.Icon(items[i], 96))
            g.DrawImage(icon, 28 + (i % 2) * 104, 28 + (i / 2) * 104, 96, 96);
      }
      SaveIco(b, outPath);
    }
  }

  static int NewGroup(string[] files) {
    NameBox ask = new NameBox(files.Length);
    if (ask.ShowDialog() != DialogResult.OK) return 0;
    string dir = Groups.Create(ask.Value);
    if (dir == null) { MessageBox.Show("That name can't be used for a group.", "New group"); return 1; }
    string note = Groups.Add(dir, files);   // also builds the icon and the desktop shortcut
    if (note != null) MessageBox.Show("Some items were not added:\n" + note, Groups.Name(dir));
    Application.Run(new Popup(dir));
    return 0;
  }

  [STAThread]
  static int Main(string[] args) {
    SetProcessDPIAware();
    Application.EnableVisualStyles();
    try {
      if (args.Length >= 3 && args[0] == "--makeicon") { MakeIcon(args[1], args[2]); return 0; }
      if (args.Length >= 1 && args[0] == "--refresh") {
        foreach (string g in Groups.All())
          if (args.Length < 2 || Groups.Name(g).Equals(args[1], StringComparison.OrdinalIgnoreCase)) Groups.UpdateIcon(g);
        if (args.Length < 2) Groups.EnsureNewGroupShortcut();
        Shell.Changed(Groups.Desktop);
        return 0;
      }
      if (args.Length >= 1 && args[0] == "--new") return NewGroup(args.Skip(1).ToArray());

      string[] plain = args.Where(a => !a.StartsWith("--")).ToArray();
      if (plain.Length == 0) { MessageBox.Show("Usage: GroupPopup.exe \"<group folder>\"", "Group"); return 1; }
      string folder = plain[0];
      if (plain.Length > 1) {
        // Icons were dropped onto the group's desktop icon: Windows passes them after the folder.
        string note = Groups.Add(folder, plain.Skip(1));
        if (note != null) MessageBox.Show("Some items were not added:\n" + note, Groups.Name(folder));
      }
      Popup popup = new Popup(folder);
      if (args.Contains("--selftest")) {
        popup.KeepOpen = true;
        Timer t = new Timer(); t.Interval = 1200; t.Tick += delegate { popup.Close(); }; t.Start();
      }
      Application.Run(popup);
      return 0;
    } catch (Exception ex) {
      MessageBox.Show(ex.Message, "Desktop groups");
      return 1;
    }
  }
}
