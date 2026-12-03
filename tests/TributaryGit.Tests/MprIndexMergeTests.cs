using System.Security.Cryptography;

using Microsoft.Data.Sqlite;

using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    public class MprIndexMergeTests
    {
        private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");
        private static readonly Guid C = Guid.Parse("33333333-3333-3333-3333-333333333333");
        private static readonly Guid Container = Guid.Parse("99999999-9999-9999-9999-999999999999");

        private static string Hash(string contents) => Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(contents)));

        /// <summary>Builds a v2 model index with the same tables Studio Pro writes.</summary>
        private static byte[] Mpr(string version, params (Guid id, string contents)[] units)
        {
            var file = Path.Combine(Path.GetTempPath(), $"tg-mpr-test-{Guid.NewGuid():N}.mpr");
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE _MetaData (_FormatVersion INTEGER, _ProductVersion TEXT, _BuildVersion TEXT, _SchemaHash TEXT);
                    CREATE TABLE Unit (UnitID BLOB PRIMARY KEY NOT NULL, ContainerID BLOB, ContainmentName TEXT, TreeConflict LONG, ContentsHash TEXT, ContentsConflicts TEXT);
                    CREATE TABLE _Transaction (LastTransactionID TEXT);
                    INSERT INTO _Transaction VALUES ('00000000-0000-0000-0000-000000000000');
                    """;
                cmd.ExecuteNonQuery();

                using var meta = conn.CreateCommand();
                meta.CommandText = "INSERT INTO _MetaData VALUES (2, $v, $v, 'schema')";
                meta.Parameters.AddWithValue("$v", version);
                meta.ExecuteNonQuery();

                foreach (var (id, contents) in units)
                {
                    using var ins = conn.CreateCommand();
                    ins.CommandText = "INSERT INTO Unit VALUES ($id, $c, 'Documents', 0, $h, '')";
                    ins.Parameters.AddWithValue("$id", id.ToByteArray());
                    ins.Parameters.AddWithValue("$c", Container.ToByteArray());
                    ins.Parameters.AddWithValue("$h", Hash(contents));
                    ins.ExecuteNonQuery();
                }
            }

            var bytes = File.ReadAllBytes(file);
            File.Delete(file);
            return bytes;
        }

        private static Func<string, byte[]> Files(params (Guid id, string contents)[] units)
        {
            var map = units.ToDictionary(u => MendixProject.UnitRelPath(u.id), u => System.Text.Encoding.UTF8.GetBytes(u.contents));
            return path => map.TryGetValue(path, out var b) ? b : null;
        }

        private static Dictionary<Guid, string> Units(byte[] mpr) =>
            MprReader.Parse(mpr).Units.ToDictionary(kv => kv.Key, kv => kv.Value.ContentsHash);

        [Fact]
        public void ChangesOnDifferentElements_AreCombined()
        {
            var baseMpr = Mpr("10.24", (A, "a"), (B, "b"));
            var ours = Mpr("10.24", (A, "a2"), (B, "b"));                // we changed A
            var theirs = Mpr("10.24", (A, "a"), (B, "b"), (C, "c"));     // they added C

            var r = MprIndexMerge.Merge(baseMpr, ours, theirs, Files((A, "a2"), (B, "b"), (C, "c")));

            Assert.True(r.Success, r.Message);
            Assert.Equal(1, r.OursChanged);
            Assert.Equal(1, r.TheirsChanged);
            var units = Units(r.Merged);
            Assert.Equal(3, units.Count);
            Assert.Equal(Hash("a2"), units[A]);
            Assert.Equal(Hash("c"), units[C]);
        }

        [Fact]
        public void DeletionOnOneSide_IsKept()
        {
            var baseMpr = Mpr("10.24", (A, "a"), (B, "b"));
            var ours = Mpr("10.24", (A, "a"));                          // we deleted B
            var theirs = Mpr("10.24", (A, "a3"), (B, "b"));             // they changed A

            var r = MprIndexMerge.Merge(baseMpr, ours, theirs, Files((A, "a3")));

            Assert.True(r.Success, r.Message);
            var units = Units(r.Merged);
            Assert.Single(units);
            Assert.Equal(Hash("a3"), units[A]);
        }

        [Fact]
        public void SameElementChangedOnBothSides_IsARealConflict()
        {
            var baseMpr = Mpr("10.24", (A, "a"));
            var r = MprIndexMerge.Merge(baseMpr, Mpr("10.24", (A, "mine")), Mpr("10.24", (A, "theirs")), Files((A, "mine")));

            Assert.False(r.Success);
            Assert.Null(r.Merged);
            Assert.Equal([A], r.ConflictingUnits);
        }

        [Fact]
        public void SameChangeOnBothSides_IsNotAConflict()
        {
            var baseMpr = Mpr("10.24", (A, "a"));
            var r = MprIndexMerge.Merge(baseMpr, Mpr("10.24", (A, "same")), Mpr("10.24", (A, "same")), Files((A, "same")));
            Assert.True(r.Success, r.Message);
        }

        [Fact]
        public void IndexNotMatchingTheMergedFiles_IsRefused()
        {
            var baseMpr = Mpr("10.24", (A, "a"), (B, "b"));
            var ours = Mpr("10.24", (A, "a2"), (B, "b"));
            var theirs = Mpr("10.24", (A, "a"), (B, "b2"));

            // B's file is still the old one (e.g. its mxunit conflict isn't resolved yet)
            var r = MprIndexMerge.Merge(baseMpr, ours, theirs, Files((A, "a2"), (B, "b")));

            Assert.False(r.Success);
            Assert.Equal([B], r.MismatchedUnits);
        }

        [Fact]
        public void DifferentStudioProVersionsOnBothSides_AreRefused()
        {
            var baseMpr = Mpr("10.24", (A, "a"));
            var r = MprIndexMerge.Merge(baseMpr, Mpr("10.25", (A, "a")), Mpr("11.0", (A, "a")), Files((A, "a")));
            Assert.False(r.Success);
            Assert.Contains("Studio Pro", r.Message);
        }

        [Fact]
        public void StudioProUpgradeOnOneSide_IsTaken()
        {
            var baseMpr = Mpr("10.24", (A, "a"));
            var r = MprIndexMerge.Merge(baseMpr, Mpr("10.24", (A, "a")), Mpr("10.25", (A, "a")), Files((A, "a")));
            Assert.True(r.Success, r.Message);
            Assert.Equal("10.25", MprReader.Parse(r.Merged).ProductVersion);
        }

        [Fact]
        public void MissingCommonVersion_IsRefused()
        {
            var r = MprIndexMerge.Merge(null, Mpr("10.24"), Mpr("10.24"), Files());
            Assert.False(r.Success);
        }
    }
}
