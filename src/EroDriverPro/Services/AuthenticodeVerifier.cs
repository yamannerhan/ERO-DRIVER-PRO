using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace EroDriverPro.Services;

/// <summary>Windows WinVerifyTrust ile dosyanın dijital imzasını (içerik bütünlüğü dahil) doğrular.</summary>
public static class AuthenticodeVerifier
{
    public sealed record Result(bool Valid, string Signer, string Message);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData;
        public uint dwUIChoice; public uint fdwRevocationChecks; public uint dwUnionChoice;
        public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData;
        public IntPtr pwszURLReference; public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static Result Verify(string path)
    {
        var fi = new WINTRUST_FILE_INFO { pcwszFilePath = path };
        fi.cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>();
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        var pData = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
        try
        {
            Marshal.StructureToPtr(fi, pFile, false);
            var data = new WINTRUST_DATA { dwUIChoice = 2 /*NONE*/, fdwRevocationChecks = 0, dwUnionChoice = 1 /*FILE*/, pFile = pFile, dwStateAction = 1 /*VERIFY*/ };
            data.cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>();
            Marshal.StructureToPtr(data, pData, false);
            uint rc = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, pData);
            data.dwStateAction = 2 /*CLOSE*/;
            Marshal.StructureToPtr(data, pData, false);
            WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, pData);

            string signer = "";
            try
            {
                using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
                // Kuruluş (O=) alanı, sertifikanın basit adından (CN) daha güvenilir bir yayıncı bilgisidir.
                var m = System.Text.RegularExpressions.Regex.Match(c.Subject, "(?:^|, )O=(?:\"(?<o>[^\"]+)\"|(?<o>[^,]+))");
                signer = m.Success ? m.Groups["o"].Value.Trim() : c.GetNameInfo(X509NameType.SimpleName, false);
            }
            catch { }

            return rc switch
            {
                0 => new Result(true, signer, "İmza geçerli."),
                0x800B0100 => new Result(false, signer, "Dosya dijital olarak imzalı değil."),
                0x80096010 => new Result(false, signer, "İmza geçersiz: dosya imzadan sonra değiştirilmiş."),
                _ => new Result(false, signer, $"İmza doğrulanamadı (0x{rc:X8}).")
            };
        }
        finally { Marshal.FreeHGlobal(pFile); Marshal.FreeHGlobal(pData); }
    }
}
