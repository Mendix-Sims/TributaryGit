using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

using Microsoft.Data.Sqlite;

namespace TributaryGit.Mendix
{
    public sealed class MprMergeResult
    {
        public bool Success { get; init; }
        public string Message { get; init; } = string.Empty;
        public byte[] Merged { get; init; }
        public int OursChanged { get; init; }
        public int TheirsChanged { get; init; }
        public List<Guid> ConflictingUnits { get; init; } = [];
        public List<Guid> MismatchedUnits { get; init; } = [];
    }

    /// <summary>
    ///     Three-way merge of a Mendix model index (.mpr, MPR format v2) - what Studio Pro does when it merges.
    ///     In format v2 the .mpr only lists the model units (UnitID, container, contents hash); the units themselves
    ///     are the mprcontents/**/*.mxunit files, which git merges like any other file. Git cannot merge the .mpr
    ///     (it is a SQLite database), but its Unit rows can be merged one by one:
    ///       - a unit changed on one side only takes that side's row;
    ///       - a unit changed identically on both sides is fine;
    ///       - a unit changed differently on both sides is a real model conflict: nothing is written.
    ///     The result is then checked against the merged .mxunit files: every row changed on either side must have
    ///     the SHA-256 of its merged file as ContentsHash, otherwise nothing is written either.
    /// </summary>
    public static class MprIndexMerge
    {
        /// <param name="readUnitFile">Reads a merged unit file (mprcontents/...) from the working tree; null if missing.</param>
        public static MprMergeResult Merge(byte[] baseMpr, byte[] oursMpr, byte[] theirsMpr, Func<string, byte[]> readUnitFile)
        {
            if (baseMpr == null || oursMpr == null || theirsMpr == null)
                return Fail("The model index was added on both sides (no common version), so it can't be merged automatically.");

            var tmp = new List<string>();
            try
            {
                var b = Load(baseMpr, tmp);
                var o = Load(oursMpr, tmp);
                var t = Load(theirsMpr, tmp);

                if (o.UnitColumns.Contains("Contents", StringComparer.OrdinalIgnoreCase))
                    return Fail("This app uses the single-file model format (MPR v1); only the v2 format (.mpr + mprcontents) can be merged automatically.");
                if (!b.UnitColumns.SequenceEqual(o.UnitColumns) || !t.UnitColumns.SequenceEqual(o.UnitColumns) || !b.Tables.SetEquals(o.Tables) || !t.Tables.SetEquals(o.Tables))
                    return Fail("The model index layout differs between the two sides (different Studio Pro versions?). Merge in Studio Pro.");

                var unknown = o.Tables.Except(KnownTables, StringComparer.OrdinalIgnoreCase).ToList();
                if (unknown.Count > 0)
                    return Fail($"The model index contains tables TributaryGit doesn't know ({string.Join(", ", unknown)}). Merge in Studio Pro.");

                // Studio Pro version / format: must not differ on both sides.
                var meta = Pick(b.Meta, o.Meta, t.Meta, RowsEqual, out var metaConflict);
                if (metaConflict)
                    return Fail("The two branches were saved with different Studio Pro versions. Merge in Studio Pro.");

                var hashCol = o.UnitColumns.FindIndex(c => c.Equals("ContentsHash", StringComparison.OrdinalIgnoreCase));
                if (hashCol < 0)
                    return Fail("The model index has no ContentsHash column. Merge in Studio Pro.");

                var merged = new Dictionary<string, object[]>();
                var touched = new HashSet<string>();
                var conflicts = new List<Guid>();
                int oursChanged = 0, theirsChanged = 0;
                foreach (var key in b.Units.Keys.Union(o.Units.Keys).Union(t.Units.Keys))
                {
                    b.Units.TryGetValue(key, out var br);
                    o.Units.TryGetValue(key, out var or);
                    t.Units.TryGetValue(key, out var tr);
                    if (!RowEquals(or, br))
                    {
                        oursChanged++;
                        touched.Add(key);
                    }
                    if (!RowEquals(tr, br))
                    {
                        theirsChanged++;
                        touched.Add(key);
                    }

                    var row = Pick(br, or, tr, RowEquals, out var conflict);
                    if (conflict)
                        conflicts.Add(KeyToGuid(key));
                    else if (row != null)
                        merged[key] = row;
                }

                if (conflicts.Count > 0)
                {
                    return new MprMergeResult
                    {
                        Message = $"{conflicts.Count} model element(s) were changed on both branches. Resolve this merge in Studio Pro.",
                        ConflictingUnits = conflicts,
                        OursChanged = oursChanged,
                        TheirsChanged = theirsChanged,
                    };
                }

                // Every element changed on either side must match its merged file exactly. (Untouched rows are left
                // alone: older commits can contain rows Studio Pro itself never re-hashed.)
                var mismatched = new List<Guid>();
                foreach (var (key, row) in merged)
                {
                    if (!touched.Contains(key))
                        continue;
                    var id = KeyToGuid(key);
                    var expected = row[hashCol] as string;
                    if (string.IsNullOrEmpty(expected))
                        continue;
                    var data = readUnitFile(MendixProject.UnitRelPath(id));
                    if (data == null || Convert.ToBase64String(SHA256.HashData(data)) != expected)
                        mismatched.Add(id);
                }

                if (mismatched.Count > 0)
                {
                    return new MprMergeResult
                    {
                        Message = $"{mismatched.Count} model file(s) in mprcontents don't match the merged index (still conflicted or changed). Resolve them first, or merge in Studio Pro.",
                        MismatchedUnits = mismatched,
                        OursChanged = oursChanged,
                        TheirsChanged = theirsChanged,
                    };
                }

                var bytes = Write(oursMpr, o, meta, merged, tmp);
                return new MprMergeResult
                {
                    Success = true,
                    Merged = bytes,
                    OursChanged = oursChanged,
                    TheirsChanged = theirsChanged,
                    Message = $"Model index merged: {oursChanged} element(s) changed on this side, {theirsChanged} on the other, no overlap.",
                };
            }
            catch (Exception e)
            {
                return Fail($"The model index could not be read: {e.Message}");
            }
            finally
            {
                foreach (var f in tmp)
                {
                    try
                    { File.Delete(f); }
                    catch { /* best effort */ }
                }
            }
        }

