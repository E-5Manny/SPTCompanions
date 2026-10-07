using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SPTCompanions.Client.Util;

/// <summary>
/// The standard Windows "Open file" dialog, run on its own thread so the game keeps rendering.
/// Returns null if cancelled or unavailable.
/// </summary>
public static class FileDialog
{
    private const int OFN_NOCHANGEDIR = 0x00000008;
    private const int OFN_PATHMUSTEXIST = 0x00000800;
    private const int OFN_FILEMUSTEXIST = 0x00001000;
    private const int OFN_EXPLORER = 0x00080000;
    private const int OFN_DONTADDTORECENT = 0x02000000;
    private const int MaxPath = 4096;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string lpstrFilter;
        public string lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public string lpstrFileTitle;
        public int nMaxFileTitle;
        public string lpstrInitialDir;
        public string lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public string lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW", SetLastError = true)]
    private static extern bool GetOpenFileName(ref OpenFileName ofn);

    public static Task<string> PickImageAsync(string title, string initialDirectory)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var buffer = IntPtr.Zero;
            try
            {
                buffer = Marshal.AllocHGlobal(MaxPath * 2);
                for (var i = 0; i < MaxPath * 2; i++)
                {
                    Marshal.WriteByte(buffer, i, 0);
                }

                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf(typeof(OpenFileName)),
                    lpstrFilter = "Images (*.png, *.jpg)\0*.png;*.jpg;*.jpeg\0\0",
                    nFilterIndex = 1,
                    lpstrFile = buffer,
                    nMaxFile = MaxPath,
                    lpstrInitialDir = initialDirectory,
                    lpstrTitle = title,
                    Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR | OFN_DONTADDTORECENT,
                };

                tcs.TrySetResult(GetOpenFileName(ref ofn) ? Marshal.PtrToStringUni(buffer) : null);
            }
            catch (Exception ex)
            {
                CompanionsPlugin.Log.LogWarning($"File dialog unavailable: {ex.Message}");
                tcs.TrySetResult(null);
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        })
        {
            IsBackground = true,
            Name = "Companions file dialog",
        };

        try
        {
            thread.SetApartmentState(ApartmentState.STA);
        }
        catch
        {
            // Not supported on this runtime; the dialog still works on most systems.
        }

        thread.Start();
        return tcs.Task;
    }
}
