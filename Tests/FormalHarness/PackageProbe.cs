using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using AvaAvaDance.Import;

static class PackageProbe
{
    static string GuidOf(int owner) => new string((char)('1' + owner), 32);
    static string PathOf(int owner, bool samePath) =>
        owner == 0 ? "Assets/Z.asset" : samePath ? "Assets/z.asset" : "Assets/A.asset";
    static string MetaOf(int owner) => "guid: " + GuidOf(owner);

    internal static bool Check(int[] row)
    {
        bool samePath = row[0] == 1, valid = row[1] == 1;
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            if (row.Length == 4) gzip.Write(new byte[1024]);
            else
            {
                using var tar = new TarWriter(gzip, TarEntryFormat.Ustar, leaveOpen: true);
                void Write(string path, byte[] bytes)
                {
                    using var data = new MemoryStream(bytes);
                    tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, path) { DataStream = data });
                }
                foreach (int part in row.Skip(4))
                {
                    if (part is 7 or 8)
                    {
                        var appleDouble = new byte[26];
                        if (part == 7) new byte[] { 0, 5, 22, 7, 0, 2, 0, 0 }.CopyTo(appleDouble, 0);
                        Write($"{GuidOf(0)}/._asset.meta", appleDouble);
                        continue;
                    }
                    if (part == 9)
                    {
                        var truncated = new byte[20];
                        truncated[11] = 17;
                        Write($"{GuidOf(1)}/pathname", Encoding.UTF8.GetBytes("Assets/broken.prefab"));
                        Write($"{GuidOf(1)}/asset", truncated);
                        continue;
                    }
                    int owner = (part - 1) / 3;
                    var (name, bytes) = ((part - 1) % 3) switch {
                        0 => ("pathname", Encoding.UTF8.GetBytes(PathOf(owner, samePath))),
                        1 => ("asset", new byte[] {(byte)owner}),
                        _ => ("asset.meta", Encoding.UTF8.GetBytes(MetaOf(owner)))
                    };
                    Write($"{GuidOf(owner)}/{name}", bytes);
                }
            }
        }
        compressed.Position = 0;
        List<UnityPackageReader.PackageAsset> assets;
        try { assets = UnityPackageReader.Read(compressed); }
        catch (InvalidDataException) when (!valid) { return true; }
        var owners = Enumerable.Range(0, 2).Where(i => row[2 + i] != 0)
            .OrderBy(i => PathOf(i, samePath), StringComparer.Ordinal).ToArray();
        if (!valid || assets.Count != owners.Length) return false;
        for (int i = 0; i < owners.Length; i++)
        {
            int owner = owners[i], flags = row[2 + owner];
            var asset = assets[i];
            if (asset.Guid != GuidOf(owner) || asset.Path != PathOf(owner, samePath) ||
                asset.HasAsset != ((flags & 2) != 0) ||
                (asset.HasAsset && !asset.Data.SequenceEqual(new byte[] {(byte)owner})) ||
                asset.Meta != ((flags & 4) != 0 ? MetaOf(owner) : null)) return false;
        }
        return true;
    }
}
