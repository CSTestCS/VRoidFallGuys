using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace VRoidFallGuys.Game
{
    /// <summary>Windows' own "open file" window, on its own thread so the game keeps running behind it.</summary>
    internal static class FileDialog
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFileName
        {
            public int StructSize;
            public IntPtr Owner, Instance;
            public string Filter;
            public IntPtr CustomFilter;
            public int MaxCustomFilter, FilterIndex;
            public IntPtr File;
            public int MaxFile;
            public IntPtr FileTitle;
            public int MaxFileTitle;
            public string InitialDir, Title;
            public int Flags;
            public short FileOffset, FileExtension;
            public string DefaultExtension;
            public IntPtr CustomData, Hook, TemplateName, Reserved;
            public int Reserved2, FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")]
        static extern bool GetOpenFileName(ref OpenFileName o);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
        static extern int MessageBox(IntPtr owner, string text, string caption, uint type);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        const int Explorer = 0x80000, FileMustExist = 0x1000, PathMustExist = 0x800, NoChangeDir = 0x8, HideReadOnly = 0x4;

        static int _open;
        static string _result;

        /// <summary>The path picked since the last call, or null.</summary>
        public static string TakeResult() => Interlocked.Exchange(ref _result, null);

        public static void Open(string folder)
        {
            if (Interlocked.Exchange(ref _open, 1) == 1) return;
            var owner = GameWindow();
            Run(() =>
            {
                const int max = 4096;
                var buffer = Marshal.AllocHGlobal(max * 2);
                try
                {
                    Marshal.WriteInt16(buffer, 0);
                    var o = new OpenFileName
                    {
                        StructSize = Marshal.SizeOf<OpenFileName>(), Owner = owner,
                        Filter = "VRoid / VRM avatars (*.vrm)\0*.vrm\0\0", FilterIndex = 1,
                        File = buffer, MaxFile = max, InitialDir = folder,
                        Title = "Choose your VRoid avatar", DefaultExtension = "vrm",
                        Flags = Explorer | FileMustExist | PathMustExist | NoChangeDir | HideReadOnly
                    };
                    if (GetOpenFileName(ref o)) Interlocked.Exchange(ref _result, Marshal.PtrToStringUni(buffer));
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                    Interlocked.Exchange(ref _open, 0);
                }
            });
        }

        public static void Message(string text)
        {
            var owner = GameWindow();
            Run(() => MessageBox(owner, text, "VRoid Fall Guys", 0x30 /* warning icon */));
        }

        static IntPtr GameWindow()
        {
            var w = GetForegroundWindow();
            if (w == IntPtr.Zero) return w;
            GetWindowThreadProcessId(w, out uint process);
            return process == (uint)Environment.ProcessId ? w : IntPtr.Zero;
        }

        static void Run(Action action)
        {
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception e) { Plugin.Logger.LogError($"Window: {e}"); }
            }) { IsBackground = true, Name = "VRoid window" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
