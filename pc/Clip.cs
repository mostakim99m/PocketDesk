using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PocketDesk
{
    /// Watches the PC's clipboard for text and can set it, on a thread of its own (the clipboard needs an STA thread).
    public sealed class Clip
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);

        public event Action<string> Changed;
        Watcher w;
        string lastSet;

        sealed class Watcher : NativeWindow
        {
            readonly Clip owner;
            public Watcher(Clip c)
            {
                owner = c;
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) });   // message-only window
                AddClipboardFormatListener(Handle);
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x031D) owner.Read();          // WM_CLIPBOARDUPDATE
                else if (m.Msg == 0x8001) owner.DoSet();    // our own: set the text waiting
                base.WndProc(ref m);
            }
        }

        public void Start()
        {
            var t = new Thread(() =>
            {
                try { w = new Watcher(this); Application.Run(); } catch (Exception) { }
            }) { IsBackground = true, Name = "clipboard" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void Read()
        {
            string s = null;
            for (int i = 0; i < 5 && s == null; i++)
            {
                try { s = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
                catch (Exception) { Thread.Sleep(40); }   // another program has it open
            }
            if (string.IsNullOrEmpty(s) || s == lastSet || s.Length > 200000) return;
            lastSet = s;
            var c = Changed; if (c != null) c(s);
        }

        volatile string pending;
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// Sets the clipboard (from the phone). Not sent back to the phone.
        public void Set(string text)
        {
            if (w == null || string.IsNullOrEmpty(text)) return;
            pending = text;
            PostMessage(w.Handle, 0x8001, IntPtr.Zero, IntPtr.Zero);
        }

        void DoSet()
        {
            string t = pending; if (t == null) return;
            lastSet = t;
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetText(t); return; } catch (Exception) { Thread.Sleep(50); }
            }
        }
    }
}
