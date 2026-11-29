using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PresentationSimulator.Common
{
    /// <summary>Windows 파일 열기 대화상자 (PC 전용). 에디터와 Windows 빌드에서 동작.</summary>
    public static class FileDialog
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public int lStructSize; public IntPtr hwndOwner; public IntPtr hInstance;
            public string lpstrFilter; public string lpstrCustomFilter; public int nMaxCustFilter; public int nFilterIndex;
            public IntPtr lpstrFile; public int nMaxFile; public string lpstrFileTitle; public int nMaxFileTitle;
            public string lpstrInitialDir; public string lpstrTitle; public int Flags; public short nFileOffset; public short nFileExtension;
            public string lpstrDefExt; public IntPtr lCustData; public IntPtr lpfnHook; public string lpTemplateName;
            public IntPtr pvReserved; public int dwReserved; public int flagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OpenFileName ofn);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        /// <param name="filter">예: "PDF 파일\0*.pdf\0모든 파일\0*.*\0\0"</param>
        /// <returns>고른 파일 경로. 취소하면 null.</returns>
        public static string Open(string filter, string title)
        {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            const int max = 4096;
            IntPtr buf = Marshal.AllocHGlobal(max * 2);
            try
            {
                Marshal.Copy(new byte[max * 2], 0, buf, max * 2);
                var ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf<OpenFileName>(),
                    hwndOwner = GetActiveWindow(),
                    lpstrFilter = filter,
                    lpstrFile = buf, nMaxFile = max,
                    lpstrTitle = title,
                    lpstrInitialDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008, // EXPLORER | FILEMUSTEXIST | PATHMUSTEXIST | NOCHANGEDIR
                };
                return GetOpenFileNameW(ref ofn) ? Marshal.PtrToStringUni(buf) : null;
            }
            finally { Marshal.FreeHGlobal(buf); }
#else
            Debug.LogWarning("[FileDialog] 파일 불러오기는 PC(Windows)에서만 됩니다.");
            return null;
#endif
        }
    }
}
