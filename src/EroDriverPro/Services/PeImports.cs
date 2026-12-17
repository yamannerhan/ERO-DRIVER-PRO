namespace EroDriverPro.Services;

public sealed record PeImport(string Name, bool Delay);

/// <summary>PE içe aktarma tablosunu (normal + gecikmeli yükleme) okur. Dosyayı yüklemez/çalıştırmaz.</summary>
public static class PeImports
{
    public static List<PeImport> Read(string path)
    {
        var list = new List<PeImport>();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var br = new BinaryReader(fs);
            if (fs.Length < 0x100 || br.ReadUInt16() != 0x5A4D) return list;
            fs.Position = 0x3C; int pe = br.ReadInt32();
            fs.Position = pe; if (br.ReadUInt32() != 0x00004550) return list;
            fs.Position = pe + 6; int nSections = br.ReadUInt16();
            fs.Position = pe + 20; int optSize = br.ReadUInt16();
            long opt = pe + 24;
            fs.Position = opt; ushort magic = br.ReadUInt16();
            long dirs = opt + (magic == 0x20B ? 112 : 96);
            var secs = new List<(uint Va, uint VSize, uint Raw, uint RawSize)>();
            long secStart = opt + optSize;
            for (int i = 0; i < nSections; i++)
            {
                fs.Position = secStart + i * 40 + 8;
                uint vs = br.ReadUInt32(), va = br.ReadUInt32(), rs = br.ReadUInt32(), rp = br.ReadUInt32();
                secs.Add((va, vs, rp, rs));
            }
            long Off(uint rva)
            {
                foreach (var s in secs) if (rva >= s.Va && rva < s.Va + Math.Max(s.VSize, s.RawSize)) return rva - s.Va + s.Raw;
                return -1;
            }
            string? Str(uint rva)
            {
                var o = Off(rva); if (o < 0 || o >= fs.Length) return null;
                fs.Position = o; var sb = new System.Text.StringBuilder(); int c;
                while ((c = fs.ReadByte()) > 0 && sb.Length < 260) sb.Append((char)c);
                return sb.ToString();
            }
            // Normal içe aktarma tablosu (dizin 1)
            fs.Position = dirs + 8; uint impRva = br.ReadUInt32();
            if (impRva != 0 && Off(impRva) >= 0)
            {
                for (int i = 0; i < 2000; i++)
                {
                    fs.Position = Off(impRva) + i * 20; var d = br.ReadBytes(20);
                    if (d.Length < 20 || d.All(b => b == 0)) break;
                    var n = Str(BitConverter.ToUInt32(d, 12)); if (!string.IsNullOrEmpty(n)) list.Add(new PeImport(n, false));
                }
            }
            // Gecikmeli içe aktarma (dizin 13)
            fs.Position = dirs + 13 * 8; uint delRva = br.ReadUInt32();
            if (delRva != 0 && Off(delRva) >= 0)
            {
                for (int i = 0; i < 2000; i++)
                {
                    fs.Position = Off(delRva) + i * 32; var d = br.ReadBytes(32);
                    if (d.Length < 32 || d.All(b => b == 0)) break;
                    var n = Str(BitConverter.ToUInt32(d, 4)); if (!string.IsNullOrEmpty(n)) list.Add(new PeImport(n, true));
                }
            }
        }
        catch { }
        return list;
    }
}
