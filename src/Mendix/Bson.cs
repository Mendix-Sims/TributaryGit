using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     Minimal, allocation-light BSON reader for Mendix model units (*.mxunit and v1 Unit.Contents).
    ///     Hand-written on purpose: the app is published with AOT/trimming, so reflection-based BSON
    ///     libraries are avoided.
    /// </summary>
    public sealed class BsonDocument
    {
        public List<KeyValuePair<string, object>> Elements { get; } = new();

        public object this[string key]
        {
            get
            {
                foreach (var kv in Elements)
                {
                    if (kv.Key.Equals(key, StringComparison.Ordinal))
                        return kv.Value;
                }
                return null;
            }
        }

        public string GetString(string key) => this[key] as string ?? string.Empty;

        /// <summary>Maximum nesting of documents/arrays. Real model units stay far below this; it prevents stack overflows on crafted input.</summary>
        public const int MaxDepth = 128;

        /// <summary>
        ///     Parses a BSON document. Input comes from repository content and is treated as untrusted:
        ///     every length is bounds-checked and nesting is limited. Throws <see cref="FormatException"/> on malformed data.
        /// </summary>
        public static BsonDocument Parse(byte[] data)
        {
            if (data == null || data.Length < 5)
                return null;

            var pos = 0;
            return ReadDocument(data, ref pos, data.Length, 0, out _);
        }

        private static void Need(byte[] d, int pos, int count, int limit)
        {
            if (count < 0 || pos < 0 || pos > limit - count || limit > d.Length)
                throw new FormatException("Truncated or corrupt BSON data");
        }

        private static BsonDocument ReadDocument(byte[] d, ref int pos, int limit, int depth, out List<object> asArray)
        {
            if (depth > MaxDepth)
                throw new FormatException("BSON nesting too deep");

            Need(d, pos, 4, limit);
            var start = pos;
            var size = BitConverter.ToInt32(d, pos);
            if (size < 5)
                throw new FormatException("Invalid BSON document size");
            Need(d, start, size, limit);

            var docLimit = start + size;
            var end = docLimit - 1; // last byte is the 0x00 terminator
            pos += 4;

            var doc = new BsonDocument();
            asArray = new List<object>();

            while (pos < end)
            {
                var type = d[pos++];
                var name = ReadCString(d, ref pos, end);
                var value = ReadValue(d, ref pos, type, end, depth);
                doc.Elements.Add(new KeyValuePair<string, object>(name, value));
                asArray.Add(value);
            }

            pos = docLimit;
            return doc;
        }

        private static object ReadValue(byte[] d, ref int pos, byte type, int limit, int depth)
        {
            switch (type)
            {
                case 0x01:
                    {
                        Need(d, pos, 8, limit);
                        var v = BitConverter.ToDouble(d, pos);
                        pos += 8;
                        return v;
                    }
                case 0x02:
                    {
                        Need(d, pos, 4, limit);
                        var len = BitConverter.ToInt32(d, pos);
                        pos += 4;
                        if (len < 1)
                            throw new FormatException("Invalid BSON string length");
                        Need(d, pos, len, limit);
                        var s = Encoding.UTF8.GetString(d, pos, len - 1);
                        pos += len;
                        return s;
                    }
                case 0x03:
                    return ReadDocument(d, ref pos, limit, depth + 1, out _);
                case 0x04:
                    {
                        ReadDocument(d, ref pos, limit, depth + 1, out var items);
                        return items;
                    }
                case 0x05:
                    {
                        Need(d, pos, 5, limit);
                        var len = BitConverter.ToInt32(d, pos);
                        pos += 4;
                        var subtype = d[pos++];
                        Need(d, pos, len, limit);
                        var bytes = new byte[len];
                        Buffer.BlockCopy(d, pos, bytes, 0, len);
                        pos += len;
                        if (len == 16 && (subtype == 0x00 || subtype == 0x03 || subtype == 0x04))
                            return new Guid(bytes);
                        return bytes;
                    }
                case 0x07:
                    {
                        Need(d, pos, 12, limit);
                        var hex = Convert.ToHexString(d, pos, 12).ToLowerInvariant();
                        pos += 12;
                        return hex;
                    }
                case 0x08:
                    Need(d, pos, 1, limit);
                    return d[pos++] != 0;
                case 0x09:
                    {
                        Need(d, pos, 8, limit);
                        var ms = BitConverter.ToInt64(d, pos);
                        pos += 8;
                        try
                        {
                            return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
                        }
                        catch (ArgumentOutOfRangeException)
                        {
                            return ms;
                        }
                    }
                case 0x0A:
                    return null;
                case 0x10:
                    {
                        Need(d, pos, 4, limit);
                        var v = BitConverter.ToInt32(d, pos);
                        pos += 4;
                        return v;
                    }
                case 0x11:
                case 0x12:
                    {
                        Need(d, pos, 8, limit);
                        var v = BitConverter.ToInt64(d, pos);
                        pos += 8;
                        return v;
                    }
                case 0x13:
                    {
                        Need(d, pos, 16, limit);
                        var hex = Convert.ToHexString(d, pos, 16);
                        pos += 16;
                        return "decimal128:" + hex;
                    }
                default:
                    throw new FormatException($"Unsupported BSON element type 0x{type:X2}");
            }
        }

        private static string ReadCString(byte[] d, ref int pos, int limit)
        {
            var start = pos;
            while (pos < limit && d[pos] != 0)
                pos++;
            if (pos >= limit)
                throw new FormatException("Unterminated BSON element name");
            var s = Encoding.UTF8.GetString(d, start, pos - start);
            pos++;
            return s;
        }

        /// <summary>
        ///     Renders the document as stable, indented, line-oriented text so that a regular line diff is readable.
        /// </summary>
        public string ToReadableText()
        {
            var sb = new StringBuilder(4096);
            WriteDoc(sb, this, 0);
            return sb.ToString();
        }

        private static void WriteDoc(StringBuilder sb, BsonDocument doc, int indent)
        {
            foreach (var kv in doc.Elements)
                WriteMember(sb, kv.Key, kv.Value, indent);
        }

        private static void WriteMember(StringBuilder sb, string key, object value, int indent)
        {
            var pad = new string(' ', indent * 2);
            switch (value)
            {
                case BsonDocument child:
                    sb.Append(pad).Append(key).Append(':');
                    var childType = child.GetString("$Type");
                    if (!string.IsNullOrEmpty(childType))
                        sb.Append(" <").Append(childType).Append('>');
                    sb.Append('\n');
                    WriteDoc(sb, child, indent + 1);
                    break;
                case List<object> list:
                    // Mendix stores a storage-format marker (an int) as the first array element. Skip it.
                    var startIdx = list.Count > 0 && list[0] is int ? 1 : 0;
                    if (list.Count - startIdx == 0)
                    {
                        sb.Append(pad).Append(key).Append(": []\n");
                        break;
                    }
                    sb.Append(pad).Append(key).Append(":\n");
                    for (var i = startIdx; i < list.Count; i++)
                    {
                        if (list[i] is BsonDocument item)
                        {
                            var t = item.GetString("$Type");
                            var n = item.GetString("Name");
                            sb.Append(pad).Append("  - <").Append(t).Append('>');
                            if (!string.IsNullOrEmpty(n))
                                sb.Append(' ').Append(n);
                            sb.Append('\n');
                            WriteDoc(sb, item, indent + 2);
                        }
                        else
                        {
                            sb.Append(pad).Append("  - ").Append(FormatScalar(list[i])).Append('\n');
                        }
                    }
                    break;
                default:
                    // $Type is already printed in the parent header line; $ID values are regenerated by Studio Pro
                    // on many edits and would drown the real changes.
                    if (key == "$Type" || key == "$ID")
                        break;
                    sb.Append(pad).Append(key).Append(": ").Append(FormatScalar(value)).Append('\n');
                    break;
            }
        }

        private static string FormatScalar(object v)
        {
            return v switch
            {
                null => "null",
                string s => "\"" + s.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\"", "\\\"") + "\"",
                bool b => b ? "true" : "false",
                double dbl => dbl.ToString("R", CultureInfo.InvariantCulture),
                Guid g => g.ToString("D"),
                byte[] bytes => $"<binary {bytes.Length} bytes>",
                DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => v.ToString(),
            };
        }
    }
}
