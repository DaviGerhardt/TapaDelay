// TapaDelay - by revmpt
// Atalhos globais (funcionam com o jogo em primeiro plano; usados pelo Stream Deck / Fifine D6).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TapaDelay
{
    class Hotkeys : NativeWindow, IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

        readonly Dictionary<int, string> idToAction = new Dictionary<int, string>();
        public readonly Dictionary<string, string> Errors = new Dictionary<string, string>();
        public event Action<string> Pressed;
        int nextId = 1;

        public Hotkeys()
        {
            CreateHandle(new CreateParams());
        }

        public void Apply(Dictionary<string, string> map)
        {
            foreach (var id in idToAction.Keys) UnregisterHotKey(Handle, id);
            idToAction.Clear();
            Errors.Clear();
            foreach (var kv in map)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                uint mods, vk;
                if (!Parse(kv.Value, out mods, out vk)) { Errors[kv.Key] = "Atalho inválido"; continue; }
                int id = nextId++;
                if (RegisterHotKey(Handle, id, mods | MOD_NOREPEAT, vk)) idToAction[id] = kv.Key;
                else Errors[kv.Key] = "Já está em uso por outro programa";
            }
        }

        public static bool Parse(string combo, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            foreach (var raw in combo.Split('+'))
            {
                string p = raw.Trim();
                string u = p.ToUpperInvariant();
                if (u == "CTRL" || u == "CONTROL") mods |= MOD_CONTROL;
                else if (u == "ALT") mods |= MOD_ALT;
                else if (u == "SHIFT") mods |= MOD_SHIFT;
                else if (u == "WIN") mods |= MOD_WIN;
                else if (u.Length == 1 && ((u[0] >= 'A' && u[0] <= 'Z') || (u[0] >= '0' && u[0] <= '9'))) vk = u[0];
                else if (u.StartsWith("F") && u.Length <= 3)
                {
                    int n;
                    if (int.TryParse(u.Substring(1), out n) && n >= 1 && n <= 24) vk = (uint)(0x70 + n - 1);
                }
                else if (u.StartsWith("NUM") && u.Length == 4 && char.IsDigit(u[3])) vk = (uint)(0x60 + (u[3] - '0'));
                else if (u == "PAGEUP") vk = 0x21;
                else if (u == "PAGEDOWN") vk = 0x22;
                else if (u == "HOME") vk = 0x24;
                else if (u == "END") vk = 0x23;
                else if (u == "INSERT") vk = 0x2D;
                else return false;
            }
            return vk != 0;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                string action;
                if (idToAction.TryGetValue(m.WParam.ToInt32(), out action))
                {
                    var h = Pressed;
                    if (h != null) h(action);
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (var id in idToAction.Keys) UnregisterHotKey(Handle, id);
            DestroyHandle();
        }
    }
}
