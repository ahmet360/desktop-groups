# Places named desktop icons at given positions. Input: a file holding a JSON array of { name, x, y }
# (same coordinates Get-DesktopLayout prints).
param([Parameter(Mandatory = $true)][string]$JsonFile)
$Json = Get-Content -LiteralPath $JsonFile -Raw
$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class DeskPlace {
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

  // names[i] goes to (xs[i], ys[i]). Returns how many icons were found and placed.
  public static int Place(string[] names, int[] xs, int[] ys) {
    IntPtr list = FindList(); if (list == IntPtr.Zero) return -1;
    uint pid; GetWindowThreadProcessId(list, out pid);
    IntPtr proc = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid); if (proc == IntPtr.Zero) return -1;
    IntPtr mem = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)4096, 0x1000, 0x04);
    int placed = 0;
    try {
      int count = (int)SendMessage(list, 0x1004, IntPtr.Zero, IntPtr.Zero);
      IntPtr textAddr = new IntPtr(mem.ToInt64() + 512), n;
      for (int i = 0; i < count; i++) {
        byte[] item = new byte[88];
        BitConverter.GetBytes(textAddr.ToInt64()).CopyTo(item, 24);
        BitConverter.GetBytes(520).CopyTo(item, 32);
        WriteProcessMemory(proc, mem, item, item.Length, out n);
        SendMessage(list, 0x1073, (IntPtr)i, mem);                               // LVM_GETITEMTEXTW
        byte[] text = new byte[1040]; ReadProcessMemory(proc, textAddr, text, text.Length, out n);
        string name = Encoding.Unicode.GetString(text); int z = name.IndexOf('\0'); if (z >= 0) name = name.Substring(0, z);
        int k = Array.IndexOf(names, name); if (k < 0) continue;
        byte[] pt = new byte[8];
        BitConverter.GetBytes(xs[k]).CopyTo(pt, 0); BitConverter.GetBytes(ys[k]).CopyTo(pt, 4);
        WriteProcessMemory(proc, mem, pt, 8, out n);
        SendMessage(list, 0x1031, (IntPtr)i, mem);                               // LVM_SETITEMPOSITION32
        placed++;
      }
    } finally { VirtualFreeEx(proc, mem, UIntPtr.Zero, 0x8000); CloseHandle(proc); }
    return placed;
  }
}
'@
Add-Type -TypeDefinition $src
$want = @($Json | ConvertFrom-Json)
"placed: $([DeskPlace]::Place([string[]]@($want.name), [int[]]@($want.x), [int[]]@($want.y))) of $($want.Count)"
