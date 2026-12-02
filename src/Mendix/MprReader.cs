using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.Data.Sqlite;

namespace TributaryGit.Mendix
{
    public sealed class UnitRow
    {
        public Guid Id { get; init; }
        public Guid ContainerId { get; init; }
        public string ContainmentName { get; init; } = string.Empty;
        public string ContentsHash { get; init; } = string.Empty;
        public byte[] Contents { get; init; } // Only present in MPR format v1 (single-file .mpr)
    }

    /// <summary>
    ///     Read-only view of a Mendix .mpr file (a SQLite database).
    ///     v2 (.mpr + mprcontents/): the .mpr is a small index; unit contents live in mprcontents/**/*.mxunit.
    ///     v1 (single .mpr): unit contents are stored in the Unit.Contents column.
    /// </summary>
    public sealed class MprData
    {
        public string ProductVersion { get; set; } = string.Empty;
        public string BuildVersion { get; set; } = string.Empty;
        public bool HasContentsColumn { get; set; }
        public Dictionary<Guid, UnitRow> Units { get; } = new();
    }

    public static class MprReader
    {
        /// <summary>
        ///     Never opens the user's .mpr in place: the bytes are copied to a temp file first, so Studio Pro's
        ///     own locks and journal are never touched.
        /// </summary>
        public static MprData Parse(byte[] mprBytes)
        {
            if (mprBytes == null || mprBytes.Length == 0)
                return null;

            var tmp = Path.Combine(Path.GetTempPath(), $"tributarygit-mpr-{Guid.NewGuid():N}.sqlite");
            File.WriteAllBytes(tmp, mprBytes);
            try
            {
                return ParseFile(tmp);
            }
            finally
            {
                try
                { File.Delete(tmp); }
                catch { /* best effort */ }
            }
        }

        public static byte[] ReadShared(string path)
        {
            if (!File.Exists(path))
                return null;

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream((int)Math.Min(fs.Length, int.MaxValue));
            fs.CopyTo(ms);
            return ms.ToArray();
        }

        private static MprData ParseFile(string file)
        {
            var data = new MprData();
            var cs = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();

            using var conn = new SqliteConnection(cs);
            conn.Open();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT _ProductVersion, _BuildVersion FROM _MetaData LIMIT 1";
                using var r = cmd.ExecuteReader();
                if (r.Read())
                {
                    data.ProductVersion = r.IsDBNull(0) ? string.Empty : r.GetValue(0).ToString();
                    data.BuildVersion = r.IsDBNull(1) ? string.Empty : r.GetValue(1).ToString();
                }
            }

            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info('Unit')";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    columns.Add(r.GetString(1));
            }

            data.HasContentsColumn = columns.Contains("Contents");
            var hasHash = columns.Contains("ContentsHash");

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT UnitID, ContainerID, ContainmentName"
                    + (hasHash ? ", ContentsHash" : ", NULL")
                    + (data.HasContentsColumn ? ", Contents" : ", NULL")
                    + " FROM Unit";

                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = ToGuid(r.GetValue(0));
                    if (id == Guid.Empty)
                        continue;

                    var contents = r.IsDBNull(4) ? null : (byte[])r.GetValue(4);
                    var hash = r.IsDBNull(3) ? string.Empty : HashToString(r.GetValue(3));
                    if (string.IsNullOrEmpty(hash) && contents != null)
                        hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(contents));

                    data.Units[id] = new UnitRow
                    {
                        Id = id,
                        ContainerId = ToGuid(r.GetValue(1)),
                        ContainmentName = r.IsDBNull(2) ? string.Empty : r.GetValue(2).ToString(),
                        ContentsHash = hash,
                        Contents = contents,
                    };
                }
            }

            return data;
        }

        private static Guid ToGuid(object v)
        {
            return v switch
            {
                byte[] { Length: 16 } b => new Guid(b),
                string s when Guid.TryParse(s, out var g) => g,
                _ => Guid.Empty,
            };
        }

        private static string HashToString(object v)
        {
            return v switch
            {
                byte[] b => Convert.ToHexString(b),
                _ => v.ToString(),
            };
        }
    }
}