        private static readonly string[] KnownTables = ["_MetaData", "Unit", "_Transaction"];

        private sealed class Index
        {
            public HashSet<string> Tables { get; } = new(StringComparer.OrdinalIgnoreCase);
            public List<string> UnitColumns { get; } = [];
            public List<object[]> Meta { get; } = [];
            public Dictionary<string, object[]> Units { get; } = new();
        }

        private static MprMergeResult Fail(string message) => new() { Message = message };

        private static string TempFile(byte[] bytes, List<string> tmp)
        {
            var path = Path.Combine(Path.GetTempPath(), $"tributarygit-mprmerge-{Guid.NewGuid():N}.sqlite");
            tmp.Add(path);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>
        ///     Returns a copy of <paramref name="mpr"/> with the ContentsHash of one unit replaced (and a new transaction id,
        ///     as Studio Pro writes with every model change). null when the unit has no row or there is no hash column.
        /// </summary>
        public static byte[] SetContentsHash(byte[] mpr, Guid unitId, string hash)
        {
            if (mpr == null || unitId == Guid.Empty)
                return null;

            var tmp = new List<string>();
            try
            {
                var file = TempFile(mpr, tmp);
                using (var conn = Open(file, SqliteOpenMode.ReadWrite))
                {
                    using var tx = conn.BeginTransaction();
                    using (var upd = conn.CreateCommand())
                    {
                        upd.Transaction = tx;
                        // Also clear Studio Pro's own conflict marker for this document (a merge started in Studio Pro).
                        var hasConflictColumn = false;
                        using (var cols = conn.CreateCommand())
                        {
                            cols.Transaction = tx;
                            cols.CommandText = "SELECT count(*) FROM pragma_table_info('Unit') WHERE name = 'ContentsConflicts'";
                            hasConflictColumn = Convert.ToInt64(cols.ExecuteScalar()) > 0;
                        }
                        upd.CommandText = hasConflictColumn
                            ? "UPDATE Unit SET ContentsHash = $h, ContentsConflicts = '' WHERE UnitID = $id"
                            : "UPDATE Unit SET ContentsHash = $h WHERE UnitID = $id";
                        upd.Parameters.AddWithValue("$h", hash);
                        upd.Parameters.AddWithValue("$id", unitId.ToByteArray());
                        if (upd.ExecuteNonQuery() != 1)
                            return null;
                    }

                    using (var check = conn.CreateCommand())
                    {
                        check.Transaction = tx;
                        check.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='_Transaction'";
                        if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                        {
                            using var t = conn.CreateCommand();
                            t.Transaction = tx;
                            t.CommandText = "UPDATE _Transaction SET LastTransactionID = $id";
                            t.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
                            t.ExecuteNonQuery();
                        }
                    }

                    tx.Commit();
                }
                return File.ReadAllBytes(file);
            }
            catch (SqliteException)
            {
                return null;
            }
            finally
            {
                foreach (var f in tmp)
                {
                    try
                    { File.Delete(f); }
                    catch { /* best effort */ }
                }
            }
        }

        /// <summary>
        ///     Like <see cref="SetContentsHash"/>, but on the model index itself, in one small SQLite transaction (SQLite's
        ///     own locking, waiting up to 10 s). Safe while Studio Pro has the app open: nothing it wrote meanwhile is
        ///     replaced, only this row. False when the unit has no row or the index cannot be written.
        /// </summary>
        public static bool SetContentsHashInPlace(string mprFullPath, Guid unitId, string hash)
        {
            if (unitId == Guid.Empty || !File.Exists(mprFullPath))
                return false;

            try
            {
                var cs = new SqliteConnectionStringBuilder { DataSource = mprFullPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 10 }.ToString();
                using var conn = new SqliteConnection(cs);
                conn.Open();
                using var tx = conn.BeginTransaction();

                var hasConflictColumn = false;
                using (var cols = conn.CreateCommand())
                {
                    cols.Transaction = tx;
                    cols.CommandText = "SELECT count(*) FROM pragma_table_info('Unit') WHERE name = 'ContentsConflicts'";
                    hasConflictColumn = Convert.ToInt64(cols.ExecuteScalar()) > 0;
                }

                using (var upd = conn.CreateCommand())
                {
                    upd.Transaction = tx;
                    upd.CommandText = hasConflictColumn
                        ? "UPDATE Unit SET ContentsHash = $h, ContentsConflicts = '' WHERE UnitID = $id"
                        : "UPDATE Unit SET ContentsHash = $h WHERE UnitID = $id";
                    upd.Parameters.AddWithValue("$h", hash);
                    upd.Parameters.AddWithValue("$id", unitId.ToByteArray());
                    if (upd.ExecuteNonQuery() != 1)
                    {
                        tx.Rollback();
                        return false;
                    }
                }

                using (var check = conn.CreateCommand())
                {
                    check.Transaction = tx;
                    check.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='_Transaction'";
                    if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                    {
                        using var t = conn.CreateCommand();
                        t.Transaction = tx;
                        t.CommandText = "UPDATE _Transaction SET LastTransactionID = $id";
                        t.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
                        t.ExecuteNonQuery();
                    }
                }

                tx.Commit();
                return true;
            }
            catch (SqliteException)
            {
                return false;
            }
        }

        private static SqliteConnection Open(string file, SqliteOpenMode mode)
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = file, Mode = mode, Pooling = false }.ToString();
            var conn = new SqliteConnection(cs);
            conn.Open();
            return conn;
        }

