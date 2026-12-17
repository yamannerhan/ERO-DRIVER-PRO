using EroDriverPro.Models;

namespace EroDriverPro.Services;

/// <summary>PE (EXE/DLL) üstbilgisini okur: mimari ve DLL bayrağı. Dosyayı yüklemez/çalıştırmaz.</summary>
public static class PeReader
{
    public static bool TryRead(string path, out PeInfo info)
    {
        info = new PeInfo(PeMachine.Unknown, false);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < 0x40) return false;
            using var br = new BinaryReader(fs);
            if (br.ReadUInt16() != 0x5A4D) return false;             // "MZ"
            fs.Position = 0x3C;
            int pe = br.ReadInt32();
            if (pe < 0x40 || pe > fs.Length - 24) return false;
            fs.Position = pe;
            if (br.ReadUInt32() != 0x00004550) return false;          // "PE\0\0"
            ushort machine = br.ReadUInt16();
            fs.Position = pe + 4 + 18;
            ushort characteristics = br.ReadUInt16();
            var m = machine switch { 0x014C => PeMachine.X86, 0x8664 => PeMachine.X64, 0xAA64 => PeMachine.Arm64, _ => PeMachine.Other };
            info = new PeInfo(m, (characteristics & 0x2000) != 0);
            return true;
        }
        catch { return false; }
    }
}
