using System;
using System.IO;

namespace Ava.Extensions
{
    public static class BoundedFile
    {
        static readonly StringComparison PathComparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public static string ResolveRelative(string root, string directory, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative[0] == '/' ||
                relative[0] == '\\' || relative.Contains(":"))
                throw new InvalidDataException("参照先には相対パスを指定してください。");
            foreach (string part in relative.Split('/', '\\'))
            {
                if (part == "." || part == "..") continue;
                string stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
                if (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                    stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                    (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                    "0123456789¹²³".Contains(stem[3])))
                    throw new InvalidDataException("参照先のファイル名が不正です。");
            }
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(directory, relative.Replace('\\', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(prefix, PathComparison) || full.Length == prefix.Length)
                throw new InvalidDataException("参照先が素材フォルダーの外にあります。");
            return full;
        }

        public static string LocalPath(string path)
        {
            string full = Path.GetFullPath(path);
            string drive = Path.GetPathRoot(full);
            if (Path.DirectorySeparatorChar == '\\' &&
                (drive.Length != 3 || drive[1] != ':' || drive[2] != '\\' || new DriveInfo(drive).DriveType == DriveType.Network))
                throw new InvalidDataException("素材にはローカルファイルを指定してください。");
            return full;
        }

        public static string LocalFile(string path)
        {
            string full = LocalPath(path);
            string current = Path.GetPathRoot(full);
            foreach (string part in full.Substring(current.Length).Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("素材の参照にはリンクを使用できません。");
            }
            return full;
        }

        public static byte[] Read(string path, int limit)
        {
            using var stream = File.OpenRead(path);
            long length = stream.Length;
            if (length > limit) throw new InvalidDataException("ファイルのサイズ上限を超えました。");
            var bytes = new byte[(int)length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = stream.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new EndOfStreamException("ファイルの読み込み中に末尾に達しました。");
                offset += count;
            }
            if (stream.ReadByte() != -1) throw new InvalidDataException("読み込み中にファイルサイズが変わりました。");
            return bytes;
        }
    }
}
