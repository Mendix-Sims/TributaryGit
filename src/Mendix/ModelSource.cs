using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     Reads many blobs through one long-lived `git cat-file --batch` process
    ///     (a Mendix app can have 8,000+ unit files; one process per file would be far too slow).
    /// </summary>
    public sealed class BlobReader : IDisposable
    {
        public BlobReader(string repo)
        {
            var start = new ProcessStartInfo
            {
                FileName = Native.OS.GitExecutable,
                Arguments = "cat-file --batch",
                WorkingDirectory = repo,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            _proc = Process.Start(start)!;
            _proc.ErrorDataReceived += (_, _) => { };
            _proc.BeginErrorReadLine();
            _stdin = new StreamWriter(_proc.StandardInput.BaseStream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = false };
            _stdout = _proc.StandardOutput.BaseStream;
        }

        /// <param name="spec">`rev:path`, or `:path` for the index.</param>
        public byte[] Read(string spec)
        {
            // One request per line: a path containing a line break would desynchronise the protocol.
            if (string.IsNullOrEmpty(spec) || spec.IndexOfAny(['\n', '\r', '\0']) >= 0)
                return null;

            lock (_lock)
            {
                _stdin.Write(spec);
                _stdin.Write('\n');
                _stdin.Flush();

                var header = ReadLine();
                if (string.IsNullOrEmpty(header) || header.EndsWith(" missing", StringComparison.Ordinal) || header.EndsWith(" ambiguous", StringComparison.Ordinal))
                    return null;

                var parts = header.Split(' ');
                if (parts.Length < 3 || !long.TryParse(parts[2], out var size))
                    return null;

                var buf = new byte[size];
                var read = 0;
                while (read < size)
                {
                    var n = _stdout.Read(buf, read, (int)(size - read));
                    if (n <= 0)
                        throw new EndOfStreamException("git cat-file ended unexpectedly");
                    read += n;
                }

                _stdout.ReadByte(); // trailing LF
                return parts[1] == "blob" ? buf : null;
            }
        }

        private string ReadLine()
        {
            var bytes = new List<byte>(96);
            while (true)
            {
                var b = _stdout.ReadByte();
                if (b < 0 || b == '\n')
                    break;
                bytes.Add((byte)b);
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        public void Dispose()
        {
            try
            {
                _stdin.Dispose();
                if (!_proc.WaitForExit(2000))
                    _proc.Kill();
            }
            catch
            {
                // ignore
            }
            _proc.Dispose();
        }

        private readonly Process _proc;
        private readonly StreamWriter _stdin;
        private readonly Stream _stdout;
        private readonly object _lock = new();
    }

    /// <summary>One side of a comparison: the working tree, the index, or a revision.</summary>
    public abstract class ModelSource
    {
        public abstract string Description { get; }
        public abstract byte[] ReadFile(string relPath);

        public static ModelSource WorkingTree(string repo) => new WorkingTreeSource(repo);
        public static ModelSource Index(BlobReader reader) => new RevisionSource(reader, string.Empty);
        public static ModelSource Revision(BlobReader reader, string rev) => new RevisionSource(reader, rev);

        private sealed class WorkingTreeSource(string repo) : ModelSource
        {
            public override string Description => "working tree";
            public override byte[] ReadFile(string relPath) => MprReader.ReadShared(Path.Combine(repo, relPath));
        }

        private sealed class RevisionSource(BlobReader reader, string rev) : ModelSource
        {
            public override string Description => string.IsNullOrEmpty(rev) ? "index" : rev;
            public override byte[] ReadFile(string relPath) => reader.Read($"{rev}:{relPath.Replace('\\', '/')}");
        }
    }

    public sealed class UnitInfo
    {
        public Guid Id { get; init; }
        public string Type { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Module { get; init; } = string.Empty;
        public string ContainmentName { get; init; } = string.Empty;

        public string FriendlyType => MendixProject.FriendlyType(Type);
    }

    /// <summary>The model as it exists in one <see cref="ModelSource"/>.</summary>
    public sealed class ModelSnapshot
    {
        public MprData Mpr { get; }
        public ModelSource Source { get; }
        public bool IsV2 => !Mpr.HasContentsColumn;

        private ModelSnapshot(MprData mpr, ModelSource source)
        {
            Mpr = mpr;
            Source = source;
        }

        public static ModelSnapshot Load(ModelSource source, string mprRelPath)
        {
            var bytes = source.ReadFile(mprRelPath);
            var mpr = MprReader.Parse(bytes);
            return mpr == null ? null : new ModelSnapshot(mpr, source);
        }

        public byte[] ReadUnitContents(Guid id)
        {
            if (!Mpr.Units.TryGetValue(id, out var row))
                return null;
            if (row.Contents != null)
                return row.Contents;
            return Source.ReadFile(MendixProject.UnitRelPath(id));
        }

        public UnitInfo Describe(Guid id)
        {
            if (_described.TryGetValue(id, out var cached))
                return cached;

            Mpr.Units.TryGetValue(id, out var row);
            var doc = SafeParse(ReadUnitContents(id));
            var info = new UnitInfo
            {
                Id = id,
                Type = doc?.GetString("$Type") ?? string.Empty,
                Name = doc?.GetString("Name") ?? string.Empty,
                Module = FindModuleName(id),
                ContainmentName = row?.ContainmentName ?? string.Empty,
            };

            _described[id] = info;
            return info;
        }

        /// <summary>All modules of the app: name -> installed from the Marketplace.</summary>
        public Dictionary<string, bool> Modules()
        {
            var modules = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, row) in Mpr.Units)
            {
                if (!row.ContainmentName.Equals("Modules", StringComparison.Ordinal))
                    continue;
                var doc = SafeParse(ReadUnitContents(id));
                var name = doc?.GetString("Name");
                if (!string.IsNullOrEmpty(name))
                    modules[name] = doc["FromAppStore"] is true;
            }
            return modules;
        }

        /// <summary>Walks up the container chain to the unit that lives in the project's `Modules` containment.</summary>
        public string FindModuleName(Guid id)
        {
            var guard = 0;
            var current = id;
            while (guard++ < 64 && Mpr.Units.TryGetValue(current, out var row))
            {
                if (row.ContainmentName.Equals("Modules", StringComparison.Ordinal))
                {
                    if (_moduleNames.TryGetValue(current, out var name))
                        return name;

                    name = SafeParse(ReadUnitContents(current))?.GetString("Name") ?? string.Empty;
                    _moduleNames[current] = name;
                    return name;
                }

                current = row.ContainerId;
            }

            return string.Empty;
        }

        internal static BsonDocument SafeParse(byte[] data)
        {
            try
            {
                return BsonDocument.Parse(data);
            }
            catch
            {
                return null;
            }
        }

        private readonly Dictionary<Guid, UnitInfo> _described = new();
        private readonly Dictionary<Guid, string> _moduleNames = new();
    }
}
