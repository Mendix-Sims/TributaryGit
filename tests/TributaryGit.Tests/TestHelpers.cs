using System.Diagnostics;
using System.Text;

using Microsoft.Data.Sqlite;

namespace TributaryGit.Tests
{
    /// <summary>Tiny BSON writer for building model-unit fixtures (the app only reads BSON).</summary>
    public sealed class Bson
    {
        private readonly List<(byte Type, string Name, byte[] Payload)> _items = new();

        public Bson Str(string name, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var payload = new byte[4 + bytes.Length + 1];
            BitConverter.GetBytes(bytes.Length + 1).CopyTo(payload, 0);
            bytes.CopyTo(payload, 4);
            _items.Add((0x02, name, payload));
            return this;
        }

        public Bson Int(string name, int value) { _items.Add((0x10, name, BitConverter.GetBytes(value))); return this; }
        public Bson Bool(string name, bool value) { _items.Add((0x08, name, new[] { (byte)(value ? 1 : 0) })); return this; }
        public Bson Double(string name, double value) { _items.Add((0x01, name, BitConverter.GetBytes(value))); return this; }

        public Bson Id(string name, Guid id)
        {
            var payload = new byte[4 + 1 + 16];
            BitConverter.GetBytes(16).CopyTo(payload, 0);
            payload[4] = 0x03;
            id.ToByteArray().CopyTo(payload, 5);
            _items.Add((0x05, name, payload));
            return this;
        }

        public Bson Doc(string name, Bson child) { _items.Add((0x03, name, child.ToBytes())); return this; }

        /// <summary>Mendix-style array: first element is a storage marker (int), then the items.</summary>
        public Bson Arr(string name, params Bson[] items)
        {
            var arr = new Bson().Int("0", 2);
            for (var i = 0; i < items.Length; i++)
                arr.Doc((i + 1).ToString(), items[i]);
            _items.Add((0x04, name, arr.ToBytes()));
            return this;
        }

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[4]);
            foreach (var (type, name, payload) in _items)
            {
                ms.WriteByte(type);
                ms.Write(Encoding.UTF8.GetBytes(name));
                ms.WriteByte(0);
                ms.Write(payload);
            }
            ms.WriteByte(0);
            var bytes = ms.ToArray();
            BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 0);
            return bytes;
        }

        public static Bson Element(string type, Guid id, string name = null)
        {
            var b = new Bson().Id("$ID", id).Str("$Type", type);
            if (name != null)
                b.Str("Name", name);
            return b;
        }
    }

    /// <summary>Builds a v2-style .mpr (SQLite index) in memory.</summary>
    public static class MprBuilder
    {
        public sealed record Unit(Guid Id, Guid Container, string Containment, string Hash);

        public static byte[] Build(string version, IEnumerable<Unit> units)
        {
            var file = Path.Combine(Path.GetTempPath(), $"tg-test-{Guid.NewGuid():N}.mpr");
            try
            {
                using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
                {
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "CREATE TABLE _MetaData (_FormatVersion INTEGER, _ProductVersion TEXT, _BuildVersion TEXT, _SchemaHash TEXT);"
                                    + "CREATE TABLE Unit (UnitID BLOB, ContainerID BLOB, ContainmentName TEXT, TreeConflict INTEGER, ContentsHash TEXT, ContentsConflicts TEXT);";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = "INSERT INTO _MetaData VALUES (2, $v, $v, 'x')";
                    cmd.Parameters.AddWithValue("$v", version);
                    cmd.ExecuteNonQuery();
                    foreach (var u in units)
                    {
                        using var ins = conn.CreateCommand();
                        ins.CommandText = "INSERT INTO Unit VALUES ($id, $c, $n, 0, $h, '')";
                        ins.Parameters.AddWithValue("$id", u.Id.ToByteArray());
                        ins.Parameters.AddWithValue("$c", u.Container.ToByteArray());
                        ins.Parameters.AddWithValue("$n", u.Containment);
                        ins.Parameters.AddWithValue("$h", u.Hash);
                        ins.ExecuteNonQuery();
                    }
                }
                return File.ReadAllBytes(file);
            }
            finally
            {
                try
                { File.Delete(file); }
                catch { /* ignore */ }
            }
        }
    }

    /// <summary>In-memory <see cref="Mendix.ModelSource"/> (path → bytes).</summary>
    public sealed class FakeSource : Mendix.ModelSource
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public override string Description => "fake";
        public override byte[] ReadFile(string relPath) => Files.TryGetValue(relPath.Replace('\\', '/'), out var b) ? b : null;
    }

    /// <summary>Temporary git repository for tests that need real git.</summary>
    public sealed class TempRepo : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tg-repo-{Guid.NewGuid():N}");

        public TempRepo()
        {
            Directory.CreateDirectory(Path);
            Git("init -q");
            Git("symbolic-ref HEAD refs/heads/main"); // `git init -b` needs Git 2.28; the app supports 2.25.1+
            Git("config user.email test@example.invalid");
            Git("config user.name Test");
            Git("config commit.gpgsign false");
        }

        public string Git(string args)
        {
            var psi = new ProcessStartInfo(Native.OS.GitExecutable ?? "git", args)
            {
                WorkingDirectory = Path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
                throw new InvalidOperationException($"git {args} failed: {p.StandardError.ReadToEnd()}");
            return output.Trim();
        }

        public void Dispose()
        {
            try
            {
                foreach (var f in Directory.GetFiles(Path, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(Path, true);
            }
            catch
            {
                // best effort
            }
        }
    }

    public static class GitSetup
    {
        private static readonly object s_lock = new();
        private static bool s_done;

        public static void Ensure()
        {
            lock (s_lock)
            {
                if (s_done)
                    return;
                Native.OS.GitExecutable = Native.OS.FindGitExecutable();
                Native.OS.CredentialHelper = "manager";
                s_done = true;
            }
        }
    }
}