        private static Index Load(byte[] bytes, List<string> tmp)
        {
            var idx = new Index();
            using var conn = Open(TempFile(bytes, tmp), SqliteOpenMode.ReadOnly);

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    idx.Tables.Add(r.GetString(0));
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info('Unit')";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    idx.UnitColumns.Add(r.GetString(1));
            }

            if (idx.UnitColumns.Count == 0 || !idx.UnitColumns[0].Equals("UnitID", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("unexpected Unit table");

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM Unit";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var row = new object[r.FieldCount];
                    r.GetValues(row);
                    idx.Units[KeyOf(row[0])] = row;
                }
            }

            if (idx.Tables.Contains("_MetaData"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT * FROM _MetaData";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var row = new object[r.FieldCount];
                    r.GetValues(row);
                    idx.Meta.Add(row);
                }
            }

            return idx;
        }

        private static byte[] Write(byte[] oursMpr, Index ours, List<object[]> meta, Dictionary<string, object[]> merged, List<string> tmp)
        {
            var file = TempFile(oursMpr, tmp);
            using (var conn = Open(file, SqliteOpenMode.ReadWrite))
            {
                using var tx = conn.BeginTransaction();

                foreach (var key in ours.Units.Keys)
                {
                    if (merged.ContainsKey(key))
                        continue;
                    using var del = conn.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM Unit WHERE UnitID = $id";
                    del.Parameters.AddWithValue("$id", ours.Units[key][0]);
                    del.ExecuteNonQuery();
                }

                var cols = string.Join(", ", ours.UnitColumns.Select(c => $"\"{c}\""));
                var pars = string.Join(", ", ours.UnitColumns.Select((_, i) => $"$p{i}"));
                foreach (var (key, row) in merged)
                {
                    if (ours.Units.TryGetValue(key, out var existing) && RowEquals(existing, row))
                        continue;
                    using var ins = conn.CreateCommand();
                    ins.Transaction = tx;
                    ins.CommandText = $"INSERT OR REPLACE INTO Unit ({cols}) VALUES ({pars})";
                    for (var i = 0; i < row.Length; i++)
                        ins.Parameters.AddWithValue($"$p{i}", row[i]);
                    ins.ExecuteNonQuery();
                }

                if (meta != null && !RowsEqual(meta, ours.Meta))
                {
                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM _MetaData";
                        del.ExecuteNonQuery();
                    }
                    foreach (var row in meta)
                    {
                        using var ins = conn.CreateCommand();
                        ins.Transaction = tx;
                        ins.CommandText = $"INSERT INTO _MetaData VALUES ({string.Join(", ", row.Select((_, i) => $"$p{i}"))})";
                        for (var i = 0; i < row.Length; i++)
                            ins.Parameters.AddWithValue($"$p{i}", row[i]);
                        ins.ExecuteNonQuery();
                    }
                }

                if (ours.Tables.Contains("_Transaction"))
                {
                    // Studio Pro writes a new id with every change of the model; do the same.
                    using var upd = conn.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE _Transaction SET LastTransactionID = $id";
                    upd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
                    upd.ExecuteNonQuery();
                }

                tx.Commit();
            }

            return File.ReadAllBytes(file);
        }

        /// <summary>Standard three-way pick: one side changed - take it; both changed the same way - fine; else conflict.</summary>
        private static T Pick<T>(T b, T o, T t, Func<T, T, bool> eq, out bool conflict) where T : class
        {
            conflict = false;
            if (eq(o, t))
                return o;
            if (eq(o, b))
                return t;
            if (eq(t, b))
                return o;
            conflict = true;
            return null;
        }

        private static bool RowsEqual(List<object[]> a, List<object[]> b)
        {
            if (a == null || b == null)
                return a == b;
            return a.Count == b.Count && a.Zip(b).All(p => RowEquals(p.First, p.Second));
        }

        private static bool RowEquals(object[] a, object[] b)
        {
            if (a == null || b == null)
                return a == b;
            if (a.Length != b.Length)
                return false;
            for (var i = 0; i < a.Length; i++)
            {
                var x = a[i];
                var y = b[i];
                if (x is byte[] xb && y is byte[] yb)
                {
                    if (!xb.AsSpan().SequenceEqual(yb))
                        return false;
                }
                else if (!Equals(x, y))
                {
                    return false;
                }
            }
            return true;
        }

        private static string KeyOf(object id) => id switch
        {
            byte[] b => Convert.ToHexString(b),
            _ => id?.ToString() ?? string.Empty,
        };

        private static Guid KeyToGuid(string key)
        {
            if (key.Length == 32)
            {
                try
                { return new Guid(Convert.FromHexString(key)); }
                catch { /* not hex */ }
            }
            return Guid.TryParse(key, out var g) ? g : Guid.Empty;
        }
    }
}
