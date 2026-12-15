# Reads every desktop icon's name and position from the live desktop and prints JSON.
# Read-only: it asks the desktop's icon list for names and coordinates and changes nothing.
$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class DeskIcons {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
  [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr addr, UIntPtr size, uint type, uint protect);
  [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr addr, UIntPtr size, uint type);
  [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr addr, byte[] buf, int size, out IntPtr read);
  [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr addr, byte[] buf, int size, out IntPtr written);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

  // The icon list lives under Progman or, when a wallpaper slideshow is active, a WorkerW window.
  static IntPtr FindList() {
    IntPtr view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
    IntPtr w = IntPtr.Zero;
    while (view == IntPtr.Zero) {
      w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null);
      if (w == IntPtr.Zero) break;
      view = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
    }
    return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
  }

  public static List<string> Read() {
    var res = new List<string>();
    IntPtr list = FindList();
    if (list == IntPtr.Zero) { res.Add("ERROR: desktop icon list not found"); return res; }
    uint pid; GetWindowThreadProcessId(list, out pid);
    IntPtr proc = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);   // VM_OPERATION | VM_READ | VM_WRITE
    if (proc == IntPtr.Zero) { res.Add("ERROR: cannot open the desktop process"); return res; }
    IntPtr mem = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)4096, 0x1000, 0x04);
    try {
      int count = (int)SendMessage(list, 0x1004, IntPtr.Zero, IntPtr.Zero);      // LVM_GETITEMCOUNT
      IntPtr textAddr = new IntPtr(mem.ToInt64() + 512), n;
      for (int i = 0; i < count; i++) {
        SendMessage(list, 0x1010, (IntPtr)i, mem);                               // LVM_GETITEMPOSITION
        byte[] pt = new byte[8]; ReadProcessMemory(proc, mem, pt, 8, out n);
        byte[] item = new byte[88];                                              // LVITEMW (64-bit)
        BitConverter.GetBytes(textAddr.ToInt64()).CopyTo(item, 24);              // pszText
        BitConverter.GetBytes(520).CopyTo(item, 32);                             // cchTextMax
        WriteProcessMemory(proc, mem, item, item.Length, out n);
        SendMessage(list, 0x1073, (IntPtr)i, mem);                               // LVM_GETITEMTEXTW
        byte[] text = new byte[1040]; ReadProcessMemory(proc, textAddr, text, text.Length, out n);
        string name = Encoding.Unicode.GetString(text); int z = name.IndexOf('\0'); if (z >= 0) name = name.Substring(0, z);
        res.Add(BitConverter.ToInt32(pt, 0) + "\t" + BitConverter.ToInt32(pt, 4) + "\t" + name);
      }
    } finally { VirtualFreeEx(proc, mem, UIntPtr.Zero, 0x8000); CloseHandle(proc); }
    return res;
  }
}
'@
Add-Type -TypeDefinition $src
[DeskIcons]::Read() | ForEach-Object {
    if ($_ -like 'ERROR*') { Write-Error $_; return }
    $p = $_ -split "`t", 3
    [pscustomobject]@{ x = [int]$p[0]; y = [int]$p[1]; name = $p[2] }
} | ConvertTo-Json
